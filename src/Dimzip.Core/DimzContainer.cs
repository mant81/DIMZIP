using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using SharpCompress.Compressors.ZStandard;

namespace Dimzip.Core;

internal static class DimzContainer
{
    private static readonly byte[] Magic = "DIMZIP\r\n"u8.ToArray();
    private const ushort Version = 2;
    private const int HeaderSize = 64;

    public static void Create(string zipPath, string dimzPath, CancellationToken token, int level = 3)
    {
        using var payload = new FileStream(zipPath, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var output = new FileStream(dimzPath, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None);
        output.Position = HeaderSize;
        using (var compressor = new CompressionStream(output, level, leaveOpen: true))
            CopyPayload(payload, compressor, token);
        var payloadLength = output.Length - HeaderSize;
        var payloadHash = HashPayload(output, HeaderSize, payloadLength, token);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(8, 2), Version);
        BinaryPrimitives.WriteUInt16LittleEndian(header.AsSpan(10, 2), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(header.AsSpan(12, 4), HeaderSize);
        BinaryPrimitives.WriteInt64LittleEndian(header.AsSpan(16, 8), payloadLength);
        payloadHash.CopyTo(header, 24);
        output.Position = 0;
        output.Write(header);
        output.Flush(flushToDisk: true);
    }

    public static ZipArchive OpenArchive(string path, CancellationToken token, ArchiveLimits? limits = null, string? scratchDirectory = null)
        => OpenArchive(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read), token, limits, scratchDirectory);

    // Takes ownership of the DIMZ input, including when validation fails.
    internal static ZipArchive OpenArchive(Stream source, CancellationToken token, ArchiveLimits? limits = null, string? scratchDirectory = null)
    {
        var payload = OpenPayload(source, token);
        var temporary = Path.Combine(scratchDirectory ?? Path.GetTempPath(), "dimzip-zstd-" + Guid.NewGuid().ToString("N") + ".zip");
        FileStream? decoded = null;
        try
        {
            var policy = limits ?? new ArchiveLimits();
            ValidateSingleFrame(payload, token);
            payload.Position = 0;
            var maxLength = policy.MaxExpandedBytes + Math.Min(long.MaxValue - policy.MaxExpandedBytes, (long)policy.MaxEntries * 1024 * 1024);
            decoded = new FileStream(temporary, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose);
            using (payload)
            using (var decompressor = new DecompressionStream(payload, checkEndOfStream: true))
            {
                var buffer = new byte[81920];
                int read;
                while ((read = decompressor.Read(buffer)) != 0)
                {
                    token.ThrowIfCancellationRequested();
                    if (read > maxLength - decoded.Length || (double)(decoded.Length + read) / Math.Max(1, payload.Length) > policy.MaxCompressionRatio)
                        throw new InvalidDataException("DIMZ 압축 해제 데이터가 작업 한도를 초과합니다.");
                    decoded.Write(buffer, 0, read);
                }
            }
            decoded.Position = 0;
            return new ZipArchive(decoded, ZipArchiveMode.Read, leaveOpen: false, entryNameEncoding: ZipFileNameEncoding.Legacy);
        }
        catch (SharpCompress.Common.IncompleteArchiveException ex)
        {
            payload.Dispose(); decoded?.Dispose();
            throw new InvalidDataException("DIMZ Zstandard 데이터가 잘렸습니다.", ex);
        }
        catch (ZstdException ex)
        {
            payload.Dispose(); decoded?.Dispose();
            throw new InvalidDataException("DIMZ Zstandard 데이터가 올바르지 않습니다.", ex);
        }
        catch { payload.Dispose(); decoded?.Dispose(); throw; }
    }

