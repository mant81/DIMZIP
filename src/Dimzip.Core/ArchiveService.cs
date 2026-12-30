using System.IO.Compression;
using System.Security.Cryptography;
using SharpCompress.Archives;
using SharpCompress.Archives.SevenZip;
using SharpCompress.Common;
using SharpCompress.Writers;
using SharpCompress.Writers.SevenZip;

namespace Dimzip.Core;

public enum ArchiveCompressionLevel { Fast, Balanced, Smallest }
public enum ArchiveOperationPhase { Compressing, Verifying }
public sealed record ArchiveCreationProgress(ArchiveOperationPhase Phase, string? CurrentItem, long CompletedItems, long? TotalItems, long? CurrentBytes = null, long? TotalBytes = null, long CompletedBytes = 0, int StageNumber = 0);
public enum IntegrityState { NotChecked, Checking, Passed, Failed, Unknown }
public sealed record ArchiveItem(string FullName, string Name, bool IsDirectory, long Size, long? CompressedSize, DateTimeOffset Modified, IntegrityState Integrity = IntegrityState.NotChecked);
public sealed record ArchiveDocument(string FilePath, IReadOnlyList<ArchiveItem> Items) { public bool IsSevenZip { get; init; } }
public sealed record ArchiveLimits(int MaxEntries = 100_000, long MaxExpandedBytes = 64L * 1024 * 1024 * 1024, long MaxEntryBytes = 16L * 1024 * 1024 * 1024, double MaxCompressionRatio = 10_000);

