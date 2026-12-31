using System.Collections.ObjectModel;
using System.ComponentModel;
using System.IO;
using System.Windows;
using Dimzip.Core;
using Dimzip.Desktop.Services;
namespace Dimzip.Desktop.ViewModels;
public sealed class EntryRow(ArchiveItem item)
{
    public ArchiveItem Item { get; } = item;
    public string Name => Item.Name;
    public string Icon => Item.IsDirectory ? "\uE8B7" : Path.GetExtension(Name).ToLowerInvariant() switch { ".pdf" => "\uEA90", ".pptx" => "\uE8A5", ".xlsx" => "\uE9F9", _ => "\uE8A5" };
    public string IconColor => Item.IsDirectory ? "#F4B627" : Path.GetExtension(Name).ToLowerInvariant() switch { ".pdf" => "#D93A32", ".pptx" => "#D45B29", ".xlsx" => "#168350", _ => "#438ADE" };
    internal static (string Text, string Fill)? GetFileBadge(string name) => Path.GetExtension(name).ToLowerInvariant() switch
    {
        ".pdf" => ("PDF", "#E31424"),
        ".md" or ".markdown" => ("M↓", "#477FF0"),
        _ => null
    };
    public string? BadgeText => Item.IsDirectory ? null : GetFileBadge(Name)?.Text;
    public bool HasFileBadge => BadgeText is not null;
    public string? BadgeFill => Item.IsDirectory ? null : GetFileBadge(Name)?.Fill;
    public string Size => Item.IsDirectory ? "" : FormatSize(Item.Size);
    public string Packed => Item.IsDirectory ? "" : Item.CompressedSize is long size ? FormatSize(size) : "—";
    public string Modified => Item.Modified.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
    public string Status => Item.Integrity switch { IntegrityState.Passed => "✓  정상", IntegrityState.Failed => "!  오류", IntegrityState.Checking => "◌  검사 중", IntegrityState.Unknown => "?  확인 불가", _ => "○  미검사" };
    public string ListStatus => Item.Integrity==IntegrityState.NotChecked ? "" : Status;
    public string StatusColor => Item.Integrity switch { IntegrityState.Passed => "#12854A", IntegrityState.Failed => "#D43C3C", _ => "#7B889B" };
    public static string FormatSize(long size) => size >= 1073741824 ? $"{size / 1073741824d:0.0} GB" : size >= 1048576 ? $"{size / 1048576d:0.0} MB" : size >= 1024 ? $"{size / 1024d:0.0} KB" : $"{size} B";
}
public sealed class ArchiveFolderNode(string name, string path, ArchiveFolderNode? parent) : Observable
{
    public string Name { get; } = name;
    public string Path { get; } = path;
    internal ArchiveFolderNode? Parent { get; } = parent;
    public List<ArchiveFolderNode> Children { get; } = [];
    private bool isExpanded, isSelected;
    public bool IsExpanded { get => isExpanded; set => Set(ref isExpanded,value); }
    public bool IsSelected { get => isSelected; set => Set(ref isSelected,value); }
}
public sealed class ArchiveContentsNode(ArchiveItem item) : Observable
{
    public EntryRow Entry { get; } = new(item);
    public List<ArchiveContentsNode> Children { get; } = [];
    public long Size { get; private set; } = item.IsDirectory ? 0 : item.Size;
    public string SizeText => EntryRow.FormatSize(Size);
    public string Kind => Entry.Item.IsDirectory ? "폴더" : "파일";
    public Thickness Indent => new(Depth * 18, 0, 0, 0);
    private bool isExpanded;
    public bool IsExpanded { get => isExpanded; set => Set(ref isExpanded, value); }
    private int Depth { get; set; }

    public static IReadOnlyList<ArchiveContentsNode> FromItems(IEnumerable<ArchiveItem> items)
    {
        var roots = new List<ArchiveContentsNode>();
        var folders = new Dictionary<string, ArchiveContentsNode>(StringComparer.Ordinal);
        foreach (var item in items.OrderBy(x => x.FullName, StringComparer.Ordinal))
        {
            var path = item.FullName.TrimEnd('/');
            var split = path.LastIndexOf('/');
            var parent = split < 0 ? null : folders.TryGetValue(path[..split], out var folder) ? folder : null;
            var node = new ArchiveContentsNode(item) { Depth = parent is null ? 0 : parent.Depth + 1, IsExpanded = parent is null };
            if (parent is null) roots.Add(node);
            else parent.Children.Add(node);
            if (item.IsDirectory) folders.Add(path, node);
        }

        foreach (var node in folders.Values.OrderByDescending(x => x.Depth))
            node.Size = node.Children.Sum(child => child.Size);
        Sort(roots);
        foreach (var node in folders.Values) Sort(node.Children);
        return roots;
    }

