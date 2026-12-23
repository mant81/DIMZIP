using System.Security.Cryptography;

namespace Dimzip.Core;

/// <summary>User-generated DIMZ recovery credential. Exported text contains a private key.</summary>
public sealed class DimzRecoveryKey : IDisposable
{
    public const int MaxTextLength = 8192;
    internal const int KeySize = 3072;
    internal const int WrappedKeySize = KeySize / 8;
    internal const int IdSize = 16;
    private const string ExportPrefix = "DIMZIP-RECOVERY-1:";
    private readonly RSA rsa;
    private readonly byte[] idBytes;

    private DimzRecoveryKey(RSA rsa)
    {
        this.rsa = rsa;
        idBytes = FrameworkCrypto.HashData(rsa.ExportSubjectPublicKeyInfo()).AsSpan(0, IdSize).ToArray();
        Id = FormatId(idBytes);
    }

    public string Id { get; }
    internal ReadOnlySpan<byte> IdBytes => idBytes;
    internal static string FormatId(ReadOnlySpan<byte> id) => "DZK-" + FrameworkCrypto.ToHexString(id);

    public static DimzRecoveryKey Generate()
    {
        var rsa = new RSACng(KeySize);
        try { return new DimzRecoveryKey(rsa); }
        catch { rsa.Dispose(); throw; }
    }

    public static DimzRecoveryKey Import(string text)
    {
        if (text is null) throw new ArgumentNullException(nameof(text));
        if (text.Length > MaxTextLength) throw new InvalidDataException("복구키 텍스트가 너무 깁니다.");
        var content = text.AsSpan().Trim();
        if (!content.StartsWith(ExportPrefix, StringComparison.Ordinal))
            throw new InvalidDataException("DIMZIP 복구키 형식이 올바르지 않습니다.");
        var parts = content[ExportPrefix.Length..];
        var separator = parts.IndexOf(':');
        if (separator < 1 || parts.Length - separator - 1 != 64)
            throw new InvalidDataException("DIMZIP 복구키 체크섬이 없거나 올바르지 않습니다.");

        var privateBytes = Array.Empty<byte>();
        var rsa = new RSACng();
        var imported = false;
        try
        {
            privateBytes = Convert.FromBase64String(parts[..separator].ToString());
            var checksum = Org.BouncyCastle.Utilities.Encoders.Hex.DecodeStrict(parts[(separator + 1)..].ToString());
            if (!FrameworkCrypto.FixedTimeEquals(checksum, FrameworkCrypto.HashData(privateBytes)))
                throw new InvalidDataException("DIMZIP 복구키 체크섬이 일치하지 않습니다.");

            var keyInfo = Org.BouncyCastle.Security.PrivateKeyFactory.CreateKey(privateBytes);
            if (keyInfo is not Org.BouncyCastle.Crypto.Parameters.RsaPrivateCrtKeyParameters parameters)
                throw new InvalidDataException("RSA ?? ????.");
            rsa.ImportParameters(Org.BouncyCastle.Security.DotNetUtilities.ToRSAParameters(parameters));
            if (rsa.KeySize != KeySize)
                throw new InvalidDataException("DIMZIP에서 지원하지 않는 복구키입니다.");

            // Validate that this private key can recover data wrapped by its public half.
            var challenge = new byte[32];
            FrameworkCrypto.Fill(challenge);
            var recovered = rsa.Decrypt(rsa.Encrypt(challenge, RSAEncryptionPadding.OaepSHA256), RSAEncryptionPadding.OaepSHA256);
            try
            {
                if (!FrameworkCrypto.FixedTimeEquals(challenge, recovered))
                    throw new InvalidDataException("DIMZIP 복구키의 키쌍이 일치하지 않습니다.");
            }
            finally
            {
                FrameworkCrypto.ZeroMemory(challenge);
                FrameworkCrypto.ZeroMemory(recovered);
            }

            var key = new DimzRecoveryKey(rsa);
            imported = true;
            return key;
        }
        catch (Exception ex) when (ex is FormatException or CryptographicException or ArgumentException or IOException)
        {
            throw new InvalidDataException("DIMZIP 복구키가 손상되었거나 올바르지 않습니다.", ex);
        }
        finally
        {
            FrameworkCrypto.ZeroMemory(privateBytes);
            if (!imported) rsa.Dispose();
        }
    }

    public string Export()
    {
        byte[] data;
        lock (rsa) data = rsa.ExportPkcs8PrivateKey();
        try { return ExportPrefix + Convert.ToBase64String(data) + ":" + FrameworkCrypto.ToHexString(FrameworkCrypto.HashData(data)); }
        finally { FrameworkCrypto.ZeroMemory(data); }
    }

    internal byte[] Wrap(ReadOnlySpan<byte> dataKey)
    {
        lock (rsa) return rsa.Encrypt(dataKey.ToArray(), RSAEncryptionPadding.OaepSHA256);
    }

    internal void Unwrap(ReadOnlySpan<byte> wrapped, Span<byte> dataKey)
    {
        byte[] clear;
        lock (rsa) clear = rsa.Decrypt(wrapped.ToArray(), RSAEncryptionPadding.OaepSHA256);
        try
        {
            if (clear.Length != dataKey.Length) throw new InvalidDataException("DIMZ 복구 슬롯의 키 길이가 올바르지 않습니다.");
            clear.CopyTo(dataKey);
        }
        finally { FrameworkCrypto.ZeroMemory(clear); }
    }

    public void Dispose()
    {
        lock (rsa) rsa.Dispose();
    }
}
