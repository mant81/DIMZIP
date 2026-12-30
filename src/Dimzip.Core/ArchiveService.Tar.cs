using LegacyTar = ICSharpCode.SharpZipLib.Tar;

using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using SharpCompress.Archives;
using SharpCompress.Archives.Tar;
using SharpCompress.Common;
using SharpCompress.Readers;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private static bool IsTarPath(string path) => path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase);
    private static bool IsGzipTar(string path) => !path.EndsWith(".tar", StringComparison.OrdinalIgnoreCase);

    private void CreateTar(string output, IEnumerable<string> inputs, CompressionLevel compression, CancellationToken token, IProgress<ArchiveOperationPhase>? progress, CreationProgressReporter? detail)
    {
        output = Path.GetFullPath(output);
        RejectLinks(output);
        if (File.Exists(output)) throw new IOException("같은 이름의 압축 파일이 이미 있습니다.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        var files = new List<(string Source, string Name, bool IsDirectory, DateTime Modified)>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var expected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var input in inputs)
            {
                token.ThrowIfCancellationRequested();
                var full = Path.GetFullPath(input);
                RejectLinks(full);
                if (full.Equals(output, StringComparison.OrdinalIgnoreCase)) throw new IOException("출력 압축 파일 자체를 추가할 수 없습니다.");
                if (Directory.Exists(full))
                {
                    if (output.StartsWith(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new IOException("압축할 폴더 내부에는 출력 압축 파일을 저장할 수 없습니다.");
                    CollectSevenZipDirectory(full, Path.GetFileName(full), files, names, token);
                }
                else
                {
                    if (!File.Exists(full)) throw new FileNotFoundException("압축할 파일을 찾을 수 없습니다.", full);
                    var name = Path.GetFileName(full);
                    if (!names.Add(name)) throw new IOException($"같은 이름의 항목이 있습니다: {name}");
                    files.Add((full, name, false, File.GetLastWriteTime(full)));
                }
            }
            if (files.Count > limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
            long expanded = 0;
            foreach (var file in files.Where(x => !x.IsDirectory))
            {
                var length = new FileInfo(file.Source).Length;
                if (length > limits.MaxEntryBytes || length > limits.MaxExpandedBytes - expanded) throw new InvalidDataException("압축할 데이터가 작업 한도를 초과합니다.");
                expanded += length;
                using var source = File.OpenRead(file.Source);
                expected.Add(file.Name, HashStream(source, token));
            }
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                detail?.Begin(ArchiveOperationPhase.Compressing, files.Count);
                using (var gzip = IsGzipTar(output) ? CreateGzip(stream, compression) : null)
                // Write exactly two end blocks without record padding.
                using (var writer = new LegacyTar.TarOutputStream((Stream?)gzip ?? stream, 1, System.Text.Encoding.UTF8) { IsStreamOwner = false })
                {
                    foreach (var file in files)
                    {
                        token.ThrowIfCancellationRequested();
                        detail?.StartItem(file.Name, file.IsDirectory ? null : new FileInfo(file.Source).Length);
                        var entry = LegacyTar.TarEntry.CreateTarEntry(file.Name);
                        entry.ModTime = file.Modified.ToUniversalTime();
                        entry.Size = file.IsDirectory ? 0 : new FileInfo(file.Source).Length;
                        WriteLongTarName(writer, entry);
                        writer.PutNextEntry(entry);
                        if (!file.IsDirectory)
                        {
                            using var source = new CancellationReadStream(File.OpenRead(file.Source), token);
                            using var measured = detail?.Track(source);
                            (measured ?? source).CopyTo(writer);
                        }
                        writer.CloseEntry();
                        detail?.FinishItem();
                    }
                }
                stream.Flush(flushToDisk: true);
            }
            progress?.Report(ArchiveOperationPhase.Verifying);
            detail?.Begin(ArchiveOperationPhase.Verifying, null);
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterArchiveWrite, temporary);
            using (var tar = OpenTar(temporary, IsGzipTar(output), token))
            {
                var entries = TarEntries(tar.Archive, new FileInfo(temporary).Length);
                if (entries.Length != names.Count || entries.Any(e => !names.Contains(e.FullName))) throw new InvalidDataException("저장한 TAR의 파일·폴더 목록이 원본과 다릅니다.");
                ValidateExtractionEntries(entries);
                detail?.Begin(ArchiveOperationPhase.Verifying, entries.Length);
                foreach (var entry in entries)
                {
                    detail?.StartItem(entry.FullName, entry.IsDirectory ? null : entry.Length);
                    if (entry.IsDirectory) { detail?.FinishItem(); continue; }
                    using var data = entry.Open();
                    using var measured = detail?.Track(data);
                    var hash = CopyAndVerify(measured ?? data, Stream.Null, entry, token);
                    if (!expected.TryGetValue(entry.FullName, out var original) || !FrameworkCrypto.FixedTimeEquals(hash, original)) throw new InvalidDataException($"원본과 재해제 데이터가 일치하지 않습니다: {entry.FullName}");
                    detail?.FinishItem();
                }
            }
            token.ThrowIfCancellationRequested();
            Checkpoint?.Invoke(ArchiveCheckpoint.BeforeArchivePublish, temporary);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    // SharpZipLib counts characters as bytes here and fails on Korean names over 512 bytes, so write the GNU record directly.
    private static void WriteLongTarName(LegacyTar.TarOutputStream writer, LegacyTar.TarEntry entry)
    {
        var name = System.Text.Encoding.UTF8.GetBytes(entry.Name + "\0");
        if (name.Length <= 100) return;
        var record = LegacyTar.TarEntry.CreateTarEntry("././@LongLink");
        record.TarHeader.TypeFlag = LegacyTar.TarHeader.LF_GNU_LONGNAME;
        record.Size = name.Length;
        writer.PutNextEntry(record);
        writer.Write(name, 0, name.Length);
        writer.CloseEntry();
        // Readers take the name from the record above; the header keeps only its start.
        var shortened = entry.Name;
        while (System.Text.Encoding.UTF8.GetByteCount(shortened) > 99) shortened = shortened.Substring(0, shortened.Length - (char.IsLowSurrogate(shortened[^1]) ? 2 : 1));
        // A trailing separator would turn a file into a folder.
        entry.Name = shortened.TrimEnd('/');
    }

    private ExtractEntry[] TarEntries(IArchive archive, long compressedLength)
    {
        var entries = new List<ExtractEntry>();
        foreach (var entry in archive.Entries)
        {
            if (entry.LinkTarget != null) throw new InvalidDataException("링크 TAR 항목은 안전하게 처리할 수 없습니다.");
            var name = SevenZipName(entry);
            // "tar -C folder ." stores names as ./file and the folder itself as "./".
            while (name.StartsWith("./", StringComparison.Ordinal)) name = name.Substring(2);
            if (name.Length == 0 && entry.IsDirectory) continue;
            entries.Add(new(name, entry.Size, compressedLength, null, 0, entry.IsDirectory, entry.OpenEntryStream, entry.LastModifiedTime));
            if (entries.Count > limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
        }
        return entries.ToArray();
    }

    private void ExtractTar(string path, string destination, IEnumerable<string>? selected, bool overwrite, bool newDirectory, CancellationToken token)
    {
        using var tar = OpenTar(path, IsGzipTar(path), token);
        var entries = TarEntries(tar.Archive, new FileInfo(path).Length);
        ExtractVerifiedEntries(entries, destination, selected, overwrite, newDirectory, token);
    }

    private ArchiveDocument ReadTar(string path, bool test, CancellationToken token)
    {
        using var tar = OpenTar(path, IsGzipTar(path), token);
        var entries = TarEntries(tar.Archive, new FileInfo(path).Length);
        ValidateExtractionEntries(entries);
        var items = new Dictionary<string, ArchiveItem>(StringComparer.Ordinal);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var parts = entry.FullName.TrimEnd('/').Split('/');
            for (var i = 1; i < parts.Length; i++)
            {
                var folder = string.Join("/", parts.Take(i)) + "/";
                items.TryAdd(folder, new(folder, parts[i - 1], true, 0, null, DateTimeOffset.MinValue, test ? IntegrityState.Unknown : IntegrityState.NotChecked));
            }
            if (test && !entry.IsDirectory)
            {
                using var source = entry.Open();
                CopyAndVerify(source, Stream.Null, entry, token);
            }
            items[entry.FullName] = new(entry.FullName, parts.Last(), entry.IsDirectory, entry.Length, null, DateTimeOffset.MinValue, test ? IntegrityState.Unknown : IntegrityState.NotChecked);
        }
        return new(Path.GetFullPath(path), items.Values.ToArray());
    }

    private sealed class TarHandle(IArchive archive, string? temporary) : IDisposable
    {
        public IArchive Archive { get; } = archive;
        public void Dispose() { Archive.Dispose(); if (temporary != null && File.Exists(temporary)) File.Delete(temporary); }
    }

    private TarHandle OpenTar(string path, bool gzip, CancellationToken token)
    {
        var options = new ReaderOptions { LeaveStreamOpen = false, ArchiveEncoding = new ArchiveEncoding { Default = System.Text.Encoding.UTF8 } };
        if (!gzip)
        {
            ValidateTarStructure(path, token);
            return new(TarArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(path), options), null);
        }
        var temporary = Path.Combine(Path.GetTempPath(), "dimzip-tar-" + Guid.NewGuid().ToString("N") + ".tar");
        try
        {
            using (var input = File.OpenRead(path))
            using (var decoder = new GZipStream(input, CompressionMode.Decompress))
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long length = 0;
                uint crc = uint.MaxValue;
                var max = limits.MaxExpandedBytes + Math.Min(long.MaxValue - limits.MaxExpandedBytes, (long)limits.MaxEntries * 1024 * 1024);
                int read;
                while ((read = decoder.Read(buffer)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (read > max - length) throw new InvalidDataException("TAR 데이터 크기가 작업 한도를 초과합니다.");
                    length += read;
                    if ((double)length / Math.Max(1, input.Length) > limits.MaxCompressionRatio) throw new InvalidDataException("TAR 전체 압축률이 작업 한도를 초과합니다.");
                    foreach (var value in buffer.AsSpan(0, read))
                    {
                        crc ^= value;
                        for (var bit = 0; bit < 8; bit++) crc = (crc >> 1) ^ (0xEDB88320u & (uint)-(int)(crc & 1));
                    }
                    output.Write(buffer, 0, read);
                }
                if (input.Length < 18) throw new InvalidDataException("GZip 종료 정보가 없습니다.");
                input.Position = input.Length - 8;
                Span<byte> trailer = stackalloc byte[8];
                input.ReadExactly(trailer);
                if (BinaryPrimitives.ReadUInt32LittleEndian(trailer) != ~crc || BinaryPrimitives.ReadUInt32LittleEndian(trailer[4..]) != unchecked((uint)length)) throw new InvalidDataException("GZip 체크섬 또는 크기가 일치하지 않습니다.");
            }
            ValidateTarStructure(temporary, token);
            return new(TarArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(temporary), options), temporary);
        }
        catch { if (File.Exists(temporary)) File.Delete(temporary); throw; }
    }

    private void ValidateTarStructure(string path, CancellationToken token)
    {
        using var input = File.OpenRead(path);
        if (input.Length < 1024 || input.Length % 512 != 0) throw new InvalidDataException("TAR 파일이 잘렸습니다.");
        var header = new byte[512];
        long rawCount = 0;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            if (input.Position > input.Length - 512) throw new InvalidDataException("TAR 종료 블록이 없습니다.");
            input.ReadExactly(header);
            if (header.All(b => b == 0)) break;
            if (++rawCount > (long)limits.MaxEntries * 3 + 1) throw new InvalidDataException("TAR 헤더 수가 작업 한도를 초과합니다.");
            var expected = ReadTarNumber(header.AsSpan(148, 8));
            long sum = 0;
            for (var i = 0; i < header.Length; i++) sum += i is >= 148 and < 156 ? 32 : header[i];
            if (sum != expected) throw new InvalidDataException("TAR 헤더 체크섬이 일치하지 않습니다.");
            // TarInputStream may skip special entries. Check the raw type before decoding.
            if (header[156] is not (0 or (byte)'0' or (byte)'5' or (byte)'x' or (byte)'g' or (byte)'L'))
                throw new InvalidDataException("링크 또는 특수 TAR 항목은 지원하지 않습니다.");
            var size = ReadTarNumber(header.AsSpan(124, 12));
            if (header[156] is (byte)'x' or (byte)'g' or (byte)'L' && size > 1024 * 1024) throw new InvalidDataException("TAR 확장 헤더가 작업 한도를 초과합니다.");
            if (size < 0 || size > input.Length - input.Position || size > long.MaxValue - 511) throw new InvalidDataException("TAR 항목이 잘렸습니다.");
            var padded = (size + 511) / 512 * 512;
            if (padded > input.Length - input.Position) throw new InvalidDataException("TAR 항목이 잘렸습니다.");
            input.Position += padded;
        }
        if (input.Length - input.Position < 512) throw new InvalidDataException("TAR 종료 블록이 잘렸습니다.");
        var padding = new byte[81920];
        int read;
        while ((read = input.Read(padding)) != 0)
        {
            token.ThrowIfCancellationRequested();
            if (padding.AsSpan(0, read).IndexOfAnyExcept((byte)0) >= 0) throw new InvalidDataException("TAR 종료 블록 뒤에 데이터가 있습니다.");
        }
        input.Position = 0;
        using var reader = new LegacyTar.TarInputStream(input, System.Text.Encoding.UTF8) { IsStreamOwner = false };
        LegacyTar.TarEntry? entry;
        long total = 0;
        var count = 0;
        while ((entry = reader.GetNextEntry()) != null)
        {
            token.ThrowIfCancellationRequested();
            if (++count > limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
            if (entry.TarHeader.TypeFlag is not (0 or (byte)'0' or (byte)'5')) throw new InvalidDataException("링크 또는 특수 TAR 항목은 지원하지 않습니다.");
            if (entry.Size < 0 || entry.Size > limits.MaxEntryBytes || entry.Size > limits.MaxExpandedBytes - total) throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
            total += entry.Size;
            if (!entry.IsDirectory) CopyAndVerify(reader, Stream.Null, entry.Size, null, entry.Name, token);
        }
    }

    private static long ReadTarNumber(ReadOnlySpan<byte> bytes)
    {
        if ((bytes[0] & 0x80) != 0)
        {
            if ((bytes[0] & 0x40) != 0) throw new InvalidDataException("음수 TAR 크기는 지원하지 않습니다.");
            long number = bytes[0] & 0x3F;
            foreach (var b in bytes[1..]) { if (number > (long.MaxValue - b) / 256) throw new InvalidDataException("TAR 숫자가 너무 큽니다."); number = number * 256 + b; }
            return number;
        }
        long value = 0;
        var started = false;
        foreach (var b in bytes)
        {
            if (b is 0 or 32) { if (started) break; continue; }
            if (b < '0' || b > '7' || value > (long.MaxValue - (b - '0')) / 8) throw new InvalidDataException("TAR 숫자 필드가 올바르지 않습니다.");
            started = true;
            value = value * 8 + b - '0';
        }
        return value;
    }

    private sealed class CancellationReadStream(Stream inner, CancellationToken token) : Stream
    {
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override int Read(byte[] buffer, int offset, int count) { token.ThrowIfCancellationRequested(); return inner.Read(buffer, offset, count); }
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void Flush() => inner.Flush();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
