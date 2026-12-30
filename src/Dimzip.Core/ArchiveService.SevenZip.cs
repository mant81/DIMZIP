using System.IO.Compression;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    // SevenZipWriter may keep encoding buffered data after the last source read.
    // Stop writes and header finalization too. The caller owns the staging file.
    private sealed class SevenZipOutput(Stream inner, CancellationToken token) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => inner.CanWrite;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) { token.ThrowIfCancellationRequested(); inner.SetLength(value); }
        public override void Flush() { token.ThrowIfCancellationRequested(); inner.Flush(); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            return inner.Read(buffer, offset, count);
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            token.ThrowIfCancellationRequested();
            inner.Write(buffer, offset, count);
        }
        public override void WriteByte(byte value)
        {
            token.ThrowIfCancellationRequested();
            inner.WriteByte(value);
        }
    }

    private static string SevenZipName(IArchiveEntry entry)
    {
        var name = entry.Key?.Replace('\\', '/') ?? throw new InvalidDataException("7Z 항목 경로를 확인할 수 없습니다.");
        return entry.IsDirectory ? name.TrimEnd('/') + "/" : name;
    }

    private void ValidateExtractionEntries(IReadOnlyCollection<ExtractEntry> entries, CancellationToken token = default)
    {
        if (entries.Count > limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
        var root = Path.Combine(Path.GetTempPath(), "dimzip-entry-layout");
        var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        long expanded = 0;
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Length < 0 || entry.Length > limits.MaxEntryBytes || entry.Length > limits.MaxExpandedBytes - expanded)
                throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
            expanded += entry.Length;
            if ((double)entry.Length / Math.Max(1, entry.CompressedLength) > limits.MaxCompressionRatio)
                throw new InvalidDataException("압축률이 작업 한도를 초과합니다.");
            var path = SafeTarget(root, entry.FullName);
            if (!paths.TryAdd(path, entry.IsDirectory)) throw new InvalidDataException("해제 경로가 중복됩니다.");
            if (entry.IsDirectory && entry.Length != 0) throw new InvalidDataException("폴더 항목에 파일 데이터가 있습니다.");
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 || (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("링크 항목은 해제할 수 없습니다.");
        }
        ValidateParents(paths, root, token);
    }

    private void ValidateSevenZipForRead(IReadOnlyCollection<IArchiveEntry> entries, string path, CancellationToken token)
    {
        ValidateSevenZipAttributes(entries, token);
        var compressedLength = new FileInfo(path).Length;
        ValidateExtractionEntries(entries.Select(e => new ExtractEntry(SevenZipName(e), e.Size, compressedLength, (uint)e.Crc, e.Attrib ?? 0, e.IsDirectory, e.OpenEntryStream)).ToArray(), token);
        var expanded = entries.Sum(e => e.Size);
        if ((double)expanded / Math.Max(1, compressedLength) > limits.MaxCompressionRatio)
            throw new InvalidDataException("7Z 전체 압축률이 작업 한도를 초과합니다.");
    }
    private ArchiveDocument ReadSevenZip(string path, bool test, CancellationToken token)
    {
        using var archive = SevenZipArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(path));
        var entries = archive.Entries.ToArray();
        ValidateSevenZipForRead(entries, path, token);
        var items = new Dictionary<string, ArchiveItem>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var name = SevenZipName(entry);
            var parts = name.TrimEnd('/').Split('/');
            var modified = entry.LastModifiedTime is DateTime date ? new DateTimeOffset(date) : DateTimeOffset.MinValue;
            // Every inserted folder already has its ancestors in the listing.
            for (var i = parts.Length - 1; i > 0; i--)
            {
                var folder = string.Join("/", parts, 0, i) + "/";
                if (items.ContainsKey(folder)) break;
                items.Add(folder, new(folder, parts[i - 1], true, 0, null, modified));
            }
            var state = IntegrityState.NotChecked;
            if (test)
            {
                // SharpCompress exposes absent CRC as zero. For nonempty files this is ambiguous; do not claim corruption or success.
                if (entry.IsEncrypted || entry.Size > 0 && entry.Crc == 0) state = IntegrityState.Unknown;
                else if (entry.IsDirectory) state = IntegrityState.Passed;
                else
                {
                    Stream data;
                    try { data = entry.OpenEntryStream(); }
                    catch (Exception ex) when (ex is NotSupportedException or InvalidDataException or IOException) { state = IntegrityState.Unknown; items[name] = new(name, parts.Last(), false, entry.Size, null, modified, state); continue; }
                    using (data)
                    {
                        try { CopyAndVerify(data, Stream.Null, entry.Size, (uint)entry.Crc, name, token); state = IntegrityState.Passed; }
                        catch (Exception ex) when (ex is IOException or InvalidDataException) { state = IntegrityState.Failed; }
                    }
                }
            }
            items[name] = new(name, parts.Last(), entry.IsDirectory, entry.Size, null, modified, state);
        }
        if (test)
            foreach (var folder in items.Values.Where(x => x.IsDirectory).ToArray())
            {
                var descendants = items.Values.Where(x => !x.IsDirectory && x.FullName.StartsWith(folder.FullName, StringComparison.Ordinal)).ToArray();
                items[folder.FullName] = folder with { Integrity = descendants.Any(x => x.Integrity == IntegrityState.Failed) ? IntegrityState.Failed : descendants.Any(x => x.Integrity == IntegrityState.Unknown) ? IntegrityState.Unknown : IntegrityState.Passed };
            }
        return new(Path.GetFullPath(path), items.Values.ToArray()) { IsSevenZip = true };
    }
}
