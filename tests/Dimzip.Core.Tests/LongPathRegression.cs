using System.IO.Compression;
using System.Security.Cryptography;
using Dimzip.Core;

// Files are checked through \\?\ directly, not through the code under test.
internal static class LongPathRegression
{
    private sealed class Immediate(Action<ArchiveExtractionProgress> report) : IProgress<ArchiveExtractionProgress> { public void Report(ArchiveExtractionProgress value) { lock (this) report(value); } }
    private static string Raw(string path) => @"\\?\" + path;

    // Manual check of a real archive: every file is compared with the ZIP by SHA-256.
    public static async Task CompareAsync(string archive, string destination)
    {
        if (Directory.Exists(destination)) throw new IOException("Destination exists: " + destination);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var next = 0d;
        var engine = new ArchiveService { ExtractionProgress = new Immediate(p => { if (p.Fraction < next) return; next = p.Fraction + .1; Console.WriteLine($"{watch.Elapsed.TotalSeconds,6:N1} s {p.Fraction:P0} {p.CompletedFiles}/{p.TotalFiles}"); }) };
        await engine.ExtractToNewDirectoryAsync(archive, destination);
        Console.WriteLine($"Extracted in {watch.Elapsed.TotalSeconds:N1} s");
        using var zip = ZipFile.OpenRead(archive);
        using var sha = SHA256.Create();
        int files = 0, longest = 0, over = 0;
        var expected = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries.Where(e => !e.FullName.EndsWith("/")))
        {
            var target = Path.Combine(destination, entry.FullName.Replace('/', '\\'));
            using var original = entry.Open();
            using var saved = File.OpenRead(Raw(target));
            if (!sha.ComputeHash(original).SequenceEqual(sha.ComputeHash(saved))) throw new Exception("FAIL: " + target);
            expected.Add(target); files++; longest = Math.Max(longest, target.Length); if (target.Length >= 260) over++;
        }
        var actual = Directory.EnumerateFiles(Raw(destination), "*", SearchOption.AllDirectories).Select(x => x.Substring(4));
        if (!expected.SetEquals(actual)) throw new Exception("FAIL: file lists differ");
        Console.WriteLine($"PASS: {files} files match by SHA-256 and name; longest path {longest}; {over} at 260 or more");
    }

    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "long-path-regression");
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
        var engine = new ArchiveService();
        try
        {
            var segment = new string('가', 60);
            var relative = string.Join("\\", "깊은 폴더", segment, segment, segment, segment, "파일.txt");
            var source = At("깊은 폴더");
            var file = Path.Combine(root, relative);
            var content = "long path content 가나다";
            var modified = new DateTime(2021, 1, 15, 9, 30, 44, DateTimeKind.Local);
            Directory.CreateDirectory(Raw(Path.GetDirectoryName(file)!));
            File.WriteAllText(Raw(file), content);
            File.SetLastWriteTime(Raw(file), modified);
            Directory.CreateDirectory(Raw(Path.Combine(Path.GetDirectoryName(file)!, "빈 폴더")));
            void CheckOutput(string output, string label)
            {
                var target = Path.Combine(output, relative);
                Check(target.Length > 300 && File.ReadAllText(Raw(target)) == content
                    && File.GetLastWriteTime(Raw(target)) == modified
                    && Directory.Exists(Raw(Path.Combine(Path.GetDirectoryName(target)!, "빈 폴더"))), label);
            }
            void CheckNoLeftovers(string folder, string label) =>
                Check(!Directory.EnumerateFileSystemEntries(Raw(folder), ".dimzip-*").Any(), label);

            foreach (var extension in new[] { ".zip", ".7z", ".dimz", ".tar", ".tar.gz" })
            {
                var archive = At("long" + extension);
                await engine.CreateAsync(archive, [source]);
                Check((await engine.TestAsync(archive)).Items.Where(x => !x.IsDirectory).All(x => x.Integrity == (extension.StartsWith(".tar") ? IntegrityState.Unknown : IntegrityState.Passed)), extension + " compresses and tests files with paths over 260");
                await engine.ExtractToNewDirectoryAsync(archive, At("new" + extension));
                CheckOutput(At("new" + extension), extension + " extracts paths over 260 to a new folder");
                await engine.ExtractAsync(archive, At("into" + extension));
                CheckOutput(At("into" + extension), extension + " extracts paths over 260 into a folder");
            }
            await engine.CreateAsync(At("max.zip"), [source], ArchiveCompressionLevel.Smallest);
            await engine.ExtractAsync(At("max.zip"), At("max-out"));
            CheckOutput(At("max-out"), "Maximum-compression ZIP keeps paths over 260");
            await engine.CreateEncryptedDimzAsync(At("secret.dimz"), [source], "correct horse battery");
            await engine.ExtractEncryptedDimzAsync(At("secret.dimz"), At("secret-out"), "correct horse battery");
            CheckOutput(At("secret-out"), "Encrypted DIMZ keeps paths over 260");

            // Name lengths around the TAR header (100 bytes) and block (512 bytes) limits, one to four bytes per character.
            foreach (var extension in new[] { ".tar", ".tar.gz" })
            {
                var names = At("names" + extension);
                foreach (var unit in new[] { "a", "é", "가", "😀" })
                    foreach (var length in new[] { 24, 25, 32, 33, 34, 48, 49, 50, 51, 95, 96, 98, 99, 100, 101, 120 })
                    {
                        Directory.CreateDirectory(Raw(Path.Combine(names, string.Concat(Enumerable.Repeat(unit, length)), "폴더", "x")));
                        File.WriteAllText(Raw(Path.Combine(names, string.Concat(Enumerable.Repeat(unit, length)), "폴더", "x", new string('나', 150) + length)), unit + length);
                    }
                await engine.CreateAsync(At("names-archive" + extension), [names]);
                await engine.ExtractToNewDirectoryAsync(At("names-archive" + extension), At("names-out" + extension));
                string[] Tree(string folder) => Directory.EnumerateFiles(Raw(folder), "*", SearchOption.AllDirectories).Select(x => x.Substring(folder.Length + 4) + "=" + File.ReadAllText(x)).OrderBy(x => x, StringComparer.Ordinal).ToArray();
                var tree = Tree(names);
                Check(tree.Length == 64 && tree.SequenceEqual(Tree(Path.Combine(At("names-out" + extension), "names" + extension))), extension + " keeps long names of every UTF-8 width");
            }

            // The archive itself and the destination are in the deep folder.
            var deep = Path.GetDirectoryName(file)!;
            foreach (var extension in new[] { ".zip", ".7z", ".dimz", ".tar", ".tar.gz" })
            {
                var archive = Path.Combine(deep, "안쪽" + extension);
                var small = At("작은 파일.txt"); File.WriteAllText(small, "small");
                await engine.CreateAsync(archive, [small]);
                await engine.ExtractToNewDirectoryAsync(archive, Path.Combine(deep, "out" + extension));
                Check(File.ReadAllText(Raw(Path.Combine(deep, "out" + extension, "작은 파일.txt"))) == "small"
                    && (await engine.OpenAsync(archive)).Items.Count == 1, extension + " archive stored at a path over 260 is created, opened and extracted");
            }
            foreach (var fixture in new[] { "Rar2.rar", "sample.txt.gz" })
            {
                var archive = Path.Combine(deep, fixture);
                File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", fixture), Raw(archive));
                await engine.ExtractAsync(archive, Path.Combine(deep, "out-" + fixture));
                Check(Directory.EnumerateFiles(Raw(Path.Combine(deep, "out-" + fixture)), "*", SearchOption.AllDirectories).Any(), fixture + " at a path over 260 extracts");
            }
            var edited = Path.Combine(deep, "안쪽.zip");
            var added = At("추가.txt"); File.WriteAllText(added, "added");
            await engine.AddAsync(edited, [added]);
            await engine.DeleteAsync(edited, ["작은 파일.txt"]);
            Check((await engine.TestAsync(edited)).Items.Select(x => x.FullName).SequenceEqual(["추가.txt"])
                && Directory.EnumerateFiles(Raw(deep), "안쪽.dimzip-backup-*").Any(), "ZIP at a path over 260 can be edited and keeps its backup");
            CheckNoLeftovers(deep, "Work at paths over 260 leaves no temporary folders");

            // Overwrite, cancel and roll back.
            var overwritten = Path.Combine(At("into.zip"), relative);
            await Reject<IOException>(() => engine.ExtractAsync(At("long.zip"), At("into.zip")), "An existing file over 260 is not overwritten without permission");
            File.WriteAllText(Raw(overwritten), "older");
            var failing = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.AfterExtractMove) throw new IOException("stop"); } };
            await Reject<IOException>(() => failing.ExtractAsync(At("long.zip"), At("into.zip"), overwrite: true), "Interrupted overwrite over 260 fails");
            Check(File.ReadAllText(Raw(overwritten)) == "older", "Interrupted overwrite over 260 restores the previous file");
            await engine.ExtractAsync(At("long.zip"), At("into.zip"), overwrite: true);
            CheckOutput(At("into.zip"), "Overwrite over 260 replaces the file");
            using (var cancel = new CancellationTokenSource())
            {
                var cancelled = new ArchiveService { Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.BeforeExtractMove) cancel.Cancel(); } };
                await Reject<OperationCanceledException>(() => cancelled.ExtractToNewDirectoryAsync(At("long.zip"), At("cancelled"), cancel.Token), "Extraction over 260 can be cancelled");
            }
            Check(!Directory.Exists(At("cancelled")), "Cancelled extraction over 260 publishes nothing");
            CheckNoLeftovers(root, "Failed and cancelled extraction over 260 removes its temporary folders");

            // Every length around the old limits, including ones only the longer staging folder exceeds.
            var passed = 0;
            for (var length = 200; length <= 270; length++)
            {
                var output = At("n" + length);
                var folder = new string('d', 40);
                var name = folder + "/" + new string('f', length - output.Length - folder.Length - 2);
                using (var zip = ZipFile.Open(At("n.zip"), ZipArchiveMode.Create))
                using (var writer = new StreamWriter(zip.CreateEntry(name).Open())) writer.Write(length);
                await engine.ExtractToNewDirectoryAsync(At("n.zip"), output);
                var target = Path.Combine(output, name.Replace('/', '\\'));
                if (target.Length == length && File.ReadAllText(Raw(target)) == length.ToString()) passed++;
                File.Delete(At("n.zip"));
            }
            Check(passed == 71, "Every path length from 200 to 270 extracts");

            using (var zip = ZipFile.Open(At("name.zip"), ZipArchiveMode.Create))
            {
                using (var writer = new StreamWriter(zip.CreateEntry("ok.txt").Open())) writer.Write("ok");
                using (var writer = new StreamWriter(zip.CreateEntry(new string('n', 256)).Open())) writer.Write("x");
            }
            await Reject<PathTooLongException>(() => engine.ExtractAsync(At("name.zip"), At("name-out")), "A single name over 255 is reported before anything is written");
            Check(!Directory.Exists(At("name-out")), "A single name over 255 leaves no partial output");
        }
        finally { Directory.Delete(Raw(root), true); }
        return count;
    }
}
