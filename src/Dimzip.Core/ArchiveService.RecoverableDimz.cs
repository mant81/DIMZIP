using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private const ushort RecoverableDimzVersion = 4;
    private const int PasswordNonceOffset = 48;
    private const int RecoveryIdOffset = 64;
    private const int PasswordSlotOffset = 80;
    private const int DataKeySize = 32;
    private const int PasswordTagOffset = PasswordSlotOffset + DataKeySize;
    private const int RecoverySlotOffset = PasswordTagOffset + TagSize;
    private const int RecoverableHeaderSize = RecoverySlotOffset + DimzRecoveryKey.WrappedKeySize;

    /// <summary>Reads an unauthenticated recipient hint for choosing a key. A full open still authenticates the archive.</summary>
    public string? GetDimzRecoveryKeyId(string path)
    {
        using var file = File.OpenRead(path);
        if (ReadEncryptedDimzVersion(file) != RecoverableDimzVersion) return null;
        var header = ReadRecoverableHeader(file, out _);
        return DimzRecoveryKey.FormatId(header.AsSpan(RecoveryIdOffset, DimzRecoveryKey.IdSize));
    }

    public Task CreateEncryptedDimzWithRecoveryAsync(string output, IEnumerable<string> inputs, string password,
        DimzRecoveryKey recoveryKey, ArchiveCompressionLevel level = ArchiveCompressionLevel.Balanced,
        CancellationToken cancellationToken = default, IProgress<ArchiveOperationPhase>? progress = null,
        IProgress<ArchiveCreationProgress>? detailedProgress = null)
    {
        if (recoveryKey is null) throw new ArgumentNullException(nameof(recoveryKey));
        return Task.Run(() => CreateEncryptedDimz(output, inputs, password, recoveryKey, level, progress, detailedProgress, cancellationToken), cancellationToken);
    }

    public Task<ArchiveDocument> OpenDimzWithRecoveryAsync(string path, DimzRecoveryKey key, CancellationToken cancellationToken = default)
        => Task.Run(() => ReadEncryptedDimz(path, null, key, test: false, cancellationToken), cancellationToken);

    public Task<ArchiveDocument> TestDimzWithRecoveryAsync(string path, DimzRecoveryKey key, CancellationToken cancellationToken = default)
        => Task.Run(() => ReadEncryptedDimz(path, null, key, test: true, cancellationToken), cancellationToken);

    public Task ExtractDimzWithRecoveryAsync(string archive, string destination, DimzRecoveryKey key,
        IEnumerable<string>? selectedPaths = null, bool overwrite = false, CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, null, key, selectedPaths, overwrite, newDirectory: false, cancellationToken);

    public Task ExtractDimzWithRecoveryToNewDirectoryAsync(string archive, string destination, DimzRecoveryKey key, CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, null, key, selectedPaths: null, overwrite: false, newDirectory: true, cancellationToken);

    public Task ExtractDimzWithRecoveryToNewDirectoryAsync(string archive, string destination, DimzRecoveryKey key,
        IEnumerable<string>? selectedPaths, CancellationToken cancellationToken = default)
        => ExtractEncryptedDimzAsync(archive, destination, null, key, selectedPaths, overwrite: false, newDirectory: true, cancellationToken);

    /// <summary>Creates a verified recoverable copy after authenticating the input with its existing password.</summary>
    public Task CopyEncryptedDimzWithRecoveryAsync(string input, string output, string password, DimzRecoveryKey recoveryKey,
        CancellationToken cancellationToken = default)
    {
        if (recoveryKey is null) throw new ArgumentNullException(nameof(recoveryKey));
        return Task.Run(() => CopyEncryptedDimzWithRecovery(input, output, password, recoveryKey, cancellationToken), cancellationToken);
    }

    private void CopyEncryptedDimzWithRecovery(string input, string output, string password, DimzRecoveryKey recoveryKey, CancellationToken token)
    {
        ValidateArchivePassword(password);
        input = Path.GetFullPath(input);
        output = Path.GetFullPath(output);
        RequireEncryptedDimzOutput(output);
        using var lease = LockArchive(output, token);
        RejectLinks(input);
        RejectLinks(output);
        if (FrameworkIO.Exists(output)) throw new IOException("같은 이름의 압축 파일이 이미 있습니다.");

        using var scratch = new PrivateDimzScratch();
        var inner = Path.Combine(scratch.Path, "payload.dimz");
        using (var source = File.OpenRead(input))
        using (var plaintext = new FileStream(inner, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
        {
            AuthenticateEncryptedDimz(source, password, null, token, plaintext, out _);
        }

        var names = new HashSet<string>(StringComparer.Ordinal);
        var hashes = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        using (var innerFile = File.OpenRead(inner))
        using (var zip = DimzContainer.OpenArchive(innerFile, token, limits, scratch.Path))
        {
            ValidateMetadata(zip.Entries);
            ValidateLayout(zip.Entries);
            foreach (var entry in zip.Entries)
            {
                token.ThrowIfCancellationRequested();
                if (entry.IsEncrypted || !names.Add(entry.FullName.Replace('\\', '/')))
                    throw new InvalidDataException("이 압축 파일의 내부 항목을 안전하게 복사할 수 없습니다.");
                if (IsDirectory(entry)) continue;
                using var data = entry.Open();
                hashes.Add(entry.FullName, CopyAndVerify(data, Stream.Null, entry, token));
            }
        }

        PublishEncryptedDimz(output, inner, password, recoveryKey, scratch, names, hashes, null, token);
    }

    private static byte[] EncryptRecoverablePayload(Stream source, Stream destination, string password, DimzRecoveryKey recoveryKey,
        CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var header = new byte[RecoverableHeaderSize];
        DimzSignature.CopyTo(header);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), RecoverableDimzVersion);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), RecoverableHeaderSize);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16, 8), source.Length);
        FrameworkCrypto.Fill(header.AsSpan(24, 36)); // Password salt and both nonce fields.
        recoveryKey.IdBytes.CopyTo(header.AsSpan(RecoveryIdOffset, DimzRecoveryKey.IdSize));

        Span<byte> dataKey = stackalloc byte[DataKeySize];
        try
        {
            FrameworkCrypto.Fill(dataKey);
            WrapPasswordSlot(password, header, dataKey, encrypt: true);
            var wrapped = recoveryKey.Wrap(dataKey);
            if (wrapped.Length != DimzRecoveryKey.WrappedKeySize)
                throw new InvalidDataException("DIMZ 복구 슬롯의 크기가 올바르지 않습니다.");
            wrapped.CopyTo(header.AsSpan(RecoverySlotOffset));
            destination.Write(header);
            return ConvertEncryptedRecords(source, destination, dataKey, header, source.Length, encrypt: true, token);
        }
        finally { FrameworkCrypto.ZeroMemory(dataKey); }
    }

    private byte[] AuthenticateRecoverablePayload(FileStream source, string? password, DimzRecoveryKey? recoveryKey,
        CancellationToken token, FileStream plaintext, out long length)
    {
        var header = ReadRecoverableHeader(source, out length);
        EnsureScratchSpace(Path.GetDirectoryName(plaintext.Name)!, length);
        Span<byte> dataKey = stackalloc byte[DataKeySize];
        Span<byte> recoveryDataKey = stackalloc byte[DataKeySize];
        try
        {
            token.ThrowIfCancellationRequested();
            if (password is not null) WrapPasswordSlot(password, header, dataKey, encrypt: false);
            if (recoveryKey is not null)
            {
                var recipient = header.AsSpan(RecoveryIdOffset, DimzRecoveryKey.IdSize);
                if (!FrameworkCrypto.FixedTimeEquals(recipient, recoveryKey.IdBytes))
                    throw new InvalidDataException("이 압축 파일에 등록된 개인 복구키가 아닙니다.");
                recoveryKey.Unwrap(header.AsSpan(RecoverySlotOffset, DimzRecoveryKey.WrappedKeySize), recoveryDataKey);
                if (password is null) recoveryDataKey.CopyTo(dataKey);
                else if (!FrameworkCrypto.FixedTimeEquals(dataKey, recoveryDataKey))
                    throw new InvalidDataException("암호 슬롯과 복구 슬롯의 키가 일치하지 않습니다.");
            }
            return ConvertEncryptedRecords(source, plaintext, dataKey, header, length, encrypt: false, token);
        }
        catch (CryptographicException ex)
        {
            throw new InvalidDataException("암호 또는 복구키가 일치하지 않거나 암호화된 DIMZ가 손상되었습니다.", ex);
        }
        finally
        {
            FrameworkCrypto.ZeroMemory(dataKey);
            FrameworkCrypto.ZeroMemory(recoveryDataKey);
        }
    }

    private byte[] ReadRecoverableHeader(FileStream source, out long length)
    {
        if (source.Length < RecoverableHeaderSize) throw new InvalidDataException("복구 가능한 DIMZ 헤더가 잘렸습니다.");
        var header = new byte[RecoverableHeaderSize];
        source.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(DimzSignature) ||
            BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(8, 2)) != RecoverableDimzVersion ||
            BinaryPrimitives.ReadUInt16LittleEndian(header.AsSpan(10, 2)) != 0 ||
            BinaryPrimitives.ReadUInt32LittleEndian(header.AsSpan(12, 4)) != RecoverableHeaderSize ||
            header.AsSpan(60, 4).IndexOfAnyExcept((byte)0) >= 0)
            throw new InvalidDataException("복구 가능한 DIMZ 헤더가 올바르지 않습니다.");

        length = BinaryPrimitives.ReadInt64LittleEndian(header.AsSpan(16, 8));
        ValidateEncryptedLength(length);
        if (source.Length != EncryptedFileLength(length, RecoverableHeaderSize))
            throw new InvalidDataException("암호화된 DIMZ의 크기가 헤더와 일치하지 않습니다.");
        return header;
    }

    private static void WrapPasswordSlot(string password, byte[] header, Span<byte> dataKey, bool encrypt)
    {
        Span<byte> passwordKey = stackalloc byte[DataKeySize];
        try
        {
            FrameworkCrypto.Pbkdf2(password, header.AsSpan(24, 16), passwordKey, KeyIterations, HashAlgorithmName.SHA256);
            using var aes = new AesGcm(passwordKey, TagSize);
            var nonce = header.AsSpan(PasswordNonceOffset, 12);
            var wrapped = header.AsSpan(PasswordSlotOffset, DataKeySize);
            var tag = header.AsSpan(PasswordTagOffset, TagSize);
            var metadata = header.AsSpan(0, PasswordSlotOffset);
            if (encrypt) aes.Encrypt(nonce, dataKey, wrapped, tag, metadata);
            else aes.Decrypt(nonce, wrapped, tag, dataKey, metadata);
        }
        finally { FrameworkCrypto.ZeroMemory(passwordKey); }
    }
}
