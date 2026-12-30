using System.Collections.ObjectModel;
namespace Dimzip.Desktop.ViewModels;
public sealed class MainViewModel : Observable
{
    public ObservableCollection<CreateSourceRow> CreateSources { get; } = [];
    private ArchiveTabViewModel? active;
    public event Action<ArchiveTabViewModel?,ArchiveTabViewModel?>? ActiveSwitching;
    public ArchiveTabViewModel? Active { get=>active; set { if(active==value) return; ActiveSwitching?.Invoke(active,value); Set(ref active,value); Changed(nameof(HasArchive)); if(value==null && !Busy) Message="준비됨"; } }
    public bool HasArchive => Active is { IsCreateDraft: false, IsIncompleteSplit: false };
    private bool creatingArchive;
    public bool CreatingArchive { get=>creatingArchive; set=>Set(ref creatingArchive,value); }
    private bool busy;
    public bool Busy { get=>busy; set { Set(ref busy,value); Changed(nameof(Idle)); } }
    public bool Idle => !Busy;
    private string message="준비됨";
    public string Message { get=>message; set=>Set(ref message,value); }
    public ObservableCollection<string> Logs { get; } = [];
    public void Log(string text) { Message=text; Logs.Insert(0,$"{DateTime.Now:MM-dd HH:mm:ss}  {text}"); Dimzip.Core.OperationLog.Info("Main",text); }
}
