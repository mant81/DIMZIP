// Every file call in Core and Desktop goes through these names, so new code cannot miss the long-path handling.
global using Directory = Dimzip.LongPaths.Directory;
global using File = Dimzip.LongPaths.File;
global using FileInfo = Dimzip.LongPaths.FileInfo;
global using FileStream = Dimzip.LongPaths.FileStream;
using IO = System.IO;

namespace Dimzip.LongPaths;

// Windows limits ordinary paths to 260 characters (248 for folders) unless an administrator changes a setting.
// The \\?\ form has no such limit. It is used only for the call itself and never returned or displayed.
internal static class LongPath
{
    private const string Prefix = @"\\?\";
    private const string UncPrefix = @"\\?\UNC\";
    private const int Threshold = 240;

    internal static string Extend(string path, bool always = false)
    {
        if (string.IsNullOrWhiteSpace(path) || path.StartsWith(Prefix, StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        // The prefix turns off Windows' own path clean-up, so it must be done first.
        string full;
        try { full = Path.GetFullPath(path); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return path; }
        if (!always && full.Length < Threshold || full.StartsWith(@"\\.\", StringComparison.Ordinal)) return path;
        return full.StartsWith(@"\\", StringComparison.Ordinal) ? UncPrefix + full.Substring(2) : Prefix + full;
    }

    internal static string Display(string path) =>
        path.StartsWith(UncPrefix, StringComparison.OrdinalIgnoreCase) ? @"\\" + path.Substring(UncPrefix.Length)
        : path.StartsWith(Prefix, StringComparison.Ordinal) ? path.Substring(Prefix.Length) : path;
}

internal static class File
{
    internal static bool Exists(string? path) => path != null && IO.File.Exists(LongPath.Extend(path));
    internal static void Delete(string path) => IO.File.Delete(LongPath.Extend(path));
    internal static void Move(string source, string target) => IO.File.Move(LongPath.Extend(source), LongPath.Extend(target));
    internal static void Replace(string source, string target, string? backup)
        => IO.File.Replace(LongPath.Extend(source), LongPath.Extend(target), backup == null ? null : LongPath.Extend(backup));
    internal static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share) => new(path, mode, access, share);
    internal static FileStream OpenRead(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.Read);
    internal static FileStream Create(string path) => new(path, FileMode.Create, FileAccess.ReadWrite, FileShare.None);
    internal static FileAttributes GetAttributes(string path) => IO.File.GetAttributes(LongPath.Extend(path));
    // True for a symbolic link or junction: a name that stands for another path.
    // Cloud placeholders, deduplicated and system-compressed files are reparse points too, but hold their own data.
    internal static bool IsLink(string path)
    {
        if ((GetAttributes(path) & FileAttributes.ReparsePoint) == 0) return false;
        var handle = FindFirstFileW(LongPath.Extend(path.TrimEnd(IO.Path.DirectorySeparatorChar, IO.Path.AltDirectorySeparatorChar)), out var found);
        if (handle == new IntPtr(-1)) return true; // the kind is unknown, so it is not trusted
        FindClose(handle);
        return (found.ReparseTag & NameSurrogate) != 0;
    }
    internal const uint NameSurrogate = 0x20000000;
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private struct FindData
    {
        public uint Attributes, CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh, SizeHigh, SizeLow, ReparseTag, Reserved;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 260)] public string Name;
        [System.Runtime.InteropServices.MarshalAs(System.Runtime.InteropServices.UnmanagedType.ByValTStr, SizeConst = 14)] public string ShortName;
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern IntPtr FindFirstFileW(string path, out FindData found);
    [System.Runtime.InteropServices.DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern bool FindClose(IntPtr handle);
    internal static DateTime GetLastWriteTime(string path) => IO.File.GetLastWriteTime(LongPath.Extend(path));
    internal static void SetLastWriteTimeUtc(string path, DateTime time) => IO.File.SetLastWriteTimeUtc(LongPath.Extend(path), time);
    internal static string ReadAllText(string path) => IO.File.ReadAllText(LongPath.Extend(path));
    internal static void WriteAllText(string path, string text) => IO.File.WriteAllText(LongPath.Extend(path), text);
}

internal static class Directory
{
    internal static bool Exists(string? path) => path != null && IO.Directory.Exists(LongPath.Extend(path));
    internal static IO.DirectoryInfo CreateDirectory(string path) => IO.Directory.CreateDirectory(LongPath.Extend(path));
    // False if anything with this name exists. CreateDirectory cannot tell a new folder from an existing one.
    internal static bool TryCreateNew(string path)
    {
        if (CreateDirectoryW(LongPath.Extend(path), IntPtr.Zero)) return true;
        const int alreadyExists = 183;
        var error = System.Runtime.InteropServices.Marshal.GetLastWin32Error();
        return error == alreadyExists ? false : throw new IOException(new System.ComponentModel.Win32Exception(error).Message + " " + path);
    }
    [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode, SetLastError = true, ExactSpelling = true)]
    private static extern bool CreateDirectoryW(string path, IntPtr security);
    internal static IO.DirectoryInfo? GetParent(string path) => IO.Directory.GetParent(path);
    internal static DateTime GetLastWriteTime(string path) => IO.Directory.GetLastWriteTime(LongPath.Extend(path));
    internal static void Delete(string path) => IO.Directory.Delete(LongPath.Extend(path));
    // A short folder can hold long paths, so a recursive delete always needs the extended form.
    internal static void Delete(string path, bool recursive) => IO.Directory.Delete(LongPath.Extend(path, recursive), recursive);
    internal static void Move(string source, string target)
    {
        // The framework rejects a move whose two roots are written differently.
        var extend = LongPath.Extend(source) != source || LongPath.Extend(target) != target;
        IO.Directory.Move(LongPath.Extend(source, extend), LongPath.Extend(target, extend));
    }
    // Only the given folder is listed, never its subfolders.
    internal static IEnumerable<string> EnumerateFiles(string path, string pattern = "*") => List(path, x => IO.Directory.EnumerateFiles(x, pattern));
    internal static IEnumerable<string> EnumerateDirectories(string path) => List(path, x => IO.Directory.EnumerateDirectories(x));
    internal static IEnumerable<string> EnumerateFileSystemEntries(string path, string pattern = "*") => List(path, x => IO.Directory.EnumerateFileSystemEntries(x, pattern));
    private static IEnumerable<string> List(string path, Func<string, IEnumerable<string>> list)
    {
        var extended = LongPath.Extend(path);
        return extended == path ? list(path) : list(extended).Select(LongPath.Display);
    }
}

internal sealed class FileInfo(string path)
{
    private readonly IO.FileInfo info = new(LongPath.Extend(path));
    internal bool Exists => info.Exists;
    internal long Length => info.Length;
    internal FileAttributes Attributes => info.Attributes;
    internal void Refresh() => info.Refresh();
    internal DateTime LastWriteTime => info.LastWriteTime;
    internal DateTime LastWriteTimeUtc => info.LastWriteTimeUtc;
}

internal sealed class FileStream : IO.FileStream
{
    internal FileStream(string path, FileMode mode, FileAccess access, FileShare share, int bufferSize = 4096, FileOptions options = FileOptions.None)
        : base(LongPath.Extend(path), mode, access, share, bufferSize, options) { }
    internal new string Name => LongPath.Display(base.Name);
}
