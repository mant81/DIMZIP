using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private const ushort EncryptedDimzVersion = 3;
    private const int EncryptedHeaderSize = 64;
    private const int ChunkSize = 1024 * 1024;
    private const int TagSize = 16;
    private const int KeyIterations = 600_000;
    private const long MaxEncryptedPayloadBytes = 128L * 1024 * 1024 * 1024;
    private static ReadOnlySpan<byte> DimzSignature => "DIMZIP\r\n"u8;

    // Detection is only for choosing the password prompt. It grants no trust in the data.
    public bool IsEncryptedDimz(string path)
    {
        using var file = File.OpenRead(path);
        return ReadEncryptedDimzVersion(file) is EncryptedDimzVersion or RecoverableDimzVersion;
    }

    private static ushort ReadEncryptedDimzVersion(FileStream file)
    {
        file.Position = 0;
        Span<byte> prefix = stackalloc byte[10];
        var count = file.ReadAtLeast(prefix, prefix.Length, throwOnEndOfStream: false);
        file.Position = 0;
        return count == prefix.Length && prefix[..8].SequenceEqual(DimzSignature)
            ? BinaryPrimitives.ReadUInt16LittleEndian(prefix[8..])
            : (ushort)0;
    }

    public Task CreateEncryptedDimzAsync(string output, IEnumerable<string> inputs, string password,
        ArchiveCompressionLevel level = ArchiveCompressionLevel.Balanced, CancellationToken cancellationToken = default,
        IProgress<ArchiveOperationPhase>? progress = null, IProgress<ArchiveCreationProgress>? detailedProgress = null)
        => Task.Run(() => CreateEncryptedDimz(output, inputs, password, null, level, progress, detailedProgress, cancellationToken), cancellationToken);

    public Task<ArchiveDocument> OpenEncryptedDimzAsync(string path, string password, CancellationToken cancellationToken = default)
        => Task.Run(() => ReadEncryptedDimz(path, password, null, test: false, cancellationToken), cancellationToken);

    public Task<ArchiveDocument> TestEncryptedDimzAsync(string path, string password, CancellationToken cancellationToken = default)
        => Task.Run(() => ReadEncryptedDimz(path, password, null, test: true, cancellationToken), cancellationToken);

    public Task ExtractEncryptedDimzAsync(string archive, string destination, string password,
        IEnumerable<string>? selectedPaths = null, bool overwrite = false, CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, password, null, selectedPaths, overwrite, newDirectory: false, cancellationToken);

    public Task ExtractEncryptedDimzToNewDirectoryAsync(string archive, string destination, string password,
        CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, password, null, selectedPaths: null, overwrite: false, newDirectory: true, cancellationToken);

    public Task ExtractEncryptedDimzToNewDirectoryAsync(string archive, string destination, string password,
        IEnumerable<string>? selectedPaths, CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, password, null, selectedPaths, overwrite: false, newDirectory: true, cancellationToken);

    private Task ExtractEncryptedDimzAsync(string archive, string destination, string? password, DimzRecoveryKey? recoveryKey,
        IEnumerable<string>? selectedPaths, bool overwrite, bool newDirectory, CancellationToken token) => Task.Run(() =>
    {
        if (recoveryKey is null) ValidateArchivePassword(password);
        using var scratch = new PrivateDimzScratch();
        using var encrypted = File.OpenRead(archive);
        using var zip = OpenAuthenticatedDimz(encrypted, password, recoveryKey, scratch.Path, token, out _, out _);
        ExtractZip(zip, destination, selectedPaths, overwrite, newDirectory, token);
    }, token);

    private ArchiveDocument ReadEncryptedDimz(string path, string? password, DimzRecoveryKey? recoveryKey, bool test, CancellationToken token)
    {
        if (recoveryKey is null) ValidateArchivePassword(password);
        using var scratch = new PrivateDimzScratch();
        using var encrypted = File.OpenRead(path);
        using var zip = OpenAuthenticatedDimz(encrypted, password, recoveryKey, scratch.Path, token, out _, out _);
        return ReadZip(zip, path, test, token);
    }

    private void CreateEncryptedDimz(string output, IEnumerable<string> inputs, string password, DimzRecoveryKey? recoveryKey,
        ArchiveCompressionLevel level, IProgress<ArchiveOperationPhase>? progress, IProgress<ArchiveCreationProgress>? detailedProgress,
        CancellationToken token)
    {
        ValidateArchivePassword(password);
        output = Path.GetFullPath(output);
        RequireEncryptedDimzOutput(output);
        var compression = level switch
        {
            ArchiveCompressionLevel.Fast => CompressionLevel.Fastest,
            ArchiveCompressionLevel.Balanced => CompressionLevel.Optimal,
            ArchiveCompressionLevel.Smallest => (CompressionLevel)3,
            _ => throw new ArgumentOutOfRangeException(nameof(level))
        };

        using var lease = LockArchive(output, token);
        RejectLinks(output);
        if (FrameworkIO.Exists(output)) throw new IOException("같은 이름의 압축 파일이 이미 있습니다.");
        var paths = inputs.Select(Path.GetFullPath).ToArray();
        foreach (var path in paths)
        {
            token.ThrowIfCancellationRequested();
            RejectLinks(path);
            if (output.Equals(path, StringComparison.OrdinalIgnoreCase) ||
                (Directory.Exists(path) && output.StartsWith(path.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar,
                    StringComparison.OrdinalIgnoreCase)))
                throw new IOException("입력 파일 또는 폴더 내부의 경로에 압축 파일을 저장할 수 없습니다.");
        }

        using var scratch = new PrivateDimzScratch();
        var inner = Path.Combine(scratch.Path, "payload.dimz");
        var detail = detailedProgress == null ? null : new CreationProgressReporter(detailedProgress);
        progress?.Report(ArchiveOperationPhase.Compressing);
        detail?.Begin(ArchiveOperationPhase.Compressing, null);

        // Fault checkpoints on this service belong only to the final encrypted output.
        // Keep the source manifest for a second comparison after decrypting that output.
        var (names, hashes) = new ArchiveService(limits).CreateDimz(inner, paths, token, compression, progress, detail, scratch.Path);
        PublishEncryptedDimz(output, inner, password, recoveryKey, scratch, names, hashes, detail, token);
    }

    private static void RequireEncryptedDimzOutput(string output)
    {
        if (!Path.GetExtension(output).Equals(".dimz", StringComparison.OrdinalIgnoreCase))
            throw new NotSupportedException("현재 비밀번호로 암호화할 수 있는 형식은 DIMZ입니다.");
    }

    private void PublishEncryptedDimz(string output, string inner, string password, DimzRecoveryKey? recoveryKey,
        PrivateDimzScratch scratch, HashSet<string> names, Dictionary<string, byte[]> hashes, CreationProgressReporter? detail,
        CancellationToken token)
    {
        var parent = Path.GetDirectoryName(output)!;
        Directory.CreateDirectory(parent);
        var stage = Path.Combine(parent, ".dimzip-encrypted-" + Guid.NewGuid().ToString("N") + ".tmp");
        bool stageCreated = false;
        try
        {
            byte[] expectedHash;
            long expectedLength;
            using (var plain = File.OpenRead(inner))
            {
                expectedLength = plain.Length;
                ValidateEncryptedLength(expectedLength);
                var headerSize = recoveryKey is null ? EncryptedHeaderSize : RecoverableHeaderSize;
                EnsureScratchSpace(parent, EncryptedFileLength(expectedLength, headerSize));
                using var encrypted = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stageCreated = true;
                expectedHash = recoveryKey is null
                    ? EncryptPayload(plain, encrypted, password, token)
                    : EncryptRecoverablePayload(plain, encrypted, password, recoveryKey, token);
                encrypted.Flush(flushToDisk: true);
            }

            detail?.Begin(ArchiveOperationPhase.Verifying, null);
            Checkpoint?.Invoke(ArchiveCheckpoint.AfterArchiveWrite, stage);
            using var saved = new FileStream(stage, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            using (var zip = OpenAuthenticatedDimz(saved, password, recoveryKey, scratch.Path, token, out var actualHash, out var actualLength))
            {
                if (actualLength != expectedLength || !FrameworkCrypto.FixedTimeEquals(expectedHash, actualHash))
                    throw new InvalidDataException("암호화된 DIMZ의 저장 검증에 실패했습니다.");
                VerifyWrittenZip(zip, names, hashes, token, detail);
            }

            // Cleanup plaintext before committing so a cleanup failure cannot report a false failure after publish.
            scratch.Remove();
            token.ThrowIfCancellationRequested();
            Checkpoint?.Invoke(ArchiveCheckpoint.BeforeArchivePublish, stage);
            token.ThrowIfCancellationRequested();
            RejectLinks(output);
            File.Move(stage, output);
            stageCreated = false;
        }
        finally
        {
            if (stageCreated && File.Exists(stage)) File.Delete(stage);
        }
    }

    private ZipArchive OpenAuthenticatedDimz(FileStream encrypted, string? password, DimzRecoveryKey? recoveryKey, string scratch, CancellationToken token,
        out byte[] hash, out long length)
    {
        var temporary = Path.Combine(scratch, "dimzip-auth-" + Guid.NewGuid().ToString("N") + ".tmp");
        using var plaintext = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920,
            FileOptions.DeleteOnClose);
        hash = AuthenticateEncryptedDimz(encrypted, password, recoveryKey, token, plaintext, out length);
        token.ThrowIfCancellationRequested();
        plaintext.Position = 0;
        return DimzContainer.OpenArchive(plaintext, token, limits, scratch);
    }

    // Version 3 is a 64-byte header followed by ciphertext/tag pairs. All header bytes are AAD for
    // every record. Nonces combine a random 8-byte prefix and a 32-bit little-endian chunk index.
    // The fixed chunk size, authenticated length, and sequential indices reject dropped or moved records.
    private static byte[] EncryptPayload(Stream source, Stream destination, string password, CancellationToken token)
    {
        var header = new byte[EncryptedHeaderSize];
        DimzSignature.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), EncryptedDimzVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), EncryptedHeaderSize);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16, 8), source.Length);
        FrameworkCrypto.Fill(header.AsSpan(24, 24)); // 16-byte salt + 8-byte nonce prefix
        destination.Write(header);
        return ConvertPasswordRecords(source, destination, password, header, source.Length, encrypt: true, token);
    }

    private byte[] AuthenticateEncryptedDimz(FileStream source, string? password, DimzRecoveryKey? recoveryKey,
        CancellationToken token, FileStream plaintext, out long length)
    {
        token.ThrowIfCancellationRequested();
        if (ReadEncryptedDimzVersion(source) == RecoverableDimzVersion)
            return AuthenticateRecoverablePayload(source, password, recoveryKey, token, plaintext, out length);
        if (password is null || recoveryKey is not null)
            throw new InvalidDataException("이 DIMZ 파일에는 개인 복구키가 등록되어 있지 않습니다.");
        return AuthenticatePayload(source, password, token, plaintext, out length);
    }

    private byte[] AuthenticatePayload(FileStream source, string password, CancellationToken token, FileStream plaintext, out long length)
    {
        token.ThrowIfCancellationRequested();
        if (source.Length < EncryptedHeaderSize) throw new InvalidDataException("암호화된 DIMZ 헤더가 잘렸습니다.");
        var header = new byte[EncryptedHeaderSize];
        source.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(DimzSignature) ||
            BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8, 2)) != EncryptedDimzVersion ||
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4)) != EncryptedHeaderSize ||
            header.AsSpan(10, 2).IndexOfAnyExcept((byte)0) >= 0 ||
            header.AsSpan(48, 16).IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("암호화된 DIMZ 헤더가 올바르지 않습니다.");
        length = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(16, 8));
        ValidateEncryptedLength(length);
        if (source.Length != EncryptedFileLength(length, EncryptedHeaderSize))
            throw new InvalidDataException("암호화된 DIMZ의 크기가 헤더와 일치하지 않습니다.");
        EnsureScratchSpace(Path.GetDirectoryName(plaintext.Name)!, length);
        return ConvertPasswordRecords(source, plaintext, password, header, length, encrypt: false, token);
    }

    private static byte[] ConvertPasswordRecords(Stream input, Stream output, string password, byte[] header,
        long length, bool encrypt, CancellationToken token)
    {
        Span<byte> key = stackalloc byte[32];
        try
        {
            token.ThrowIfCancellationRequested();
            FrameworkCrypto.Pbkdf2(password, header.AsSpan(24, 16), key, KeyIterations, HashAlgorithmName.SHA256);
            return ConvertEncryptedRecords(input, output, key, header, length, encrypt, token);
        }
        finally { FrameworkCrypto.ZeroMemory(key); }
    }

    private static byte[] ConvertEncryptedRecords(Stream input, Stream output, ReadOnlySpan<byte> key, byte[] header,
        long length, bool encrypt, CancellationToken token)
    {
        var plaintext = new byte[ChunkSize];
        var ciphertext = new byte[ChunkSize];
        Span<byte> nonce = stackalloc byte[12];
        Span<byte> tag = stackalloc byte[TagSize];
        header.AsSpan(40, 8).CopyTo(nonce);
        try
        {
            token.ThrowIfCancellationRequested();
            using var aes = new AesGcm(key, TagSize);
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            for (uint index = 0; length > 0; index++)
            {
                token.ThrowIfCancellationRequested();
                var size = (int)Math.Min(length, ChunkSize);
                var clear = plaintext.AsSpan(0, size);
                var cipher = ciphertext.AsSpan(0, size);
                BinaryPrimitives.WriteUInt32LittleEndian(nonce[8..], index);
                if (encrypt)
                {
                    input.ReadExactly(clear);
                    aes.Encrypt(nonce, clear, cipher, tag, header);
                    output.Write(cipher);
                    output.Write(tag);
                }
                else
                {
                    input.ReadExactly(cipher);
                    input.ReadExactly(tag);
                    aes.Decrypt(nonce, cipher, tag, clear, header);
                    output.Write(clear);
                }
                hash.AppendData(plaintext, 0, size);
                length -= size;
            }
            token.ThrowIfCancellationRequested();
            return hash.GetHashAndReset();
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("암호 또는 복구키가 일치하지 않거나 암호화된 DIMZ가 손상되었습니다.", ex);
        }
        catch (EndOfStreamException ex)
        {
            throw new InvalidDataException("암호화된 DIMZ 데이터가 잘렸습니다.", ex);
        }
        finally
        {
            FrameworkCrypto.ZeroMemory(plaintext);
        }
    }

    private static long EncryptedFileLength(long payloadLength, int headerSize)
        => headerSize + payloadLength + ((payloadLength + ChunkSize - 1) / ChunkSize) * TagSize;

    private void ValidateEncryptedLength(long length)
    {
        var overhead = Math.Min(MaxEncryptedPayloadBytes, (long)limits.MaxEntries * ChunkSize);
        var allowed = Math.Min(MaxEncryptedPayloadBytes, limits.MaxExpandedBytes) + overhead;
        if (length < EncryptedHeaderSize || length > Math.Min(allowed, MaxEncryptedPayloadBytes))
            throw new InvalidDataException("암호화된 DIMZ 데이터 크기가 작업 한도를 벗어납니다.");
    }

    private static void ValidateArchivePassword(string? password)
    {
        if (password is null || password.Length == 0 || password.Length > 1024)
            throw new ArgumentException("비밀번호는 1자 이상 1024자 이하여야 합니다.", nameof(password));
    }

    private static void EnsureScratchSpace(string directory, long required)
    {
        var drive = new DriveInfo(Path.GetPathRoot(directory)!);
        if (drive.IsReady && drive.AvailableFreeSpace < required)
            throw new IOException("암호화된 DIMZ를 처리할 임시 저장 공간이 부족합니다.");
    }

    private sealed class PrivateDimzScratch : IDisposable
    {
        public string Path { get; }
        private bool removed;

        public PrivateDimzScratch()
        {
            var directory = Directory.CreateDirectory(System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dimzip-sec-" + Guid.NewGuid().ToString("N")));
            try
            {
                using var identity = WindowsIdentity.GetCurrent();
                var user = identity.User ?? throw new IOException("압축을 처리할 Windows 사용자 정보를 확인할 수 없습니다.");
                var security = new DirectorySecurity();
                security.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
                security.AddAccessRule(new FileSystemAccessRule(user, FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
                directory.SetAccessControl(security);
                Path = directory.FullName;
            }
            catch
            {
                directory.Delete();
                throw;
            }
        }

        public void Remove()
        {
            if (removed) return;
            Directory.Delete(Path, recursive: true);
            removed = true;
        }

        public void Dispose()
        {
            try { Remove(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A cleanup warning must not mask an authentication error or completed extraction.
                System.Diagnostics.Trace.TraceWarning("Protected DIMZ temporary workspace cleanup failed: {0}", ex.GetType().Name);
            }
        }
    }
}
