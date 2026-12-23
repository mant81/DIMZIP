using System.Security.Cryptography;
using System.Text;
using Dimzip.Core;

internal static class RecoveryDimzRegression
{
    public static async Task<int> Run(string root)
    {
        root = Path.Combine(root, "dimz-recovery-regression");
        var source = Path.Combine(root, "recovery-source");
        Directory.CreateDirectory(Path.Combine(source, "빈 폴더"));
        var binaryFile = Path.Combine(source, "binary.bin");
        var binary = new byte[1024 * 1024 + 73];
        new Random(195).NextBytes(binary);
        File.WriteAllBytes(binaryFile, binary);
        var textFile = Path.Combine(root, "내용.txt");
        const string text = "복구키 안전성 테스트";
        File.WriteAllText(textFile, text);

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

        string keyId;
        string portableKey;
        using (var generated = DimzRecoveryKey.Generate())
        {
            keyId = generated.Id;
            portableKey = generated.Export();
        }
        using var key = DimzRecoveryKey.Import(portableKey);
        using var differentKey = DimzRecoveryKey.Generate();
        Check(key.Id == keyId && differentKey.Id != keyId, "Imported DIMZ recovery key keeps its ID and differs from independently generated keys");
        await Reject<InvalidDataException>(() =>
        {
            using var invalid = DimzRecoveryKey.Import("이 텍스트는 키가 아닙니다.");
            return Task.CompletedTask;
        }, "Recovery key import rejects malformed text");
        var changedKey = portableKey.ToCharArray();
        int middle = changedKey.Length / 2;
        changedKey[middle] = changedKey[middle] == 'A' ? 'B' : 'A';
        await Reject<InvalidDataException>(() =>
        {
            using var invalid = DimzRecoveryKey.Import(new string(changedKey));
            return Task.CompletedTask;
        }, "Recovery key import rejects modified portable key text");
        using (var unsupportedKey = new RSACng(2048))
        {
            var bytes = unsupportedKey.ExportPkcs8PrivateKey();
            try
            {
                var validChecksum = BitConverter.ToString(TestData.HashData(bytes)).Replace("-", "");
                var unsupportedText = "DIMZIP-RECOVERY-1:" + Convert.ToBase64String(bytes) + ":" + validChecksum;
                await Reject<InvalidDataException>(() =>
                {
                    using var invalid = DimzRecoveryKey.Import(unsupportedText);
                    return Task.CompletedTask;
                }, "A valid portable checksum does not bypass DIMZ key validation");
            }
            finally { Array.Clear(bytes, 0, bytes.Length); }
        }

        var engine = new ArchiveService();
        const string firstPassword = "첫 번째 시험용 비밀번호 5481";
        const string secondPassword = "두 번째 시험용 비밀번호 2396";
        var first = Path.Combine(root, "first-recoverable.dimz");
        var second = Path.Combine(root, "second-recoverable.dimz");
        await engine.CreateEncryptedDimzWithRecoveryAsync(first, [source], firstPassword, key);
        await engine.CreateEncryptedDimzWithRecoveryAsync(second, [textFile], secondPassword, key);
        var firstBytes = File.ReadAllBytes(first);
        var secondBytes = File.ReadAllBytes(second);

        Check(engine.IsEncryptedDimz(first) && engine.IsEncryptedDimz(second)
            && engine.GetDimzRecoveryKeyId(first) == keyId && engine.GetDimzRecoveryKeyId(second) == keyId,
            "Independently password-encrypted DIMZ files carry the same registered personal key ID");
        Check(new[] { Path.GetFileName(textFile), text }.All(marker => secondBytes.AsSpan().IndexOf(Encoding.UTF8.GetBytes(marker)) < 0),
            "A registered recovery slot does not expose file names or contents without a credential");
        var passwordOpen = await engine.OpenEncryptedDimzAsync(first, firstPassword);
        var recoveryOpen = await engine.OpenDimzWithRecoveryAsync(first, key);
        Check(recoveryOpen.Items.Count == 3 && recoveryOpen.Items.Select(item => item.FullName)
                .SequenceEqual(passwordOpen.Items.Select(item => item.FullName))
            && recoveryOpen.Items.All(item => item.Integrity == IntegrityState.NotChecked),
            "Password and recovery key open the same real entries and leave integrity unchecked");
        await Reject<InvalidDataException>(() => engine.OpenEncryptedDimzAsync(first, secondPassword),
            "Using a shared personal recovery key does not make archive passwords interchangeable");
        Check((await engine.TestDimzWithRecoveryAsync(first, key)).Items.All(item => item.Integrity == IntegrityState.Passed)
            && (await engine.TestEncryptedDimzAsync(second, secondPassword)).Items.Single().Integrity == IntegrityState.Passed,
            "Recovery-key and password verification both authenticate and verify archive contents");

        var firstOut = Path.Combine(root, "first-recovered");
        var secondOut = Path.Combine(root, "second-recovered");
        await engine.ExtractDimzWithRecoveryToNewDirectoryAsync(first, firstOut, key);
        await engine.ExtractDimzWithRecoveryAsync(second, secondOut, key);
        var recoveredSource = Path.Combine(firstOut, Path.GetFileName(source));
        Check(File.ReadAllBytes(Path.Combine(recoveredSource, Path.GetFileName(binaryFile))).SequenceEqual(binary)
            && Directory.Exists(Path.Combine(recoveredSource, "빈 폴더"))
            && File.ReadAllText(Path.Combine(secondOut, Path.GetFileName(textFile))) == text,
            "One imported key recovers multi-chunk data, empty directories and text across two archives without either password");

        var rejectedOut = Path.Combine(root, "rejected-recovery");
        await Reject<InvalidDataException>(() => engine.ExtractDimzWithRecoveryToNewDirectoryAsync(first, rejectedOut, differentKey),
            "A different personal key cannot unlock a recoverable DIMZ");
        Check(!File.Exists(rejectedOut) && !Directory.Exists(rejectedOut) && File.ReadAllBytes(first).SequenceEqual(firstBytes),
            "Wrong recovery key publishes nothing and preserves the source archive");
        var damage = Path.Combine(root, "damaged-recoverable.dimz");
        var damaged = (byte[])firstBytes.Clone();
        damaged[damaged.Length-1] ^= 0x80;
        File.WriteAllBytes(damage, damaged);
        await Reject<InvalidDataException>(() => engine.ExtractDimzWithRecoveryToNewDirectoryAsync(damage, rejectedOut, key),
            "Final-record authentication failure with the right key prevents partial extraction");
        Check(!File.Exists(rejectedOut) && !Directory.Exists(rejectedOut) && File.ReadAllBytes(damage).SequenceEqual(damaged),
            "Damage rejection leaves the archive intact and the destination absent");
        var headerDamage = Path.Combine(root, "modified-recovery-header.dimz");
        var changedHeader = (byte[])secondBytes.Clone();
        changedHeader[64] ^= 0x80;
        File.WriteAllBytes(headerDamage, changedHeader);
        await Reject<InvalidDataException>(() => engine.OpenEncryptedDimzAsync(headerDamage, secondPassword),
            "Password unlock rejects tampering with the registered recovery key ID");

        var old = Path.Combine(root, "legacy-password-only.dimz");
        await engine.CreateEncryptedDimzAsync(old, [textFile], firstPassword);
        var oldBytes = File.ReadAllBytes(old);
        Check(engine.GetDimzRecoveryKeyId(old) is null
            && (await engine.OpenEncryptedDimzAsync(old, firstPassword)).Items.Single().Integrity == IntegrityState.NotChecked,
            "Legacy password-only DIMZ still opens and has no recovery key ID");
        await Reject<InvalidDataException>(() => engine.OpenDimzWithRecoveryAsync(old, key),
            "A new recovery key cannot retroactively unlock a password-only archive");
        var migrated = Path.Combine(root, "recoverable-copy.dimz");
        await Reject<InvalidDataException>(() => engine.CopyEncryptedDimzWithRecoveryAsync(old, migrated, secondPassword, key),
            "Adding recovery to a prior archive requires its correct password");
        Check(!File.Exists(migrated) && !Directory.Exists(migrated) && File.ReadAllBytes(old).SequenceEqual(oldBytes),
            "Wrong password migration does not create output or alter the old archive");
        await engine.CopyEncryptedDimzWithRecoveryAsync(old, migrated, firstPassword, key);
        Check(engine.GetDimzRecoveryKeyId(migrated) == keyId
            && (await engine.TestEncryptedDimzAsync(migrated, firstPassword)).Items.Single().Integrity == IntegrityState.Passed
            && File.ReadAllBytes(old).SequenceEqual(oldBytes),
            "Migration creates a recoverable copy, keeps the original password and preserves the old archive bytes");
        var migratedOut = Path.Combine(root, "migrated-recovery");
        await engine.ExtractDimzWithRecoveryToNewDirectoryAsync(migrated, migratedOut, key);
        Check(File.ReadAllText(Path.Combine(migratedOut, Path.GetFileName(textFile))) == text,
            "The migrated copy extracts with the personal key alone");
        await Reject<IOException>(() => engine.CopyEncryptedDimzWithRecoveryAsync(old, second, firstPassword, key),
            "Recovery migration refuses to overwrite an existing output archive");
        Check(File.ReadAllBytes(second).SequenceEqual(secondBytes) && File.ReadAllBytes(old).SequenceEqual(oldBytes),
            "Migration output collisions preserve both archives");

        var failedStage = Path.Combine(root, "failed-recovery-stage.dimz");
        var tamperStage = new ArchiveService
        {
            Checkpoint = (step, path) =>
            {
                if (step != ArchiveCheckpoint.AfterArchiveWrite) return;
                using var stream = File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                stream.Position = stream.Length - 1;
                int lastByte = stream.ReadByte();
                stream.Position--;
                stream.WriteByte((byte)(lastByte ^ 0x80));
            }
        };
        await Reject<InvalidDataException>(() => tamperStage.CreateEncryptedDimzWithRecoveryAsync(failedStage, [textFile], firstPassword, key),
            "Recoverable creation reopens and authenticates the final staged archive before publishing");
        Check(!File.Exists(failedStage) && !Directory.Exists(failedStage), "Damaged recoverable staging publishes no archive");

        var cancelledCopy = Path.Combine(root, "cancelled-recovery-copy.dimz");
        using var stop = new CancellationTokenSource();
        var cancelPublish = new ArchiveService
        {
            Checkpoint = (step, _) => { if (step == ArchiveCheckpoint.BeforeArchivePublish) stop.Cancel(); }
        };
        await Reject<OperationCanceledException>(() => cancelPublish.CopyEncryptedDimzWithRecoveryAsync(old, cancelledCopy, firstPassword, key, stop.Token),
            "Cancellation after verifying a recoverable copy prevents publication");
        Check(!File.Exists(cancelledCopy) && !Directory.Exists(cancelledCopy) && File.ReadAllBytes(old).SequenceEqual(oldBytes)
            && File.ReadAllText(textFile) == text && File.ReadAllBytes(binaryFile).SequenceEqual(binary),
            "Cancelled recovery updates cannot publish an archive or change any original input");
        return count;
    }
}
