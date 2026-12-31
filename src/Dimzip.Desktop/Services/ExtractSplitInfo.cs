using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using Dimzip.Desktop.ViewModels;

namespace Dimzip.Desktop.Services;

internal sealed record ExtractSplitInfo(int Total, long? TotalBytes, bool HasExpectedTotal, int Found, IReadOnlyList<string> Missing)
{
    private const int MaxParts = 10_000;
    public string TotalText => (HasExpectedTotal ? $"{Total:N0}개" : $"{Total:N0}개 이상") +
        (TotalBytes is long bytes ? $" (약 {EntryRow.FormatSize(bytes)})" : "");
    public string FoundText => $"{Found:N0}개";
    public string MissingText => Missing.Count == 0 ? "없음" : $"{Missing.Count:N0}개 ({Missing[0]}{(Missing.Count > 1 ? " 외" : "")})";
    public string? MissingFiles => Missing.Count == 0 ? null : string.Join(", ", Missing.Take(20));
    public bool HasMissing => Missing.Count > 0;
    public string SummaryText => $"총 {Total:N0}개{(HasExpectedTotal ? "" : " 이상")} ({Found:N0}개 확인{(HasMissing ? $", {Missing.Count:N0}개 누락" : "")})";

    public static ExtractSplitInfo? Read(string path, CancellationToken token)
    {
        try
        {
            return Inspect(path, token);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or OverflowException)
        {
            // The engine still determines whether an archive can open if optional UI metadata is unavailable.
            return null;
        }
    }

    private static ExtractSplitInfo? Inspect(string path, CancellationToken token)
    {
        var name = Path.GetFileName(path);
        var raw = name.EndsWith(".zip.001", StringComparison.OrdinalIgnoreCase) ||
            name.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase);
        var zip = name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) &&
            (File.Exists(Path.ChangeExtension(path, ".z01")) || ReadZipDiskCount(path) is > 1);
        var rar = Regex.Match(name, @"^(.*)\.part(0*1)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!raw && !zip && !rar.Success) return null;

        var parent = Path.GetDirectoryName(path)!;
        var prefix = raw ? name[..^3] : zip ? name[..^3] + "z" : rar.Groups[1].Value + ".part";
        var suffix = rar.Success ? ".rar" : "";
        var digits = raw ? 3 : zip ? 2 : rar.Groups[2].Length;
        var pattern = new Regex("^" + Regex.Escape(prefix) + @"([0-9]+)" + Regex.Escape(suffix) + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var parts = new Dictionary<int, long>();
        foreach (var candidate in Directory.EnumerateFiles(parent, prefix + "*" + suffix))
        {
            token.ThrowIfCancellationRequested();
            var match = pattern.Match(Path.GetFileName(candidate));
            if (!match.Success || (!rar.Success && match.Groups[1].Length < digits)) continue;
            if (!int.TryParse(match.Groups[1].Value, out var number) || number is < 1 or > MaxParts ||
                parts.ContainsKey(number)) return null;
            parts.Add(number, new FileInfo(candidate).Length);
        }
        var manifest = raw ? ReadManifest(path[..^4] + ".dimzip-parts.json") : null;
        var highest = Math.Max(parts.Keys.DefaultIfEmpty().Max(), manifest?.Count ?? 0);
        if (zip)
        {
            var diskCount = ReadZipDiskCount(path);
            if (diskCount is > 1 and <= MaxParts) highest = Math.Max(highest, diskCount.Value - 1);
        }
        if (highest == 0) return null;
        var missing = Enumerable.Range(1, highest).Where(number => !parts.ContainsKey(number))
            .Select(number => prefix + number.ToString($"D{digits}") + suffix).ToArray();
        var lastPartCount = zip ? 1 : 0;
        var bytes = manifest?.Bytes ?? (missing.Length == 0 ? parts.Values.Sum() + (zip ? new FileInfo(path).Length : 0) : (long?)null);
        return new ExtractSplitInfo(highest + lastPartCount, bytes, manifest is not null || zip && highest > 0, parts.Count + lastPartCount, missing);
    }

    // EOCD's "this disk number" is zero based and includes the final .zip volume.
    internal static int? ReadZipDiskCount(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length < 22) return null;
        var length = (int)Math.Min(info.Length, 22 + ushort.MaxValue);
        var bytes = new byte[length];
        using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
        {
            stream.Seek(-length, SeekOrigin.End);
            var read = 0;
            while (read < length)
            {
                var amount = stream.Read(bytes, read, length - read);
                if (amount == 0) return null;
                read += amount;
            }
        }
        for (var offset = bytes.Length - 22; offset >= 0; offset--)
        {
            if (BitConverter.ToUInt32(bytes, offset) != 0x06054b50) continue;
            var commentLength = BitConverter.ToUInt16(bytes, offset + 20);
            if (offset + 22 + commentLength != bytes.Length) continue;
            return BitConverter.ToUInt16(bytes, offset + 4) + 1;
        }
        return null;
    }

    private static (int Count, long Bytes)? ReadManifest(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > 2_000_000 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
            return null;
        using var stream = File.OpenRead(path);
        if (stream.Length > 2_000_000) return null;
        using var document = JsonDocument.Parse(stream);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            !root.TryGetProperty("Version", out var version) || version.ValueKind != JsonValueKind.Number ||
            !version.TryGetInt32(out var number) || number != 1 ||
            !root.TryGetProperty("ArchiveLength", out var archiveLength) || archiveLength.ValueKind != JsonValueKind.Number ||
            !archiveLength.TryGetInt64(out var bytes) || bytes <= 0 ||
            !root.TryGetProperty("Parts", out var parts) || parts.ValueKind != JsonValueKind.Array ||
            parts.GetArrayLength() is < 1 or > MaxParts) return null;
        var expected = 1;
        foreach (var part in parts.EnumerateArray())
        {
            if (part.ValueKind != JsonValueKind.Object ||
                !part.TryGetProperty("Number", out var index) || index.ValueKind != JsonValueKind.Number ||
                !index.TryGetInt32(out var actual) || actual != expected++) return null;
        }
        return (parts.GetArrayLength(), bytes);
    }
}
