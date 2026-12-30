using System.IO;
using System.Text.RegularExpressions;

namespace Dimzip.Desktop.Services;

internal enum ExplorerExtractMode { Here, Smart, Folder }

internal sealed record ExplorerArchiveOperation(string Source, string Destination, ExplorerExtractMode? ExtractMode)
{
    internal const string CreateCommand = "--quick-create";
    // Several selected items: an archive for each one, or one archive that holds them all.
    internal const string CreateEachCommand = "--quick-create-each";
    internal const string CreateAllCommand = "--quick-create-all";
    internal const string ExtractCommand = "--quick-extract";
    internal const string ExtractSettingsCommand = "--extract-settings";
    internal const string OpenArchiveCommand = "--open-archive";

    internal bool Extracting => ExtractMode.HasValue;

    internal static bool IsCommand(string argument, string command) =>
        argument.Equals(command, StringComparison.OrdinalIgnoreCase);

    internal static ExplorerArchiveOperation Prepare(string[] arguments, CancellationToken token)
    {
        var mode = GetExtractMode(arguments);
        var extracting = mode.HasValue;
        var creating = arguments.Length == 3 && IsCommand(arguments[0], CreateCommand) && arguments[1] is ".zip" or ".7z";
        if (!extracting && !creating)
            throw new ArgumentException("탐색기 명령의 형식 또는 입력 경로가 올바르지 않습니다.");

        var source = FrameworkCompat.TrimEndingDirectorySeparator(Path.GetFullPath(arguments[^1]));
        if (extracting ? !File.Exists(source) : !FrameworkCompat.PathExists(source))
            throw new FileNotFoundException(extracting ? "압축 파일을 찾을 수 없습니다." : "압축할 파일이나 폴더를 찾을 수 없습니다.");

        var destination = mode switch
        {
            ExplorerExtractMode.Here or ExplorerExtractMode.Smart => ExtractionParent(source),
            ExplorerExtractMode.Folder => UniqueExtractionFolder(source, token),
            _ => QuickCreateOutputPath(source, arguments[1], token)
        };
        return new(source, destination, mode);
    }

    private static ExplorerExtractMode? GetExtractMode(string[] arguments)
    {
        if (arguments.Length == 0 || !IsCommand(arguments[0], ExtractCommand))
            return null;
        return arguments.Length switch
        {
            2 => ExplorerExtractMode.Folder,
            3 => arguments[1] switch
            {
                "here" => ExplorerExtractMode.Here,
                "smart" => ExplorerExtractMode.Smart,
                "folder" => ExplorerExtractMode.Folder,
                _ => null
            },
            _ => null
        };
    }

    internal static string QuickCreateOutputPath(string input, string extension, CancellationToken token = default)
    {
        var full = FrameworkCompat.TrimEndingDirectorySeparator(Path.GetFullPath(input));
        var parent = Path.GetDirectoryName(full) ?? throw new IOException("드라이브 루트에는 압축 파일을 만들 수 없습니다.");
        var name = Path.GetFileName(full);
        if (string.IsNullOrWhiteSpace(name))
            throw new IOException("압축 파일 이름을 만들 수 없습니다.");

        var destination = Path.Combine(parent, name + extension);
        for (var suffix = 2; FrameworkCompat.PathExists(destination) || destination.Equals(full, StringComparison.OrdinalIgnoreCase); suffix++)
        {
            token.ThrowIfCancellationRequested();
            destination = Path.Combine(parent, $"{name} ({suffix}){extension}");
        }
        return destination;
    }

    internal static bool IsBatchCreate(string[] arguments) => arguments.Length > 0 &&
        (IsCommand(arguments[0], CreateEachCommand) || IsCommand(arguments[0], CreateAllCommand));

    // Returns the selected items of a several-item command, each checked to exist.
    internal static string[] BatchSources(string[] arguments)
    {
        if (!IsBatchCreate(arguments) || arguments.Length < 3 || arguments[1] is not (".zip" or ".7z"))
            throw new ArgumentException("탐색기 명령의 형식 또는 입력 경로가 올바르지 않습니다.");
        var sources = arguments.Skip(2).Select(path => FrameworkCompat.TrimEndingDirectorySeparator(Path.GetFullPath(path)))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        foreach (var source in sources)
            if (!FrameworkCompat.PathExists(source))
                throw new FileNotFoundException("압축할 파일이나 폴더를 찾을 수 없습니다: " + source);
        return sources;
    }

    // One archive for all items is named after the folder they are in and saved there.
    internal static string BundleOutputPath(string[] sources, string extension, CancellationToken token = default)
    {
        var parent = Path.GetDirectoryName(sources[0]) ?? throw new IOException("드라이브 루트에는 압축 파일을 만들 수 없습니다.");
        var name = Path.GetFileName(FrameworkCompat.TrimEndingDirectorySeparator(parent));
        if (string.IsNullOrWhiteSpace(name)) name = Path.GetFileName(sources[0]);
        return QuickCreateOutputPath(Path.Combine(parent, name), extension, token);
    }

    private static string ExtractionParent(string archive) =>
        Path.GetDirectoryName(archive) ?? throw new IOException("압축을 풀 폴더를 만들 수 없습니다.");

    internal static string UniqueExtractionFolder(string archive, CancellationToken token)
    {
        var parent = ExtractionParent(archive);
        var name = ExtractFolderName(Path.GetFileName(archive));
        var destination = Path.Combine(parent, name);
        for (var suffix = 1; FrameworkCompat.PathExists(destination); suffix++)
        {
            token.ThrowIfCancellationRequested();
            destination = Path.Combine(parent, $"{name}({suffix})");
        }
        return destination;
    }

    internal static string ExtractFolderName(string archiveName)
    {
        var rarPart = Regex.Match(archiveName, @"\.part0*1\.rar$", RegexOptions.IgnoreCase);
        var stem = (archiveName.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) ? archiveName[..^7]
            : archiveName.EndsWith(".zip.001", StringComparison.OrdinalIgnoreCase) ? archiveName[..^8]
            : archiveName.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase) ? archiveName[..^7]
            : rarPart.Success ? archiveName[..rarPart.Index]
            : Path.GetFileNameWithoutExtension(archiveName)).TrimEnd(' ', '.');
        return stem.Length == 0 ? archiveName + " 풀기" : stem;
    }
}