    private static void ValidateSingleFrame(Stream stream, CancellationToken token)
    {
        Span<byte> magic = stackalloc byte[4];
        stream.ReadExactly(magic);
        if (!magic.SequenceEqual(new byte[] { 0x28, 0xb5, 0x2f, 0xfd })) throw new InvalidDataException("DIMZ Zstandard 프레임 서명이 올바르지 않습니다.");
        int descriptor = stream.ReadByte();
        if (descriptor < 0 || (descriptor & 0x18) != 0) throw new InvalidDataException("DIMZ Zstandard 헤더가 올바르지 않습니다.");
        bool singleSegment = (descriptor & 0x20) != 0;
        int dictionaryBytes = (descriptor & 3) switch { 0 => 0, 1 => 1, 2 => 2, _ => 4 };
        int sizeFlag = descriptor >> 6;
        int sizeBytes = sizeFlag switch { 0 => singleSegment ? 1 : 0, 1 => 2, 2 => 4, _ => 8 };
        long headerEnd = stream.Position + (singleSegment ? 0 : 1) + dictionaryBytes + sizeBytes;
        if (headerEnd > stream.Length) throw new InvalidDataException("DIMZ Zstandard 헤더가 잘렸습니다.");
        stream.Position = headerEnd;
        bool last;
        do
        {
            token.ThrowIfCancellationRequested();
            int a = stream.ReadByte(), b = stream.ReadByte(), c = stream.ReadByte();
            if (a < 0 || b < 0 || c < 0) throw new InvalidDataException("DIMZ Zstandard 블록이 잘렸습니다.");
            int header = a | b << 8 | c << 16;
            last = (header & 1) != 0;
            int type = (header >> 1) & 3;
            int size = header >> 3;
            if (type == 3) throw new InvalidDataException("DIMZ Zstandard 블록 형식이 올바르지 않습니다.");
            long end = stream.Position + (type == 1 ? 1 : size);
            if (end > stream.Length) throw new InvalidDataException("DIMZ Zstandard 블록이 잘렸습니다.");
            stream.Position = end;
        } while (!last);
        if (stream.Position + ((descriptor & 4) != 0 ? 4 : 0) != stream.Length)
            throw new InvalidDataException("DIMZ Zstandard 프레임에 추가 데이터가 있습니다.");
    }

    private static Stream OpenPayload(Stream file, CancellationToken token)
    {
        try
        {
            if (file.Length < HeaderSize) throw new InvalidDataException("DIMZ 헤더가 잘렸습니다.");
            Span<byte> header = stackalloc byte[HeaderSize];
            file.ReadExactly(header);
            if (!header[..8].SequenceEqual(Magic)) throw new InvalidDataException("DIMZ 서명이 올바르지 않습니다.");
            if (BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(8, 2)) != Version)
                throw new NotSupportedException("지원하지 않는 DIMZ 버전입니다.");
            if (BinaryPrimitives.ReadUInt16LittleEndian(header.Slice(10, 2)) != 0 ||
                BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(12, 4)) != HeaderSize ||
                header.Slice(56, 8).IndexOfAnyExcept((byte)0) >= 0)
                throw new InvalidDataException("DIMZ 헤더 필드가 올바르지 않습니다.");
            var payloadLength = BinaryPrimitives.ReadInt64LittleEndian(header.Slice(16, 8));
            if (payloadLength < 1 || payloadLength != file.Length - HeaderSize)
                throw new InvalidDataException("DIMZ payload 크기가 헤더와 일치하지 않습니다.");
            var expectedHash = header.Slice(24, 32).ToArray();
            var actualHash = HashPayload(file, HeaderSize, payloadLength, token);
            if (!FrameworkCrypto.FixedTimeEquals(expectedHash, actualHash))
                throw new InvalidDataException("DIMZ payload SHA-256 검증에 실패했습니다.");
            file.Position = HeaderSize;
            return new PayloadStream(file, HeaderSize, payloadLength);
        }
        catch { file.Dispose(); throw; }
    }

    private static byte[] HashPayload(Stream stream, long offset, long length, CancellationToken token)
    {
        stream.Position = offset;
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[81920];
        long remaining = length;
        while (remaining > 0)
        {
            token.ThrowIfCancellationRequested();
            var read = stream.Read(buffer, 0, (int)Math.Min(buffer.Length, remaining));
            if (read == 0) throw new EndOfStreamException("DIMZ payload가 잘렸습니다.");
            hash.AppendData(buffer, 0, read);
            remaining -= read;
        }
        return hash.GetHashAndReset();
    }

    private static void CopyPayload(Stream source, Stream destination, CancellationToken token)
    {
        var buffer = new byte[81920];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) != 0)
        {
            token.ThrowIfCancellationRequested();
            destination.Write(buffer, 0, read);
        }
    }

    private sealed class PayloadStream(Stream inner, long start, long length) : Stream
    {
        private long position;
        public override bool CanRead => inner.CanRead;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => position; set => Seek(value, SeekOrigin.Begin); }
        public override int Read(byte[] buffer, int offset, int count)
        {
            var allowed = (int)Math.Min(count, length - position);
            if (allowed <= 0) return 0;
            var read = inner.Read(buffer, offset, allowed);
            position += read;
            return read;
        }
        public override long Seek(long offset, SeekOrigin origin)
        {
            var target = origin switch
            {
                SeekOrigin.Begin => offset,
                SeekOrigin.Current => position + offset,
                SeekOrigin.End => length + offset,
                _ => throw new ArgumentOutOfRangeException(nameof(origin))
            };
            if (target < 0 || target > length) throw new IOException("DIMZ payload 범위를 벗어난 seek입니다.");
            inner.Position = start + target;
            return position = target;
        }
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
        public override void Flush() => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