    private static void Sort(List<ArchiveContentsNode> nodes) => nodes.Sort((left, right) =>
    {
        var byKind = right.Entry.Item.IsDirectory.CompareTo(left.Entry.Item.IsDirectory);
        return byKind != 0 ? byKind : StringComparer.CurrentCultureIgnoreCase.Compare(left.Entry.Name, right.Entry.Name);
    });
}
public sealed class ArchiveTabViewModel : Observable
{
    public required string FilePath { get; init; }
    public bool IsCreateDraft { get; init; }
    private ExtractSplitInfo? splitInfo;
    internal ExtractSplitInfo? SplitInfo
    {
        get => splitInfo;
        set
        {
            if (!Set(ref splitInfo, value)) return;
            Changed(nameof(HasSplitInfo)); Changed(nameof(IsIncompleteSplit));
            Changed(nameof(SplitTotalText)); Changed(nameof(SplitFoundText)); Changed(nameof(SplitMissingText)); Changed(nameof(SplitMissingFiles));
            Changed(nameof(ExtractSummary));
        }
    }
    public bool HasSplitInfo => SplitInfo is not null;
    public bool IsIncompleteSplit => SplitInfo?.HasMissing == true;
    public string? SplitTotalText => SplitInfo?.TotalText;
    public string? SplitFoundText => SplitInfo?.FoundText;
    public string? SplitMissingText => SplitInfo?.MissingText;
    public string? SplitMissingFiles => SplitInfo?.MissingFiles;
    public string ExtractSummary => SplitInfo?.SummaryText ?? FileSummary;
    internal string? DimzPassword { get; set; }
    internal DimzRecoveryKey? RecoveryCredential { get; set; }
    public bool CanAttachRecoveryKey => DimzPassword is not null;
    internal void ClearCredentials()
    {
        DimzPassword = null;
        RecoveryCredential?.Dispose();
        RecoveryCredential = null;
    }
    public CreateDraftState Draft { get; } = new();
    public string Title => IsCreateDraft ? "새 압축" : Path.GetFileName(FilePath);
    public bool IsSevenZip { get; set; }
    public bool CanModify => !IsSevenZip && !IsIncompleteSplit && Path.GetExtension(FilePath).Equals(".zip",StringComparison.OrdinalIgnoreCase)
        && !File.Exists(Path.ChangeExtension(FilePath,".z01"));
    private List<ArchiveItem> items = [];
    private Dictionary<string,ArchiveFolderNode> folders = new(StringComparer.Ordinal);
    private ArchiveFolderNode? selectedFolder;
    public List<ArchiveItem> Items
    {
        get => items;
        set
        {
            items=value;
            UpdateFolderTree();
            archiveContents=null;
            Changed(nameof(ArchiveContents));
        }
    }
    public IReadOnlyList<ArchiveFolderNode> FolderTree { get; private set; } = [];
    // The folder panel is only useful when the archive has folders.
    public bool HasFolders => folders.Count>1;
    private IReadOnlyList<ArchiveContentsNode>? archiveContents;
    public IReadOnlyList<ArchiveContentsNode> ArchiveContents => archiveContents ??= ArchiveContentsNode.FromItems(Items);
    public string ContentsCount => IsIncompleteSplit ? "" :
        $"({Items.Count:N0}개 항목, {EntryRow.FormatSize(Items.Where(item => !item.IsDirectory).Sum(item => item.Size))})";
    public bool IsSplitPart => FilePath.EndsWith(".zip.001",StringComparison.OrdinalIgnoreCase)
        || FilePath.EndsWith(".7z.001",StringComparison.OrdinalIgnoreCase)
        || System.Text.RegularExpressions.Regex.IsMatch(FilePath,@"\.part0*1\.rar$",System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    public bool IsStandardSplitZip => FilePath.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
        && (File.Exists(Path.ChangeExtension(FilePath, ".z01")) ||
            Dimzip.Desktop.Services.ExtractSplitInfo.ReadZipDiskCount(FilePath) is > 1);
    public string FileFormat => IsSevenZip && !IsSplitPart ? "7Z" : IsSplitPart
        ? FilePath.EndsWith(".zip.001",StringComparison.OrdinalIgnoreCase) ? "ZIP"
            : FilePath.EndsWith(".7z.001",StringComparison.OrdinalIgnoreCase) ? "7Z" : "RAR"
        : FilePath.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase) || FilePath.EndsWith(".tgz", StringComparison.OrdinalIgnoreCase)
            ? "TAR.GZ" : Path.GetExtension(FilePath).TrimStart('.').ToUpperInvariant();
    public string FileSummary => IsStandardSplitZip ? $"분할 ZIP · 마지막 조각 {EntryRow.FormatSize(FileLength)}"
        : IsSplitPart ? $"분할 {FileFormat} · 첫 조각 {EntryRow.FormatSize(FileLength)}"
        : $"{FileFormat} 파일 · {EntryRow.FormatSize(FileLength)}";
    public HashSet<string> SelectedPaths { get; } = [];
    public List<SortDescription> SortDescriptions { get; set; } = [];
    public DateTime LastWriteUtc { get; set; }
    public long FileLength { get; set; }
    public ObservableCollection<EntryRow> Rows { get; } = [];
    public event Action? RowsRefreshing;
    public event Action? RowsRefreshed;
    public List<string> History { get; } = [""];
    public int HistoryIndex { get; set; }
    private string folder="", search="";
    public string Folder { get => folder; set { if(Set(ref folder,value)) { UpdateSelectedFolder(); Refresh(); } } }
    public string Search { get => search; set { if(Set(ref search,value)) Refresh(); } }
    public string Breadcrumb => Title + (Folder.Length>0 ? "   ›   " + Folder.TrimEnd('/').Replace("/","   ›   ") : "");
    public string CountText
    {
        get
        {
            var directories=Items.Count(x=>x.IsDirectory);
            return $"파일 {Items.Count-directories:N0}개  ·  폴더 {directories:N0}개";
        }
    }
    public string OriginalText => "원본 " + EntryRow.FormatSize(Items.Where(x=>!x.IsDirectory).Sum(x=>x.Size));
    public string PackedText => Items.Any(x=>!x.IsDirectory && x.CompressedSize.HasValue) ? "압축 " + EntryRow.FormatSize(Items.Sum(x=>x.CompressedSize ?? 0)) : "압축 —";
    public string IntegrityText => Items.Any(x=>x.Integrity==IntegrityState.Checking) ? "무결성 검사 중" : Items.Any(x=>x.Integrity==IntegrityState.Failed) ? "무결성 검사 오류" : Items.Any(x=>x.Integrity==IntegrityState.Unknown) ? "무결성 확인 불가" : Items.Count>0 && Items.All(x=>x.Integrity==IntegrityState.Passed) ? "무결성 검사 통과" : "무결성 미검사";
    public void Navigate(string path) { if(path==Folder) return; History.RemoveRange(HistoryIndex+1,History.Count-HistoryIndex-1); History.Add(path); HistoryIndex=History.Count-1; Folder=path; }
    private void UpdateFolderTree()
    {
        var paths=items.Where(x=>x.IsDirectory).Select(x=>x.FullName.TrimEnd('/')+"/").Distinct(StringComparer.Ordinal).ToArray();
        if(folders.Count==paths.Length+1 && paths.All(folders.ContainsKey)) return;

        var root=new ArchiveFolderNode("압축 파일 내부","",null) { IsExpanded=true };
        var newFolders=new Dictionary<string,ArchiveFolderNode>(StringComparer.Ordinal) { [""]=root };
        foreach(var path in paths.OrderBy(x=>x,StringComparer.Ordinal))
        {
            var parent=newFolders.TryGetValue(Parent(path),out var parentNode) ? parentNode : root;
            var trimmed=path.TrimEnd('/');
            var name=trimmed[(trimmed.LastIndexOf('/')+1)..];
            var node=new ArchiveFolderNode(name,path,parent)
            {
                IsExpanded=folders.TryGetValue(path,out var previous) && previous.IsExpanded
            };
            newFolders.Add(path,node);
            parent.Children.Add(node);
        }
        folders=newFolders;
        FolderTree=[root];
        if(!folders.ContainsKey(Folder)) Navigate("");
        UpdateSelectedFolder();
        Changed(nameof(FolderTree)); Changed(nameof(HasFolders));
    }
    private void UpdateSelectedFolder()
    {
        folders.TryGetValue(Folder,out var next);
        if(next==selectedFolder) return;
        if(selectedFolder!=null) selectedFolder.IsSelected=false;
        selectedFolder=next;
        if(next==null) return;
        for(var ancestor=next.Parent; ancestor!=null; ancestor=ancestor.Parent) ancestor.IsExpanded=true;
        next.IsSelected=true;
    }
    public void Refresh()
    {
        RowsRefreshing?.Invoke();
        Rows.Clear();
        foreach(var item in Items.Where(x=> Search.Length>0 ? x.Name.IndexOf(Search,StringComparison.CurrentCultureIgnoreCase)>=0 : Parent(x.FullName)==Folder).OrderByDescending(x=>x.IsDirectory).ThenBy(x=>x.Name)) Rows.Add(new(item));
        Changed(nameof(Breadcrumb)); Changed(nameof(CountText)); Changed(nameof(OriginalText)); Changed(nameof(PackedText)); Changed(nameof(IntegrityText));
        Changed(nameof(ContentsCount)); Changed(nameof(FileSummary)); Changed(nameof(ExtractSummary));
        RowsRefreshed?.Invoke();
    }
    private static string Parent(string path) { var trim=path.TrimEnd('/'); var i=trim.LastIndexOf('/'); return i<0 ? "" : trim[..(i+1)]; }
}
