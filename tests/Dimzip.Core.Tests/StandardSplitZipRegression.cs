using Dimzip.Core;

internal static class StandardSplitZipRegression
{
    public static async Task<int> Run(string root)
    {
        var folder = Path.Combine(root, "standard-split-create");
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "입력.bin");
        var bytes = new byte[2_300_000];
        new Random(79231).NextBytes(bytes);
        File.WriteAllBytes(source, bytes);
        var nested = Directory.CreateDirectory(Path.Combine(folder, "자료")).FullName;
        Directory.CreateDirectory(Path.Combine(nested, "빈 폴더"));
        File.WriteAllBytes(Path.Combine(nested, "empty"), Array.Empty<byte>());
        var archive = Path.Combine(folder, "설치 파일.zip");
        var engine = new ArchiveService();
        var returned = await engine.CreateSplitAsync(archive, [source, nested], 1_000_000, ArchiveCompressionLevel.Balanced);
        var parts = Directory.GetFiles(folder, "설치 파일.z*").OrderBy(x => x, StringComparer.OrdinalIgnoreCase).ToArray();
        Check(Path.GetFullPath(returned) == Path.GetFullPath(archive) && parts.Length == 3 && File.Exists(Path.ChangeExtension(archive, ".z02"))
            && parts.All(x => new FileInfo(x).Length <= 1_000_000)
            && !File.Exists(archive + ".001") && !File.Exists(archive + ".dimzip-parts.json"),
            "ZIP split publishes .z01 volumes and a final .zip without DIMZip manifest");
        var opened = await engine.OpenAsync(archive);
        Check(opened.Items.All(x => x.Integrity == IntegrityState.NotChecked), "Standard split ZIP opens with unchecked integrity");
        Check((await engine.TestAsync(archive)).Items.Where(x => !x.IsDirectory).All(x => x.Integrity == IntegrityState.Passed),
            "Standard split ZIP passes full archive verification");
        var destination = Path.Combine(folder, "extract");
        await engine.ExtractToNewDirectoryAsync(archive, destination);
        Check(File.ReadAllBytes(Path.Combine(destination, "입력.bin")).SequenceEqual(bytes),
            "Standard split ZIP restores exact source bytes");
        Check(Directory.Exists(Path.Combine(destination, "자료", "빈 폴더"))
            && new FileInfo(Path.Combine(destination, "자료", "empty")).Length == 0,
            "Split ZIP preserves empty files and folders on a later volume");
        var second = Path.ChangeExtension(archive, ".z02");
        var data = File.ReadAllBytes(second);
        data[100] ^= 1;
        File.WriteAllBytes(second, data);
        var failed = Path.Combine(folder, "failed");
        try { await engine.ExtractToNewDirectoryAsync(archive, failed); throw new Exception("Accepted damaged ZIP"); }
        catch (Exception e) when (e is IOException or InvalidDataException) { }
        Check(!Directory.Exists(failed) && File.ReadAllBytes(source).SequenceEqual(bytes),
            "Damaged middle volume publishes nothing and leaves the source intact");
        return 6;
    }

    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception("FAIL: " + name);
        Console.WriteLine("PASS: " + name);
    }
}
