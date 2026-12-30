using System.IO.Compression;
using System.Security.Cryptography;
using Dimzip.Core;
using ICSharpCode.SharpZipLib.Tar;
using SharpZip = ICSharpCode.SharpZipLib.Zip;

internal static class ExtractionRegression
{
    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "extraction-regression");
        Directory.CreateDirectory(root);
        int count = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); count++; }
        async Task Reject<T>(Func<Task> action, string name) where T : Exception
        {
            try { await action(); }
            catch (T) { Check(true, name); return; }
            throw new Exception("FAIL: " + name);
        }
        string At(string name) => Path.Combine(root, name);
        byte[] Hash(string file) { using var sha = SHA256.Create(); return sha.ComputeHash(File.ReadAllBytes(file)); }
        var engine = new ArchiveService();

        // Even seconds: ZIP dates have two-second resolution. One date per side of daylight saving.
        var source = At("원본"); Directory.CreateDirectory(Path.Combine(source, "하위"));
        var winter = new DateTime(2021, 1, 15, 9, 30, 44, DateTimeKind.Local);
        var summer = new DateTime(2019, 7, 20, 23, 5, 2, DateTimeKind.Local);
        var first = Path.Combine(source, "겨울.txt"); File.WriteAllText(first, "winter"); File.SetLastWriteTime(first, winter);
        var second = Path.Combine(source, "하위", "summer.txt"); File.WriteAllText(second, "summer"); File.SetLastWriteTime(second, summer);
        void CheckDates(string output, string label) => Check(
            File.GetLastWriteTime(Path.Combine(output, "원본", "겨울.txt")) == winter
            && File.GetLastWriteTime(Path.Combine(output, "원본", "하위", "summer.txt")) == summer
            && Hash(Path.Combine(output, "원본", "겨울.txt")).SequenceEqual(Hash(first)), label + " extraction restores each file's modified time");
        foreach (var extension in new[] { ".zip", ".7z", ".dimz", ".tar", ".tar.gz" })
        {
            var archive = At("dates" + extension);
            await engine.CreateAsync(archive, [source]);
            await engine.ExtractAsync(archive, At("dates-out" + extension));
            CheckDates(At("dates-out" + extension), extension);
        }
        await engine.CreateAsync(At("dates-max.zip"), [source], ArchiveCompressionLevel.Smallest);
        await engine.ExtractAsync(At("dates-max.zip"), At("dates-out-max"));
        CheckDates(At("dates-out-max"), "Maximum-compression ZIP");
        await engine.CreateEncryptedDimzAsync(At("dates-secret.dimz"), [source], "correct horse battery");
        await engine.ExtractEncryptedDimzAsync(At("dates-secret.dimz"), At("dates-out-secret"), "correct horse battery");
        CheckDates(At("dates-out-secret"), "Encrypted DIMZ");
        var rar = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Rar2.rar");
        await engine.ExtractAsync(rar, At("dates-rar"));
        using (var reference = SharpCompress.Archives.Rar.RarArchive.OpenArchive(rar))
            Check(reference.Entries.Where(e => !e.IsDirectory).All(e =>
                File.GetLastWriteTime(Path.Combine(At("dates-rar"), e.Key!.Replace('/', '\\'))) == e.LastModifiedTime), "RAR extraction restores each file's modified time");

        void WriteTar(string path, params (string Name, string? Text)[] entries)
        {
            using var tar = new TarOutputStream(File.Create(path), 1, System.Text.Encoding.UTF8);
            foreach (var (name, text) in entries)
            {
                var data = System.Text.Encoding.UTF8.GetBytes(text ?? "");
                var entry = TarEntry.CreateTarEntry("x");
                entry.TarHeader.Name = name;
                entry.TarHeader.TypeFlag = text == null ? TarHeader.LF_DIR : TarHeader.LF_NORMAL;
                entry.Size = data.Length;
                tar.PutNextEntry(entry); tar.Write(data, 0, data.Length); tar.CloseEntry();
            }
        }
        var dotTar = At("dot.tar");
        WriteTar(dotTar, ("./", null), ("./docs/", null), ("./docs/readme.txt", "hello"), ("./top.txt", "top"));
        var listed = (await engine.OpenAsync(dotTar)).Items.Select(x => x.FullName).OrderBy(x => x, StringComparer.Ordinal);
        Check(listed.SequenceEqual(["docs/", "docs/readme.txt", "top.txt"]), "TAR made from '.' lists names without the ./ prefix");
        await engine.ExtractAsync(dotTar, At("dot-out"));
        Check(File.ReadAllText(Path.Combine(At("dot-out"), "docs", "readme.txt")) == "hello" && File.ReadAllText(Path.Combine(At("dot-out"), "top.txt")) == "top", "TAR made from '.' extracts");
        using (var gzip = new GZipStream(File.Create(At("dot.tgz")), CompressionLevel.Optimal)) { var bytes = File.ReadAllBytes(dotTar); gzip.Write(bytes, 0, bytes.Length); }
        await engine.ExtractAsync(At("dot.tgz"), At("dot-tgz-out"));
        Check(File.ReadAllText(Path.Combine(At("dot-tgz-out"), "top.txt")) == "top", "TGZ made from '.' extracts");
        var number = 0;
        foreach (var name in new[] { "../escape.txt", "./../escape.txt", ".//etc/escape.txt", "./a/../../escape.txt", "./C:/escape.txt", "/escape.txt" })
        {
            var unsafeTar = At($"unsafe{number}.tar"); WriteTar(unsafeTar, (name, "x"));
            var output = At($"unsafe-out{number++}");
            await Reject<InvalidDataException>(() => engine.ExtractAsync(unsafeTar, output), $"Unsafe TAR path stays rejected: {name}");
            Check(!Directory.Exists(output) && !File.Exists(At("escape.txt")), $"Unsafe TAR path writes nothing: {name}");
        }
        WriteTar(At("duplicate.tar"), ("same.txt", "1"), ("./same.txt", "2"));
        await Reject<InvalidDataException>(() => engine.OpenAsync(At("duplicate.tar")), "TAR names that collide without ./ are rejected");

        var splitZip = Path.Combine(AppContext.BaseDirectory, "Fixtures", "Infozip.nocomp.multi.zip");
        var splitBytes = (await engine.OpenAsync(splitZip)).Items.Where(x => !x.IsDirectory).Sum(x => x.Size);
        Check((await new ArchiveService(new ArchiveLimits(MaxExpandedBytes: splitBytes)).OpenAsync(splitZip)).Items.Count > 0, "Split ZIP counts each expanded byte once");
        await Reject<InvalidDataException>(() => new ArchiveService(new ArchiveLimits(MaxExpandedBytes: splitBytes - 1)).OpenAsync(splitZip), "Split ZIP over the expanded limit is rejected");

        // Real program data: deflate level 9 gains little, and synthetic text may show no gain at all.
        var random = new Random(7);
        var large = At("압축 대상.txt");
        File.Copy(Path.Combine(AppContext.BaseDirectory, "SharpCompress.dll"), large);
        var noise = At("noise.bin"); var noiseBytes = new byte[300_000]; random.NextBytes(noiseBytes); File.WriteAllBytes(noise, noiseBytes);
        var empty = At("empty.txt"); File.WriteAllText(empty, "");
        foreach (var extension in new[] { ".zip", ".tar.gz" })
        {
            var sizes = new Dictionary<ArchiveCompressionLevel, long>();
            foreach (var level in new[] { ArchiveCompressionLevel.Fast, ArchiveCompressionLevel.Balanced, ArchiveCompressionLevel.Smallest })
            {
                var archive = At("level-" + level + extension);
                await engine.CreateAsync(archive, [large, noise, empty, source], level);
                sizes[level] = new FileInfo(archive).Length;
            }
            Console.WriteLine($"{extension}: " + string.Join(", ", sizes.Select(x => $"{x.Key}={x.Value:N0}")));
            Check(sizes[ArchiveCompressionLevel.Smallest] < sizes[ArchiveCompressionLevel.Balanced] && sizes[ArchiveCompressionLevel.Balanced] < sizes[ArchiveCompressionLevel.Fast], extension + " levels produce progressively smaller archives");
            var output = At("level-out" + extension);
            await engine.ExtractAsync(At("level-Smallest" + extension), output);
            Check(new[] { large, noise, empty }.All(file => Hash(file).SequenceEqual(Hash(Path.Combine(output, Path.GetFileName(file))))), extension + " maximum compression round-trips every byte");
        }
        var maximum = At("level-Smallest.zip");
        Check((await engine.TestAsync(maximum)).Items.All(x => x.Integrity == IntegrityState.Passed), "Maximum-compression ZIP passes the integrity test");
        using (var zip = ZipFile.OpenRead(maximum))
            Check(zip.Entries.Any(e => e.FullName == "압축 대상.txt") && zip.Entries.Any(e => e.FullName == "원본/하위/"), "Maximum-compression ZIP is readable by the Windows framework with Korean names and folders");
        await engine.AddAsync(maximum, [rar]);
        await engine.DeleteAsync(maximum, ["noise.bin"]);
        Check((await engine.TestAsync(maximum)).Items.All(x => x.Integrity == IntegrityState.Passed), "Maximum-compression ZIP can be edited");
        var tamper = new ArchiveService { Checkpoint = (stage, path) => {
            if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
            using var zip = ZipFile.Open(path, ZipArchiveMode.Update);
            using var stream = zip.GetEntry("empty.txt")!.Open(); stream.WriteByte(1);
        }};
        await Reject<InvalidDataException>(() => tamper.CreateAsync(At("tampered.zip"), [empty], ArchiveCompressionLevel.Smallest), "Maximum compression still compares the saved ZIP with its sources");
        using (var cancel = new CancellationTokenSource())
        {
            var cancelled = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterArchiveWrite) cancel.Cancel(); } };
            await Reject<OperationCanceledException>(() => cancelled.CreateAsync(At("cancelled.zip"), [large], ArchiveCompressionLevel.Smallest, cancel.Token), "Maximum compression can be cancelled");
        }
        Check(!File.Exists(At("tampered.zip")) && !File.Exists(At("cancelled.zip")) && Directory.GetFiles(root, "*.tmp").Length == 0, "Failed maximum compression publishes nothing");

        var secret = At("secret.zip");
        using (var zip = new SharpZip.ZipOutputStream(File.Create(secret)) { Password = "password" })
        {
            var data = System.Text.Encoding.UTF8.GetBytes("classified");
            zip.PutNextEntry(new SharpZip.ZipEntry("secret.txt")); zip.Write(data, 0, data.Length); zip.CloseEntry();
        }
        var secretHash = Hash(secret);
        await Reject<NotSupportedException>(() => engine.ExtractAsync(secret, At("secret-out")), "Encrypted ZIP extraction reports unsupported encryption, not damage");
        Check(!Directory.Exists(At("secret-out")) && Directory.GetDirectories(root, ".dimzip-*").Length == 0, "Encrypted ZIP extraction leaves no partial output");
        await Reject<NotSupportedException>(() => engine.AddAsync(secret, [first]), "Editing an encrypted ZIP reports unsupported encryption");
        Check(Hash(secret).SequenceEqual(secretHash) && Directory.GetFiles(root, "secret.dimzip-backup-*").Length == 0, "Rejected encrypted ZIP edit preserves the original");

        // Extraction writes straight into the destination folder.
        var many = At("many.zip");
        using (var zip = ZipFile.Open(many, ZipArchiveMode.Create))
            for (var i = 0; i < 1200; i++)
                using (var writer = new StreamWriter(zip.CreateEntry($"폴더{i % 7}/{i}.txt").Open())) writer.Write("file " + i);
        bool NoTemporary() => Directory.GetDirectories(root, ".dimzip-*").Length == 0;
        var reports = new List<ArchiveExtractionProgress>();
        var temporaryFree = true;
        var direct = new ArchiveService {
            ExtractionProgress = new Recorder(reports),
            Checkpoint = (stage, path) => { if (stage == ArchiveCheckpoint.AfterExtractWrite) temporaryFree &= path == At("many-out") && NoTemporary(); }
        };
        await direct.ExtractToNewDirectoryAsync(many, At("many-out"));
        Check(temporaryFree, "Extraction writes into the destination folder without a temporary folder");
        Check(Enumerable.Range(0, 1200).All(i => File.ReadAllText(Path.Combine(At("many-out"), $"폴더{i % 7}", i + ".txt")) == "file " + i), "Batched extraction keeps every file");
        Check(reports.Count > 0 && reports.All(x => x.TotalFiles == 1200 && x.Fraction is >= 0 and <= 1), "Extraction reports measured progress");

        foreach (var newFolder in new[] { true, false })
        {
            var label = newFolder ? "new folder" : "existing folder";
            async Task Fails<T>(string name, ArchiveService service, string output, CancellationToken token = default) where T : Exception =>
                await Reject<T>(() => newFolder ? service.ExtractToNewDirectoryAsync(many, output, token) : service.ExtractAsync(many, output, cancellationToken: token), $"{name} ({label})");
            void Prepare(string output) { if (newFolder) return; Directory.CreateDirectory(Path.Combine(output, "폴더1")); File.WriteAllText(Path.Combine(output, "폴더1", "내 파일.txt"), "mine"); }
            bool OnlyMine(string output) => newFolder ? !Directory.Exists(output)
                : Directory.GetFiles(output, "*", SearchOption.AllDirectories).Length == 1 && Directory.GetDirectories(output).Length == 1 && File.ReadAllText(Path.Combine(output, "폴더1", "내 파일.txt")) == "mine";

            var damagedOut = At("write-damage-" + newFolder); Prepare(damagedOut);
            var damaged = false;
            var damaging = new ArchiveService { Checkpoint = (stage, path) => {
                if (stage != ArchiveCheckpoint.AfterExtractWrite || damaged) return;
                damaged = true; File.WriteAllText(Path.Combine(path, "폴더3", "3.txt"), "FILE 3");
            }};
            await Fails<InvalidDataException>("A file changed after writing fails its SHA-256 check", damaging, damagedOut);
            Check(damaged && OnlyMine(damagedOut), $"Failed verification removes every created file and nothing else ({label})");

            var cancelledOut = At("cancel-" + newFolder); Prepare(cancelledOut);
            using var cancel = new CancellationTokenSource();
            var written = 0;
            var cancelling = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove && ++written == 700) cancel.Cancel(); } };
            await Fails<OperationCanceledException>("Extraction can be cancelled midway", cancelling, cancelledOut, cancel.Token);
            Check(written == 700 && OnlyMine(cancelledOut), $"Cancelling removes every created file and nothing else ({label})");

            var addedOut = At("added-" + newFolder); Prepare(addedOut);
            var foreign = Path.Combine(addedOut, "폴더2", "다른 프로그램.txt");
            var adding = new ArchiveService { Checkpoint = (stage, path) => { if (stage == ArchiveCheckpoint.AfterExtractWrite) { File.WriteAllText(foreign, "keep"); throw new IOException("stop"); } } };
            await Fails<IOException>("Interrupted extraction fails", adding, addedOut);
            Check(File.ReadAllText(foreign) == "keep" && Directory.GetFiles(addedOut, "*", SearchOption.AllDirectories).Length == (newFolder ? 1 : 2), $"Clean-up keeps files made by others during extraction ({label})");
        }
        Check(NoTemporary(), "Failed direct extraction leaves no temporary folder");
        return count;
    }
    private sealed class Recorder(List<ArchiveExtractionProgress> list) : IProgress<ArchiveExtractionProgress> { public void Report(ArchiveExtractionProgress value) { lock (list) list.Add(value); } }
}
