using System.Security.Cryptography;
using Org.BouncyCastle.Crypto;
using Org.BouncyCastle.Crypto.Engines;
using Org.BouncyCastle.Crypto.Modes;
using Org.BouncyCastle.Crypto.Parameters;
using Org.BouncyCastle.Pkcs;
using Org.BouncyCastle.Security;
using Org.BouncyCastle.X509;
using Org.BouncyCastle.Utilities.Encoders;

namespace Dimzip.Core;

internal static class FrameworkCrypto
{
    internal static byte[] HashData(byte[] data) { using var sha = SHA256.Create(); return sha.ComputeHash(data); }
    internal static byte[] HashData(Stream input) { using var sha = SHA256.Create(); return sha.ComputeHash(input); }
    internal static string ToHexString(ReadOnlySpan<byte> bytes) => Hex.ToHexString(bytes.ToArray()).ToUpperInvariant();
    internal static byte[] GetBytes(int length)
    {
        using var rng = RandomNumberGenerator.Create();
        var bytes = new byte[length];
        rng.GetBytes(bytes);
        return bytes;
    }
    internal static void Fill(Span<byte> target)
    {
        var bytes = GetBytes(target.Length);
        try { bytes.CopyTo(target); }
        finally { ZeroMemory(bytes); }
    }
    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining |
        System.Runtime.CompilerServices.MethodImplOptions.NoOptimization)]
    internal static void ZeroMemory(Span<byte> data) => data.Clear();

    internal static bool FixedTimeEquals(ReadOnlySpan<byte> a, ReadOnlySpan<byte> b)
    {
        if (a.Length != b.Length) return false;
        int result = 0;
        for (int i = 0; i < a.Length; i++) result |= a[i] ^ b[i];
        return result == 0;
    }

    internal static void Pbkdf2(string password, Span<byte> salt, Span<byte> key, int iterations, HashAlgorithmName algorithm)
    {
        using var kdf = new Rfc2898DeriveBytes(password, salt.ToArray(), iterations, algorithm);
        var bytes = kdf.GetBytes(key.Length);
        try { bytes.CopyTo(key); }
        finally { ZeroMemory(bytes); }
    }

    internal static byte[] ExportSubjectPublicKeyInfo(this RSA rsa) =>
        SubjectPublicKeyInfoFactory.CreateSubjectPublicKeyInfo(DotNetUtilities.GetRsaPublicKey(rsa)).GetEncoded();

    internal static byte[] ExportPkcs8PrivateKey(this RSA rsa) =>
        PrivateKeyInfoFactory.CreatePrivateKeyInfo(DotNetUtilities.GetRsaKeyPair(rsa).Private).GetEncoded();
}

// Keep the existing DIMZ wire format. Never release plaintext until GCM authentication succeeds.
internal sealed class AesGcm(ReadOnlySpan<byte> key, int tagSize) : IDisposable
{
    private readonly byte[] secret = key.ToArray();

    internal void Encrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> clear, Span<byte> cipher, Span<byte> tag, ReadOnlySpan<byte> aad)
    {
        var output = Transform(true, nonce, clear, default, aad);
        output.AsSpan(0, clear.Length).CopyTo(cipher);
        output.AsSpan(clear.Length).CopyTo(tag);
    }

    internal void Decrypt(ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> cipher, ReadOnlySpan<byte> tag, Span<byte> clear, ReadOnlySpan<byte> aad)
    {
        var output = Transform(false, nonce, cipher, tag, aad);
        try { output.CopyTo(clear); }
        finally { FrameworkCrypto.ZeroMemory(output); }
    }

    private byte[] Transform(bool encrypt, ReadOnlySpan<byte> nonce, ReadOnlySpan<byte> data, ReadOnlySpan<byte> tag, ReadOnlySpan<byte> aad)
    {
        var gcm = new GcmBlockCipher(new AesEngine());
        gcm.Init(encrypt, new AeadParameters(new KeyParameter(secret), tagSize * 8, nonce.ToArray(), aad.ToArray()));
        var input = new byte[data.Length + tag.Length];
        data.CopyTo(input);
        tag.CopyTo(input.AsSpan(data.Length));
        var output = new byte[gcm.GetOutputSize(input.Length)];
        try
        {
            int count = gcm.ProcessBytes(input, 0, input.Length, output, 0);
            gcm.DoFinal(output, count);
            return output;
        }
        catch (InvalidCipherTextException ex)
        {
            FrameworkCrypto.ZeroMemory(output);
            throw new CryptographicException("DIMZ ?? ??", ex);
        }
        finally { FrameworkCrypto.ZeroMemory(input); }
    }

    public void Dispose() => FrameworkCrypto.ZeroMemory(secret);
}
