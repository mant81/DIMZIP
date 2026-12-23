using Dimzip.Core;
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

internal static class CompressionBenchmark
{
    private const string BenchmarkPassword = "DIMZIP benchmark sample";
    private const string LogoHash = "F80080DD8D056D44DC70E41327C9CD89EAA3AFE7608B20C0934796637C73CDBA";

    public static async Task RunAsync()
    {
        var root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "dimzip-compression-benchmark-" + Guid.NewGuid().ToString("N")));
        try
        {
            var inputRoot = Directory.CreateDirectory(Path.Combine(root.FullName, "input")).FullName;
            var sample = CreateSample(inputRoot);
            var expected = Snapshot(inputRoot);
            Console.WriteLine("Input relative path | bytes | SHA-256");
            long inputBytes = 0;
            foreach (var pair in expected)
            {
                var name = pair.Key;
                var hash = pair.Value;
                if (hash is null) continue;
                var length = new FileInfo(Path.Combine(inputRoot, name)).Length;
                inputBytes += length;
                Console.WriteLine($"{name} | {length} | {hash}");
            }
            Console.WriteLine($"Total input bytes: {inputBytes}");
            Console.WriteLine($"Runtime: {Environment.Version}");
            Console.WriteLine("Format | Level | Archive bytes | Fast bytes / level bytes (%)");

            var archiveService = new ArchiveService();
            var formats = new (string Name, string Extension, bool UsePassword)[]
            {
                ("ZIP", ".zip", false),
                ("TAR.GZ", ".tar.gz", false),
                ("DIMZ", ".dimz", false),
                ("DIMZ (password)", ".dimz", true)
            };

            for (var i = 0; i < formats.Length; i++)
            {
                var (name, extension, usePassword) = formats[i];
                long fastBytes = 0;
                foreach (var level in new[] { ArchiveCompressionLevel.Fast, ArchiveCompressionLevel.Balanced, ArchiveCompressionLevel.Smallest })
                {
                    var stem = Path.Combine(root.FullName, $"case-{i}-{level}");
                    var archive = stem + extension;
                    var destination = stem + "-extracted";
                    if (usePassword)
                    {
                        await archiveService.CreateEncryptedDimzAsync(archive, [sample], BenchmarkPassword, level);
                        await archiveService.ExtractEncryptedDimzAsync(archive, destination, BenchmarkPassword);
                    }
                    else
                    {
                        await archiveService.CreateAsync(archive, [sample], level);
                        await archiveService.ExtractAsync(archive, destination);
                    }

                    if (!expected.SequenceEqual(Snapshot(destination)))
                        throw new InvalidDataException($"Extracted paths or hashes differ for {name} {level}.");

                    var archiveBytes = new FileInfo(archive).Length;
                    if (level == ArchiveCompressionLevel.Fast) fastBytes = archiveBytes;
                    Console.WriteLine(FormattableString.Invariant($"{name} | {level} | {archiveBytes} | {100d * fastBytes / archiveBytes:F1}"));
                }
            }
            Console.WriteLine("All 12 archives matched the input file and folder list and SHA-256 hashes after extraction.");
        }
        finally
        {
            root.Delete(recursive: true);
        }
    }

    private static string CreateSample(string inputRoot)
    {
        var sample = Directory.CreateDirectory(Path.Combine(inputRoot, "sample")).FullName;
        var events = Directory.CreateDirectory(Path.Combine(sample, "events")).FullName;
        var assets = Directory.CreateDirectory(Path.Combine(sample, "assets")).FullName;
        Directory.CreateDirectory(Path.Combine(sample, "empty"));
        var timestamp = new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc);

        string[] actions = ["파일 읽기", "목록 검색", "압축 검사", "설정 저장", "압축 파일 열기", "폴더 이동"];
        string[] components = ["workspace", "archive", "storage", "search"];
        using (var log = new StreamWriter(Path.Combine(events, "activity.log"), false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            for (var i = 0; i < 20_000; i++)
            {
                var status = i % 37 == 0 ? "WARN" : "INFO";
                log.WriteLine(FormattableString.Invariant(
                    $"{timestamp.AddSeconds(i):yyyy-MM-dd'T'HH:mm:ss'Z'} [{status}] {components[i / 7 % components.Length]} request={i:D6} tab={i / 31 % 48:D2} action=\"{actions[i % actions.Length]}\" elapsed_ms={5 + i * 43 % 177:D3} bytes={4096 + i * 257 % 123456}"));
            }
        }

        using (var binary = File.Create(Path.Combine(sample, "session-cache.bin")))
        {
            var counter = new byte[sizeof(int)];
            using var sha = SHA256.Create();
            for (var i = 0; i < 2048; i++)
            {
                BinaryPrimitives.WriteInt32LittleEndian(counter, i);
                var block = sha.ComputeHash(counter);
                binary.Write(block, 0, block.Length);
            }
        }

        var logo = Path.Combine("src", "Dimzip.Desktop", "Assets", "MainMark.png");
        if (!Hash(logo).Equals(LogoHash, StringComparison.Ordinal))
            throw new InvalidDataException("The benchmark PNG fixture changed.");
        File.Copy(logo, Path.Combine(assets, "app-logo.png"));

        foreach (var file in Directory.EnumerateFiles(sample, "*", SearchOption.AllDirectories))
            File.SetLastWriteTimeUtc(file, timestamp);
        foreach (var directory in Directory.EnumerateDirectories(sample, "*", SearchOption.AllDirectories))
            Directory.SetLastWriteTimeUtc(directory, timestamp);
        Directory.SetLastWriteTimeUtc(sample, timestamp);
        return sample;
    }

    private static SortedDictionary<string, string?> Snapshot(string root)
    {
        var snapshot = new SortedDictionary<string, string?>(StringComparer.Ordinal);
        foreach (var path in Directory.EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories))
        {
            var name = path.Substring(root.TrimEnd(Path.DirectorySeparatorChar).Length + 1).Replace(Path.DirectorySeparatorChar, '/');
            snapshot.Add(name, Directory.Exists(path) ? null : Hash(path));
        }
        return snapshot;
    }

    private static string Hash(string path)
    {
        using var file = File.OpenRead(path);
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(file)).Replace("-", "");
    }
}
