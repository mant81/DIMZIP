using System.IO;

namespace Dimzip.Desktop;

internal static class FrameworkCompat
{
    public static bool PathExists(string path)
    {
        try { File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
        catch (DirectoryNotFoundException) { return false; }
    }

    public static double Clamp(double value, double minimum, double maximum)
        => Math.Min(Math.Max(value, minimum), maximum);

    private static bool IsSeparator(char ch) => ch is '\\' or '/';

    public static bool IsPathFullyQualified(string path) =>
        (path.Length >= 2 && IsSeparator(path[0]) && IsSeparator(path[1])) ||
        (path.Length >= 3 && path[0] is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') &&
         path[1] == ':' && IsSeparator(path[2]));

    public static bool EndsInDirectorySeparator(string path) =>
        path.Length > 0 && IsSeparator(path[path.Length - 1]);

    public static string TrimEndingDirectorySeparator(string path) =>
        EndsInDirectorySeparator(path) && path.Length > Path.GetPathRoot(path).Length
            ? path.Substring(0, path.Length - 1) : path;

    // The draft scan is shared. Cancelling this wait should leave the scan running.
    public static async Task WaitAsync(Task task, CancellationToken token)
    {
        if (!task.IsCompleted)
        {
            var cancelled = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            using (token.Register(() => cancelled.TrySetResult(true)))
                if (await Task.WhenAny(task, cancelled.Task) != task)
                    token.ThrowIfCancellationRequested();
        }
        await task;
    }
}
