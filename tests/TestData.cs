using System.IO;
using System.Security.Cryptography;

internal static class TestData
{
    internal static byte[] RandomBytes(int count)
    {
        var bytes = new byte[count];
        using var rng = RandomNumberGenerator.Create();
        rng.GetBytes(bytes);
        return bytes;
    }

    internal static byte[] HashData(Stream stream)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(stream);
    }

    internal static byte[] HashData(byte[] bytes, int offset = 0)
    {
        using var sha = SHA256.Create();
        return sha.ComputeHash(bytes, offset, bytes.Length - offset);
    }
}
