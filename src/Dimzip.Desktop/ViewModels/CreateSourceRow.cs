using System.IO;

namespace Dimzip.Desktop.ViewModels;

public sealed class CreateSourceRow : Observable
{
    private bool isIncluded = true;
    public bool IsIncluded { get => isIncluded; set => Set(ref isIncluded, value); }
    public string FullPath { get; }
    public string Name => Path.GetFileName(FullPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
    private long? scannedSize;
    public string SizeText => IsDirectory ? scannedSize is long bytes ? EntryRow.FormatSize(bytes) : "—" : EntryRow.FormatSize(FileSize);
    public string ModifiedText { get; }
    public long FileSize { get; }
    public long SortSize => IsDirectory ? scannedSize ?? 0 : FileSize;
    public bool IsDirectory { get; }
    public string ParentPath => Path.GetDirectoryName(FullPath) ?? FullPath;
    public string Icon => Path.GetExtension(Name).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "\uEA90" : "\uE8A5";
    public string IconColor => Path.GetExtension(Name).Equals(".pdf", StringComparison.OrdinalIgnoreCase) ? "#D93A32" : "#087AE8";
    public string? BadgeText => IsDirectory ? null : EntryRow.GetFileBadge(Name)?.Text;
    public bool HasFileBadge => BadgeText is not null;
    public string? BadgeFill => IsDirectory ? null : EntryRow.GetFileBadge(Name)?.Fill;

    public CreateSourceRow(string fullPath)
    {
        FullPath = Path.GetFullPath(fullPath);
        IsDirectory = Directory.Exists(FullPath);
        if (IsDirectory)
        {
            ModifiedText = Directory.GetLastWriteTime(FullPath).ToString("yyyy-MM-dd HH:mm");
        }
        else
        {
            var info = new FileInfo(FullPath);
            FileSize=info.Length;
            ModifiedText = info.LastWriteTime.ToString("yyyy-MM-dd HH:mm");
        }
    }

    internal void SetScannedSize(long? bytes)
    {
        if (scannedSize == bytes) return;
        scannedSize = bytes;
        Changed(nameof(SizeText));
        Changed(nameof(SortSize));
    }
}
