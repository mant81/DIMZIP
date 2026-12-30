using System.Diagnostics;
using Dimzip.Core;

// A junction needs no administrator rights, unlike a symbolic link.
internal static class LinkRegression
{
    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "link-regression");
        Directory.CreateDirectory(root);
        int count = 0;
        void Check(bool condition, string name) { if (!condition) throw new Exception("FAIL: " + name); Console.WriteLine("PASS: " + name); count++; }
        string At(string name) => Path.Combine(root, name);

        var outside = Directory.CreateDirectory(At("outside")).FullName;
        File.WriteAllText(Path.Combine(outside, "secret.txt"), "outside the selected folder");
        var source = Directory.CreateDirectory(At("source")).FullName;
        var plain = Path.Combine(source, "plain.txt");
        File.WriteAllText(plain, "plain content");
        var link = Path.Combine(source, "link");
        using (var made = Process.Start(new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{link}\" \"{outside}\"")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!)
        {
            made.WaitForExit();
            if (made.ExitCode != 0 || !Directory.Exists(link)) throw new Exception("FAIL: junction fixture was not created");
        }
        try
        {
            Check(Dimzip.LongPaths.File.IsLink(link) && !Dimzip.LongPaths.File.IsLink(source) && !Dimzip.LongPaths.File.IsLink(plain),
                "Only the junction is classified as a link");
            const uint symbolicLink = 0xA000000C, junction = 0xA0000003, cloudFile = 0x9000001A, deduplicated = 0x80000013, systemCompressed = 0x80000017;
            Check(new[] { symbolicLink, junction }.All(tag => (tag & Dimzip.LongPaths.File.NameSurrogate) != 0)
                && new[] { cloudFile, deduplicated, systemCompressed }.All(tag => (tag & Dimzip.LongPaths.File.NameSurrogate) == 0),
                "Cloud, deduplicated and system-compressed reparse tags are not links");

            var engine = new ArchiveService();
            foreach (var extension in new[] { ".zip", ".7z", ".dimz", ".tar.gz" })
            {
                var output = At("with-link" + extension);
                string? message = null;
                try { await engine.CreateAsync(output, [source]); }
                catch (IOException error) { message = error.Message; }
                Check(message != null && message.Contains(link), extension + " creation names the link it refuses");
                Check(!File.Exists(output) && !Directory.EnumerateFiles(root, "with-link*").Any(),
                    extension + " creation with a link publishes no output or staging file");
            }
            Check(File.ReadAllText(plain) == "plain content" && File.ReadAllText(Path.Combine(outside, "secret.txt")) == "outside the selected folder",
                "Refused creation leaves the source and the link target unchanged");

            var archive = At("plain.zip");
            await engine.CreateAsync(archive, [plain]);
            string? refused = null;
            try { await engine.ExtractAsync(archive, link); }
            catch (IOException error) { refused = error.Message; }
            Check(refused != null && refused.Contains(link) && Directory.GetFiles(outside).Length == 1,
                "Extraction through a junction is refused and writes nothing behind it");
        }
        finally { Directory.Delete(link); } // removes the junction only, never its target
        return count;
    }
}
