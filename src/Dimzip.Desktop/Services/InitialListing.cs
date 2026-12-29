using System.IO;
using Dimzip.Core;
using Dimzip.Desktop.ViewModels;
using SplitArchiveInfo = Dimzip.Desktop.Services.ExtractSplitInfo;
using static Dimzip.Desktop.Services.ExplorerArchiveOperation;

namespace Dimzip.Desktop.Services;

internal sealed class InitialListing : IDisposable
{
    public string Path { get; }
    public CancellationTokenSource Cancellation { get; } = new();
    public Task<(SplitArchiveInfo? Split, ArchiveTabViewModel? Tab)> Result { get; }

    public static InitialListing? Start(string[] args)
    {
        var path=args.Length==1 ? args[0] : args.Length==2 && IsCommand(args[0],OpenArchiveCommand) ? args[1] : null;
        if(path==null || !(path.EndsWith(".zip",StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith(".apk",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".7z",StringComparison.OrdinalIgnoreCase)) || !File.Exists(path)) return null;
        return new InitialListing(System.IO.Path.GetFullPath(path));
    }

    private InitialListing(string path)
    {
        Path=path;
        var token=Cancellation.Token;
        Result=Task.Run(async () =>
        {
            var before=new FileInfo(path);
            before.Refresh();
            var split=SplitArchiveInfo.Read(path,token);
            if(split?.HasMissing==true) return (split,(ArchiveTabViewModel?)null);
            var document=await new ArchiveService().OpenAsync(path,token).ConfigureAwait(false);
            var after=new FileInfo(path);
            if(before.Length!=after.Length || before.LastWriteTimeUtc!=after.LastWriteTimeUtc)
                throw new IOException("목록을 읽는 동안 원본이 변경되었습니다. 다시 열어 주세요.");
            // Prepare unbound rows before handing ownership to the UI thread.
            var tab=new ArchiveTabViewModel
            {
                FilePath=path, IsSevenZip=document.IsSevenZip, Items=document.Items.ToList(),
                FileLength=after.Length, LastWriteUtc=after.LastWriteTimeUtc, SplitInfo=split
            };
            token.ThrowIfCancellationRequested();
            tab.Refresh();
            return (split,tab);
        },token);
    }
    public void Dispose() => Cancellation.Dispose();
}
