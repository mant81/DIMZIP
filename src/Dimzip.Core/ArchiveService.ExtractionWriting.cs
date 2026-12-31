using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;

namespace Dimzip.Core;

public sealed record ArchiveExtractionProgress(double Fraction, int CompletedFiles, int TotalFiles)
{
    public string? CurrentFile { get; init; }
    public long CurrentBytes { get; init; }
    public long FileBytes { get; init; }
    public bool Verifying { get; init; }
}

public sealed partial class ArchiveService
{
    // Reported from worker threads while files are written and checked. Not reported while a compressed TAR or RAR is unpacked first.
    public IProgress<ArchiveExtractionProgress>? ExtractionProgress { get; set; }

    private const int BatchFiles = 512;
    private const long BatchBytes = 128L * 1024 * 1024;

    // Nothing here exists yet, so files go straight to their final place. On failure only what this call created is removed.
    private void ExtractInPlace(IReadOnlyCollection<ExtractEntry> entries, string root, bool newDirectory, CancellationToken token)
    {
        var files = new List<string>();
        var folders = new List<string>();
        try
        {
            if (newDirectory)
            {
                Checkpoint?.Invoke(ArchiveCheckpoint.BeforeExtractMove, root);
                token.ThrowIfCancellationRequested();
                if (Path.GetDirectoryName(root) is { } parent) EnsureDirectories(parent, folders);
                RejectLinks(root);
                if (!Directory.TryCreateNew(root)) throw new IOException($"풀 위치에 같은 이름의 파일이나 폴더가 생겼습니다: {root}");
                folders.Add(root);
            }
            else EnsureDirectories(root, folders);
            WriteEntries(entries, root, keepExisting: true, files, folders, token);
            token.ThrowIfCancellationRequested();
        }
        catch (Exception error)
        {
            var remaining = RemoveCreated(files, folders);
            if (remaining != null) throw new IOException($"압축을 풀지 못했고 일부 파일을 지우지 못했습니다. 직접 지워 주세요: {remaining}", error);
            throw;
        }
    }

    // Returns the first path that could not be removed. Folders that hold someone else's files stay.
    private static string? RemoveCreated(List<string> files, List<string> folders)
    {
        string? remaining = null;
        foreach (var path in files.Concat(folders.AsEnumerable().Reverse()))
        {
            for (var attempt = 0; ; attempt++)
            {
                try
                {
                    if (File.Exists(path)) File.Delete(path);
                    else if (Directory.Exists(path) && !Directory.EnumerateFileSystemEntries(path).Any()) Directory.Delete(path);
                    break;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // A virus scanner may still hold a new file. Wait only while nothing else has failed.
                    if (remaining != null || attempt == 10) { remaining ??= path; break; }
                    Thread.Sleep(200);
                }
            }
        }
        return remaining;
    }

