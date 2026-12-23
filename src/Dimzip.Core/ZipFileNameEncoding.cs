using System.Text;

namespace Dimzip.Core;

/// <summary>
/// Encoding used by legacy ZIP entries that do not set the UTF-8 language flag.
/// DIMZIP targets Korean Windows archives, which commonly use code page 949.
/// </summary>
internal static class ZipFileNameEncoding
{
    public static Encoding Legacy { get; } = CreateLegacyEncoding();

    private static Encoding CreateLegacyEncoding()
    {
        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        return Encoding.GetEncoding(949);
    }
}
