using System.Diagnostics;
using System.Globalization;
using System.Text;
using IO = System.IO;

namespace Dimzip.Core;

// One file a day (2026-12-30.log) in the folder given to Start. Files older than three months are removed.
// A line reads: date time level process --- [thread] category : text.
// Nothing is written until Start is called, and a line that cannot be written is dropped without an error.
// Passwords and recovery keys are never passed to this class.
public static class OperationLog
{
    private const string NameFormat = "yyyy-MM-dd", Ending = ".log";
    private const int KeepMonths = 3;
    private static readonly object Gate = new();
    private static readonly int Pid = Process.GetCurrentProcess().Id;
    private static string? folder, opened;
    private static IO.StreamWriter? writer;

    public static string DefaultFolder =>
        IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Dimzip", "logs");

    public static string? Folder => folder;
    public static string? TodayFile => folder is { } directory ? IO.Path.Combine(directory, DateTime.Now.ToString(NameFormat, CultureInfo.InvariantCulture) + Ending) : null;

    public static void Start(string? directory = null)
    {
        lock (Gate)
        {
            writer?.Dispose();
            writer = null;
            opened = null;
            folder = string.IsNullOrWhiteSpace(directory) ? DefaultFolder : IO.Path.GetFullPath(directory);
        }
        Clean(DateTime.Now);
    }

    // Closes the file and writes nothing more until Start is called again.
    public static void Stop()
    {
        lock (Gate)
        {
            writer?.Dispose();
            writer = null;
            opened = folder = null;
        }
    }

    public static void Info(string category, string text) => Line("INFO", category, text);
    public static void Warn(string category, string text) => Line("WARN", category, text);
    // The exception is written with its stack, so the failing step can be found.
    public static void Error(string category, string text, Exception error) => Line("ERROR", category, text + Environment.NewLine + error);

    private static void Line(string level, string category, string text)
    {
        try
        {
            lock (Gate)
            {
                if (folder == null) return;
                var file = IO.Path.Combine(folder, DateTime.Now.ToString(NameFormat, CultureInfo.InvariantCulture) + Ending);
                if (file != opened || writer == null)
                {
                    writer?.Dispose();
                    writer = null;
                    IO.Directory.CreateDirectory(folder);
                    // Several DIMZIP windows write to the same file, and it can be read while they run.
                    writer = new IO.StreamWriter(new IO.FileStream(file, IO.FileMode.Append, IO.FileAccess.Write, IO.FileShare.ReadWrite | IO.FileShare.Delete), new UTF8Encoding(false)) { AutoFlush = true };
                    opened = file;
                }
                var thread = Thread.CurrentThread;
                writer.WriteLine(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture) + " " + level.PadLeft(5) + " " + Pid + " --- ["
                    + (thread.Name ?? "thread-" + thread.ManagedThreadId).PadLeft(12) + "] " + category.PadRight(10) + " : " + text);
            }
        }
        catch (IO.IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    // Files whose name is not a date are left alone.
    public static int Clean(DateTime now)
    {
        var removed = 0;
        try
        {
            var directory = folder;
            if (directory == null || !IO.Directory.Exists(directory)) return 0;
            var oldest = now.Date.AddMonths(-KeepMonths);
            foreach (var file in IO.Directory.GetFiles(directory, "*" + Ending))
            {
                if (!DateTime.TryParseExact(IO.Path.GetFileNameWithoutExtension(file), NameFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day >= oldest) continue;
                IO.File.Delete(file);
                removed++;
            }
        }
        catch (IO.IOException) { }
        catch (UnauthorizedAccessException) { }
        return removed;
    }
}
