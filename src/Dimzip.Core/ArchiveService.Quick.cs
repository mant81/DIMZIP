using System.Text;
using ICSharpCode.SharpZipLib.Checksum;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    // Explorer quick creation only. Explicit compression levels keep their normal encoders.
    public Task CreateQuickAsync(string output, string source, CancellationToken token,
        IProgress<ArchiveCreationProgress>? progress = null)
    {
        var store = Path.GetExtension(source).Equals(".mp4", StringComparison.OrdinalIgnoreCase)
            && File.Exists(source) && new FileInfo(source).Length > 0;
        return CreateCoreAsync(output, [source], ArchiveCompressionLevel.Balanced, token, null, progress, store);
    }

    // One nonempty file, one uncompressed 7z Copy stream, no external names or attributes.
    private static byte[] WriteStoredSevenZip(Stream target, string source, string name, DateTime modified,
        ArchiveLimits limits, CancellationToken token, CreationProgressReporter? detail)
    {
        using var input = File.OpenRead(source);
        var length = input.Length;
        if (length <= 0 || length > limits.MaxEntryBytes || length > limits.MaxExpandedBytes)
            throw new InvalidDataException("원본 크기가 변경되었거나 작업 한도를 초과합니다.");
        target.Position = 32; // reserve signature and start header
        detail?.StartItem(name, length);
        using var measured = detail?.Track(input);
        var crc = new Crc32();
        var hash = CopyAndVerify(measured ?? input, target, length, null, name, token, crc);
        detail?.FinishItem();

        using var header = new MemoryStream();
        using var writer = new BinaryWriter(header, Encoding.Unicode, true);
        // 7z NUMBER permits the full 64-bit form regardless of value.
        void Number(long value) { writer.Write((byte)0xff); writer.Write(value); }
        void Fields(params byte[] values) => writer.Write(values);
        Fields(0x01, 0x04, 0x06, 0, 1, 0x09); // Header, MainStreamsInfo, PackInfo, Size
        Number(length);
        Fields(0, 0x07, 0x0b, 1, 0, 1, 1, 0, 0x0c); // UnpackInfo, one folder, Copy, unpack size
        Number(length);
        Fields(0, 0x08, 0x0a, 1); // SubStreamsInfo, CRC
        writer.Write((uint)crc.Value);
        Fields(0, 0, 0x05, 1, 0x11); // FilesInfo, Name
        var encoded = Encoding.Unicode.GetBytes(name + "\0");
        Number(encoded.Length + 1);
        Fields(0);
        writer.Write(encoded);
        Fields(0x14, 10, 1, 0); // MTime, all defined, inline
        writer.Write(modified.ToFileTimeUtc());
        Fields(0, 0);
        var next = header.ToArray();
        target.Write(next, 0, next.Length);

        static uint Checksum(byte[] bytes)
        {
            var sum = new Crc32();
            sum.Update(bytes);
            return (uint)sum.Value;
        }
        header.SetLength(0);
        writer.Write(length);
        writer.Write((long)next.Length);
        writer.Write(Checksum(next));
        var start = header.ToArray();
        target.Position = 0;
        using var signature = new BinaryWriter(target, Encoding.ASCII, true);
        signature.Write(new byte[] { 0x37, 0x7a, 0xbc, 0xaf, 0x27, 0x1c, 0, 4 });
        signature.Write(Checksum(start));
        signature.Write(start);
        return hash;
    }
}
