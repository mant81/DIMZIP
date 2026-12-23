using System.Text;
using Dimzip.Core;

internal static class EncryptedDimzRegression
{
    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "encrypted-dimz-regression");
        var source = Path.Combine(root, "private-folder-marker");
        Directory.CreateDirectory(Path.Combine(source, "빈 폴더"));
        var sourceFile = Path.Combine(source, "private-file-marker.txt");
        const string secret = "private-contents-marker";
        File.WriteAllText(sourceFile, secret);
        var binaryFile = Path.Combine(source, "binary.bin");
        var binary = new byte[2 * 1024 * 1024 + 47];
        new Random(47).NextBytes(binary);
        File.WriteAllBytes(binaryFile, binary);

        int count = 0;
        void Check(bool condition, string name)
        {
            if (!condition) throw new Exception("FAIL: " + name);
            Console.WriteLine("PASS: " + name);
            count++;
        }
        async Task Reject<TException>(Func<Task> action, string name) where TException : Exception
        {
            try { await action(); }
            catch (TException) { Check(true, name); return; }
            throw new Exception("FAIL: " + name);
        }

        const string password = "테스트 전용 비밀번호 4286";
        var engine = new ArchiveService();
        var encrypted = Path.Combine(root, "private.dimz");
        await engine.CreateEncryptedDimzAsync(encrypted, [source], password);
        var encryptedBytes = File.ReadAllBytes(encrypted);
        Check(engine.IsEncryptedDimz(encrypted), "Password-protected DIMZ is recognized from its outer format");
        Check(new[] { Path.GetFileName(source), Path.GetFileName(sourceFile), secret }
            .All(marker => encryptedBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)) < 0),
            "Encrypted DIMZ does not expose sample file names, directory names or contents in clear text");

        await Reject<NotSupportedException>(() => engine.OpenAsync(encrypted), "Legacy open cannot list encrypted DIMZ without a password");
        await Reject<ArgumentException>(() => engine.OpenEncryptedDimzAsync(encrypted, ""), "A missing DIMZ password cannot unlock the archive");
        await Reject<InvalidDataException>(() => engine.OpenEncryptedDimzAsync(encrypted, "incorrect password"), "An incorrect DIMZ password cannot expose the file list");
        var rejectedDestination = Path.Combine(root, "wrong-password-output");
        await Reject<InvalidDataException>(() => engine.ExtractEncryptedDimzAsync(encrypted, rejectedDestination, "incorrect password"),
            "An incorrect DIMZ password rejects extraction");
        Check(!Directory.Exists(rejectedDestination), "Failed authentication does not publish an extraction directory");

        var opened = await engine.OpenEncryptedDimzAsync(encrypted, password);
        Check(opened.Items.Count == 4 && opened.Items.All(item => item.Integrity == IntegrityState.NotChecked),
            "Authenticated DIMZ opens with real entries and an unchecked file integrity status");
        var verified = await engine.TestEncryptedDimzAsync(encrypted, password);
        Check(verified.Items.Count == opened.Items.Count && verified.Items.All(item => item.Integrity == IntegrityState.Passed),
            "Encrypted DIMZ integrity test authenticates the envelope and verifies all underlying entries");

        var extracted = Path.Combine(root, "extracted");
        await engine.ExtractEncryptedDimzToNewDirectoryAsync(encrypted, extracted, password);
        var extractedSource = Path.Combine(extracted, Path.GetFileName(source));
        Check(Directory.Exists(Path.Combine(extractedSource, "빈 폴더"))
            && File.ReadAllBytes(Path.Combine(extractedSource, "binary.bin")).SequenceEqual(binary)
            && File.ReadAllText(Path.Combine(extractedSource, Path.GetFileName(sourceFile))) == secret,
            "Encrypted DIMZ roundtrip restores multi-chunk binary bytes, text and empty folders");

        var existingFile = Path.Combine(extractedSource, Path.GetFileName(sourceFile));
        File.WriteAllText(existingFile, "existing destination");
        await Reject<IOException>(() => engine.ExtractEncryptedDimzAsync(encrypted, extracted, password),
            "Encrypted DIMZ extraction refuses implicit overwrite");
        Check(File.ReadAllText(existingFile) == "existing destination" && File.ReadAllBytes(encrypted).SequenceEqual(encryptedBytes),
            "Encrypted extraction collision preserves the destination and the encrypted original");

        var existingBinary = Path.Combine(extractedSource, "binary.bin");
        byte[] priorBinary = [0x12, 0x34];
        File.WriteAllBytes(existingBinary, priorBinary);
        var interruptExtract = new ArchiveService
        {
            Checkpoint = (stage, _) =>
            {
                if (stage == ArchiveCheckpoint.AfterExtractMove) throw new IOException("simulated extraction failure");
            }
        };
        await Reject<IOException>(() => interruptExtract.ExtractEncryptedDimzAsync(encrypted, extracted, password, overwrite: true),
            "Encrypted DIMZ extraction rolls back a failed commit");
        Check(File.ReadAllBytes(existingBinary).SequenceEqual(priorBinary) && File.ReadAllText(existingFile) == "existing destination"
            && File.ReadAllBytes(encrypted).SequenceEqual(encryptedBytes),
            "Failed encrypted extraction restores existing files and preserves the encrypted original");

        var damaged = Path.Combine(root, "damaged.dimz");
        var damagedBytes = (byte[])encryptedBytes.Clone();
        damagedBytes[damagedBytes.Length-1] ^= 0x80;
        File.WriteAllBytes(damaged, damagedBytes);
        await Reject<InvalidDataException>(() => engine.TestEncryptedDimzAsync(damaged, password), "A modified authentication tag cannot pass integrity testing");
        var damagedOutput = Path.Combine(root, "damaged-output");
        await Reject<InvalidDataException>(() => engine.ExtractEncryptedDimzToNewDirectoryAsync(damaged, damagedOutput, password),
            "Damage at the end of an authenticated multi-chunk archive prevents extraction");
        Check(!Directory.Exists(damagedOutput) && File.ReadAllBytes(damaged).SequenceEqual(damagedBytes),
            "Late authentication failure publishes no files and preserves the damaged input");

        var truncated = Path.Combine(root, "truncated.dimz");
        File.WriteAllBytes(truncated, encryptedBytes.Take(encryptedBytes.Length - 1).ToArray());
        await Reject<InvalidDataException>(() => engine.OpenEncryptedDimzAsync(truncated, password), "Encrypted DIMZ rejects truncated authentication data");
        var appended = Path.Combine(root, "appended.dimz");
        File.WriteAllBytes(appended, [.. encryptedBytes, 0]);
        await Reject<InvalidDataException>(() => engine.OpenEncryptedDimzAsync(appended, password), "Encrypted DIMZ rejects appended data");

        var cancelled = Path.Combine(root, "cancelled.dimz");
        using (var cancellation = new CancellationTokenSource())
        {
            cancellation.Cancel();
            await Reject<OperationCanceledException>(() => engine.CreateEncryptedDimzAsync(cancelled, [source], password, cancellationToken: cancellation.Token),
                "Cancelled password-protected creation does not proceed");
        }
        Check(!File.Exists(cancelled) && File.ReadAllBytes(binaryFile).SequenceEqual(binary) && File.ReadAllText(sourceFile) == secret,
            "Cancelled encrypted creation preserves all source bytes and publishes no archive");

        var lateCancelled = Path.Combine(root, "late-cancelled.dimz");
        using (var cancellation = new CancellationTokenSource())
        {
            var cancelPublish = new ArchiveService
            {
                Checkpoint = (stage, _) => { if (stage == ArchiveCheckpoint.BeforeArchivePublish) cancellation.Cancel(); }
            };
            await Reject<OperationCanceledException>(() => cancelPublish.CreateEncryptedDimzAsync(lateCancelled, [sourceFile], password, cancellationToken: cancellation.Token),
                "Cancellation after encrypted output verification prevents final publication");
        }
        Check(!File.Exists(lateCancelled) && File.ReadAllText(sourceFile) == secret, "Late cancellation leaves the original input and no encrypted output");

        var damagedStageOutput = Path.Combine(root, "damaged-stage.dimz");
        var damageStage = new ArchiveService
        {
            Checkpoint = (stage, path) =>
            {
                if (stage != ArchiveCheckpoint.AfterArchiveWrite) return;
                using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                stream.Position = stream.Length - 1;
                int value = stream.ReadByte();
                stream.Position--;
                stream.WriteByte((byte)(value ^ 0x80));
            }
        };
        await Reject<InvalidDataException>(() => damageStage.CreateEncryptedDimzAsync(damagedStageOutput, [sourceFile], password),
            "Creation reopens and authenticates the staged encrypted bytes before saving");
        Check(!File.Exists(damagedStageOutput) && File.ReadAllText(sourceFile) == secret,
            "Damaged encrypted staging leaves no final archive and preserves the original input");

        var limitedOutput = Path.Combine(root, "limited-output");
        var bounded = new ArchiveService(new ArchiveLimits(MaxEntryBytes: 2));
        await Reject<InvalidDataException>(() => bounded.ExtractEncryptedDimzAsync(encrypted, limitedOutput, password),
            "Encrypted DIMZ still enforces archive extraction limits");
        Check(!Directory.Exists(limitedOutput) && File.ReadAllBytes(encrypted).SequenceEqual(encryptedBytes),
            "Encrypted extraction resource rejection publishes nothing and preserves its input");

        await Reject<IOException>(() => engine.CreateEncryptedDimzAsync(encrypted, [source], password),
            "Encrypted DIMZ creation refuses to overwrite an existing archive");
        Check(File.ReadAllBytes(encrypted).SequenceEqual(encryptedBytes), "Existing encrypted output is preserved byte-for-byte");

        var plain = Path.Combine(root, "plain.dimz");
        await engine.CreateAsync(plain, [sourceFile]);
        Check(!engine.IsEncryptedDimz(plain) && (await engine.TestAsync(plain)).Items.Single().Integrity == IntegrityState.Passed,
            "Existing unencrypted DIMZ creation and verification remain compatible");
        return count;
    }
}
