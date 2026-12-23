using System.Security.Cryptography;
using System.Text.Json;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private const int MaxSplitParts = 10_000;
    private const int MaxSplitManifestBytes = 2_000_000;
    private sealed record SplitPartInfo(int Number, long Length, string Sha256);
    private sealed record SplitManifest(int Version, long ArchiveLength, string Sha256, SplitPartInfo[] Parts);

    // These are byte-for-byte archive fragments, not PKWARE .z01 multi-disk ZIP volumes.
    public Task<string> CreateSplitAsync(string output, IEnumerable<string> inputFiles, long partSizeBytes,
        ArchiveCompressionLevel level, CancellationToken cancellationToken = default,
        IProgress<ArchiveOperationPhase>? progress = null, IProgress<ArchiveCreationProgress>? detailedProgress = null)
        => Task.Run(() => CreateSplit(output, inputFiles.ToArray(), partSizeBytes, level,
            cancellationToken, progress, detailedProgress), cancellationToken);

    private string CreateSplit(string output, string[] inputFiles, long partSizeBytes, ArchiveCompressionLevel level,
        CancellationToken token, IProgress<ArchiveOperationPhase>? progress, IProgress<ArchiveCreationProgress>? detail)
    {
        output = Path.GetFullPath(output);
        var extension = Path.GetExtension(output);
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) &&
            !extension.Equals(".7z", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("분할 압축 생성은 ZIP과 7Z만 지원합니다. RAR 생성은 지원하지 않습니다.");
        if (partSizeBytes < 1) throw new ArgumentOutOfRangeException(nameof(partSizeBytes), "분할 크기는 1바이트 이상이어야 합니다.");
        RejectLinks(output);
        var parent = Path.GetDirectoryName(output)!;
        foreach (var input in inputFiles)
        {
            var full = Path.GetFullPath(input);
            RejectLinks(full);
            if (full.Equals(output, StringComparison.OrdinalIgnoreCase) ||
                Directory.Exists(full) && output.StartsWith(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                throw new IOException("압축할 항목의 내부 또는 같은 경로에 분할 압축을 저장할 수 없습니다.");
        }
        Directory.CreateDirectory(parent);
        using var lease = LockArchive(output, token);
        if (FrameworkIO.Exists(output) || FrameworkIO.Exists(SplitManifestPath(output)) || ExistingSplitParts(output).Any())
            throw new IOException("같은 이름의 압축 파일 또는 분할 조각이 이미 있습니다.");
        var stage = Path.Combine(parent, ".dimzip-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var stagedArchive = Path.Combine(stage, Path.GetFileName(output));
        var published = new List<string>();
        try
        {
            // CreateAsync verifies every entry against its source before publishing the complete archive in staging.
            CreateAsync(stagedArchive, inputFiles, level, token, progress, detail).GetAwaiter().GetResult();
            token.ThrowIfCancellationRequested();
            var sourceLength = new FileInfo(stagedArchive).Length;
            var partCount = Math.Max(1, sourceLength / partSizeBytes + (sourceLength % partSizeBytes == 0 ? 0 : 1));
            if (partCount > MaxSplitParts) throw new IOException($"분할 조각은 최대 {MaxSplitParts:N0}개까지 만들 수 있습니다.");
            byte[] sourceHash;
            using (var source = File.OpenRead(stagedArchive)) sourceHash = HashStream(source, token);
            using (var source = File.OpenRead(stagedArchive))
            {
                for (var number = 1; number <= partCount; number++)
                {
                    token.ThrowIfCancellationRequested();
                    var part = SplitPartPath(stagedArchive, number);
                    using var target = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    CopyPart(source, target, partSizeBytes, token);
                    target.Flush(flushToDisk: true);
                }
                if (source.Position != source.Length) throw new InvalidDataException("분할 조각의 합계가 압축 파일과 다릅니다.");
            }
            var partInfos = new SplitPartInfo[(int)partCount];
            for (var number = 1; number <= partCount; number++)
            {
                token.ThrowIfCancellationRequested();
                var part = SplitPartPath(stagedArchive, number);
                using var stream = File.OpenRead(part);
                partInfos[number - 1] = new SplitPartInfo(number, stream.Length, FrameworkCrypto.ToHexString(HashStream(stream, token)));
            }
            var manifest = new SplitManifest(1, sourceLength, FrameworkCrypto.ToHexString(sourceHash), partInfos);
            using (var manifestStream = new FileStream(SplitManifestPath(stagedArchive), FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(manifestStream, manifest);
                manifestStream.Flush(flushToDisk: true);
            }
            using (var joined = AssembleSplit(SplitPartPath(stagedArchive, 1), token))
            using (var stream = File.OpenRead(joined.ArchivePath))
                if (!FrameworkCrypto.FixedTimeEquals(sourceHash, HashStream(stream, token)))
                    throw new InvalidDataException("분할 조각을 합친 파일이 검증된 압축 파일과 다릅니다.");
            token.ThrowIfCancellationRequested();
            File.Delete(stagedArchive);
            if (FrameworkIO.Exists(output) || FrameworkIO.Exists(SplitManifestPath(output)) || ExistingSplitParts(output).Any())
                throw new IOException("같은 이름의 압축 파일 또는 분할 조각이 이미 있습니다.");
            // Publish .001 last so an interrupted publication has no selectable first volume.
            for (var number = (int)partCount; number >= 2; number--)
            {
                token.ThrowIfCancellationRequested();
                var target = SplitPartPath(output, number);
                RejectLinks(target);
                File.Move(SplitPartPath(stagedArchive, number), target);
                published.Add(target);
            }
            var finalManifest = SplitManifestPath(output);
            File.Move(SplitManifestPath(stagedArchive), finalManifest);
            published.Add(finalManifest);
            token.ThrowIfCancellationRequested();
            var firstPart = SplitPartPath(output, 1);
            File.Move(SplitPartPath(stagedArchive, 1), firstPart);
            published.Add(firstPart);
            return SplitPartPath(output, 1);
        }
        catch
        {
            foreach (var path in published)
                if (File.Exists(path)) File.Delete(path);
            throw;
        }
        finally { if (Directory.Exists(stage)) Directory.Delete(stage, true); }
    }

    private static void CopyPart(Stream source, Stream target, long partSizeBytes, CancellationToken token)
    {
        var buffer = new byte[81920];
        var remaining = partSizeBytes;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = source.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read == 0) break;
            target.Write(buffer, 0, read);
            remaining -= read;
        }
    }

    private static string SplitPartPath(string archive, int number) => archive + "." + number.ToString("D3");
    private static string SplitManifestPath(string archive) => archive + ".dimzip-parts.json";

    private static IEnumerable<string> ExistingSplitParts(string archive)
    {
        var parent = Path.GetDirectoryName(archive)!;
        if (!Directory.Exists(parent)) yield break;
        var stem = Path.GetFileName(archive);
        foreach (var path in Directory.EnumerateFileSystemEntries(parent, stem + ".*"))
        {
            var name = Path.GetFileName(path);
            if (!name.StartsWith(stem + ".", StringComparison.OrdinalIgnoreCase)) continue;
            var suffix = name[(stem.Length + 1)..];
            if (suffix.Length >= 3 && suffix.All(c => c >= '0' && c <= '9')) yield return path;
        }
    }

    private static bool IsRawSplitFirstPart(string path)
    {
        if (!path.EndsWith(".001", StringComparison.OrdinalIgnoreCase)) return false;
        var archive = path[..^4];
        return archive.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ||
            archive.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
    }

    private sealed class AssembledSplit(string directory, string archivePath) : IDisposable
    {
        public string ArchivePath { get; } = archivePath;
        public void Dispose() { if (Directory.Exists(directory)) Directory.Delete(directory, true); }
    }

    private AssembledSplit AssembleSplit(string firstPart, CancellationToken token)
    {
        firstPart = Path.GetFullPath(firstPart);
        if (!IsRawSplitFirstPart(firstPart)) throw new NotSupportedException("첫 번째 ZIP 또는 7Z 분할 파일(.001)을 선택해 주세요.");
        RejectLinks(firstPart);
        var archive = firstPart[..^4];
        var stem = Path.GetFileName(archive);
        var indexed = ExistingSplitParts(archive).Select(path =>
        {
            var suffix = Path.GetFileName(path)[(stem.Length + 1)..];
            return (Path: path, Number: int.TryParse(suffix, out var number) ? number : -1);
        }).OrderBy(part => part.Number).ToArray();
        if (indexed.Length == 0 || indexed.Length > MaxSplitParts || indexed[0].Number != 1 ||
            indexed.Where((part, index) => part.Number != index + 1).Any())
            throw new InvalidDataException("분할 파일이 누락되었거나 번호가 이어지지 않습니다.");
        var maxArchiveBytes = limits.MaxExpandedBytes + Math.Min(2L * 1024 * 1024 * 1024, long.MaxValue - limits.MaxExpandedBytes);
        long total = 0;
        foreach (var part in indexed)
        {
            token.ThrowIfCancellationRequested();
            RejectLinks(part.Path);
            var length = new FileInfo(part.Path).Length;
            if (length <= 0 || length > maxArchiveBytes - total) throw new InvalidDataException("분할 파일의 크기가 작업 한도를 초과하거나 비어 있습니다.");
            total += length;
        }
        SplitManifest? manifest = null;
        var manifestPath = SplitManifestPath(archive);
        if (File.Exists(manifestPath))
        {
            RejectLinks(manifestPath);
            using var manifestStream = File.OpenRead(manifestPath);
            if (manifestStream.Length > MaxSplitManifestBytes) throw new InvalidDataException("분할 파일 검증 정보가 작업 한도를 초과합니다.");
            try { manifest = JsonSerializer.Deserialize<SplitManifest>(manifestStream); }
            catch (JsonException ex) { throw new InvalidDataException("분할 파일 검증 정보를 읽을 수 없습니다.", ex); }
            if (manifest is not { Version: 1, Parts: not null } || manifest.ArchiveLength != total || manifest.Parts.Length != indexed.Length)
                throw new InvalidDataException("분할 파일 검증 정보와 조각 목록이 일치하지 않습니다.");
            for (var index = 0; index < indexed.Length; index++)
            {
                token.ThrowIfCancellationRequested();
                var expected = manifest.Parts[index];
                if (expected.Number != index + 1 || expected.Length != new FileInfo(indexed[index].Path).Length)
                    throw new InvalidDataException("분할 파일 검증 정보와 조각 크기가 다릅니다.");
                using var part = File.OpenRead(indexed[index].Path);
                if (!string.Equals(expected.Sha256, FrameworkCrypto.ToHexString(HashStream(part, token)), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("분할 파일의 SHA-256 검증에 실패했습니다.");
            }
        }
        var directory = Path.Combine(Path.GetTempPath(), "dimzip-split-read-" + Guid.NewGuid().ToString("N"));
        RejectLinks(directory);
        Directory.CreateDirectory(directory);
        var combined = Path.Combine(directory, Path.GetFileName(archive));
        try
        {
            using var output = new FileStream(combined, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            foreach (var part in indexed)
            {
                token.ThrowIfCancellationRequested();
                using var input = new FileStream(part.Path, FileMode.Open, FileAccess.Read, FileShare.Read);
                CopyPart(input, output, long.MaxValue, token);
            }
            output.Flush(flushToDisk: true);
            if (output.Length != total) throw new InvalidDataException("분할 파일의 길이가 읽는 동안 변경되었습니다.");
            if (manifest != null)
            {
                output.Dispose();
                using var joined = File.OpenRead(combined);
                if (!string.Equals(manifest.Sha256, FrameworkCrypto.ToHexString(HashStream(joined, token)), StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("합친 압축 파일의 SHA-256 검증에 실패했습니다.");
            }
            return new AssembledSplit(directory, combined);
        }
        catch
        {
            Directory.Delete(directory, true);
            throw;
        }
    }
}
