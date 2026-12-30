using System.IO.Compression;
using ICSharpCode.SharpZipLib.GZip;
using ICSharpCode.SharpZipLib.Zip;

namespace Dimzip.Core;

public sealed partial class ArchiveService
{
    private const int MaximumDeflateLevel = 9;

    private interface IZipWriter : IDisposable
    {
        void AddDirectory(string name);
        Stream OpenFile(string name, DateTime? modified, long length);
    }

    private sealed class StandardZipWriter(string path, CompressionLevel compression) : IZipWriter
    {
        public ZipArchive Archive { get; } = System.IO.Compression.ZipFile.Open(Dimzip.LongPaths.LongPath.Extend(path), ZipArchiveMode.Create);
        public void AddDirectory(string name) => Archive.CreateEntry(name);
        public Stream OpenFile(string name, DateTime? modified, long length)
        {
            var entry = Archive.CreateEntry(name, compression);
            if (modified is { } time) entry.LastWriteTime = time;
            return entry.Open();
        }
        public void Dispose() => Archive.Dispose();
    }

    // .NET Framework 4.8.1 has no level above Optimal. SharpZipLib provides deflate level 9.
    // The finished file still passes the same full re-extraction and SHA-256 comparison.
    private sealed class MaximumZipWriter : IZipWriter
    {
        private readonly ZipOutputStream output;

        public MaximumZipWriter(string path)
        {
            output = new ZipOutputStream(new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None));
            output.SetLevel(MaximumDeflateLevel);
        }

        public void AddDirectory(string name)
        {
            Begin(name, null, 0);
            output.CloseEntry();
        }

        public Stream OpenFile(string name, DateTime? modified, long length)
        {
            Begin(name, modified, length);
            return new EntryStream(output);
        }

        private void Begin(string name, DateTime? modified, long length)
        {
            var entry = new ZipEntry(name) { DateTime = modified ?? DateTime.Now, IsUnicodeText = name.Any(c => c > 127) };
            // Size stays unset so a source that changes while being read is judged by the
            // verification step; reserve ZIP64 fields only for files that can need them.
            if (length > 0xF000_0000L) entry.ForceZip64();
            output.UseZip64 = length > 0xF000_0000L ? UseZip64.On : UseZip64.Off;
            output.PutNextEntry(entry);
        }

        // Once every entry is written, let the central directory use ZIP64 when it needs to.
        public void Dispose()
        {
            output.UseZip64 = UseZip64.Dynamic;
            output.Dispose();
        }

        private sealed class EntryStream(ZipOutputStream output) : Stream
        {
            private bool closed;
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Write(byte[] buffer, int offset, int count) => output.Write(buffer, offset, count);
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            protected override void Dispose(bool disposing)
            {
                if (disposing && !closed) { closed = true; output.CloseEntry(); }
                base.Dispose(disposing);
            }
        }
    }

    private static Stream CreateGzip(Stream output, CompressionLevel compression)
    {
        if (compression != (CompressionLevel)3) return new GZipStream(output, compression, leaveOpen: true);
        var gzip = new GZipOutputStream(output) { IsStreamOwner = false };
        gzip.SetLevel(MaximumDeflateLevel);
        return new FlushAtEndStream(gzip);
    }

    // The TAR writer flushes after every 512-byte record. Each flush would add a deflate sync
    // block and make the result larger than the default level, so data is flushed only at the end.
    private sealed class FlushAtEndStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { if (disposing) inner.Dispose(); base.Dispose(disposing); }
    }
}
