using System.IO.Compression;
using System.Reflection;

namespace Dimzip.Core;

internal static class FrameworkIO
{
    [System.Runtime.InteropServices.DllImport("kernel32.dll", EntryPoint = "GetTickCount64")]
    internal static extern long TickCount64();

    internal static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);
    internal static string TrimSeparator(string path) => path.Length > Path.GetPathRoot(path).Length
        ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;

    internal static void AddArgument(System.Diagnostics.ProcessStartInfo start, string argument)
    {
        if (argument.Contains('"') || argument.EndsWith("\\", StringComparison.Ordinal))
            throw new ArgumentException(nameof(argument));
        start.Arguments += " \"" + argument + "\"";
    }

    internal static bool TryAdd<T>(this Dictionary<string,T> items, string name, T value)
    {
        if (items.ContainsKey(name)) return false;
        items.Add(name, value);
        return true;
    }
    internal static void Deconstruct<T>(this KeyValuePair<string,T> pair, out string name, out T value)
        => (name, value) = (pair.Key, pair.Value);

    internal static int IndexOfAnyExcept(this Span<byte> bytes, byte value) => IndexOfAnyExcept((ReadOnlySpan<byte>)bytes, value);
    internal static int IndexOfAnyExcept(this ReadOnlySpan<byte> bytes, byte value)
    {
        for (int i = 0; i < bytes.Length; i++) if (bytes[i] != value) return i;
        return -1;
    }
    internal static int Read(this Stream input, byte[] bytes) => input.Read(bytes, 0, bytes.Length);
    internal static int Read(this Stream input, Span<byte> bytes)
    {
        var buffer = new byte[Math.Min(81920, bytes.Length)];
        var count = input.Read(buffer);
        buffer.AsSpan(0, count).CopyTo(bytes);
        Array.Clear(buffer, 0, count);
        return count;
    }
    internal static int ReadAtLeast(this Stream input, Span<byte> bytes, int minimum, bool throwOnEndOfStream)
    {
        int count = 0;
        while (count < minimum)
        {
            int read = input.Read(bytes[count..]);
            if (read == 0)
            {
                if (throwOnEndOfStream) throw new EndOfStreamException();
                break;
            }
            count += read;
        }
        return count;
    }
    internal static void ReadExactly(this Stream input, Span<byte> bytes) => input.ReadAtLeast(bytes, bytes.Length, true);
    internal static void Write(this Stream output, byte[] bytes) => output.Write(bytes, 0, bytes.Length);
    internal static void Write(this Stream output, ReadOnlySpan<byte> bytes)
    {
        var buffer = bytes.ToArray();
        try { output.Write(buffer); }
        finally { Array.Clear(buffer, 0, buffer.Length); }
    }

    // Framework 4.8.1 reads these central-directory fields but exposes neither publicly.
    // Fail closed if a servicing change makes the metadata unavailable.
    private static class ZipMetadata
    {
        internal static readonly FieldInfo Crc = Field("_crc32");
        internal static readonly FieldInfo Flags = Field("_generalPurposeBitFlag");
        private static FieldInfo Field(string name) =>
            typeof(ZipArchiveEntry).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new NotSupportedException("ZIP 내부 정보를 읽을 수 없습니다. " + name);
    }

    extension(ZipArchiveEntry entry)
    {
        internal uint Crc32 => (uint)ZipMetadata.Crc.GetValue(entry);
        internal bool IsEncrypted => (Convert.ToUInt16(ZipMetadata.Flags.GetValue(entry)) & 1) != 0;
    }
}
