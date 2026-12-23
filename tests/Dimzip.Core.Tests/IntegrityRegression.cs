using System.IO.Compression;
using ICSharpCode.SharpZipLib.Tar;
using Dimzip.Core;

internal static class IntegrityRegression
{
    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "integrity-regression");
        Directory.CreateDirectory(root);
        int count = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); count++; }
        async Task Reject(Func<Task> action, string name)
        {
            try { await action(); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException) { Check(true, name); return; }
            throw new Exception("FAIL: " + name);
        }
        var engine = new ArchiveService();
        var first = Path.Combine(root, "first.txt"); File.WriteAllText(first, "original content");
        var second = Path.Combine(root, "second.txt"); File.WriteAllText(second, "additional content");
        var archive = Path.Combine(root, "editable.zip"); await engine.CreateAsync(archive, [first]);
        var original = File.ReadAllBytes(archive);
        await engine.AddAsync(archive, [second]);
        var backup = Directory.GetFiles(root, "editable.dimzip-backup-*.zip").Single();
        Check(File.ReadAllBytes(backup).SequenceEqual(original), "Successful edit retains byte-identical original ZIP backup");
        Check((await engine.TestAsync(backup)).Items.All(x => x.Integrity == IntegrityState.Passed), "Retained original backup can be verified and restored");

        var bounded = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 2));
        var overLimit = Path.Combine(root, "over-limit.zip");
        await Reject(() => bounded.CreateAsync(overLimit, [first]), "Create rejects an archive its own extraction policy cannot read");
        Check(!File.Exists(overLimit), "Rejected create publishes no ZIP");
        var tamper = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            var entry = zip.Entries.First();
            using var stream = entry.Open(); stream.SetLength(0); using var writer = new StreamWriter(stream); writer.Write("different but valid CRC");
        }};
        original = File.ReadAllBytes(archive);
        await Reject(() => tamper.DeleteAsync(archive, ["second.txt"]), "SHA-256 roundtrip rejects valid-CRC data differing from source");
        Check(File.ReadAllBytes(archive).SequenceEqual(original), "SHA mismatch leaves original archive untouched");

        var failPublish = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.BeforeArchivePublish) throw new IOException("simulated storage failure"); } };
        await Reject(() => failPublish.DeleteAsync(archive, ["second.txt"]), "I/O failure before publish aborts edit");
        Check(File.ReadAllBytes(archive).SequenceEqual(original), "Publish failure preserves original bytes");
        using (var cts = new CancellationTokenSource())
        {
            var cancelPublish = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.BeforeArchivePublish) cts.Cancel(); } };
            await Reject(() => cancelPublish.DeleteAsync(archive, ["second.txt"], cts.Token), "Cancellation after verification aborts before replacement");
            Check(File.ReadAllBytes(archive).SequenceEqual(original), "Late cancellation preserves original archive");
        }
        using (var locked = File.Open(archive, FileMode.Open, FileAccess.Read, FileShare.Read))
            await Reject(() => engine.DeleteAsync(archive, ["second.txt"]), "Replacement sharing failure is reported");
        Check(File.ReadAllBytes(archive).SequenceEqual(original), "Replacement sharing failure preserves original archive");

        var inputFolder = Path.Combine(root, "folder"); Directory.CreateDirectory(inputFolder); File.WriteAllText(Path.Combine(inputFolder, "file.txt"), "data");
        await Reject(() => engine.CreateAsync(Path.Combine(inputFolder, "inside.zip"), [inputFolder]), "Output inside input tree is rejected without consuming temporary archive");
        Check(Directory.GetFiles(inputFolder).Length == 1, "Rejected recursive input leaves only source data");

        var layout = Path.Combine(root, "layout.zip");
        using (var zip = ZipFile.Open(layout, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("folder").Open()); writer.Write("a file"); }
        var layoutOriginal = File.ReadAllBytes(layout);
        await Reject(() => engine.AddAsync(layout, [inputFolder]), "File-folder conflict blocks unextractable archive generation");
        Check(File.ReadAllBytes(layout).SequenceEqual(layoutOriginal), "Path conflict preserves original archive");
        var oddDirectory = Path.Combine(root, "directory-data.zip");
        using (var zip = ZipFile.Open(oddDirectory, ZipArchiveMode.Create)) { using var writer = new StreamWriter(zip.CreateEntry("folder/").Open()); writer.Write("must not discard"); }
        var oddOriginal = File.ReadAllBytes(oddDirectory);
        await Reject(() => engine.AddAsync(oddDirectory, [second]), "Directory payload cannot be silently discarded during rewrite");
        Check(File.ReadAllBytes(oddDirectory).SequenceEqual(oddOriginal), "Directory payload rejection preserves original data");

        var destination = Path.Combine(root, "rollback"); Directory.CreateDirectory(destination);
        File.WriteAllText(Path.Combine(destination, "first.txt"), "old first"); File.WriteAllText(Path.Combine(destination, "second.txt"), "old second");
        var failExtract = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove) throw new IOException("simulated commit failure"); } };
        await Reject(() => failExtract.ExtractAsync(archive, destination, overwrite: true), "Failure after publishing first extracted file triggers rollback");
        Check(File.ReadAllText(Path.Combine(destination, "first.txt")) == "old first" && File.ReadAllText(Path.Combine(destination, "second.txt")) == "old second", "Partial extraction failure restores overwritten originals");
        using (var cts = new CancellationTokenSource())
        {
            var cancelExtract = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove) cts.Cancel(); } };
            await Reject(() => cancelExtract.ExtractAsync(archive, destination, overwrite: true, cancellationToken: cts.Token), "Cancellation during extraction commit triggers rollback");
            Check(File.ReadAllText(Path.Combine(destination, "first.txt")) == "old first" && File.ReadAllText(Path.Combine(destination, "second.txt")) == "old second", "Cancelled extraction restores original files");
        }
        var raceDestination = Path.Combine(root, "race");
        var race = new ArchiveService { Checkpoint = (stage, path) => { if (stage == ArchiveCheckpoint.BeforeExtractMove) File.WriteAllText(path, "concurrent file"); } };
        await Reject(() => race.ExtractAsync(archive, raceDestination), "Concurrent target creation aborts extraction commit");
        Check(File.ReadAllText(Path.Combine(raceDestination, "first.txt")) == "concurrent file", "Failed move never deletes a target the operation did not create");
        var newDirectory = Path.Combine(root, "new-directory-race");
        var directoryRace = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage != ArchiveCheckpoint.BeforeExtractMove) return;
            Directory.CreateDirectory(path);
            File.WriteAllText(Path.Combine(path, "other.txt"), "concurrent folder");
        }};
        await Reject(() => directoryRace.ExtractToNewDirectoryAsync(archive, newDirectory), "Concurrent destination creation aborts whole-folder extraction");
        Check(Directory.GetFileSystemEntries(newDirectory).Length == 1 && File.ReadAllText(Path.Combine(newDirectory, "other.txt")) == "concurrent folder" && Directory.GetDirectories(root, ".dimzip-extract-*").Length == 0,
            "Whole-folder extraction neither merges with a concurrent directory nor leaves staging");
        var selectedDirectory = Path.Combine(root, "selected-directory");
        await engine.ExtractToNewDirectoryAsync(archive, selectedDirectory, new[] { "first.txt" });
        Check(File.Exists(Path.Combine(selectedDirectory,"first.txt")) && !File.Exists(Path.Combine(selectedDirectory,"second.txt")), "Atomic new directory extraction honors selected paths");
        var selectedRace = Path.Combine(root, "selected-directory-race");
        await Reject(() => directoryRace.ExtractToNewDirectoryAsync(archive, selectedRace, new[] { "first.txt" }), "Concurrent directory creation aborts selected extraction");
        Check(Directory.GetFileSystemEntries(selectedRace).Length == 1 && File.ReadAllText(Path.Combine(selectedRace,"other.txt")) == "concurrent folder", "Selected extraction preserves a concurrently created directory");
        var restoreConflict = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage == ArchiveCheckpoint.BeforeExtractMove && Path.GetFileName(path) == "second.txt") File.WriteAllText(path, "concurrent replacement");
        }};
        await Reject(() => restoreConflict.ExtractAsync(archive, destination, overwrite: true), "Rollback conflict is reported without overwriting concurrent data");
        Check(File.ReadAllText(Path.Combine(destination, "first.txt")) == "old first", "One failed restoration does not block restoring other originals");
        Check(File.ReadAllText(Path.Combine(destination, "second.txt")) == "concurrent replacement", "Rollback preserves concurrent replacement file");
        var recovery = Directory.GetDirectories(root, ".dimzip-backup-*").Single();
        Check(File.ReadAllText(Path.Combine(recovery, "second.txt")) == "old second", "Unrestorable original remains in recovery backup");

        var corpus = Path.Combine(root, "자료"); Directory.CreateDirectory(Path.Combine(corpus, "빈 폴더"));
        File.WriteAllBytes(Path.Combine(corpus, "empty.bin"), []);
        File.WriteAllBytes(Path.Combine(corpus, "random.bin"), TestData.RandomBytes(2 * 1024 * 1024));
        File.WriteAllText(Path.Combine(corpus, "한글 문서.txt"), string.Concat(Enumerable.Repeat("정확하게 복구되는 데이터\n", 1000)));
        foreach (var suffix in new[] { ".tar", ".tar.gz", ".tgz" })
        {
            var tarPath = Path.Combine(root, "archive" + suffix);
            await engine.CreateAsync(tarPath, [corpus]);
            var tarItems = await engine.OpenAsync(tarPath);
            Check(tarItems.Items.All(x => x.Integrity == IntegrityState.NotChecked), suffix + " lists unverified items honestly");
            var checkedTar = await engine.TestAsync(tarPath);
            Check(checkedTar.Items.All(x => x.Integrity == IntegrityState.Unknown), suffix + " data without per-file CRC remains inconclusive");
            var tarDestination = Path.Combine(root, "extract-" + suffix.Replace('.', '-'));
            await engine.ExtractAsync(tarPath, tarDestination);
            Check(Directory.Exists(Path.Combine(tarDestination, "자료", "빈 폴더")) && File.ReadAllBytes(Path.Combine(tarDestination, "자료", "random.bin")).SequenceEqual(File.ReadAllBytes(Path.Combine(corpus, "random.bin"))), suffix + " restores binary data and empty folders");
        }
        var gzipOriginal = File.ReadAllBytes(Path.Combine(root, "archive.tar.gz"));
        var brokenGzip = Path.Combine(root, "broken.tar.gz");
        File.WriteAllBytes(brokenGzip, gzipOriginal.Take(gzipOriginal.Length - 1).ToArray());
        await Reject(() => engine.ExtractAsync(brokenGzip, Path.Combine(root, "bad-gzip")), "Truncated gzip trailer is rejected");
        var damagedGzip = (byte[])gzipOriginal.Clone(); damagedGzip[damagedGzip.Length-8] ^= 1;
        File.WriteAllBytes(brokenGzip, damagedGzip);
        await Reject(() => engine.ExtractAsync(brokenGzip, Path.Combine(root, "bad-crc")), "Corrupt gzip checksum is rejected");
        var tarOriginal = File.ReadAllBytes(Path.Combine(root, "archive.tar"));
        var brokenTar = Path.Combine(root, "broken.tar");
        File.WriteAllBytes(brokenTar, tarOriginal.Take(tarOriginal.Length - 512).ToArray());
        await Reject(() => engine.ExtractAsync(brokenTar, Path.Combine(root, "bad-tar")), "Truncated TAR end is rejected");
        var badHeader = (byte[])tarOriginal.Clone(); badHeader[0] ^= 1;
        File.WriteAllBytes(brokenTar, badHeader);
        await Reject(() => engine.ExtractAsync(brokenTar, Path.Combine(root, "bad-header")), "Invalid TAR header checksum is rejected");
        static void WriteTestTar(string path, TarHeader header, byte[]? content = null)
        {
            using var output = File.Create(path);
            var block = new byte[512];
            header.Size = content?.Length ?? 0;
            header.ModTime = DateTime.UtcNow;
            header.WriteHeader(block, System.Text.Encoding.UTF8);
            output.Write(block, 0, block.Length);
            if (content != null) output.Write(content, 0, content.Length);
            output.SetLength((content == null ? 3 : 4) * 512L); // pad the entry and add two end blocks
        }
        var tarLink = Path.Combine(root, "link.tar");
        WriteTestTar(tarLink, new TarHeader { Name = "link", TypeFlag = TarHeader.LF_SYMLINK, LinkName = "../../outside" });
        await Reject(() => engine.ExtractAsync(tarLink, Path.Combine(root, "bad-link")), "TAR symbolic link is rejected");
        Check(!Directory.Exists(Path.Combine(root, "bad-link")) && !Directory.Exists(Path.Combine(root, "bad-gzip")), "Rejected TAR extraction publishes no output");
        var tarSpecial = Path.Combine(root, "special.tar");
        WriteTestTar(tarSpecial, new TarHeader { Name = "pipe", TypeFlag = TarHeader.LF_FIFO });
        await Reject(() => engine.ExtractAsync(tarSpecial, Path.Combine(root, "bad-special")), "TAR special entries are rejected");
        var tarSlip = Path.Combine(root, "slip.tar");
        WriteTestTar(tarSlip, new TarHeader { Name = "../outside", TypeFlag = TarHeader.LF_NORMAL }, [1, 2, 3]);
        await Reject(() => engine.ExtractAsync(tarSlip, Path.Combine(root, "bad-slip")), "TAR traversal is rejected");
        var limitedTar = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 1));
        await Reject(() => limitedTar.ExtractAsync(Path.Combine(root, "archive.tar.gz"), Path.Combine(root, "bad-limit")), "TAR resource limit rejects extraction");
        var tarFailed = Path.Combine(root, "failed.tar");
        var corruptTarWrite = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
            using var file = new FileStream(path, FileMode.Open, FileAccess.ReadWrite);
            var firstByte = file.ReadByte(); file.Position = 0; file.WriteByte((byte)(firstByte ^ 1));
        }};
        await Reject(() => corruptTarWrite.CreateAsync(tarFailed, [first]), "Damaged staged TAR is not published");
        Check(!File.Exists(tarFailed) && File.ReadAllText(first) == "original content", "Failed TAR creation preserves input and publishes nothing");
        using (var tarCts = new CancellationTokenSource())
        {
            var cancelledTar = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.BeforeArchivePublish) tarCts.Cancel(); } };
            await Reject(() => cancelledTar.CreateAsync(tarFailed, [first], tarCts.Token), "Cancelled TAR creation is not published");
            Check(!File.Exists(tarFailed), "Cancelled TAR creation leaves no output");
        }
        var corpusZip = Path.Combine(root, "corpus.zip"); await engine.CreateAsync(corpusZip, [corpus]);
        var corpusDimz = Path.Combine(root, "corpus.dimz"); await engine.CreateAsync(corpusDimz, [corpus]);
        var corpusDimzTest = await engine.TestAsync(corpusDimz);
        Check(corpusDimzTest.Items.All(x => x.Integrity == IntegrityState.Passed) && corpusDimzTest.Items.Any(x => x.IsDirectory && x.FullName == "자료/빈 폴더/"), "DIMZ roundtrip verifies nested files and empty directory manifest");
        var dimzExtracted = Path.Combine(root, "dimz-independent-extract"); await engine.ExtractAsync(corpusDimz, dimzExtracted);
        Check(Directory.Exists(Path.Combine(dimzExtracted, "자료", "빈 폴더")) && File.ReadAllBytes(Path.Combine(dimzExtracted, "자료", "random.bin")).SequenceEqual(File.ReadAllBytes(Path.Combine(corpus, "random.bin"))), "DIMZ extraction preserves empty folders and binary source bytes");
        var dimzRollbackTarget = Path.Combine(root, "dimz-rollback");
        Directory.CreateDirectory(Path.Combine(dimzRollbackTarget, "자료"));
        var existingFile = Path.Combine(dimzRollbackTarget, "자료", "random.bin");
        File.WriteAllText(existingFile, "existing data");
        var failedDimzExtract = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove) throw new IOException("simulated DIMZ commit failure"); } };
        var originalArchiveBytes = File.ReadAllBytes(corpusDimz);
        await Reject(() => failedDimzExtract.ExtractAsync(corpusDimz, dimzRollbackTarget, overwrite: true), "DIMZ partial extraction failure rolls back");
        Check(File.ReadAllText(existingFile) == "existing data" && Directory.GetFiles(dimzRollbackTarget, "*", SearchOption.AllDirectories).Length == 1 && originalArchiveBytes.SequenceEqual(File.ReadAllBytes(corpusDimz)), "DIMZ failure preserves existing destination and archive");
        var hostileZip = Path.Combine(root, "hostile-dimz-payload.zip");
        using (var zip = ZipFile.Open(hostileZip, ZipArchiveMode.Create))
        using (var writer = new StreamWriter(zip.CreateEntry("../dimz-escaped.txt").Open())) writer.Write("escape");
        var hostileDimz = Path.Combine(root, "hostile.dimz");
        DimzContainer.Create(hostileZip, hostileDimz, CancellationToken.None);
        var hostileBytes = File.ReadAllBytes(hostileDimz);
        await Reject(() => engine.ExtractAsync(hostileDimz, Path.Combine(root, "dimz-hostile-output")), "DIMZ rejects traversal inside its ZIP payload");
        Check(!File.Exists(Path.Combine(root, "dimz-escaped.txt")) && !Directory.Exists(Path.Combine(root, "dimz-hostile-output")) && hostileBytes.SequenceEqual(File.ReadAllBytes(hostileDimz)), "DIMZ traversal rejection preserves source and publishes nothing");
        var extracted = Path.Combine(root, "independent-extract"); ZipFile.ExtractToDirectory(corpusZip, extracted);
        Check(Directory.Exists(Path.Combine(extracted, "자료", "빈 폴더")), "Standard ZIP extraction preserves empty directories");
        Check(Directory.GetFiles(corpus).All(path => TestData.HashData(File.ReadAllBytes(path)).SequenceEqual(TestData.HashData(File.ReadAllBytes(Path.Combine(extracted, "자료", Path.GetFileName(path)))))), "Standard ZIP extraction restores binary, Unicode and empty files byte-for-byte");
        var omitFolder = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            zip.Entries.First(e => e.FullName.EndsWith("빈 폴더/")).Delete();
        }};
        var missingFolderZip = Path.Combine(root, "missing-folder.zip");
        await Reject(() => omitFolder.CreateAsync(missingFolderZip, [corpus]), "Roundtrip manifest detects a missing empty directory");
        Check(!File.Exists(missingFolderZip), "Incomplete directory manifest is not published");
        var substitutedZip = Path.Combine(root, "substitute.zip");
        var substitutedDimz = Path.Combine(root, "substitute.dimz");
        using (var zip = ZipFile.Open(substitutedZip, ZipArchiveMode.Create))
        {
            using var writer = new StreamWriter(zip.CreateEntry("first.txt").Open());
            writer.Write("different but valid CRC");
        }
        ArchiveService SubstituteDimzPayload(string zipPath) => new() { Checkpoint = (stage, path) =>
        {
            if (stage != ArchiveCheckpoint.AfterArchiveWrite || path.Contains(".payload.zip.")) return;
            DimzContainer.Create(zipPath, substitutedDimz, CancellationToken.None);
            File.Replace(substitutedDimz, path, null);
        }};
        var wrongPayloadDimz = Path.Combine(root, "wrong-payload.dimz");
        await Reject(() => SubstituteDimzPayload(substitutedZip).CreateAsync(wrongPayloadDimz, [first]), "Final DIMZ rejects different source data with valid CRC and container SHA-256");
        Check(!File.Exists(wrongPayloadDimz), "DIMZ source mismatch publishes no archive");

        File.Copy(corpusZip, missingFolderZip);
        using (var zip = ZipFile.Open(missingFolderZip, ZipArchiveMode.Update))
            zip.Entries.Single(e => e.FullName == "자료/빈 폴더/").Delete();
        var missingFolderDimz = Path.Combine(root, "missing-folder.dimz");
        await Reject(() => SubstituteDimzPayload(missingFolderZip).CreateAsync(missingFolderDimz, [corpus]), "Final DIMZ manifest detects a missing empty directory");
        Check(!File.Exists(missingFolderDimz), "DIMZ directory mismatch publishes no archive");

        using (var cts = new CancellationTokenSource())
        {
            var cancelDimz = new ArchiveService { Checkpoint = (stage, path) =>
            {
                if (stage == ArchiveCheckpoint.AfterArchiveWrite && !path.Contains(".payload.zip.")) cts.Cancel();
            }};
            var cancelledDimz = Path.Combine(root, "cancelled.dimz");
            await Reject(() => cancelDimz.CreateAsync(cancelledDimz, [first], cts.Token), "Cancelling before final DIMZ payload verification aborts creation");
            Check(!File.Exists(cancelledDimz), "Cancelled DIMZ verification publishes no archive");
        }
        Check(!Directory.GetFiles(root, "*.payload.zip").Any(), "Failed DIMZ writes leave no staged ZIP payload files");
        Check(!Directory.GetFiles(root, "*.tmp", SearchOption.AllDirectories).Any(), "Failed archive writes leave no temporary ZIP files");
        var concurrentZip = Path.Combine(root, "concurrent.zip");
        await engine.CreateAsync(concurrentZip, [first]);
        var third = Path.Combine(root, "third.txt"); File.WriteAllText(third, "third content");
        using (var firstWritten = new ManualResetEventSlim())
        using (var releaseFirst = new ManualResetEventSlim())
        using (var secondWritten = new ManualResetEventSlim())
        {
            var concurrent = new ArchiveService { Checkpoint = (stage, _) => {
                if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
                if (!firstWritten.IsSet) { firstWritten.Set(); releaseFirst.Wait(TimeSpan.FromSeconds(10)); }
                else secondWritten.Set();
            }};
            var addSecond = concurrent.AddAsync(concurrentZip, [second]);
            Check(firstWritten.Wait(TimeSpan.FromSeconds(10)), "First concurrent edit reaches verified write staging");
            var addThird = concurrent.AddAsync(concurrentZip, [third]);
            secondWritten.Wait(TimeSpan.FromMilliseconds(300));
            releaseFirst.Set();
            await Task.WhenAll(addSecond, addThird);
            Check((await engine.TestAsync(concurrentZip)).Items.Select(x => x.Name).OrderBy(name => name).SequenceEqual(new[] { "first.txt", "second.txt", "third.txt" }), "Concurrent edits serialize without losing either source file");
        }
        var fastZip = Path.Combine(root, "fast.zip");
        var smallZip = Path.Combine(root, "small.zip");
        var repeated = Path.Combine(root, "repeated.txt"); File.WriteAllText(repeated, new string('x', 100000));
        await engine.CreateAsync(fastZip, [repeated], ArchiveCompressionLevel.Fast);
        await engine.CreateAsync(smallZip, [repeated], ArchiveCompressionLevel.Smallest);
        Check((await engine.TestAsync(fastZip)).Items.All(x => x.Integrity == IntegrityState.Passed) && (await engine.TestAsync(smallZip)).Items.All(x => x.Integrity == IntegrityState.Passed), "Selectable ZIP compression levels both pass full data validation");
        var fastOut = Path.Combine(root, "fast-out"); var smallOut = Path.Combine(root, "small-out");
        await engine.ExtractAsync(fastZip, fastOut); await engine.ExtractAsync(smallZip, smallOut);
        Check(File.ReadAllBytes(Path.Combine(fastOut, "repeated.txt")).SequenceEqual(File.ReadAllBytes(repeated)) && File.ReadAllBytes(Path.Combine(smallOut, "repeated.txt")).SequenceEqual(File.ReadAllBytes(repeated)), "Different compression levels restore identical source bytes");
        var processZip = Path.Combine(root, "process.zip");
        await engine.CreateAsync(processZip, [first]);
        var readyOne = Path.Combine(root, "worker-one.ready"); var readyTwo = Path.Combine(root, "worker-two.ready");
        var release = Path.Combine(root, "workers.release");
        System.Diagnostics.Process StartWorker(string source, string ready)
        {
            var info = new System.Diagnostics.ProcessStartInfo(System.Reflection.Assembly.GetExecutingAssembly().Location) { UseShellExecute = false, CreateNoWindow = true };
            info.Arguments = $"--edit-worker \"{processZip}\" \"{source}\" \"{ready}\" \"{release}\"";
            return System.Diagnostics.Process.Start(info)!;
        }
        using (var workerOne = StartWorker(second, readyOne))
        {
            System.Diagnostics.Process? workerTwo = null;
            try
            {
                var timeout = System.Diagnostics.Stopwatch.StartNew();
                while (!File.Exists(readyOne)) { if (workerOne.HasExited || timeout.Elapsed > TimeSpan.FromSeconds(15)) throw new Exception("First worker failed to stage archive"); await Task.Delay(10); }
                using (var waitingCancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(100)))
                    await Reject(() => engine.DeleteAsync(processZip, ["first.txt"], waitingCancel.Token), "Cancelling a named archive lock wait leaves the active writer untouched");
                workerTwo = StartWorker(third, readyTwo);
                await Task.Delay(300);
                Check(!File.Exists(readyTwo), "Second app process waits before reading and rewriting the locked ZIP");
                File.WriteAllText(release, "continue");
                if (!Task.WaitAll(new[] { Task.Run(workerOne.WaitForExit), Task.Run(workerTwo.WaitForExit) }, TimeSpan.FromSeconds(20)))
                    throw new TimeoutException("ZIP edit workers did not finish in time.");
                Check(workerOne.ExitCode == 0 && workerTwo.ExitCode == 0, "Both app processes complete serialized ZIP edits");
                Check((await engine.TestAsync(processZip)).Items.Select(x => x.Name).OrderBy(name => name).SequenceEqual(new[] { "first.txt", "second.txt", "third.txt" }), "Cross-process ZIP editing preserves both updates and original data");
            }
            finally
            {
                File.WriteAllText(release, "continue");
                if (!workerOne.HasExited) { workerOne.Kill(); workerOne.WaitForExit(); }
                if (workerTwo != null) { if (!workerTwo.HasExited) { workerTwo.Kill(); workerTwo.WaitForExit(); } workerTwo.Dispose(); }
            }
        }
        var reportedPhases = new List<ArchiveOperationPhase>();
        var phaseZip = Path.Combine(root, "phase.zip");
        await engine.CreateAsync(phaseZip, [first], ArchiveCompressionLevel.Balanced, progress: new ImmediateProgress<ArchiveOperationPhase>(reportedPhases.Add));
        Check(reportedPhases.SequenceEqual(new[] { ArchiveOperationPhase.Compressing, ArchiveOperationPhase.Verifying }), "Creation reports real compression and full verification phases in order");
        foreach (var extension in new[] { ".zip", ".dimz", ".7z", ".tar", ".tar.gz", ".tgz" })
        {
            var updates = new List<ArchiveCreationProgress>();
            var target = Path.Combine(root, "progress" + extension);
            await engine.CreateAsync(target, [first, second], ArchiveCompressionLevel.Balanced, CancellationToken.None, null,
                detailedProgress: new ImmediateProgress<ArchiveCreationProgress>(updates.Add));
            var verified = updates.Last(x => x.Phase == ArchiveOperationPhase.Verifying && x.TotalItems.HasValue);
            Check(verified.CompletedItems == 2 && verified.TotalItems == 2 && updates[0].Phase == ArchiveOperationPhase.Compressing &&
                updates.All(x => x.CompletedItems >= 0 && (!x.TotalItems.HasValue || x.CompletedItems <= x.TotalItems)),
                $"{extension} reports measured creation and verification progress");
        }
        return count;
    }
}

internal sealed class ImmediateProgress<T>(Action<T> report) : IProgress<T>
{
    public void Report(T value) => report(value);
}
