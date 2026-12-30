using SharpCompress.Readers;
using SharpCompress.Compressors.BZip2;
using SharpCompress.Compressors.Xz;
using SharpCompress.Compressors.ZStandard;
using SharpCompress.Archives.Rar;
using System.Text.RegularExpressions;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private static bool IsAdditionalPath(string path) => IsStandardSplitZip(path) ||
        Path.GetExtension(path).ToLowerInvariant() is ".rar" or ".gz" or ".bz2" or ".xz" or ".zst" or ".zstd";
    private static bool IsStandardSplitZip(string path) => Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)
        && File.Exists(Path.ChangeExtension(path, ".z01"));

    private sealed class AdditionalHandle(string root, ExtractEntry[] entries) : IDisposable
    {
        public ExtractEntry[] Entries { get; } = entries;
        public void Dispose() { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }

    private AdditionalHandle OpenAdditional(string path, CancellationToken token)
    {
        if (IsStandardSplitZip(path)) return OpenStandardSplitZip(path, token);
        if (Path.GetExtension(path).Equals(".rar", StringComparison.OrdinalIgnoreCase))
            return OpenRar(path, token);
        if (Path.GetExtension(path).ToLowerInvariant() is ".bz2" or ".xz" or ".zst" or ".zstd")
            return OpenSingleCompressed(path, token);
        var scratch = Path.Combine(Path.GetTempPath(), "dimzip-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var result = new List<ExtractEntry>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var compressedLength = new FileInfo(path).Length;
            long expanded = 0;
            using var reader = ReaderFactory.OpenReader(Dimzip.LongPaths.LongPath.Extend(path));
            while (reader.MoveToNextEntry())
            {
                token.ThrowIfCancellationRequested();
                var sourceEntry = reader.Entry;
                if (sourceEntry.IsEncrypted) throw new NotSupportedException("암호화된 압축 파일은 이 형식에서 지원하지 않습니다.");
                if (sourceEntry.LinkTarget != null) throw new InvalidDataException("링크 항목은 안전하게 해제할 수 없습니다.");
                var name = sourceEntry.Key?.Replace('\\', '/');
                if (name is null || string.IsNullOrWhiteSpace(name)) name = Path.GetFileNameWithoutExtension(path);
                if (sourceEntry.IsDirectory) name = name.TrimEnd('/') + "/";
                if (!names.Add(name)) throw new InvalidDataException("압축 파일에 중복된 항목이 있습니다.");
                if (result.Count >= limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
                var staged = SafeTarget(scratch, name);
                if (sourceEntry.IsDirectory)
                {
                    result.Add(new(name, 0, compressedLength, null, 0, true, () => Stream.Null));
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                using (var input = reader.OpenEntryStream())
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int read;
                    long itemLength = 0;
                    while ((read = input.Read(buffer)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (read > limits.MaxEntryBytes - itemLength || read > limits.MaxExpandedBytes - expanded)
                            throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
                        output.Write(buffer, 0, read);
                        itemLength += read;
                        expanded += read;
                    }
                    if (sourceEntry.Size >= 0 && sourceEntry.Size != itemLength)
                        throw new InvalidDataException("압축 항목의 실제 해제 크기가 다릅니다.");
                    output.Flush(flushToDisk: true);
                    uint? crc = sourceEntry.Crc == 0 ? null : (uint)sourceEntry.Crc;
                    result.Add(new(name, itemLength, compressedLength, crc, 0, false, () => File.OpenRead(staged), sourceEntry.LastModifiedTime));
                }
                if (sourceEntry.Crc != 0)
                {
                    using var stagedData = File.OpenRead(staged);
                    CopyAndVerify(stagedData, Stream.Null, result[^1].Length, (uint)sourceEntry.Crc, name, token);
                }
            }
            if (result.Count == 0) throw new InvalidDataException("압축 파일에 해제할 항목이 없습니다.");
            if ((double)expanded / Math.Max(1, compressedLength) > limits.MaxCompressionRatio)
                throw new InvalidDataException("압축률이 작업 한도를 초과합니다.");
            ValidateExtractionEntries(result);
            return new AdditionalHandle(scratch, result.ToArray());
        }
        catch (SharpCompress.Common.ArchiveOperationException ex)
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터가 손상되었거나 끝까지 읽을 수 없습니다.", ex);
        }
        catch (SharpCompress.Common.InvalidFormatException ex)
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터 형식을 읽을 수 없습니다.", ex);
        }
        catch (Exception ex) when (ex.GetType().Name == "DataErrorException")
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터가 손상되었습니다.", ex);
        }
        catch
        {
            Directory.Delete(scratch, true);
            throw;
        }
    }

    private AdditionalHandle OpenStandardSplitZip(string path, CancellationToken token)
    {
        var parts = StandardZipParts(path);
        long compressedLength = 0;
        var maxArchiveBytes = limits.MaxExpandedBytes + Math.Min(2L * 1024 * 1024 * 1024, long.MaxValue - limits.MaxExpandedBytes);
        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            RejectLinks(part);
            var length = new FileInfo(part).Length;
            if (length <= 0 || length > maxArchiveBytes - compressedLength)
                throw new InvalidDataException("ZIP 분할 파일의 크기가 작업 한도를 초과하거나 비어 있습니다.");
            compressedLength += length;
        }
        var scratch = Path.Combine(Path.GetTempPath(), "dimzip-read-" + Guid.NewGuid().ToString("N"));
        RejectLinks(scratch);
        Directory.CreateDirectory(scratch);
        try
        {
            var result = new List<ExtractEntry>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded = 0;
            using var archive = SharpCompress.Archives.Zip.ZipArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(path));
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsEncrypted) throw new NotSupportedException("암호화된 분할 ZIP 파일은 아직 지원하지 않습니다.");
                if (entry.LinkTarget != null) throw new InvalidDataException("링크 항목은 안전하게 해제할 수 없습니다.");
                var name = entry.Key?.Replace('\\', '/');
                if (name is null || string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("ZIP 항목 이름이 없습니다.");
                if (entry.IsDirectory) name = name.TrimEnd('/') + "/";
                if (!names.Add(name)) throw new InvalidDataException("압축 파일에 중복된 항목이 있습니다.");
                if (result.Count >= limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
                var staged = SafeTarget(scratch, name);
                if (entry.IsDirectory)
                {
                    result.Add(new(name, 0, compressedLength, null, 0, true, () => Stream.Null));
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                long itemLength = 0;
                using (var input = entry.OpenEntryStream())
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = input.Read(buffer)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (read > limits.MaxEntryBytes - itemLength || read > limits.MaxExpandedBytes - expanded)
                            throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
                        output.Write(buffer, 0, read);
                        itemLength += read;
                        expanded += read;
                    }
                    if (entry.Size >= 0 && entry.Size != itemLength)
                        throw new InvalidDataException("압축 항목의 실제 해제 크기가 다릅니다.");
                    output.Flush(flushToDisk: true);
                }
                uint? crc = entry.Crc == 0 ? null : (uint)entry.Crc;
                if (crc.HasValue)
                {
                    using var stagedData = File.OpenRead(staged);
                    CopyAndVerify(stagedData, Stream.Null, itemLength, crc, name, token);
                }
                result.Add(new(name, itemLength, compressedLength, crc, 0, false, () => File.OpenRead(staged), entry.LastModifiedTime));
            }
            if (result.Count == 0) throw new InvalidDataException("압축 파일에 해제할 항목이 없습니다.");
            if ((double)expanded / Math.Max(1, compressedLength) > limits.MaxCompressionRatio)
                throw new InvalidDataException("압축률이 작업 한도를 초과합니다.");
            ValidateExtractionEntries(result);
            return new AdditionalHandle(scratch, result.ToArray());
        }
        catch (SharpCompress.Common.ArchiveOperationException ex)
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw new InvalidDataException("ZIP 분할 파일이 누락되었거나 압축 데이터를 끝까지 읽을 수 없습니다.", ex);
        }
        catch (SharpCompress.Common.InvalidFormatException ex)
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw new InvalidDataException("ZIP 분할 파일 형식을 읽을 수 없습니다.", ex);
        }
        catch
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw;
        }
    }

    private static string[] StandardZipParts(string path)
    {
        path = Path.GetFullPath(path);
        var parent = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var pattern = new Regex("^" + Regex.Escape(stem) + @"\.z(\d{2,})$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        var numbered = Directory.EnumerateFiles(parent)
            .Select(part => (Path: part, Match: pattern.Match(Path.GetFileName(part))))
            .Where(part => part.Match.Success)
            .Select(part => (part.Path, Number: int.TryParse(part.Match.Groups[1].Value, out var number) ? number : -1))
            .OrderBy(part => part.Number).ToArray();
        if (numbered.Length == 0 || numbered.Length > 10_000 ||
            numbered.Where((part, index) => part.Number != index + 1).Any())
            throw new InvalidDataException("ZIP 분할 파일(.z01부터)이 누락되었거나 번호가 이어지지 않습니다.");
        return numbered.Select(part => part.Path).Append(path).ToArray();
    }

    private AdditionalHandle OpenRar(string path, CancellationToken token)
    {
        var parts = RarParts(path);
        long compressedLength = 0;
        var maxArchiveBytes = limits.MaxExpandedBytes + Math.Min(2L * 1024 * 1024 * 1024, long.MaxValue - limits.MaxExpandedBytes);
        foreach (var part in parts)
        {
            token.ThrowIfCancellationRequested();
            RejectLinks(part);
            var length = new FileInfo(part).Length;
            if (length <= 0 || length > maxArchiveBytes - compressedLength)
                throw new InvalidDataException("RAR 분할 파일의 크기가 작업 한도를 초과하거나 비어 있습니다.");
            compressedLength += length;
        }
        var scratch = Path.Combine(Path.GetTempPath(), "dimzip-read-" + Guid.NewGuid().ToString("N"));
        RejectLinks(scratch);
        Directory.CreateDirectory(scratch);
        try
        {
            var result = new List<ExtractEntry>();
            var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            long expanded = 0;
            using var archive = RarArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(path));
            foreach (var entry in archive.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsEncrypted) throw new NotSupportedException("암호화된 RAR 파일은 아직 지원하지 않습니다.");
                if (entry.LinkTarget != null) throw new InvalidDataException("링크 항목은 안전하게 해제할 수 없습니다.");
                var name = entry.Key?.Replace('\\', '/');
                if (name is null || string.IsNullOrWhiteSpace(name)) throw new InvalidDataException("RAR 항목 이름이 없습니다.");
                if (entry.IsDirectory) name = name.TrimEnd('/') + "/";
                if (!names.Add(name)) throw new InvalidDataException("압축 파일에 중복된 항목이 있습니다.");
                if (result.Count >= limits.MaxEntries) throw new InvalidDataException("압축 항목 수가 작업 한도를 초과합니다.");
                var staged = SafeTarget(scratch, name);
                if (entry.IsDirectory)
                {
                    result.Add(new(name, 0, compressedLength, null, 0, true, () => Stream.Null));
                    continue;
                }
                Directory.CreateDirectory(Path.GetDirectoryName(staged)!);
                long itemLength = 0;
                using (var input = entry.OpenEntryStream())
                using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    var buffer = new byte[81920];
                    int read;
                    while ((read = input.Read(buffer)) != 0)
                    {
                        token.ThrowIfCancellationRequested();
                        if (read > limits.MaxEntryBytes - itemLength || read > limits.MaxExpandedBytes - expanded)
                            throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
                        output.Write(buffer, 0, read);
                        itemLength += read;
                        expanded += read;
                    }
                    if (entry.Size >= 0 && entry.Size != itemLength)
                        throw new InvalidDataException("압축 항목의 실제 해제 크기가 다릅니다.");
                    output.Flush(flushToDisk: true);
                }
                uint? crc = entry.Crc == 0 ? null : (uint)entry.Crc;
                if (crc.HasValue)
                {
                    using var stagedData = File.OpenRead(staged);
                    CopyAndVerify(stagedData, Stream.Null, itemLength, crc, name, token);
                }
                result.Add(new(name, itemLength, compressedLength, crc, 0, false, () => File.OpenRead(staged), entry.LastModifiedTime));
            }
            if (result.Count == 0) throw new InvalidDataException("압축 파일에 해제할 항목이 없습니다.");
            if ((double)expanded / Math.Max(1, compressedLength) > limits.MaxCompressionRatio)
                throw new InvalidDataException("압축률이 작업 한도를 초과합니다.");
            ValidateExtractionEntries(result);
            return new AdditionalHandle(scratch, result.ToArray());
        }
        catch (SharpCompress.Common.ArchiveOperationException ex)
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw new InvalidDataException("RAR 분할 파일이 누락되었거나 압축 데이터를 끝까지 읽을 수 없습니다.", ex);
        }
        catch (SharpCompress.Common.InvalidFormatException ex)
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw new InvalidDataException("RAR 압축 데이터 형식을 읽을 수 없습니다.", ex);
        }
        catch
        {
            if (Directory.Exists(scratch)) Directory.Delete(scratch, true);
            throw;
        }
    }

    private static string[] RarParts(string path)
    {
        path = Path.GetFullPath(path);
        var file = Path.GetFileName(path);
        var match = Regex.Match(file, @"^(.*)\.part(\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        if (!match.Success) return [path];
        if (!int.TryParse(match.Groups[2].Value, out var first) || first != 1)
            throw new InvalidDataException("첫 번째 RAR 분할 파일(.part1.rar)을 선택해 주세요.");
        var parent = Path.GetDirectoryName(path)!;
        var stem = match.Groups[1].Value;
        var candidates = Directory.EnumerateFiles(parent, "*.rar")
            .Select(candidate => (Path: candidate, Match: Regex.Match(Path.GetFileName(candidate),
                "^" + Regex.Escape(stem) + @"\.part(\d+)\.rar$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)))
            .Where(candidate => candidate.Match.Success)
            .Select(candidate => (candidate.Path, Number: int.TryParse(candidate.Match.Groups[1].Value, out var number) ? number : -1))
            .OrderBy(candidate => candidate.Number).ToArray();
        if (candidates.Length == 0 || candidates.Length > 10_000 ||
            candidates.Where((candidate, index) => candidate.Number != index + 1).Any())
            throw new InvalidDataException("RAR 분할 파일이 누락되었거나 번호가 이어지지 않습니다.");
        return candidates.Select(candidate => candidate.Path).ToArray();
    }

    private AdditionalHandle OpenSingleCompressed(string path, CancellationToken token)
    {
        var scratch = Path.Combine(Path.GetTempPath(), "dimzip-read-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(scratch);
        try
        {
            var name = Path.GetFileNameWithoutExtension(path);
            var staged = SafeTarget(scratch, name);
            var compressedLength = new FileInfo(path).Length;
            using var input = File.OpenRead(path);
            using Stream decoder = Path.GetExtension(path).ToLowerInvariant() switch
            {
                ".bz2" => BZip2Stream.Create(input, SharpCompress.Compressors.CompressionMode.Decompress, decompressConcatenated: true, leaveOpen: true),
                ".xz" => new XZStream(input),
                _ => new DecompressionStream(input, checkEndOfStream: true)
            };
            using (var output = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                var buffer = new byte[81920];
                long length = 0;
                int read;
                while ((read = decoder.Read(buffer)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (read > limits.MaxEntryBytes - length || read > limits.MaxExpandedBytes - length)
                        throw new InvalidDataException("해제 크기가 작업 한도를 초과합니다.");
                    length += read;
                    if ((double)length / Math.Max(1, compressedLength) > limits.MaxCompressionRatio)
                        throw new InvalidDataException("압축률이 작업 한도를 초과합니다.");
                    output.Write(buffer, 0, read);
                }
                output.Flush(flushToDisk: true);
                var entry = new ExtractEntry(name, length, compressedLength, null, 0, false, () => File.OpenRead(staged));
                ValidateExtractionEntries([entry]);
                return new AdditionalHandle(scratch, [entry]);
            }
        }
        catch (SharpCompress.Common.ArchiveOperationException ex)
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터가 손상되었거나 끝까지 읽을 수 없습니다.", ex);
        }
        catch (SharpCompress.Common.InvalidFormatException ex)
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터 형식을 읽을 수 없습니다.", ex);
        }
        catch (Exception ex) when (ex.GetType().Name == "DataErrorException")
        {
            Directory.Delete(scratch, true);
            throw new InvalidDataException("압축 데이터가 손상되었습니다.", ex);
        }
        catch
        {
            Directory.Delete(scratch, true);
            throw;
        }
    }

    private ArchiveDocument ReadAdditional(string path, bool test, CancellationToken token)
    {
        using var source = OpenAdditional(path, token);
        var items = source.Entries.Select(entry => new ArchiveItem(entry.FullName,
            Path.GetFileName(entry.FullName.TrimEnd('/')), entry.IsDirectory, entry.Length, null,
            DateTimeOffset.MinValue, test ? entry.Crc32.HasValue ? IntegrityState.Passed : IntegrityState.Unknown : IntegrityState.NotChecked)).ToArray();
        return new ArchiveDocument(Path.GetFullPath(path), items);
    }

    private void ExtractAdditional(string path, string destination, IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken token)
    {
        using var source = OpenAdditional(path, token);
        ExtractVerifiedEntries(source.Entries, destination, selectedPaths, overwrite, newDirectory, token);
    }
}
