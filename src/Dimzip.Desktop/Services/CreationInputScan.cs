using System.IO;

namespace Dimzip.Desktop.Services;

internal static class CreationInputScan
{
    internal static (long Bytes, long Items, Dictionary<string,long> Sizes) Measure(
        IEnumerable<string> paths, CancellationToken token)
    {
        long total=0; int count=0;
        var sizes=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
        foreach(var root in paths)
        {
            long rootBytes=0;
            var pending=new Stack<string>();
            pending.Push(root);
            while(pending.Count>0)
            {
                token.ThrowIfCancellationRequested();
                if(++count>100000) throw new IOException("크기 계산 항목 한도 초과");
                var path=pending.Pop();
                var attributes=File.GetAttributes(path);
                if((attributes & FileAttributes.ReparsePoint)!=0 && File.IsLink(path)) throw new IOException("링크 경로는 계산하지 않음");
                if((attributes & FileAttributes.Directory)!=0)
                {
                    foreach(var child in Directory.EnumerateFileSystemEntries(path))
                    {
                        token.ThrowIfCancellationRequested();
                        if(pending.Count>=100000) throw new IOException("크기 계산 항목 한도 초과");
                        pending.Push(child);
                    }
                }
                else rootBytes=checked(rootBytes+new FileInfo(path).Length);
            }
            sizes.Add(root,rootBytes);
            total=checked(total+rootBytes);
        }
        return (Bytes:total,Items:(long)count,Sizes:sizes);
    }
}
