using System.Security.Cryptography;
using System.Text;

namespace Dimzip.Desktop.Services;

// Windows accepts a default-app record only when this value matches its contents.
// The calculation is not documented by Microsoft, so callers must confirm the result with the shell.
internal static class UserChoiceHash
{
    private const string Experience = "User Choice set via Windows User Experience {D18B6DD5-6124-4341-9318-804003BAFA0B}";

    public static string Compute(string extension, string sid, string progId, long minuteFileTime)
    {
        var text = (extension + sid + progId + minuteFileTime.ToString("x16") + Experience).ToLowerInvariant();
        var data = Encoding.Unicode.GetBytes(text + "\0");
        byte[] md5;
        using (var algorithm = MD5.Create()) md5 = algorithm.ComputeHash(data);
        var blocks = data.Length / 8;
        uint key1 = BitConverter.ToUInt32(md5, 0) | 1, key2 = BitConverter.ToUInt32(md5, 4) | 1;
        uint first = 0, firstSum = 0, second = 0, secondSum = 0;
        unchecked
        {
            for (var i = 0; i < blocks; i++)
            {
                uint low = BitConverter.ToUInt32(data, i * 8), high = BitConverter.ToUInt32(data, i * 8 + 4);

                var a = low + first;
                a = a * (key1 + 0x69FB0000) - 0x10FA9605 * (a >> 16);
                a = 0x79F8A395 * a + 0x689B6B9F * (a >> 16);
                a = 0xEA970001 * a - 0x3C101569 * (a >> 16);
                var b = a + high;
                b = b * (key2 + 0x13DB0000) - 0x3CE8EC25 * (b >> 16);
                b = 0x59C3AF2D * b - 0x2232E0F1 * (b >> 16);
                first = 0x1EC90001 * b + 0x35BD1EC9 * (b >> 16);
                firstSum += a + first;

                var c = (low + second) * key1;
                c = 0xB1110000 * c - 0x30674EEF * (c >> 16);
                c = 0x5B9F0000 * c - 0x78F7A461 * (c >> 16);
                c = 0x12CEB96D * (c >> 16) - 0x46930000 * c;
                c = 0x1D830000 * c + 0x257E1D83 * (c >> 16);
                var d = key2 * (c + high);
                d = 0x16F50000 * d - 0x5D8BE90B * (d >> 16);
                d = 0x96FF0000 * d - 0x2C7C6901 * (d >> 16);
                d = 0x2B890000 * d + 0x7C932B89 * (d >> 16);
                second = 0x9F690000 * d - 0x405B6097 * (d >> 16);
                secondSum += c + second;
            }
        }
        var result = new byte[8];
        BitConverter.GetBytes(first ^ second).CopyTo(result, 0);
        BitConverter.GetBytes(firstSum ^ secondSum).CopyTo(result, 4);
        return Convert.ToBase64String(result);
    }
}
