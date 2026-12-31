using System.Security.Cryptography;
using System.Text.Json;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private const int MaxSplitParts = 10_000;
    private const int MaxSplitManifestBytes = 2_000_000;
    private sealed record SplitPartInfo(int Number, long Length, string Sha256);
    private sealed record SplitManifest(int Version, long ArchiveLength, string Sha256, SplitPartInfo[] Parts);

    // ZIP uses PKWARE split volumes. 7Z remains byte-for-byte numbered fragments.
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
        if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && partSizeBytes < 65_536)
            throw new ArgumentOutOfRangeException(nameof(partSizeBytes), "표준 ZIP 분할 크기는 64 KiB 이상이어야 합니다.");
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
        if (FrameworkIO.Exists(output) || FrameworkIO.Exists(SplitManifestPath(output)) || ExistingSplitParts(output).Any() || ExistingStandardZipParts(output).Any())
            throw new IOException("같은 이름의 압축 파일 또는 분할 조각이 이미 있습니다.");
        var stage = Path.Combine(parent, ".dimzip-split-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        var stagedArchive = Path.Combine(stage, Path.GetFileName(output));
        var published = new List<string>();
        try
        {
            if (extension.Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                progress?.Report(ArchiveOperationPhase.Compressing);
                var reporter = detail == null ? null : new CreationProgressReporter(detail);
                reporter?.Begin(ArchiveOperationPhase.Compressing, null);
                var compression = level switch
                {
                    ArchiveCompressionLevel.Fast => System.IO.Compression.CompressionLevel.Fastest,
                    ArchiveCompressionLevel.Balanced => System.IO.Compression.CompressionLevel.Optimal,
                    ArchiveCompressionLevel.Smallest => (System.IO.Compression.CompressionLevel)3,
                    _ => throw new ArgumentOutOfRangeException(nameof(level))
                };
                var verified = Rewrite(stagedArchive, null, inputFiles, [], token, compression, progress, reporter);
                token.ThrowIfCancellationRequested();
                return CreateStandardSplitZip(stagedArchive, output, partSizeBytes, token, verified.Names, verified.FileHashes);
            }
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

    private sealed record SplitCentral(byte[] Bytes, long LocalOffset, int WideOffset, long Compressed, long Expanded);

    private string CreateStandardSplitZip(string stagedArchive, string output, long partSize, CancellationToken token,
        HashSet<string> names, Dictionary<string, byte[]> hashes)
    {
        using var source = new FileStream(stagedArchive, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (source.Length <= partSize)
        {
            source.Dispose();
            if (ExistingStandardZipParts(output).Any()) throw new IOException("기존 ZIP 조각이 있습니다.");
            File.Move(stagedArchive, output);
            return output;
        }
        var end = ReadZipEnd(source);
        if (end.Entries != names.Count || end.CdOffset < 0 || end.CdSize < 0 || end.CdOffset != end.EndPosition - end.CdSize)
            throw new InvalidDataException("ZIP 중앙 디렉터리 범위가 잘못되었습니다.");
        bool zip64 = end.Wide || source.Length >= uint.MaxValue || end.Entries >= ushort.MaxValue;
        var central = new List<SplitCentral>((int)end.Entries);
        source.Position = end.CdOffset;
        for (var i = 0; i < end.Entries; i++)
        {
            token.ThrowIfCancellationRequested();
            var fixedPart = ReadExactly(source, 46);
            if (BitConverter.ToUInt32(fixedPart, 0) != 0x02014b50) throw new InvalidDataException("ZIP 중앙 디렉터리 항목이 잘못되었습니다.");
            var nameLength = BitConverter.ToUInt16(fixedPart, 28);
            var extraLength = BitConverter.ToUInt16(fixedPart, 30);
            var commentLength = BitConverter.ToUInt16(fixedPart, 32);
            var variable = ReadExactly(source, (int)nameLength + extraLength + commentLength);
            long offset = BitConverter.ToUInt32(fixedPart, 42);
            long compressed = BitConverter.ToUInt32(fixedPart, 20);
            long expanded = BitConverter.ToUInt32(fixedPart, 24);
            int wideOffset = -1;
            // ZIP64 values appear in field order only for saturated legacy fields.
            for (int pos = nameLength; pos < nameLength + extraLength;)
            {
                int limit = nameLength + extraLength;
                if (pos + 4 > limit) throw new InvalidDataException("ZIP 확장 필드가 잘렸습니다.");
                int next = pos + 4 + BitConverter.ToUInt16(variable, pos + 2);
                if (next > limit) throw new InvalidDataException("ZIP 확장 필드 길이가 잘못되었습니다.");
                if (BitConverter.ToUInt16(variable, pos) == 1)
                {
                    zip64 = true;
                    int cursor = pos + 4;
                    long Take()
                    {
                        if (cursor + 8 > next) throw new InvalidDataException("ZIP64 필드가 잘렸습니다.");
                        cursor += 8;
                        return checked((long)BitConverter.ToUInt64(variable, cursor - 8));
                    }
                    if (expanded == uint.MaxValue) expanded = Take();
                    if (compressed == uint.MaxValue) compressed = Take();
                    if (offset == uint.MaxValue) { wideOffset = 46 + cursor; offset = Take(); }
                }
                pos = next;
            }
            var record = new byte[46 + variable.Length];
            Buffer.BlockCopy(fixedPart, 0, record, 0, 46);
            Buffer.BlockCopy(variable, 0, record, 46, variable.Length);
            central.Add(new(record, offset, wideOffset, compressed, expanded));
        }
        if (source.Position != (long)end.CdOffset + end.CdSize) throw new InvalidDataException("ZIP 중앙 디렉터리 크기가 맞지 않습니다.");

        var partPaths = new List<string>();
        var byOffset = central.ToDictionary(item => item.LocalOffset);
        var disk = 0;
        FileStream? volume = null;
        long used = 0;
        string VolumePath(int index) => output[..^4] + ".z" + (index + 1).ToString("D2");
        void StartVolume()
        {
            volume?.Flush(true); volume?.Dispose();
            disk = partPaths.Count;
            if (disk >= MaxSplitParts) throw new InvalidDataException("ZIP 분할 볼륨이 너무 많습니다.");
            var path = Path.Combine(Path.GetDirectoryName(stagedArchive)!, Path.GetFileName(VolumePath(disk)));
            volume = new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
            partPaths.Add(path); used = 0;
        }
        void EnsureRecordRoom(int length)
        {
            if (length > partSize) throw new InvalidDataException("ZIP 헤더가 분할 크기보다 큽니다.");
            if (volume is null || used + length > partSize) { StartVolume(); }
        }
        StartVolume();
        try
        {
            volume!.Write(BitConverter.GetBytes(0x08074b50u));
            used = 4;
            source.Position = 0;
            while (source.Position < end.CdOffset)
            {
                token.ThrowIfCancellationRequested();
                var localOffset = source.Position;
                var header = ReadExactly(source, 30);
                if (BitConverter.ToUInt32(header, 0) != 0x04034b50) throw new InvalidDataException("지원하지 않는 ZIP 로컬 항목 구조입니다.");
                var flags = BitConverter.ToUInt16(header, 6);

                if (!byOffset.TryGetValue(localOffset, out var item))
                    throw new InvalidDataException("ZIP 로컬 항목 위치가 잘못되었습니다.");
                var nameLength = BitConverter.ToUInt16(header, 26);
                var extraLength = BitConverter.ToUInt16(header, 28);
                var localVariable = ReadExactly(source, (int)nameLength + extraLength);
                // The Framework streams large entries with a trailing data descriptor.
                // Materialize the known sizes in the local header for seekable readers.
                if ((flags & 8) != 0)
                {
                    header[6] &= 0xf7;
                    item.Bytes[8] &= 0xf7;
                    Buffer.BlockCopy(item.Bytes, 16, header, 14, 12);
                    if (item.Compressed >= uint.MaxValue || item.Expanded >= uint.MaxValue)
                    {
                        if (extraLength != 0) throw new InvalidDataException("ZIP64 로컬 확장 필드가 중복됩니다.");
                        BitConverter.GetBytes((ushort)45).CopyTo(header, 4);
                        BitConverter.GetBytes(uint.MaxValue).CopyTo(header, 18);
                        BitConverter.GetBytes(uint.MaxValue).CopyTo(header, 22);
                        BitConverter.GetBytes((ushort)20).CopyTo(header, 28);
                        Array.Resize(ref localVariable, nameLength + 20);
                        BitConverter.GetBytes(0x00100001).CopyTo(localVariable, nameLength);
                        BitConverter.GetBytes(item.Expanded).CopyTo(localVariable, nameLength + 4);
                        BitConverter.GetBytes(item.Compressed).CopyTo(localVariable, nameLength + 12);
                    }
                }
                var headerLength = 30 + localVariable.Length;
                EnsureRecordRoom(headerLength);
                // The first split signature can push an offset across the 32-bit boundary.
                if (used >= uint.MaxValue && item.WideOffset < 0) StartVolume();
                BitConverter.GetBytes((ushort)disk).CopyTo(item.Bytes, 34);
                if (item.WideOffset >= 0) BitConverter.GetBytes(used).CopyTo(item.Bytes, item.WideOffset);
                else BitConverter.GetBytes(checked((uint)used)).CopyTo(item.Bytes, 42);
                volume!.Write(header); volume!.Write(localVariable); used += headerLength;
                CopyVolumeData(source, () => volume!, item.Compressed, partSize, ref used, token, () => StartVolume());
                if ((flags & 8) != 0)
                {
                    var descriptor = ReadExactly(source, 4);
                    if (BitConverter.ToUInt32(descriptor, 0) == 0x08074b50) descriptor = ReadExactly(source, 4);
                    if (BitConverter.ToUInt32(descriptor, 0) != BitConverter.ToUInt32(item.Bytes, 16))
                        throw new InvalidDataException("ZIP 데이터 설명자 CRC 불일치");
                    ReadExactly(source, item.Expanded >= uint.MaxValue || item.Compressed >= uint.MaxValue ? 16 : 8);
                }
            }

            // Keep the directory, ZIP64 end record and locator together for split readers.
            long directoryBytes = end.CdSize + (zip64 ? 98 : 22);
            if (directoryBytes > partSize) throw new InvalidDataException("ZIP 중앙 디렉터리가 큽니다. 분할 크기를 늘려 주세요.");
            if (used + directoryBytes > partSize) StartVolume();
            long cdStart = used;
            foreach (var item in central)
            {
                token.ThrowIfCancellationRequested();
                volume!.Write(item.Bytes);
            }
            using (var writer = new BinaryWriter(volume!, System.Text.Encoding.UTF8, true))
            {
                if (zip64)
                {
                    long endOffset = volume!.Position;
                    writer.Write(0x06064b50u);
                    writer.Write(44L);
                    writer.Write((ushort)45);
                    writer.Write((ushort)45);
                    writer.Write(disk);
                    writer.Write(disk);
                    writer.Write(end.Entries);
                    writer.Write(end.Entries);
                    writer.Write(end.CdSize);
                    writer.Write(cdStart);
                    writer.Write(0x07064b50u);
                    writer.Write(disk);
                    writer.Write(endOffset);
                    writer.Write(disk + 1);
                }
                writer.Write(0x06054b50u);
                writer.Write((ushort)disk);
                writer.Write((ushort)disk);
                ushort count = (ushort)Math.Min(ushort.MaxValue, end.Entries);
                writer.Write(count);
                writer.Write(count);
                writer.Write((uint)Math.Min(uint.MaxValue, end.CdSize));
                writer.Write((uint)Math.Min(uint.MaxValue, cdStart));
                writer.Write((ushort)0);
            }
            volume!.Flush(true);
            volume.Dispose();
            volume = null;
            source.Dispose();
            File.Delete(stagedArchive);
            File.Move(partPaths[^1], stagedArchive);
            partPaths[^1] = stagedArchive;

            using (var validated = OpenStandardSplitZip(stagedArchive, token))
            {
                if (validated.Entries.Length != names.Count || !names.SetEquals(validated.Entries.Select(e => e.FullName))) throw new InvalidDataException("분할 ZIP 항목 수가 원본과 다릅니다.");
                foreach (var entry in validated.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (hashes.TryGetValue(entry.FullName, out var hash) == entry.IsDirectory)
                        throw new InvalidDataException("분할 ZIP 목록 불일치");
                    if (entry.IsDirectory) continue;
                    using var data = entry.Open();
                    var actual = CopyAndVerify(data, Stream.Null, entry.Length, entry.Crc32 ?? throw new InvalidDataException("ZIP 항목 CRC가 없습니다."), entry.FullName, token);
                    if (!FrameworkCrypto.FixedTimeEquals(hash!, actual)) throw new InvalidDataException("분할 ZIP 원본 대조 실패");
                }
            }
            var stagedFinal = partPaths[^1];
            var total = partPaths.Sum(p => new FileInfo(p).Length);
            if (total < 22) throw new InvalidDataException("분할 ZIP이 잘렸습니다.");
            token.ThrowIfCancellationRequested();
            if (FrameworkIO.Exists(output) || ExistingSplitParts(output).Any() || ExistingStandardZipParts(output).Any()) throw new IOException("분할 ZIP 출력 파일이 이미 있습니다.");
            var published = new List<string>();
            try
            {
                for (var i = 0; i < partPaths.Count - 1; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var target = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileName(partPaths[i]));
                    if (File.Exists(target)) throw new IOException("분할 ZIP 조각이 이미 있습니다.");
                    File.Move(partPaths[i], target); published.Add(target);
                }
                token.ThrowIfCancellationRequested();
                File.Move(stagedFinal, output); published.Add(output);
            }
            catch
            {
                foreach (var path in published) if (File.Exists(path)) File.Delete(path);
                throw;
            }
            return output;
        }
        finally { volume?.Dispose(); }
    }

    private static (long Entries, long CdSize, long CdOffset, long EndPosition, bool Wide) ReadZipEnd(Stream source)
    {
        var length = (int)Math.Min(source.Length, 65_557);
        var tail = new byte[length]; source.Position = source.Length - length; source.ReadExactly(tail);
        for (var i = tail.Length - 22; i >= 0; i--)
        {
            if (BitConverter.ToUInt32(tail, i) != 0x06054b50) continue;
            var comment = BitConverter.ToUInt16(tail, i + 20);
            if (i + 22 + comment != tail.Length) continue;
            long position = source.Length - length + i;
            if (i >= 20 && BitConverter.ToUInt32(tail, i - 20) == 0x07064b50)
            {
                long start = BitConverter.ToInt64(tail, i - 12);
                if (start < 0 || start > position - 76) throw new InvalidDataException("ZIP64 종료 위치가 잘못되었습니다.");
                source.Position = start;
                var wide = ReadExactly(source, 56);
                if (BitConverter.ToUInt32(wide, 0) != 0x06064b50 || BitConverter.ToInt64(wide, 4) != position - start - 32)
                    throw new InvalidDataException("ZIP64 종료 기록이 잘못되었습니다.");
                return (BitConverter.ToInt64(wide, 32), BitConverter.ToInt64(wide, 40), BitConverter.ToInt64(wide, 48), start, true);
            }
            return (BitConverter.ToUInt16(tail, i + 10), BitConverter.ToUInt32(tail, i + 12), BitConverter.ToUInt32(tail, i + 16), position, false);
        }
        throw new InvalidDataException("ZIP 종료 기록을 찾을 수 없습니다.");
    }

    private static byte[] ReadExactly(Stream source, int length)
    {
        var bytes = new byte[length]; source.ReadExactly(bytes); return bytes;
    }

    private static void CopyVolumeData(Stream source, Func<Stream> target, long length, long partSize, ref long used,
        CancellationToken token, Action nextVolume)
    {
        var remaining = (long)length; var buffer = new byte[81920];
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            if (used == partSize) nextVolume();
            var take = (int)Math.Min(Math.Min(buffer.Length, remaining), partSize - used);
            var read = source.Read(buffer, 0, take);
            if (read == 0) throw new InvalidDataException("ZIP 압축 데이터가 잘렸습니다.");
            target().Write(buffer, 0, read); used += read; remaining -= read;
        }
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

    private static IEnumerable<string> ExistingStandardZipParts(string archive)
    {
        if (!Path.GetExtension(archive).Equals(".zip", StringComparison.OrdinalIgnoreCase)) yield break;
        var parent = Path.GetDirectoryName(archive)!;
        var prefix = Path.GetFileNameWithoutExtension(archive) + ".z";
        if (!Directory.Exists(parent)) yield break;
        foreach (var path in Directory.EnumerateFileSystemEntries(parent, prefix + "*"))
        {
            var suffix = Path.GetFileName(path)[prefix.Length..];
            if (suffix.Length >= 2 && suffix.All(c => c >= '0' && c <= '9')) yield return path;
        }
    }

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
