using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace Dimzip.Desktop.Services;

internal static class ArchiveIcons
{
    private const string FallbackOwnerValue = "DIMZIP.FallbackProgId";
    private const string PreviousProgIdValue = "DIMZIP.PreviousProgId";
    private const string ArchiveFolderProgId = "ArchiveFolder";
    private const int NoAssociation = unchecked((int)0x80070483);
    public static readonly string[] Formats = ["zip","7z","dimz","rar","tar","tgz","gz","bz2","xz","zst","zstd"];
    // Remembers what opened each format before DIMZIP took over, so clearing the choice can undo it.
    private const string PreviousDefaultsKey = @"Software\DIMZIP\PreviousDefaults";
    private static string ProgId(string format) => "DIMZIP.Archive." + format;
    private static string ExtensionKey(string format) => $@"Software\Classes\.{format}";
    private static string IconKey(string format) => $@"Software\Classes\{ProgId(format)}\DefaultIcon";
    private static string IconPath(string format) => Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"icons",format+".ico");
    private static string IconValue(string format) => $"\"{IconPath(format)}\",0";

    public static bool Installed
    {
        get
        {
            var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Dimzip.exe");
            using var key = Registry.LocalMachine.OpenSubKey(@"Software\Classes\DIMZIP.Archive.zip\shell\open\command");
            return string.Equals(key?.GetValue("") as string, $"\"{exe}\" \"%1\"", StringComparison.OrdinalIgnoreCase)
                && Formats.All(format => File.Exists(IconPath(format)));
        }
    }

    public static bool IsSelected(string format)
    {
        using var key = Registry.CurrentUser.OpenSubKey(IconKey(format));
        return string.Equals(key?.GetValue("") as string, IconValue(format), StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("shlwapi.dll", CharSet = CharSet.Unicode)]
    private static extern int AssocQueryString(uint flags, uint query, string association, string? extra,
        StringBuilder output, ref uint length);

    private static int QueryDefaultProgId(string format, out string progId)
    {
        var result = new StringBuilder(512);
        uint length = (uint)result.Capacity;
        const uint ASSOCSTR_PROGID = 20;
        var status = AssocQueryString(0, ASSOCSTR_PROGID, "."+format, null, result, ref length);
        progId = result.ToString();
        return status;
    }

    public static bool IsDefault(string format)
    {
        // The Windows picker can use Applications\Dimzip.exe instead of the format ProgID.
        const uint ASSOCSTR_EXECUTABLE = 2;
        var executable = new StringBuilder(32768);
        uint length = (uint)executable.Capacity;
        return AssocQueryString(0, ASSOCSTR_EXECUTABLE, "." + format, "open", executable, ref length) == 0
            && string.Equals(executable.ToString(), Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Dimzip.exe"),
                StringComparison.OrdinalIgnoreCase);
    }

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint change, uint flags, IntPtr item1, IntPtr item2);

    public static void Apply(string[] selected)
    {
        if (!Installed) throw new InvalidOperationException("설치된 DIMZip에서 다시 시도해 주세요.");
        try
        {
            foreach (var format in Formats)
            {
                var enabled = selected.Contains(format);
                if (enabled)
                {
                    RegisterOpenWithAndFallback(format);
                    if (!IsSelected(format))
                    {
                        using var icon = Registry.CurrentUser.CreateSubKey(IconKey(format));
                        icon.SetValue("", IconValue(format));
                    }
                }
                else
                {
                    RestorePreviousDefault(format);
                    RemoveOwnedFallback(format);
                    if (IsSelected(format))
                    {
                        using var icon = Registry.CurrentUser.OpenSubKey(IconKey(format), writable:true);
                        icon?.DeleteValue("", false);
                    }
                }
            }
        }
        finally { NotifyShell(); }
    }

    // Call only after the user confirmed these formats. Returns the formats Windows did not accept.
    public static string[] SetDefaults(IEnumerable<string> formats)
    {
        if (!Installed) throw new InvalidOperationException("설치된 DIMZip에서 다시 시도해 주세요.");
        var failed = new List<string>();
        try
        {
            foreach (var format in formats)
            {
                if (IsDefault(format)) continue;
                var extension = "." + format;
                var previous = UserDefaultApp.Current(extension);
                if (UserDefaultApp.TrySet(extension, ProgId(format)) && IsDefault(format))
                {
                    using var saved = Registry.CurrentUser.CreateSubKey(PreviousDefaultsKey);
                    saved.SetValue(format, previous ?? "", RegistryValueKind.String);
                    continue;
                }
                // Leave no half-applied choice behind when the shell does not honor it.
                if (string.Equals(UserDefaultApp.Current(extension), ProgId(format), StringComparison.OrdinalIgnoreCase))
                    PutBack(extension, previous);
                failed.Add(format);
            }
        }
        finally { NotifyShell(); }
        return failed.ToArray();
    }

    // Runs from the uninstaller so that no format keeps pointing at a removed app.
    public static void ReleaseDefaults()
    {
        foreach (var format in Formats) ReleaseDefault(format);
        NotifyShell();
    }

    private static void ReleaseDefault(string format)
    {
        RestorePreviousDefault(format);
        // Covers a choice the user made in Windows Settings, which has no saved predecessor.
        if (string.Equals(UserDefaultApp.Current("." + format), ProgId(format), StringComparison.OrdinalIgnoreCase))
            UserDefaultApp.TryClear("." + format);
    }

    private static void RestorePreviousDefault(string format)
    {
        using var saved = Registry.CurrentUser.OpenSubKey(PreviousDefaultsKey, writable: true);
        if (saved?.GetValue(format) is not string previous) return;
        // The user may have picked another app since then; that choice wins.
        if (string.Equals(UserDefaultApp.Current("." + format), ProgId(format), StringComparison.OrdinalIgnoreCase))
            PutBack("." + format, previous);
        saved.DeleteValue(format, false);
    }

    private static void PutBack(string extension, string? previous)
    {
        // An app that was removed in the meantime cannot open the file any more.
        if (previous is null || previous.Length == 0 || IsOrphanedChoice(previous)) UserDefaultApp.TryClear(extension);
        else UserDefaultApp.TrySet(extension, previous);
    }

    private static void NotifyShell()
    {
        const uint SHCNE_ASSOCCHANGED = 0x08000000;
        SHChangeNotify(SHCNE_ASSOCCHANGED, 0, IntPtr.Zero, IntPtr.Zero);
    }

    private static void RegisterOpenWithAndFallback(string format)
    {
        var progId = ProgId(format);
        using var handler = Registry.LocalMachine.OpenSubKey($@"Software\Classes\{progId}\shell\open\command");
        var exe = Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Dimzip.exe");
        if (!string.Equals(handler?.GetValue("") as string, $"\"{exe}\" \"%1\"", StringComparison.OrdinalIgnoreCase)) return;

        var extensionKey = ExtensionKey(format);
        using (var mergedOpenWith = Registry.ClassesRoot.OpenSubKey($@".{format}\OpenWithProgids"))
        {
            if (mergedOpenWith?.GetValue(progId) is null)
            {
                using var openWith = Registry.CurrentUser.CreateSubKey(extensionKey + @"\OpenWithProgids");
                openWith.SetValue(progId, "", RegistryValueKind.String);
            }
        }

        if (!CanUseFallback(format, extensionKey)) return;
        using var extension = Registry.CurrentUser.CreateSubKey(extensionKey);
        var previous = ReadRegistryDefault(extension);
        if (!IsReplaceableDefault(previous)) return;

        try
        {
            if (IsArchiveFolder(previous))
                extension.SetValue(PreviousProgIdValue, previous!, extension.GetValueKind(""));
            else
                extension.DeleteValue(PreviousProgIdValue, false);
            extension.SetValue(FallbackOwnerValue, progId, RegistryValueKind.String);
            extension.SetValue("", progId, RegistryValueKind.String);
        }
        catch
        {
            extension.DeleteValue(FallbackOwnerValue, false);
            extension.DeleteValue(PreviousProgIdValue, false);
            throw;
        }
    }

    private static bool CanUseFallback(string format, string extensionKey)
    {
        // Leave Windows' explicit choices intact. Only a missing ProgID registration is treated as orphaned.
        try
        {
            using var fileExtension = Registry.CurrentUser.OpenSubKey(
                $@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.{format}");
            using var userChoice = fileExtension?.OpenSubKey("UserChoice");
            using var userChoiceLatest = fileExtension?.OpenSubKey("UserChoiceLatest");
            using var latestProgIdKey = userChoiceLatest?.OpenSubKey("ProgId");
            var userProgId = userChoice?.GetValue("ProgId") as string;
            var latestProgId = latestProgIdKey?.GetValue("ProgId") as string;
            if (userChoice is not null && !IsOrphanedChoice(userProgId) ||
                userChoiceLatest is not null && !IsOrphanedChoice(latestProgId))
                return false;

            using var machine = Registry.LocalMachine.OpenSubKey(extensionKey);
            using var user = Registry.CurrentUser.OpenSubKey(extensionKey);
            if (!IsReplaceableDefault(ReadRegistryDefault(machine)) || !IsReplaceableDefault(ReadRegistryDefault(user)))
                return false;

            var status = QueryDefaultProgId(format, out var progId);
            return status == NoAssociation || status == 0 &&
                (IsReplaceableDefault(progId) ||
                 string.Equals(progId, "Unknown", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(progId, userProgId, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(progId, latestProgId, StringComparison.OrdinalIgnoreCase));
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException)
        {
            return false;
        }
    }

    private static bool IsOrphanedChoice(string? progId)
    {
        if (progId is null || string.IsNullOrWhiteSpace(progId) || progId.IndexOfAny(['\\', '/', '\0']) >= 0) return false;
        using var registration = Registry.ClassesRoot.OpenSubKey(progId);
        return registration is null;
    }

    private static object? ReadRegistryDefault(RegistryKey? key) =>
        key?.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames);

    private static bool IsArchiveFolder(object? value) =>
        value is string progId && string.Equals(progId, ArchiveFolderProgId, StringComparison.OrdinalIgnoreCase);

    private static bool IsReplaceableDefault(object? value) => value is null or "" || IsArchiveFolder(value);

    private static void RemoveOwnedFallback(string format)
    {
        using var extension = Registry.CurrentUser.OpenSubKey(ExtensionKey(format), writable:true);
        var progId = ProgId(format);
        if (extension is null || !string.Equals(extension.GetValue(FallbackOwnerValue) as string, progId,
            StringComparison.OrdinalIgnoreCase)) return;

        if (string.Equals(extension.GetValue("") as string, progId, StringComparison.OrdinalIgnoreCase))
        {
            var previous = extension.GetValue(PreviousProgIdValue, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
            if (IsArchiveFolder(previous))
                extension.SetValue("", previous!, extension.GetValueKind(PreviousProgIdValue));
            else
                extension.DeleteValue("", false);
        }
        extension.DeleteValue(FallbackOwnerValue, false);
        extension.DeleteValue(PreviousProgIdValue, false);
    }
}