public sealed partial class ArchiveService
{
    // Acquire and release on the same Task.Run thread; coordinate app instances in this Windows session.
    private static IDisposable LockArchive(string path, CancellationToken token)
    {
        var key = FrameworkCrypto.ToHexString(FrameworkCrypto.HashData(System.Text.Encoding.UTF8.GetBytes(Path.GetFullPath(path).ToUpperInvariant())));
        var mutex = new Mutex(false, @"Local\DIMZIP-Archive-" + key);
        var acquired = false;
        try
        {
            try { acquired = WaitHandle.WaitAny([mutex, token.WaitHandle]) == 0; }
            catch (AbandonedMutexException) { acquired = true; }
            token.ThrowIfCancellationRequested();
            return new ArchiveLease(mutex);
        }
        catch
        {
            if (acquired) mutex.ReleaseMutex();
            mutex.Dispose();
            throw;
        }
    }
    private sealed class ArchiveLease(Mutex mutex) : IDisposable
    {
        public void Dispose() { mutex.ReleaseMutex(); mutex.Dispose(); }
    }
    internal Action<ArchiveCheckpoint, string>? Checkpoint { get; init; }
    private readonly ArchiveLimits limits;
    public ArchiveLimits Limits => limits;
    public ArchiveService(ArchiveLimits? limits = null)
    {
        this.limits = limits ?? new();
        if (this.limits.MaxEntries < 1 || this.limits.MaxExpandedBytes < 1 || this.limits.MaxEntryBytes < 1 || (double.IsNaN(this.limits.MaxCompressionRatio) || double.IsInfinity(this.limits.MaxCompressionRatio)) || this.limits.MaxCompressionRatio < 1)
            throw new ArgumentOutOfRangeException(nameof(limits), "압축 작업 자원 제한은 양수여야 합니다.");
    }
    public Task<ArchiveDocument> OpenAsync(string path, CancellationToken cancellationToken = default) => Task.Run(() => Read(path, false, cancellationToken), cancellationToken);
    public Task<ArchiveDocument> TestAsync(string path, CancellationToken cancellationToken = default) => Task.Run(() => Read(path, true, cancellationToken), cancellationToken);
    public Task CreateAsync(string output, IEnumerable<string> inputFiles, CancellationToken cancellationToken = default) => CreateAsync(output, inputFiles, ArchiveCompressionLevel.Balanced, cancellationToken);
    public Task CreateAsync(string output, IEnumerable<string> inputFiles, ArchiveCompressionLevel level, CancellationToken cancellationToken = default, IProgress<ArchiveOperationPhase>? progress = null)
        => CreateAsync(output, inputFiles, level, cancellationToken, progress, null);
    public Task CreateAsync(string output, IEnumerable<string> inputFiles, ArchiveCompressionLevel level, CancellationToken cancellationToken, IProgress<ArchiveOperationPhase>? progress, IProgress<ArchiveCreationProgress>? detailedProgress)
        => CreateCoreAsync(output, inputFiles, level, cancellationToken, progress, detailedProgress, false);
    private Task CreateCoreAsync(string output, IEnumerable<string> inputFiles, ArchiveCompressionLevel level,
        CancellationToken cancellationToken, IProgress<ArchiveOperationPhase>? progress,
        IProgress<ArchiveCreationProgress>? detailedProgress, bool store) => Task.Run(() =>
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var sources = inputFiles.ToArray();
        OperationLog.Info("Create", $"시작 {output} · 수준 {level} · 원본 {sources.Length}개: {string.Join(" | ", sources.Take(20))}");
        CreateCore(output, sources, level, cancellationToken, progress, detailedProgress, store);
        OperationLog.Info("Create", $"완료 {output} · {(File.Exists(output) ? new FileInfo(output).Length.ToString("N0") + " bytes · " : "")}{watch.ElapsedMilliseconds:N0} ms");
    }, cancellationToken);

    private void CreateCore(string output, IEnumerable<string> inputFiles, ArchiveCompressionLevel level,
        CancellationToken cancellationToken, IProgress<ArchiveOperationPhase>? progress,
        IProgress<ArchiveCreationProgress>? detailedProgress, bool store)
    {
        using var lease = LockArchive(output, cancellationToken);
        progress?.Report(ArchiveOperationPhase.Compressing);
        var detail = detailedProgress == null ? null : new CreationProgressReporter(detailedProgress);
        detail?.Begin(ArchiveOperationPhase.Compressing, null);
        var compression = level switch
        {
            ArchiveCompressionLevel.Fast => CompressionLevel.Fastest,
            ArchiveCompressionLevel.Balanced => CompressionLevel.Optimal,
            ArchiveCompressionLevel.Smallest => (CompressionLevel)3,
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };
        var extension = Path.GetExtension(output);
        if (IsTarPath(output))
        {
            if (extension.Equals(".tar", StringComparison.OrdinalIgnoreCase) && level != ArchiveCompressionLevel.Balanced) throw new NotSupportedException("TAR는 압축 수준 설정을 지원하지 않습니다.");
            CreateTar(output, inputFiles, compression, cancellationToken, progress, detail);
            return;
        }
        if (extension.Equals(".7z", StringComparison.OrdinalIgnoreCase))
        {
            if (level != ArchiveCompressionLevel.Balanced) throw new NotSupportedException("7Z는 현재 기본 압축 수준만 지원합니다.");
            CreateSevenZip(output, inputFiles, cancellationToken, progress, detail, store);
            return;
        }
        if (extension.Equals(".dimz", StringComparison.OrdinalIgnoreCase))
        {
            CreateDimz(output, inputFiles, cancellationToken, compression, progress, detail);
            return;
        }
        RequireZip(output);
        if (File.Exists(output)) throw new IOException("같은 이름의 압축 파일이 이미 있습니다.");
        Rewrite(output, null, inputFiles, [], cancellationToken, store ? CompressionLevel.NoCompression : compression, progress, detail);
    }

    private (HashSet<string> Names, Dictionary<string, byte[]> FileHashes) CreateDimz(string output, IEnumerable<string> inputs, CancellationToken token, CompressionLevel compression, IProgress<ArchiveOperationPhase>? progress, CreationProgressReporter? detail, string? scratchDirectory = null)
    {
        output = Path.GetFullPath(output);
        RejectLinks(output);
        if (File.Exists(output)) throw new IOException("같은 이름의 압축 파일이 이미 있습니다.");
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var stageZip = output + "." + Guid.NewGuid().ToString("N") + ".payload.zip";
        var stageDimz = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var (names, expected) = Rewrite(stageZip, null, inputs, [], token, CompressionLevel.NoCompression, progress, detail, intermediateVerification: true);
            detail?.Begin(ArchiveOperationPhase.Verifying, null);
            DimzContainer.Create(stageZip, stageDimz, token, compression switch { CompressionLevel.Fastest => 1, (CompressionLevel)3 => 12, _ => 3 });
            progress?.Report(ArchiveOperationPhase.Verifying);
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterArchiveWrite, stageDimz);
            using (var archive = DimzContainer.OpenArchive(stageDimz, token, limits, scratchDirectory))
                VerifyWrittenZip(archive, names, expected, token, detail);
            token.ThrowIfCancellationRequested();
            Checkpoint?.Invoke(ArchiveCheckpoint.BeforeArchivePublish, stageDimz);
            token.ThrowIfCancellationRequested();
            File.Move(stageDimz, output);
            return (names, expected);
        }
        finally
        {
            if (File.Exists(stageZip)) File.Delete(stageZip);
            if (File.Exists(stageDimz)) File.Delete(stageDimz);
        }
    }

    private void CreateSevenZip(string output, IEnumerable<string> inputs, CancellationToken token, IProgress<ArchiveOperationPhase>? progress, CreationProgressReporter? detail, bool store)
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
                    if (output.StartsWith(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                        throw new IOException("압축할 폴더 내부에는 출력 압축 파일을 저장할 수 없습니다. 다른 폴더를 선택해 주세요.");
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
            if (names.Count > limits.MaxEntries) throw new InvalidDataException($"압축 항목 수가 작업 한도({limits.MaxEntries:N0}개)를 초과합니다.");
            store = store && files.Count == 1 && !files[0].IsDirectory;
            long total = 0;
            foreach (var file in files.Where(x => !x.IsDirectory))
            {
                token.ThrowIfCancellationRequested();
                var info = new FileInfo(file.Source);
                if (info.Length > limits.MaxEntryBytes || info.Length > limits.MaxExpandedBytes - total)
                    throw new InvalidDataException("압축할 데이터가 작업의 해제 크기 한도를 초과합니다.");
                total += info.Length;
                if (store) continue;
                using var source = File.OpenRead(file.Source);
                detail?.StartItem(file.Name, source.Length);
                using var measured = detail?.Track(source);
                expected.Add(file.Name, HashStream(measured ?? source, token));
                detail?.FinishItem();
            }
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            {
                detail?.Begin(ArchiveOperationPhase.Compressing, files.Count);
                if (store)
                {
                    var item = files[0];
                    expected.Add(item.Name, WriteStoredSevenZip(stream, item.Source, item.Name, item.Modified, limits, token, detail));
                }
                else using (var outputStream = new SevenZipOutput(stream, token))
                using (var writer = new SevenZipWriter(outputStream,
                           new SevenZipWriterOptions(CompressionType.LZMA2) { CompressHeader = true, LeaveStreamOpen = true }))
                {
                    foreach (var item in files)
                    {
                        token.ThrowIfCancellationRequested();
                        detail?.StartItem(item.Name, item.IsDirectory ? null : new FileInfo(item.Source).Length);
                        if (item.IsDirectory) writer.WriteDirectory(item.Name, item.Modified);
                        else
                        {
                            using var source = new CancellationReadStream(File.OpenRead(item.Source), token);
                            using var measured = detail?.Track(source);
                            writer.Write(item.Name, measured ?? source, item.Modified);
                            token.ThrowIfCancellationRequested();
                        }
                        detail?.FinishItem();
                    }
                }
                token.ThrowIfCancellationRequested();
                stream.Flush(flushToDisk: true);
            }
            progress?.Report(ArchiveOperationPhase.Verifying);
            detail?.Begin(ArchiveOperationPhase.Verifying, null);
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterArchiveWrite, temporary);
            using (var archive = SevenZipArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(temporary)))
            {
                var entries = archive.Entries.ToArray();
                if (entries.Length != files.Count || entries.Any(x => x.Key == null || !names.Contains(x.IsDirectory ? x.Key.TrimEnd('/') + "/" : x.Key)))
                    throw new InvalidDataException("저장한 7Z의 파일·폴더 목록이 원본과 다릅니다.");
                ValidateSevenZipForRead(entries, temporary, token);
                detail?.Begin(ArchiveOperationPhase.Verifying, entries.Length);
                foreach (var entry in entries)
                {
                    token.ThrowIfCancellationRequested();
                    var key = entry.Key ?? throw new InvalidDataException("저장한 7Z에 경로가 없는 항목이 있습니다.");
                    var name = entry.IsDirectory ? key.TrimEnd('/') + "/" : key.Replace('\\', '/');
                    _ = SafeTarget(Path.Combine(Path.GetTempPath(), "dimzip-7z-layout"), name);
                    detail?.StartItem(name, entry.IsDirectory ? null : entry.Size);
                    if (entry.IsDirectory) { detail?.FinishItem(); continue; }
                    using var data = entry.OpenEntryStream();
                    using var measured = detail?.Track(data);
                    var hash = CopyAndVerify(measured ?? data, Stream.Null, entry.Size, (uint)entry.Crc, name, token);
                    if (!expected.TryGetValue(name, out var sourceHash) || !FrameworkCrypto.FixedTimeEquals(sourceHash, hash))
                        throw new InvalidDataException($"원본과 재해제 데이터가 일치하지 않습니다: {name}");
                    detail?.FinishItem();
                }
                if (entries.Count(x => !x.IsDirectory) != expected.Count)
                    throw new InvalidDataException("저장한 7Z의 파일 수가 원본과 다릅니다.");
            }
            token.ThrowIfCancellationRequested();
            Checkpoint?.Invoke(ArchiveCheckpoint.BeforeArchivePublish, temporary);
            token.ThrowIfCancellationRequested();
            File.Move(temporary, output);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private static void CollectSevenZipDirectory(string directory, string prefix, List<(string Source, string Name, bool IsDirectory, DateTime Modified)> files, HashSet<string> names, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var directoryName = prefix.TrimEnd('/') + "/";
        if (!names.Add(directoryName)) throw new IOException($"같은 이름의 항목이 있습니다: {prefix}");
        files.Add((directory, directoryName, true, Directory.GetLastWriteTime(directory)));
        foreach (var file in Directory.EnumerateFiles(directory))
        {
            RejectLinks(file);
            var name = prefix + "/" + Path.GetFileName(file);
            if (!names.Add(name)) throw new IOException($"같은 이름의 항목이 있습니다: {name}");
            files.Add((file, name, false, File.GetLastWriteTime(file)));
        }
        foreach (var child in Directory.EnumerateDirectories(directory))
        {
            RejectLinks(child);
            CollectSevenZipDirectory(child, prefix + "/" + Path.GetFileName(child), files, names, token);
        }
    }

    // Shared extraction validation checks paths, collisions and sizes once for all formats.
    private static void ValidateSevenZipAttributes(IReadOnlyCollection<IArchiveEntry> entries, CancellationToken token)
    {
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry is SevenZipArchiveEntry { IsAnti: true }) throw new NotSupportedException("7Z 삭제 표시(anti item)는 지원하지 않습니다.");
            if (entry is SevenZipArchiveEntry seven && ((seven.ExtendedAttrib.GetValueOrDefault() & 0xF000) == 0xA000 || ((seven.ExtendedAttrib.GetValueOrDefault() >> 16) & 0xF000) == 0xA000))
                throw new InvalidDataException("링크 7Z 항목은 안전하게 처리할 수 없습니다.");
            if (entry.LinkTarget != null || ((entry.Attrib.GetValueOrDefault() >> 16) & 0xF000) == 0xA000 || (entry.Attrib.GetValueOrDefault() & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("링크 7Z 항목은 안전하게 처리할 수 없습니다.");
        }
    }
    public Task AddAsync(string archive, IEnumerable<string> inputFiles, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        using var lease = LockArchive(archive, cancellationToken);
        RequireZip(archive);
        Rewrite(archive, archive, inputFiles, [], cancellationToken);
    }, cancellationToken);
    public Task DeleteAsync(string archive, IEnumerable<string> paths, CancellationToken cancellationToken = default) => Task.Run(() =>
    {
        using var lease = LockArchive(archive, cancellationToken);
        RequireZip(archive);
        Rewrite(archive, archive, [], paths.ToArray(), cancellationToken);
    }, cancellationToken);

    private sealed record ExtractEntry(string FullName, long Length, long CompressedLength, uint? Crc32, int ExternalAttributes, bool IsDirectory, Func<Stream> Open, DateTime? Modified = null);
    public Task ExtractAsync(string archive, string destination, IEnumerable<string>? selectedPaths = null, bool overwrite = false, CancellationToken cancellationToken = default)
        => ExtractAsync(archive, destination, selectedPaths, overwrite, newDirectory: false, cancellationToken);

    public Task ExtractToNewDirectoryAsync(string archive, string destination, CancellationToken cancellationToken = default)
        => ExtractAsync(archive, destination, selectedPaths: null, overwrite: false, newDirectory: true, cancellationToken);

    public Task ExtractToNewDirectoryAsync(string archive, string destination, IEnumerable<string>? selectedPaths, CancellationToken cancellationToken = default)
        => ExtractAsync(archive, destination, selectedPaths, overwrite: false, newDirectory: true, cancellationToken);

    private Task ExtractAsync(string archive, string destination, IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken cancellationToken) => Task.Run(() =>
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var selected = selectedPaths?.ToArray();
        OperationLog.Info("Extract", $"시작 {archive} -> {destination} · {(selected == null ? "전체" : $"선택 {selected.Length}개")}{(newDirectory ? " · 새 폴더" : "")}{(overwrite ? " · 덮어쓰기" : "")}");
        ExtractCore(archive, destination, selected, overwrite, newDirectory, cancellationToken);
        OperationLog.Info("Extract", $"완료 {archive} -> {destination} · {watch.ElapsedMilliseconds:N0} ms");
    }, cancellationToken);

    private void ExtractCore(string archive, string destination, IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken cancellationToken)
    {
        if (IsRawSplitFirstPart(archive))
        {
            using var assembled = AssembleSplit(archive, cancellationToken);
            ExtractCore(assembled.ArchivePath, destination, selectedPaths, overwrite, newDirectory, cancellationToken);
            return;
        }
        if (IsTarPath(archive))
        {
            ExtractTar(archive, destination, selectedPaths, overwrite, newDirectory, cancellationToken);
            return;
        }
        if (IsAdditionalPath(archive))
        {
            ExtractAdditional(archive, destination, selectedPaths, overwrite, newDirectory, cancellationToken);
            return;
        }
        if (IsSevenZipInput(archive))
        {
            using var seven = SevenZipArchive.OpenArchive(Dimzip.LongPaths.LongPath.Extend(archive));
            var entries = seven.Entries.ToArray();
            ValidateSevenZipForRead(entries, archive, cancellationToken);
            var compressedLength = new FileInfo(archive).Length;
            ExtractVerifiedEntries(entries.Select(e => new ExtractEntry(SevenZipName(e), e.Size, compressedLength, (uint)e.Crc, e.Attrib ?? 0, e.IsDirectory, () =>
            {
                if (e.IsEncrypted) throw new NotSupportedException("암호화된 7Z 해제는 아직 지원하지 않습니다.");
                if (e.Size > 0 && e.Crc == 0) throw new NotSupportedException("7Z 항목의 CRC 제공 여부를 확인할 수 없어 안전하게 해제할 수 없습니다.");
                return e.OpenEntryStream();
            }, e.LastModifiedTime)).ToArray(), destination, selectedPaths, overwrite, newDirectory, cancellationToken);
            return;
        }
        RequireReadableArchive(archive);
        using var zip = OpenZipArchive(archive, cancellationToken);
        ExtractZip(zip, destination, selectedPaths, overwrite, newDirectory, cancellationToken);
    }

    private void ExtractZip(ZipArchive zip, string destination, IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken cancellationToken)
    {
        ValidateMetadata(zip.Entries);
        ValidateLayout(zip.Entries);
        ExtractVerifiedEntries(zip.Entries.Select(e => new ExtractEntry(e.FullName, e.Length, e.CompressedLength, e.Crc32, e.ExternalAttributes, IsDirectory(e), () =>
        {
            RejectEncrypted(e);
            return e.Open();
        }, e.LastWriteTime.LocalDateTime)).ToArray(), destination, selectedPaths, overwrite, newDirectory, cancellationToken);
    }

    private static void RejectEncrypted(ZipArchiveEntry entry)
    {
        if (entry.IsEncrypted) throw new NotSupportedException($"암호화된 ZIP 항목은 아직 지원하지 않습니다: {entry.FullName}");
    }

    // Runs after the staged bytes are verified. A date that cannot be stored must not fail the extraction.
    private static void RestoreModifiedTime(string file, DateTime? modified)
    {
        // Formats report a missing time as year 1 or the Unix epoch.
        if (modified is not { } time || time.Year is <= 1970 or > 9998) return;
        try { File.SetLastWriteTimeUtc(file, time.ToUniversalTime()); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentOutOfRangeException) { }
    }

    private void ExtractVerifiedEntries(IReadOnlyCollection<ExtractEntry> allEntries, string destination, IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken cancellationToken)
    {
        var root = Path.GetFullPath(destination);
        RejectLinks(root);
        if (newDirectory && FrameworkIO.Exists(root)) throw new IOException($"풀 위치에 같은 이름의 파일이나 폴더가 있습니다: {root}");
        var selected = selectedPaths?.ToArray();
        ValidateExtractionEntries(allEntries);
        var entries = allEntries.Where(e => selected == null || selected.Any(s => Matches(e.FullName, s))).ToArray();
        var expanded = entries.Sum(e => e.Length);
        var drive = new DriveInfo(Path.GetPathRoot(root)!);
        if (drive.IsReady && drive.AvailableFreeSpace < expanded) throw new IOException("압축을 풀 임시 저장 공간이 부족합니다. 대상 드라이브의 여유 공간을 확인해 주세요.");
        var targets = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var checkedPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var target = SafeTarget(root, entry.FullName);
            if (!targets.Add(target)) throw new InvalidDataException("중복된 압축 경로가 있습니다.");
            if (entry.FullName.Split('/', '\\').Any(part => part.Length > 255))
                throw new PathTooLongException($"파일이나 폴더 이름 하나가 255자를 넘어 Windows에서 만들 수 없습니다: {entry.FullName}");
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new InvalidDataException("심볼릭 링크 항목은 해제할 수 없습니다.");
            RejectLinks(target, checkedPaths);
            if (File.Exists(target) && !overwrite) throw new IOException($"파일이 이미 있습니다: {entry.FullName}");
            if (!entry.IsDirectory && Directory.Exists(target)) throw new IOException("파일과 폴더 경로가 충돌합니다.");
        }
        if (!overwrite)
        {
            ExtractInPlace(entries, root, newDirectory, cancellationToken);
            return;
        }
        // Existing files may be replaced: prepare everything beside the folder first so they can be restored.
        var parent = Directory.GetParent(root)?.FullName ?? throw new IOException("드라이브 루트에는 직접 해제할 수 없습니다.");
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, ".dimzip-extract-" + Guid.NewGuid().ToString("N"));
        var rollback = Path.Combine(parent, ".dimzip-backup-" + Guid.NewGuid().ToString("N"));
        var committed = new List<(string Target, string? Backup, bool Installed)>();
        var createdDirectories = new List<string>();
        var keepBackup = false;
        try
        {
            Directory.CreateDirectory(staging);
            WriteEntries(entries, staging, keepExisting: false, [], [], cancellationToken);
            foreach (var entry in entries)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var target = SafeTarget(root, entry.FullName);
                RejectLinks(target);
                EnsureDirectories(entry.IsDirectory ? target : Path.GetDirectoryName(target)!, createdDirectories);
                if (entry.IsDirectory) continue;
                string? backup = null;
                if (File.Exists(target))
                {
                    if (!overwrite) throw new IOException($"파일이 이미 있습니다: {entry.FullName}");
                    backup = SafeTarget(rollback, entry.FullName);
                    Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                    File.Move(target, backup);
                }
                committed.Add((target, backup, false));
                Checkpoint?.Invoke(ArchiveCheckpoint.BeforeExtractMove, target);
                File.Move(SafeTarget(staging, entry.FullName), target);
                committed[^1] = (target, backup, true);
                Checkpoint?.Invoke(ArchiveCheckpoint.AfterExtractMove, target);
            }
            cancellationToken.ThrowIfCancellationRequested();
        }
        catch
        {
            var rollbackErrors = new List<Exception>();
            foreach (var (target, backup, installed) in committed.AsEnumerable().Reverse())
            {
                try
                {
                    // A failed Move does not give us ownership of the target.
                    if (installed && File.Exists(target)) File.Delete(target);
                    if (backup != null && File.Exists(backup)) File.Move(backup, target);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rollbackErrors.Add(ex); }
            }
            foreach (var dir in createdDirectories.AsEnumerable().Reverse())
            {
                try { if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { rollbackErrors.Add(ex); }
            }
            if (rollbackErrors.Count > 0)
            {
                keepBackup = true;
                throw new IOException($"해제 작업 복원 중 오류가 발생했습니다. 원본 백업을 보존했습니다: {rollback}", new AggregateException(rollbackErrors));
            }
            throw;
        }
        finally
        {
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            if (!keepBackup && Directory.Exists(rollback)) Directory.Delete(rollback, true);
        }
    }

    private ArchiveDocument Read(string path, bool test, CancellationToken token)
    {
        if (IsRawSplitFirstPart(path))
        {
            using var assembled = AssembleSplit(path, token);
            return Read(assembled.ArchivePath, test, token) with { FilePath = path };
        }
        if (IsTarPath(path)) return ReadTar(path, test, token);
        if (IsAdditionalPath(path)) return ReadAdditional(path, test, token);
        if (IsSevenZipInput(path)) return ReadSevenZip(path, test, token);
        RequireReadableArchive(path);
        using var zip = OpenZipArchive(path, token);
        return ReadZip(zip, path, test, token);
    }

    private ArchiveDocument ReadZip(ZipArchive zip, string path, bool test, CancellationToken token)
    {
        ValidateMetadata(zip.Entries);
        ValidateLayout(zip.Entries, token);
        var items = new Dictionary<string, ArchiveItem>(StringComparer.Ordinal);
        var storedNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName.Replace('\\', '/');
            if (!storedNames.Add(name)) throw new InvalidDataException("대소문자 또는 경로 구분자가 중복되는 압축 항목은 안전하게 처리할 수 없습니다.");
            var parts = name.TrimEnd('/').Split('/');
            // Every inserted folder already has its ancestors in the listing.
            for (var i = parts.Length - 1; i > 0; i--)
            {
                var folder = string.Join("/", parts, 0, i) + "/";
                if (items.ContainsKey(folder)) break;
                items.Add(folder, new(folder, parts[i - 1], true, 0, null, entry.LastWriteTime));
            }
            var state = IntegrityState.NotChecked;
            if (test)
            {
                state = VerifyEntry(entry, token);
            }
            items[name] = new(name, parts.LastOrDefault() ?? name, IsDirectory(entry), entry.Length, IsDirectory(entry) ? null : entry.CompressedLength, entry.LastWriteTime, state);
        }
        if (test)
            foreach (var folder in items.Values.Where(x => x.IsDirectory).ToArray())
            {
                var descendants = items.Values.Where(x => !x.IsDirectory && x.FullName.StartsWith(folder.FullName, StringComparison.Ordinal)).ToArray();
                items[folder.FullName] = folder with { Integrity = descendants.Any(x => x.Integrity == IntegrityState.Failed) ? IntegrityState.Failed : descendants.Any(x => x.Integrity == IntegrityState.Unknown) ? IntegrityState.Unknown : folder.Integrity == IntegrityState.Unknown ? IntegrityState.Unknown : IntegrityState.Passed };
            }
        return new(Path.GetFullPath(path), items.Values.ToArray());
    }

    private static IntegrityState VerifyEntry(ZipArchiveEntry entry, CancellationToken token)
    {
        if (entry.IsEncrypted) return IntegrityState.Unknown;
        if (IsDirectory(entry)) return IntegrityState.Passed;
        Stream data;
        // Open may reject an unsupported compression method or inaccessible header.
        // No data has been verified yet, so an opening failure is inconclusive.
        try { data = entry.Open(); }
        catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) { return IntegrityState.Unknown; }
        using (data)
        {
            try { CopyAndVerify(data, Stream.Null, entry, token); return IntegrityState.Passed; }
            catch (Exception ex) when (ex is InvalidDataException or IOException) { return IntegrityState.Failed; }
        }
    }

    private long ValidateMetadata(IReadOnlyCollection<ZipArchiveEntry> entries)
    {
        if (entries.Count > limits.MaxEntries) throw new InvalidDataException($"압축 항목 수가 작업 한도({limits.MaxEntries:N0}개)를 초과합니다.");
        long expanded = 0;
        foreach (var entry in entries)
        {
            if (entry.Length > limits.MaxEntryBytes) throw new InvalidDataException($"단일 파일의 해제 크기가 작업 한도를 초과합니다: {entry.FullName}");
            if (entry.Length > limits.MaxExpandedBytes - expanded) throw new InvalidDataException("전체 해제 크기가 작업 한도를 초과합니다.");
            expanded += entry.Length;
            if ((double)entry.Length / Math.Max(1, entry.CompressedLength) > limits.MaxCompressionRatio) throw new InvalidDataException($"압축률이 작업 한도를 초과합니다: {entry.FullName}");
        }
        return expanded;
    }

    private (HashSet<string> Names, Dictionary<string, byte[]> FileHashes) Rewrite(
        string output, string? original, IEnumerable<string> inputs, string[] deleted, CancellationToken token,
        CompressionLevel compression = CompressionLevel.Optimal, IProgress<ArchiveOperationPhase>? progress = null,
        CreationProgressReporter? detail = null, bool intermediateVerification = false)
    {
        output = Path.GetFullPath(output);
        RejectLinks(output);
        Directory.CreateDirectory(Path.GetDirectoryName(output)!);
        var temporary = output + "." + Guid.NewGuid().ToString("N") + ".tmp";
        // Keep the source write-locked until the verified replacement is ready.
        using var originalStream = original == null ? null : File.Open(original, FileMode.Open, FileAccess.Read, FileShare.Read);
        var expected = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            // Edits copy existing entries, so only new archives use the maximum-compression writer.
            using (var target = original == null && compression == (CompressionLevel)3 ? new MaximumZipWriter(temporary) : null)
            using (var standard = target == null ? new StandardZipWriter(temporary, compression) : null)
            {
                IZipWriter writerTarget = (IZipWriter?)target ?? standard!;
                if (original != null)
                {
                    using var source = new ZipArchive(originalStream!, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: ZipFileNameEncoding.Legacy);
                    ValidateMetadata(source.Entries);
                    ValidateLayout(source.Entries);
                    foreach (var entry in source.Entries)
                    {
                        token.ThrowIfCancellationRequested();
                        if (deleted.Any(d => Matches(entry.FullName, d))) continue;
                        if (!names.Add(entry.FullName.Replace('\\', '/'))) throw new InvalidDataException("중복된 압축 경로는 수정할 수 없습니다.");
                        RejectEncrypted(entry);
                        var copy = standard!.Archive.CreateEntry(entry.FullName, compression);
                        copy.LastWriteTime = entry.LastWriteTime;
                        copy.ExternalAttributes = entry.ExternalAttributes;
                        if (!IsDirectory(entry)) { using var reader = entry.Open(); using var writer = copy.Open(); expected.Add(entry.FullName, CopyAndVerify(reader, writer, entry, token)); }
                    }
                }
                foreach (var input in inputs)
                {
                    var full = Path.GetFullPath(input);
                    RejectLinks(full);
                    if (full.Equals(output, StringComparison.OrdinalIgnoreCase)) throw new IOException("출력 압축 파일 자체를 추가할 수 없습니다.");
                    if (Directory.Exists(full))
                    {
                        if (output.StartsWith(full.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            throw new IOException("압축할 폴더 내부에는 출력 압축 파일을 저장할 수 없습니다. 다른 폴더를 선택해 주세요.");
                        AddDirectory(writerTarget, full, Path.GetFileName(full), names, expected, token, detail);
                    }
                    else AddFile(writerTarget, full, Path.GetFileName(full), names, expected, token, detail);
                }
            }
            progress?.Report(ArchiveOperationPhase.Verifying);
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterArchiveWrite, temporary);
            using (var saved = File.Open(temporary, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) saved.Flush(flushToDisk: true);
            using (var zip = ZipFile.OpenRead(Dimzip.LongPaths.LongPath.Extend(temporary)))
                VerifyWrittenZip(zip, names, expected, token, detail, intermediateVerification);
            token.ThrowIfCancellationRequested();
            Checkpoint?.Invoke(ArchiveCheckpoint.BeforeArchivePublish, temporary);
            token.ThrowIfCancellationRequested();
            originalStream?.Dispose();
            if (original != null)
            {
                // Keep a recoverable ZIP; never automatically delete a user's previous version.
                var backup = Path.Combine(Path.GetDirectoryName(output)!, Path.GetFileNameWithoutExtension(output) + ".dimzip-backup-" + Guid.NewGuid().ToString("N") + ".zip");
                File.Replace(temporary, output, backup);
            }
            else File.Move(temporary, output);
            return (names, expected);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }

    private void VerifyWrittenZip(ZipArchive zip, HashSet<string> names, Dictionary<string, byte[]> expected, CancellationToken token, CreationProgressReporter? detail = null, bool intermediate = false)
    {
        ValidateMetadata(zip.Entries);
        ValidateLayout(zip.Entries);
        if (zip.Entries.Count != names.Count || zip.Entries.Any(e => !names.Contains(e.FullName.Replace('\\', '/'))))
            throw new InvalidDataException("저장한 압축 파일의 파일·폴더 목록이 원본과 다릅니다.");
        if (zip.Entries.Count(e => !IsDirectory(e)) != expected.Count)
            throw new InvalidDataException("저장한 압축 파일의 항목 수가 원본과 다릅니다.");
        detail?.Begin(ArchiveOperationPhase.Verifying, intermediate ? null : zip.Entries.Count);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.IsEncrypted)
                throw new InvalidDataException($"저장한 압축 파일에 암호화된 항목이 있습니다: {entry.FullName}");
            detail?.StartItem(entry.FullName, IsDirectory(entry) ? null : entry.Length);
            if (IsDirectory(entry)) { detail?.FinishItem(); continue; }
            using var data = entry.Open();
            using var measured = detail?.Track(data);
            var actual = CopyAndVerify(measured ?? data, Stream.Null, entry, token);
            if (!expected.TryGetValue(entry.FullName, out var sourceHash) || !FrameworkCrypto.FixedTimeEquals(sourceHash, actual))
                throw new InvalidDataException($"원본과 재해제 데이터가 일치하지 않습니다: {entry.FullName}");
            detail?.FinishItem();
        }
    }

    private static void AddDirectory(IZipWriter zip, string directory, string prefix, HashSet<string> names, Dictionary<string, byte[]> expected, CancellationToken token, CreationProgressReporter? detail)
    {
        RejectLinks(directory);
        token.ThrowIfCancellationRequested();
        if (!names.Add(prefix + "/")) throw new IOException($"같은 이름의 항목이 있습니다: {prefix}");
        zip.AddDirectory(prefix + "/");
        detail?.StartItem(prefix + "/", null); detail?.FinishItem();
        foreach (var file in Directory.EnumerateFiles(directory)) AddFile(zip, file, prefix + "/" + Path.GetFileName(file), names, expected, token, detail);
        foreach (var child in Directory.EnumerateDirectories(directory)) AddDirectory(zip, child, prefix + "/" + Path.GetFileName(child), names, expected, token, detail);
    }

    private static void AddFile(IZipWriter zip, string file, string name, HashSet<string> names, Dictionary<string, byte[]> expected, CancellationToken token, CreationProgressReporter? detail)
    {
        RejectLinks(file);
        if (!File.Exists(file)) throw new FileNotFoundException("추가할 파일을 찾을 수 없습니다.", file);
        if (!names.Add(name)) throw new IOException($"같은 이름의 항목이 있습니다: {name}");
        var modified = File.GetLastWriteTime(file);
        using var source = File.OpenRead(file);
        detail?.StartItem(name, source.Length);
        using var target = zip.OpenFile(name, modified.Year is >= 1980 and <= 2107 ? modified : null, source.Length);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, read); target.Write(buffer, 0, read); detail?.Advance(read); }
        expected.Add(name, hash.GetHashAndReset());
        detail?.FinishItem();
    }

    private static byte[] CopyAndVerify(Stream source, Stream destination, ZipArchiveEntry entry, CancellationToken token)
        => CopyAndVerify(source, destination, entry.Length, entry.Crc32, entry.FullName, token);
    private static byte[] CopyAndVerify(Stream source, Stream destination, ExtractEntry entry, CancellationToken token)
        => CopyAndVerify(source, destination, entry.Length, entry.Crc32, entry.FullName, token);
    private static byte[] CopyAndVerify(Stream source, Stream destination, long length, uint? expectedCrc, string name, CancellationToken token, ICSharpCode.SharpZipLib.Checksum.Crc32? checksum = null)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var crc = checksum ?? new ICSharpCode.SharpZipLib.Checksum.Crc32();
        long size = 0;
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0)
        {
            token.ThrowIfCancellationRequested();
            if (read > length - size) throw new InvalidDataException($"실제 해제 크기가 선언된 크기를 초과합니다: {name}");
            size += read;
            hash.AppendData(buffer, 0, read);
            crc.Update(new ArraySegment<byte>(buffer, 0, read));
            destination.Write(buffer, 0, read);
        }
        if (size != length || expectedCrc.HasValue && crc.Value != expectedCrc.Value) throw new InvalidDataException($"체크섬 검증에 실패했습니다: {name}");
        return hash.GetHashAndReset();
    }

    private static byte[] HashStream(Stream source, CancellationToken token)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer)) > 0) { token.ThrowIfCancellationRequested(); hash.AppendData(buffer, 0, read); }
        return hash.GetHashAndReset();
    }

    private static void ValidateLayout(IReadOnlyCollection<ZipArchiveEntry> entries, CancellationToken token = default)
    {
        var root = Path.Combine(Path.GetTempPath(), "dimzip-layout");
        var paths = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var path = SafeTarget(root, entry.FullName);
            var directory = IsDirectory(entry);
            if (!paths.TryAdd(path, directory)) throw new InvalidDataException("해제 경로가 중복되는 압축 항목이 있습니다.");
            if (directory && entry.Length != 0) throw new InvalidDataException("폴더 항목에 파일 데이터가 들어 있어 안전하게 처리할 수 없습니다.");
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000) throw new InvalidDataException("심볼릭 링크 항목은 안전하게 저장할 수 없습니다.");
        }
        ValidateParents(paths, root, token);
    }

    private static void ValidateParents(Dictionary<string, bool> paths, string root, CancellationToken token)
    {
        // The complete path map is immutable here. Each shared ancestor needs checking only once.
        var visited = new HashSet<string>(paths.Comparer);
        foreach (var path in paths.Keys)
        {
            token.ThrowIfCancellationRequested();
            for (var parent = Path.GetDirectoryName(path); parent != null && !parent.Equals(root, StringComparison.OrdinalIgnoreCase); parent = Path.GetDirectoryName(parent))
            {
                if (!visited.Add(parent)) break;
                if (paths.TryGetValue(parent, out var directory) && !directory) throw new InvalidDataException("파일과 폴더의 해제 경로가 충돌합니다.");
            }
        }
    }

    private static readonly char[] InvalidFileNameChars = Path.GetInvalidFileNameChars();
    private static string SafeTarget(string root, string name)
    {
        if (name.Contains(':') || name.StartsWith("/", StringComparison.Ordinal) || name.StartsWith("\\", StringComparison.Ordinal)) throw new InvalidDataException("허용하지 않는 압축 경로입니다.");
        var parts = name.Replace('\\', '/').Split(new[] { '/' }, StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length == 0 || parts.Any(p => p is "." or ".." || p.EndsWith(" ", StringComparison.Ordinal) || p.EndsWith(".", StringComparison.Ordinal) || p.IndexOfAny(InvalidFileNameChars) >= 0 || IsDevice(p))) throw new InvalidDataException("압축 경로가 안전하지 않습니다.");
        var path = Path.GetFullPath(Path.Combine(root, Path.Combine(parts)));
        if (!path.StartsWith(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("압축 경로가 출력 폴더를 벗어납니다.");
        return path;
    }
    private static bool IsDevice(string value)
    {
        var stem = value.Split('.')[0].ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL" || stem.Length == 4 && (stem.StartsWith("COM") || stem.StartsWith("LPT")) && stem[3] is >= '1' and <= '9';
    }
    // Pass the same set for many paths to check each shared parent folder once.
    private static void RejectLinks(string path, HashSet<string>? visited = null)
    {
        for (var current = Path.GetFullPath(path); current != null && visited?.Add(current) != false; current = Path.GetDirectoryName(current))
            if ((File.Exists(current) || Directory.Exists(current)) && File.IsLink(current))
                throw new IOException("링크(심볼릭 링크·연결 폴더)는 압축하거나 풀 위치로 쓸 수 없습니다: " + current);
    }
    private static void EnsureDirectories(string path, List<string> created)
    {
        if (Directory.Exists(path)) return;
        var parent = Path.GetDirectoryName(path);
        if (parent != null) EnsureDirectories(parent, created);
        Directory.CreateDirectory(path);
        created.Add(path);
    }
    private static bool Matches(string name, string selected)
    {
        name = name.Replace('\\', '/');
        selected = selected.Replace('\\', '/');
        return name == selected || selected.EndsWith("/", StringComparison.Ordinal) && name.StartsWith(selected, StringComparison.Ordinal);
    }
    private static bool IsDirectory(ZipArchiveEntry entry) => entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName.EndsWith("\\", StringComparison.Ordinal);
    private ZipArchive OpenZipArchive(string path, CancellationToken token)
        => Path.GetExtension(path).Equals(".dimz", StringComparison.OrdinalIgnoreCase) ? DimzContainer.OpenArchive(path, token, limits) : ZipFile.Open(Dimzip.LongPaths.LongPath.Extend(path), ZipArchiveMode.Read, ZipFileNameEncoding.Legacy);
    private static void RequireReadableArchive(string path)
    {
        var extension = Path.GetExtension(path);
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".apk", StringComparison.OrdinalIgnoreCase) && !extension.Equals(".dimz", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("지원하지 않는 압축 형식입니다. ZIP, APK, 비암호 7Z, DIMZ, TAR, TAR.GZ, TGZ, RAR, GZ, BZ2, XZ 또는 ZSTD 파일을 선택해 주세요.");
    }
    private static bool IsSevenZipInput(string path)
    {
        var extension = Path.GetExtension(path);
        if (extension.Equals(".7z", StringComparison.OrdinalIgnoreCase)) return true;
        if (!extension.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return false;
        using var input = File.OpenRead(path);
        return input.ReadByte() == 0x37 && input.ReadByte() == 0x7A && input.ReadByte() == 0xBC
            && input.ReadByte() == 0xAF && input.ReadByte() == 0x27 && input.ReadByte() == 0x1C;
    }

    private static void RequireZip(string path)
    {
        if (!Path.GetExtension(path).Equals(".zip", StringComparison.OrdinalIgnoreCase)) throw new NotSupportedException("현재 아카이브 추가·삭제 편집은 ZIP만 지원합니다. DIMZ와 7Z의 수정은 지원하지 않습니다.");
        if (File.Exists(path) && IsSevenZipInput(path)) throw new NotSupportedException("실제 형식이 7Z인 파일은 편집할 수 없습니다.");
        if (IsStandardSplitZip(path)) throw new NotSupportedException("분할 ZIP의 항목 추가·삭제는 지원하지 않습니다. 원본 분할 파일을 보존합니다.");
    }
}
