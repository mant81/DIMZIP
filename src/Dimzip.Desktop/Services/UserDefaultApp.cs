using System.IO;
using System.Security;
using System.Security.Principal;
using Microsoft.Win32;

namespace Dimzip.Desktop.Services;

// Changes the current user's default app for one extension. Call only after the user asked for it.
internal static class UserDefaultApp
{
    private const string FileExts = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\";

    public static string? Current(string extension)
    {
        using var key = Registry.CurrentUser.OpenSubKey(FileExts + extension + @"\UserChoice");
        return key?.GetValue("ProgId") as string;
    }

    // Returns false when Windows refuses the change; the earlier choice is put back in that case.
    public static bool TrySet(string extension, string progId)
    {
        var previous = Current(extension);
        try
        {
            Write(extension, progId);
            return string.Equals(Current(extension), progId, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (IsRegistryFailure(ex))
        {
            try { if (previous is not null && Current(extension) is null) Write(extension, previous); }
            catch (Exception restore) when (IsRegistryFailure(restore)) { }
            return false;
        }
    }

    public static bool TryClear(string extension)
    {
        try
        {
            using var parent = Registry.CurrentUser.OpenSubKey(FileExts + extension, writable: true);
            parent?.DeleteSubKey("UserChoice", throwOnMissingSubKey: false);
            return true;
        }
        catch (Exception ex) when (IsRegistryFailure(ex)) { return false; }
    }

    private static void Write(string extension, string progId)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var sid = identity.User?.Value ?? throw new SecurityException("사용자 정보를 확인할 수 없습니다.");
        // The hash covers the minute in which the key was written, so do not cross a minute boundary.
        var remaining = 60_000 - (int)(DateTime.UtcNow.Ticks % TimeSpan.TicksPerMinute / TimeSpan.TicksPerMillisecond);
        if (remaining < 2_000) Thread.Sleep(remaining + 50);

        using var parent = Registry.CurrentUser.CreateSubKey(FileExts + extension);
        // Windows denies value changes on an existing choice but lets its owner replace the key.
        parent.DeleteSubKey("UserChoice", throwOnMissingSubKey: false);
        using var choice = parent.CreateSubKey("UserChoice");
        var time = DateTime.UtcNow.ToFileTimeUtc();
        time -= time % TimeSpan.TicksPerMinute;
        choice.SetValue("Hash", UserChoiceHash.Compute(extension, sid, progId, time), RegistryValueKind.String);
        choice.SetValue("ProgId", progId, RegistryValueKind.String);
    }

    private static bool IsRegistryFailure(Exception ex) =>
        ex is UnauthorizedAccessException or SecurityException or IOException or ArgumentException or InvalidOperationException;
}