    // Every file is written, then read back in batches and compared by SHA-256.
    // keepExisting: the folder may belong to the user, so links are refused and created items are recorded.
    // Otherwise the files will replace existing ones, and are first forced out to the disk.
    private void WriteEntries(IReadOnlyCollection<ExtractEntry> entries, string root, bool keepExisting, List<string> files, List<string> folders, CancellationToken token)
    {
        var progress = ExtractionProgress == null ? null : new ExtractionReporter(ExtractionProgress, entries);
        var directories = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var batch = new List<(ExtractEntry Entry, string Path, byte[] Hash)>();
        long batchBytes = 0;
        string? last = null;
        progress?.Report();
        foreach (var entry in entries)
        {
            token.ThrowIfCancellationRequested();
            var path = SafeTarget(root, entry.FullName);
            var directory = entry.IsDirectory ? path : Path.GetDirectoryName(path)!;
            if (directories.Add(directory))
            {
                if (keepExisting) RejectLinks(directory);
                EnsureDirectories(directory, folders);
            }
            if (entry.IsDirectory) continue;
            if (keepExisting) Checkpoint?.Invoke(ArchiveCheckpoint.BeforeExtractMove, path);
            progress?.Start(entry);
            using (var source = entry.Open())
            using (var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                files.Add(path);
                using var measured = progress?.Track(target, entry, false);
                batch.Add((entry, path, CopyAndVerify(source, (Stream?)measured ?? target, entry, token)));
            }
            if (keepExisting) Checkpoint?.Invoke(ArchiveCheckpoint.AfterExtractMove, path);
            progress?.Written();
            last = path;
            batchBytes += entry.Length;
            if (batch.Count >= BatchFiles || batchBytes >= BatchBytes) CheckBatch();
        }
        CheckBatch();
        if (last != null && !keepExisting)
            using (var file = File.Open(last, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) file.Flush(flushToDisk: true);

        void CheckBatch()
        {
            if (batch.Count == 0) return;
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterExtractWrite, root);
            try
            {
                Parallel.ForEach(batch, new ParallelOptions { CancellationToken = token, MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) }, item =>
                {
                    using (var saved = keepExisting ? File.OpenRead(item.Path) : File.Open(item.Path, FileMode.Open, FileAccess.ReadWrite, FileShare.Read))
                    {
                        if (!keepExisting) WriteToDisk(saved);
                        using var measured = progress?.Track(saved, item.Entry, true);
                        if (!FrameworkCrypto.FixedTimeEquals(item.Hash, HashStream((Stream?)measured ?? saved, token)))
                            throw new InvalidDataException($"임시 해제 파일의 저장 검증에 실패했습니다: {item.Entry.FullName}");
                    }
                    RestoreModifiedTime(item.Path, item.Entry.Modified);
                    progress?.Checked();
                });
            }
            catch (AggregateException ex)
            {
                ExceptionDispatchInfo.Capture(ex.Flatten().InnerExceptions[0]).Throw();
            }
            batch.Clear();
            batchBytes = 0;
        }
    }

    // Writes the file's data without making the drive empty its own cache; the last full flush does that once for all files.
    private static void WriteToDisk(FileStream file)
    {
        const uint dataOnly = 1;
        if (NtFlushBuffersFileEx(file.SafeFileHandle, dataOnly, IntPtr.Zero, 0, out _) < 0) file.Flush(flushToDisk: true);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoStatusBlock { public IntPtr Status; public IntPtr Information; }

    [DllImport("ntdll.dll")]
    private static extern int NtFlushBuffersFileEx(Microsoft.Win32.SafeHandles.SafeFileHandle file, uint flags, IntPtr parameters, uint size, out IoStatusBlock status);

    private sealed class ExtractionReporter
    {
        // Opening and closing a file costs about as much as this many bytes.
        private const long FileCost = 256 * 1024;
        private readonly IProgress<ArchiveExtractionProgress> progress;
        private readonly int files;
        private readonly double total;
        private long done;
        private int completed;
        private long lastReported;

        internal ExtractionReporter(IProgress<ArchiveExtractionProgress> progress, IReadOnlyCollection<ExtractEntry> entries)
        {
            this.progress = progress;
            files = entries.Count(e => !e.IsDirectory);
            total = 2 * (entries.Sum(e => (double)e.Length) + (double)files * FileCost);
        }
        private bool started;
        internal void Start(ExtractEntry entry)
        {
            if (!started || entry.Length >= 1024 * 1024 || FrameworkIO.TickCount64() - lastReported >= 100)
            {
                started = true;
                lastReported = FrameworkIO.TickCount64();
                Report(entry);
            }
        }

        internal Stream Track(Stream stream, ExtractEntry entry, bool verifying)
        {
            long bytes = 0;
            bool firstBlock = true;
            return new CountingStream(stream, amount =>
            {
                if (amount == 0) return;
                bytes += amount;
                Interlocked.Add(ref done, amount);
                var now = FrameworkIO.TickCount64();
                var last = Interlocked.Read(ref lastReported);
                // Keep counters local to each stream because saved files are verified in parallel.
                if ((now - last >= 100 || firstBlock && entry.Length >= 1024 * 1024) &&
                    Interlocked.CompareExchange(ref lastReported, now, last) == last)
                    Report(entry, bytes, verifying);
                firstBlock = false;
            });
        }

        internal void Written() => Interlocked.Add(ref done, FileCost);
        internal void Checked()
        {
            Interlocked.Increment(ref completed);
            Interlocked.Add(ref done, FileCost);
        }
        internal void Report(ExtractEntry? entry = null, long bytes = 0, bool verifying = false) =>
            progress.Report(new(total > 0 ? Math.Min(1, Interlocked.Read(ref done) / total) : 0, Volatile.Read(ref completed), files)
            {
                CurrentFile = entry?.FullName, CurrentBytes = bytes,
                FileBytes = entry?.Length ?? 0, Verifying = verifying
            });
    }

    // Leaves the wrapped stream open.
    private sealed class CountingStream(Stream stream, Action<long> count) : Stream
    {
        public override bool CanRead => stream.CanRead;
        public override bool CanSeek => false;
        public override bool CanWrite => stream.CanWrite;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int size) { var read = stream.Read(buffer, offset, size); count(read); return read; }
        public override void Write(byte[] buffer, int offset, int size) { stream.Write(buffer, offset, size); count(size); }
        public override void Flush() => stream.Flush();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
