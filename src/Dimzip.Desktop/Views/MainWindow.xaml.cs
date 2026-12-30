using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Dimzip.Core;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.ViewModels;
using Microsoft.Win32;
using SplitArchiveInfo = Dimzip.Desktop.Services.ExtractSplitInfo;
using static Dimzip.Desktop.Services.ExplorerArchiveOperation;
namespace Dimzip.Desktop.Views;
public partial class MainWindow : Window
{
    private readonly MainViewModel vm = new();
    private readonly ArchiveService engine = new();
    private string? rarExecutable=ArchiveService.FindRarExecutable();
    private string? rarExecutablePath;
    private readonly RecoveryKeyStore? recoveryKeys;
    private RecoveryKeyInfo? defaultRecoveryKey;
    private string? defaultRecoveryKeyId => defaultRecoveryKey?.Id;
    private int registeredKeyCount;
    private bool recoveryConfigurationUnavailable;
    private CancellationTokenSource? cancellation;
    private HashSet<string> createExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".7z", ".dimz", ".tar", ".tar.gz" };
    private HashSet<string> extractExtensions = new(StringComparer.OrdinalIgnoreCase) { ".zip", ".apk", ".zip.001", ".7z", ".7z.001", ".dimz", ".tar", ".tar.gz", ".tgz", ".rar", ".gz", ".bz2", ".xz", ".zst", ".zstd" };
    private ArchiveTabViewModel? openingInBrowser;
    private ArchiveTabViewModel? createTab;
    private string? completedOutput;
    private string? completedRequestedOutput;
    private bool createRunning;
    private string[] completedInputs=[];
    private bool hideDefaultAppsNotice;
    private ArchiveCompressionLevel completedLevel;
    private long completedSplitSizeBytes;
    private bool restoringDraft;
    private bool updatingSourceChecks;
    private readonly HashSet<CreateSourceRow> observedCreateSources=[];
    private CancellationTokenSource? scanCancellation;
    private Task scanTask=Task.CompletedTask;
    private string[] scanInputPaths=[];
    private long? scannedBytes;
    private long? scannedItems;
    private string scanState="입력 대기";
    private readonly bool persistSettings;
    private readonly Func<string?> selectArchiveFile;
    private readonly Func<string?>? archiveFilePickerOverride;
    private string StatePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Dimzip","settings.json");
    public MainWindow() : this(true) { }
    public MainWindow(bool persistSettings, RecoveryKeyStore? recoveryKeyStore=null, Func<string?>? archiveFilePicker=null, string[]? startupArgs=null)
    {
        this.persistSettings=persistSettings;
        var args=startupArgs ?? (persistSettings ? Environment.GetCommandLineArgs().Skip(1).ToArray() : Array.Empty<string>());
        var preload=args.Length>0 ? (Application.Current as App)?.TakeStartupListing(args) : null;
        archiveFilePickerOverride=archiveFilePicker;
        selectArchiveFile=archiveFilePicker ?? SelectArchiveFile;
        recoveryKeys=recoveryKeyStore ?? (persistSettings ? new RecoveryKeyStore() : null);
        InitializeComponent(); DataContext=vm;
        if(rarExecutable!=null) createExtensions.Add(".rar");
        ApplyCreateExtensions();
        UpdateCompressionLevels(SelectedCreateExtension());
        UpdateSplitSizeAvailability();
        RefreshRecoveryDefault();
        vm.PropertyChanged+=(_,e)=> {
            if(e.PropertyName is nameof(MainViewModel.Busy) or nameof(MainViewModel.Active)) UpdateExtractWorkspaceInputs();
        };
        StateChanged += (_, _) => UpdateWindowFramePadding();
        SizeChanged += (_, _) => { UpdateWindowFramePadding(); UpdateWorkspaceDensity(); };
        LocationChanged += (_, _) => UpdateWindowFramePadding();
        DpiChanged += (_, _) =>
        {
            UpdateWindowFramePadding();
            UpdatePathPreview(CreateOutputInput,CreateOutputPreview);
            UpdatePathPreview(ExtractPathInput,ExtractPathPreview);
        };
        vm.CreateSources.CollectionChanged+=(_,e)=> {
            if(e.Action==System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
            {
                foreach(var row in observedCreateSources) row.PropertyChanged-=CreateSourceChanged;
                observedCreateSources.Clear();
            }
            if(e.OldItems!=null)
                foreach(CreateSourceRow row in e.OldItems)
                {
                    row.PropertyChanged-=CreateSourceChanged;
                    observedCreateSources.Remove(row);
                }
            if(e.NewItems!=null)
                foreach(CreateSourceRow row in e.NewItems)
                {
                    row.PropertyChanged+=CreateSourceChanged;
                    observedCreateSources.Add(row);
                }
            if(!restoringDraft && !updatingSourceChecks) ScheduleCreateScan();
        };
        if(persistSettings) LoadSettings();
        vm.ActiveSwitching+=(oldTab,newTab)=> {
            if(InlineExtractPanel!=null) { InlineExtractPanel.Visibility=Visibility.Collapsed; inlineExtractResult=null; }
            if(oldTab?.IsCreateDraft==true) scanCancellation?.Cancel();
            if(oldTab is { IsCreateDraft: false }) oldTab.ClearCredentials();
            createTab=newTab?.IsCreateDraft==true ? newTab : null;
            vm.CreatingArchive=createTab!=null;
            if(createTab!=null) RestoreDraft(createTab);
            else ClearCreateEncryption();
            if(oldTab is { IsCreateDraft:false }) { CaptureSelection(oldTab); oldTab.SortDescriptions=CollectionViewSource.GetDefaultView(oldTab.Rows).SortDescriptions.ToList(); }
            var browser=newTab!=null && newTab==openingInBrowser;
            ArchiveExplorerPanel.Visibility=browser ? Visibility.Visible : Visibility.Collapsed;
            CreateExplorerPanel.Visibility=newTab?.IsCreateDraft==true ? Visibility.Visible : Visibility.Collapsed;
            ExtractWorkspacePanel.Visibility=!browser && newTab is { IsCreateDraft:false } ? Visibility.Visible : Visibility.Collapsed;
            if(newTab is { IsCreateDraft:false }) PrepareExtractWorkspace(newTab);
            Dispatcher.BeginInvoke(async ()=> {
                if(newTab==null || newTab.IsCreateDraft || newTab.IsIncompleteSplit || vm.Active!=newTab) return;
                if(HasChanged(newTab)) { newTab.Items=newTab.Items.Select(x=>x with { Integrity=IntegrityState.NotChecked }).ToList(); newTab.Refresh(); if(!vm.Busy) await Run("외부 변경 새로 고침",token=>Reload(newTab,token)); }
                var view=CollectionViewSource.GetDefaultView(newTab.Rows);
                using(view.DeferRefresh()) { view.SortDescriptions.Clear(); foreach(var sort in newTab.SortDescriptions) view.SortDescriptions.Add(sort); }
                foreach(var column in FileGrid.Columns) column.SortDirection=newTab.SortDescriptions.FirstOrDefault(x=>x.PropertyName==column.SortMemberPath) is var description && description.PropertyName!=null ? description.Direction : null;
                RestoreSelection(newTab);
            });
        };
        Activated+=async (_,_)=> { if(!vm.Busy && vm.Active is { IsCreateDraft:false, IsIncompleteSplit:false } tab && HasChanged(tab)) await Run("외부 변경 새로 고침",token=>Reload(tab,token)); };
        Loaded += async (_,_) => {
            UpdateWindowFramePadding();
            if(preload!=null)
            {
                var listing=preload;
                preload=null;
                using(listing) await OpenFromExplorerAsync(listing.Path,true,listing);
            }
            else if(args is ["--extension-settings"])
                await Dispatcher.InvokeAsync(ShowSettings);
            else if(args.Length>0) await ProcessArgumentsAsync(args);
            else await Dispatcher.InvokeAsync(OfferDefaultAppsAtStartup,DispatcherPriority.ApplicationIdle);
        };
    }

    private void UpdateWorkspaceDensity()
    {
        WindowFrame.Tag = "Compact";
        CreateExplorerPanel.Tag = "Compact";
        ExtractWorkspacePanel.Tag = "Compact";
        UpdateCreateHeaderLayout();
    }

    // The buttons move below the heading whenever the two do not fit on one line. A fixed window width
    // cannot tell: the room depends on the panel split, the item count badge and the display scale.
    private void UpdateCreateHeaderLayout()
    {
        // The heading row keeps its full width and is cut off by the card, so the card's inner width is the real limit.
        var body = (FrameworkElement)CreateSourcesHeader.Parent;
        var room = CreateSourcesPanel.ActualWidth - CreateSourcesPanel.Padding.Left - CreateSourcesPanel.Padding.Right
            - CreateSourcesPanel.BorderThickness.Left - CreateSourcesPanel.BorderThickness.Right
            - body.Margin.Left - body.Margin.Right - CreateSourcesHeader.Margin.Left - CreateSourcesHeader.Margin.Right;
        if (room <= 0) return;
        var needed = CreateSourcesTitle.DesiredSize.Width + CreateSourceActions.DesiredSize.Width;
        var tag = needed > room ? "Narrow" : null;
        if (!Equals(CreateSourcesPanel.Tag, tag)) CreateSourcesPanel.Tag = tag;
    }
    private void CreateSourcesHeader_SizeChanged(object sender, SizeChangedEventArgs e) => UpdateCreateHeaderLayout();

    private void UpdateWindowFramePadding()
    {
        var padding = default(Thickness);
        if (WindowState == WindowState.Maximized && PresentationSource.FromVisual(this) is HwndSource source)
            padding = MaximizedWindowFrame.GetWorkAreaPadding(source);

        if (WindowFrame.Padding != padding)
            WindowFrame.Padding = padding;
    }

    private void AttachTab(ArchiveTabViewModel tab)
    {
        tab.RowsRefreshing+=()=> { if(vm.Active==tab) CaptureSelection(tab); };
        tab.RowsRefreshed+=()=>Dispatcher.BeginInvoke(()=> { if(vm.Active==tab) RestoreSelection(tab); });
    }
    private void CaptureSelection(ArchiveTabViewModel tab)
    {
        foreach(var row in tab.Rows) tab.SelectedPaths.Remove(row.Item.FullName);
        foreach(EntryRow row in FileGrid.SelectedItems) tab.SelectedPaths.Add(row.Item.FullName);
    }
    private void RestoreSelection(ArchiveTabViewModel tab)
    { foreach(var row in tab.Rows.Where(x=>tab.SelectedPaths.Contains(x.Item.FullName))) if(!FileGrid.SelectedItems.Contains(row)) FileGrid.SelectedItems.Add(row); }
    private void Info(string message,string title="DIMZip") => MessageBox.Show(this,message,title,MessageBoxButton.OK,MessageBoxImage.Information);
    private async Task Run(string label,Func<CancellationToken,Task> action,Func<string>? completionMessage=null,Action<string>? showError=null)
    {
        if(vm.Busy) return;
        vm.Busy=true; UpdateCreateSelectionUi(); cancellation=new(); vm.Log(label+" 중…");
        try { await action(cancellation.Token); vm.Log(completionMessage?.Invoke() ?? label+" 완료"); }
        catch(OperationCanceledException) { vm.Log(label+" 취소됨"); }
        catch(Exception ex)
        {
            vm.Log(label+" 실패: "+ex.Message); OperationLog.Error("Main",label+" 실패",ex);
            if(showError is null) Info(ex.Message,label+" 실패");
            else showError(ex.Message);
        }
        finally
        {
            cancellation.Dispose();
            cancellation=null;
            vm.Busy=false;
            UpdateCreateSelectionUi();
            if(closeAfterOpening)
            {
                closeAfterOpening=false;
                _ = Dispatcher.BeginInvoke(new Action(Close));
            }
        }
    }
    private async Task Open(string path, InitialListing? initial=null, bool showList=false)
    {
        if(vm.Busy) return;
        var full=Path.GetFullPath(path);
        if(vm.Active is { IsCreateDraft:false, HasSplitInfo:false } active && string.Equals(active.FilePath,full,StringComparison.OrdinalIgnoreCase) && !HasChanged(active))
        {
            ShowExtractWorkspace();
            return;
        }
        if(!ConfirmLeaveDraft()) return;
        await Run("압축 파일 열기",async token=>
        {
            string? password=null;
            DimzRecoveryKey? recoveryKey=null;
            try
            {
                OpeningLabel.Text="압축 파일을 여는 중…  "+Path.GetFileName(full);
                OpeningCancel.IsEnabled=true;
                OpeningBanner.Visibility=Visibility.Visible;
                using var registration=initial==null ? default : token.Register(initial.Cancellation.Cancel);
                var prepared=initial==null ? default : await initial.Result;
                var splitInfo=initial==null ? await Task.Run(()=>SplitArchiveInfo.Read(full,token),token) : prepared.Split;
                token.ThrowIfCancellationRequested();
                if(splitInfo?.HasMissing==true)
                {
                    ShowIncompleteSplit(full,splitInfo);
                    return;
                }
                if(ArchiveExtension(full)==".dimz" && await Task.Run(()=>engine.IsEncryptedDimz(full),token))
                {
                    var recoveryId=await Task.Run(()=>engine.GetDimzRecoveryKeyId(full),token);
                    var prompt=new ArchivePasswordWindow(Path.GetFileName(full),recoveryId) { Owner=this };
                    if(prompt.ShowDialog()!=true) throw new OperationCanceledException(token);
                    if(prompt.OpenWithRecovery)
                    {
                        recoveryKey=SelectRecoveryCredential(recoveryId!);
                        if(recoveryKey is null) throw new OperationCanceledException(token);
                    }
                    else password=prompt.TakePassword();
                }
                var tab=prepared.Tab;
                if(tab==null)
                {
                    var document=recoveryKey is not null
                        ? await engine.OpenDimzWithRecoveryAsync(full,recoveryKey,token)
                        : password is not null ? await engine.OpenEncryptedDimzAsync(full,password,token) : await engine.OpenAsync(full,token);
                    token.ThrowIfCancellationRequested();
                    tab=new ArchiveTabViewModel { FilePath=full, IsSevenZip=document.IsSevenZip, Items=document.Items.ToList(), DimzPassword=password, RecoveryCredential=recoveryKey, SplitInfo=splitInfo };
                    Stamp(tab);
                    tab.Refresh();
                }
                else if(HasChanged(tab)) throw new IOException("목록을 읽는 동안 원본이 변경되었습니다. 다시 열어 주세요.");
                AttachTab(tab);
                openingInBrowser=showList ? tab : null;
                try { ActivateExtractTab(tab); }
                finally { openingInBrowser=null; }
                recoveryKey=null;
                SaveSettings();
            }
            finally { OpeningBanner.Visibility=Visibility.Collapsed; recoveryKey?.Dispose(); }
        },completionMessage:()=>vm.Active?.IsIncompleteSplit==true ? "누락된 분할 파일이 있습니다." : "압축 파일 열기 완료",
          showError:message=>new ArchiveOpenErrorWindow(message) { Owner=this }.ShowDialog());
    }
    private DimzRecoveryKey? SelectRecoveryCredential(string id)
    {
        try
        {
            if(recoveryKeys?.List().Any(key=>string.Equals(key.Id,id,StringComparison.Ordinal))==true)
                return recoveryKeys.Load(id);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException)
        {
            Info("등록된 복구키를 읽지 못했습니다. 백업한 복구키를 이번 작업에 사용할 수 있습니다.","복구키 열기");
        }
        var key=RecoveryKeyManagerWindow.PromptForOneTimeKey(this);
        if(key is null || string.Equals(key.Id,id,StringComparison.Ordinal)) return key;
        key.Dispose();
        throw new InvalidDataException("이 DIMZ에 등록된 복구키와 일치하지 않습니다.");
    }
    public Task OpenArchiveAsync(string path)=>Open(path);
    private async void Open_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || selectArchiveFile() is not { } path) return;
        await Open(path);
    }
    private async void ExtractSplitFind_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || vm.Active is not { IsIncompleteSplit:true } tab) return;
        var path=archiveFilePickerOverride is null ? SelectSplitArchiveFile(tab) : archiveFilePickerOverride();
        if(path is null) return;
        if(tab.SplitInfo!.Missing.Contains(Path.GetFileName(path),StringComparer.OrdinalIgnoreCase))
        {
            var first=Path.Combine(Path.GetDirectoryName(path)!,tab.Title);
            if(!File.Exists(first))
            {
                SetExtractionStatus(true,"분할 파일을 한 폴더에 모은 다음 첫 조각을 선택해 주세요.","");
                return;
            }
            path=first;
        }
        else if(!string.Equals(Path.GetFileName(path),tab.Title,StringComparison.OrdinalIgnoreCase))
        {
            SetExtractionStatus(true,"현재 압축 파일의 첫 조각 또는 누락된 조각을 선택해 주세요.","");
            return;
        }
        await Open(path);
    }
    private string? SelectSplitArchiveFile(ArchiveTabViewModel tab)
    {
        var missingExtensions=tab.SplitInfo!.Missing.Select(Path.GetExtension).Distinct(StringComparer.OrdinalIgnoreCase).Take(20);
        var patterns=string.Join(";",missingExtensions.Select(ext=>"*"+ext).Append("*"+ArchiveExtension(tab.FilePath)));
        var dialog=new OpenFileDialog
        {
            Title="분할 파일 또는 첫 조각 선택",
            InitialDirectory=Path.GetDirectoryName(tab.FilePath),
            Filter=$"분할 파일|{patterns}|모든 파일|*.*"
        };
        return dialog.ShowDialog(this)==true ? dialog.FileName : null;
    }
    private string? SelectArchiveFile()
    {
        var patterns=string.Join(";",extractExtensions.OrderBy(x=>x).Select(x=>"*"+x));
        var dialog=new OpenFileDialog { Title="압축을 풀 파일 선택",Filter=$"선택한 압축 파일|{patterns}|모든 파일|*.*" };
        return dialog.ShowDialog(this)==true ? dialog.FileName : null;
    }
    private ArchiveTabViewModel? RealTab()
    {
        var tab=vm.Active;
        if(tab is null || tab.IsCreateDraft || tab.IsIncompleteSplit) { Info("먼저 압축 파일을 열어 주세요."); return null; }
        return tab;
    }
    private async Task Reload(ArchiveTabViewModel tab,CancellationToken token)
    {
        tab.Items=tab.Items.Select(x=>x with { Integrity=IntegrityState.NotChecked }).ToList();
        tab.Refresh();
        var document=tab.RecoveryCredential is { } recoveryKey
            ? await engine.OpenDimzWithRecoveryAsync(tab.FilePath,recoveryKey,token)
            : tab.DimzPassword is string password
                ? await engine.OpenEncryptedDimzAsync(tab.FilePath,password,token)
                : await engine.OpenAsync(tab.FilePath,token);
        tab.IsSevenZip=document.IsSevenZip;
        tab.Items=document.Items.ToList();
        Stamp(tab);
        tab.Refresh();
    }
    private static bool HasChanged(ArchiveTabViewModel tab) { var info=new FileInfo(tab.FilePath); return !info.Exists || info.LastWriteTimeUtc!=tab.LastWriteUtc || info.Length!=tab.FileLength; }
    private static void Stamp(ArchiveTabViewModel tab) { var info=new FileInfo(tab.FilePath); tab.LastWriteUtc=info.LastWriteTimeUtc; tab.FileLength=info.Length; }
    private void Create_Click(object sender,RoutedEventArgs e)=>StartCreate([]);
    private void RecoveryManager_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || recoveryKeys is null) return;
        var previous=defaultRecoveryKeyId;
        var optedOut=previous!=null && CreateRecoveryCheck.IsChecked!=true;
        new RecoveryKeyManagerWindow(recoveryKeys) { Owner=this }.ShowDialog();
        RefreshRecoveryDefault();
        if(optedOut && previous==defaultRecoveryKeyId) CreateRecoveryCheck.IsChecked=false;
    }
    private void RefreshRecoveryDefault()
    {
        try
        {
            var keys=recoveryKeys?.List() ?? Array.Empty<RecoveryKeyInfo>();
            registeredKeyCount=keys.Count;
            defaultRecoveryKey=keys.SingleOrDefault(key=>key.IsDefault);
            recoveryConfigurationUnavailable=false;
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException)
        {
            defaultRecoveryKey=null;
            recoveryConfigurationUnavailable=true;
        }
        UpdateRecoveryControls();
    }
    private void UpdateRecoveryControls()
    {
        if(CreateRecoveryStatus is null) return;
        CreateRecoveryCheck.IsEnabled=CreateEncryptToggle.IsChecked==true && defaultRecoveryKey!=null;
        CreateRecoveryCheck.IsChecked=CreateRecoveryCheck.IsEnabled;
        UpdateRecoveryStatus();
    }
    private void UpdateRecoveryStatus()
    {
        if(CreateRecoveryStatus==null) return;
        CreateRecoveryStatus.Text=recoveryConfigurationUnavailable ? "키 확인 실패 · 관리" :
            defaultRecoveryKey is { } key
                ? (CreateRecoveryCheck.IsChecked==true ? "자동 적용 · " : "사용 안 함 · ")+key.Alias
                : registeredKeyCount==0 ? "복구키 등록" : $"등록 {registeredKeyCount}개 · 기본 키 선택";
        CreateManageRecoveryButton.ToolTip=defaultRecoveryKey is { } current
            ? $"기본 키 · {current.Alias}\n{current.Id}\n복구키 관리"
            : "복구키 관리에서 새 암호화 DIMZ에 사용할 기본 키를 선택하세요.";
    }
    private async void CopyWithRecovery_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || vm.Active is not { DimzPassword: { } password } tab || recoveryKeys is null) return;
        RefreshRecoveryDefault();
        if(defaultRecoveryKeyId is not string keyId)
        {
            Info("복구키 관리에서 기본 복구키를 설정한 뒤 다시 선택해 주세요.","복구키 적용");
            return;
        }
        var save=new SaveFileDialog
        {
            Title="복구키를 적용한 DIMZ 복사본 저장",
            Filter="DIMZ 압축|*.dimz", DefaultExt=".dimz", AddExtension=true,
            InitialDirectory=Path.GetDirectoryName(tab.FilePath),
            FileName=Path.GetFileNameWithoutExtension(tab.FilePath)+" (복구 가능).dimz",
            OverwritePrompt=false
        };
        if(save.ShowDialog(this)!=true) return;
        await Run("복구키 적용",async token=>
        {
            using var key=recoveryKeys.Load(keyId);
            await engine.CopyEncryptedDimzWithRecoveryAsync(tab.FilePath,save.FileName,password,key,token);
        },()=>"복구키 적용 완료 · 원본을 유지하고 복사본을 저장했습니다.");
    }
    private void StartEncryptedCreate_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        if(vm.Active?.IsCreateDraft!=true) StartCreate([]);
        CreateEncryptionShortcut_Click(sender,e);
    }
    private void StartSplitCreate_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        var format=createExtensions.Contains(".7z") ? 1 : createExtensions.Contains(".zip") ? 0 : -1;
        if(format<0) { Info("설정에서 ZIP 또는 7Z 압축 형식을 활성화해 주세요."); return; }
        StartCreate([]);
        if(vm.Active?.IsCreateDraft!=true) return;
        CreateFormatCombo.SelectedIndex=format;
        CreateSplitSize.SelectedIndex=1;
        CreateSplitCustom.Clear();
        CreateSplitSize.Focus();
    }
    private void CreateWorkspace_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        if(vm.Active?.IsCreateDraft!=true) StartCreate([]);
        else CreateEncryptToggle.IsChecked=false;
    }
    private void CreateEncryptionShortcut_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || vm.Active?.IsCreateDraft!=true) return;
        CreateFormatCombo.SelectedIndex=2;
        CreateEncryptToggle.IsChecked=true;
        CreateEncryptionPanel.BringIntoView();
        CreatePassword.Focus();
    }
    private void QuickFormat_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button button || button.Tag is not string extension) return;
        StartCreate([]);
        if(vm.Active?.IsCreateDraft!=true) return;
        CreateFormatCombo.SelectedIndex=extension==".7z" ? 1 : 0;
    }
    private void Help_Click(object sender,RoutedEventArgs e)=>ShowProgramInformation();
    private void StartCreate(IEnumerable<string> paths,string? outputPath=null)
    {
        if(vm.Busy || !ConfirmLeaveDraft()) return;
        var previous=createTab;
        createTab=null;
        ShowCreateExplorer(paths,outputPath);
        if(createTab==null) createTab=previous;
    }
    public async Task ProcessArgumentsAsync(IEnumerable<string> arguments)
    {
        var args=arguments.ToArray();
        if(args.Length>0 && args[0].Equals("--create",StringComparison.OrdinalIgnoreCase))
        {
            if(vm.Busy) return;
            try
            {
                var inputs=args.Skip(1).Select(Path.GetFullPath).ToArray();
                var missing=inputs.Where(path=>!File.Exists(path) && !Directory.Exists(path)).ToArray();
                if(missing.Length>0)
                {
                    Info("전달된 항목을 찾을 수 없어 입력을 중단했습니다. 원본 위치를 확인해 주세요.\n"+string.Join("\n",missing));
                    return;
                }
                StartCreate(inputs,inputs.Length==0 ? null : SuggestExplorerCreateOutput(inputs));
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                Info("압축 파일 저장 경로를 만들 수 없습니다. 선택한 항목의 위치를 확인해 주세요.\n"+ex.Message,"압축 입력 오류");
            }
            return;
        }
        if(args.Length>0 && IsCommand(args[0],CreateCommand))
        {
            if(args.Length!=3 || args[1] is not (".zip" or ".7z")) { Info("탐색기 압축 명령의 형식 또는 입력 경로가 올바르지 않습니다."); return; }
            string input,output;
            try
            {
                input=Path.GetFullPath(args[2]);
                if(!File.Exists(input) && !Directory.Exists(input)) { Info("압축할 파일이나 폴더를 찾을 수 없습니다. 원본 위치를 확인해 주세요."); return; }
                output=QuickCreateOutputPath(input,args[1]);
            }
            catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            { Info("압축 파일 저장 경로를 만들 수 없습니다. 선택한 항목의 위치를 확인해 주세요.\n"+ex.Message,"압축 입력 오류"); return; }
            ShowCreateExplorer([input],output);
            await CreateSelectedSourcesAsync();
            return;
        }
        if(args.Length>0 && (IsCommand(args[0],ExtractSettingsCommand) || IsCommand(args[0],OpenArchiveCommand)))
        {
            if(args.Length!=2 || !File.Exists(args[1]))
            {
                Info("선택한 압축 파일을 찾을 수 없습니다.");
                return;
            }
            await OpenFromExplorerAsync(args[1], IsCommand(args[0],OpenArchiveCommand));
            return;
        }
        var archives=args.Where(File.Exists).ToArray();
        if(archives.Length>1) { Info("압축 파일은 한 번에 하나씩 열어 주세요."); return; }
        if(archives.Length==1) await OpenFromExplorerAsync(archives[0], true);
    }
    private static string SuggestExplorerCreateOutput(string[] inputs)
    {
        var first=FrameworkCompat.TrimEndingDirectorySeparator(inputs[0]);
        var directories=inputs.Where(Directory.Exists)
            .Select(path=>path.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar)+Path.DirectorySeparatorChar)
            .ToArray();
        var parent=Path.GetDirectoryName(first);
        // Nested selections can also be passed on the command line. Keep the destination outside every source folder.
        while(parent is { } candidate && directories.Any(source=>(candidate.TrimEnd(Path.DirectorySeparatorChar)+Path.DirectorySeparatorChar)
            .StartsWith(source,StringComparison.OrdinalIgnoreCase)))
            parent=Path.GetDirectoryName(parent);
        if(parent is null) return "";

        var name=Directory.Exists(first) ? Path.GetFileName(first) : Path.GetFileNameWithoutExtension(first);
        if(string.IsNullOrWhiteSpace(name) || !IsValidWindowsName(name+".zip")) name="새 압축";
        var output=Path.Combine(parent,name+".zip");
        for(var suffix=2; inputs.Contains(output,StringComparer.OrdinalIgnoreCase); suffix++)
            output=Path.Combine(parent,$"{name} ({suffix}).zip");
        return output;
    }
    private async Task OpenFromExplorerAsync(string path, bool showList, InitialListing? initial=null)
    {
        await Open(path,initial,showList);
        if(showList && vm.Active is { IsCreateDraft:false, IsIncompleteSplit:false } opened
            && string.Equals(opened.FilePath,Path.GetFullPath(path),StringComparison.OrdinalIgnoreCase))
            ShowArchiveExplorer();
    }
    public void ShowCreateExplorer(IEnumerable<string> inputPaths,string? outputPath=null)
    {
        try { ShowCreateExplorerCore(inputPaths,outputPath); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        { Info("선택 항목을 읽을 수 없습니다. 입력과 저장 경로를 확인해 주세요.\n"+ex.Message,"압축 입력 오류"); }
    }
    private void ShowCreateExplorerCore(IEnumerable<string> inputPaths,string? outputPath)
    {
        if(vm.Busy) return;
        var paths=inputPaths.ToArray();
        var missing=paths.Where(x=>!File.Exists(x) && !Directory.Exists(x)).ToArray();
        if(missing.Length>0) { Info("전달된 항목을 찾을 수 없어 입력을 중단했습니다. 원본 위치를 확인해 주세요.\n"+string.Join("\n",missing)); return; }
        var rows=paths.Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase).Select(x=>new CreateSourceRow(x)).ToArray();
        var startingDraft=createTab==null;
        if(startingDraft)
        {
            var tab=new ArchiveTabViewModel { FilePath="",IsCreateDraft=true };
            tab.Draft.OutputPath=outputPath ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"새 압축.zip");
            AttachTab(tab);
            vm.Active=tab;
            vm.CreatingArchive=true;
        }
        if(rows.Length>0 && vm.CreateSources.Count==0 && outputPath==null && ExtractFolderName(Path.GetFileName(CreateOutputInput.Text))=="새 압축")
        {
            var first=rows[0];
            var suggested=first.IsDirectory ? first.Name : Path.GetFileNameWithoutExtension(first.Name);
            var directory=Path.GetDirectoryName(CreateOutputInput.Text);
            if(directory!=null && IsValidWindowsName(suggested+SelectedCreateExtension()) && !string.IsNullOrWhiteSpace(suggested))
                CreateOutputInput.Text=Path.Combine(directory,suggested+SelectedCreateExtension());
        }
        if(rows.Length>0)
        {
            var knownPaths=vm.CreateSources.Select(x=>x.FullPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
            updatingSourceChecks=true;
            try
            {
                foreach(var row in rows)
                    if(knownPaths.Add(row.FullPath)) vm.CreateSources.Add(row);
            }
            finally { updatingSourceChecks=false; }
            ScheduleCreateScan();
        }
        if(outputPath!=null)
        {
            CreateFormatCombo.SelectedIndex=ArchiveExtension(outputPath) switch { ".7z"=>1,".dimz"=>2,".tar"=>3,".tar.gz"=>4,_=>0 };
            if(outputPath.Length==0) CreateOutputInput.Clear();
            else SetCreateOutputPath(outputPath);
        }
        vm.Active=createTab;
        ArchiveExplorerPanel.Visibility=Visibility.Collapsed;
        CreateExplorerPanel.Visibility=Visibility.Visible;
        UpdateCreateSelectionUi();
        if(startingDraft)
        {
            CreateListAddFileButton.Focus();
            if (vm.CreateSources.Count>0) CreateFileGrid.ScrollIntoView(vm.CreateSources[0]);
        }
    }
    private void RestoreDraft(ArchiveTabViewModel tab)
    {
        CreateSettingsScroll.ScrollToTop();
        restoringDraft=true;
        try
        {
            ClearCreateEncryption();
            RefreshRecoveryDefault();
            vm.CreateSources.Clear();
            foreach(var row in tab.Draft.Sources) vm.CreateSources.Add(row);
            CreateFormatCombo.SelectedIndex=tab.Draft.FormatIndex;
            if(CreateLevelCombo.IsEnabled) CreateLevelCombo.SelectedValue=tab.Draft.Level;
            CreateSplitSize.SelectedIndex=0;
            CreateSplitCustom.Clear();
            SetCreateOutputPath(tab.Draft.OutputPath);
            CreateProgressText.Text=tab.Draft.Status;
            completedOutput=null;
            completedInputs=[];
            ShowCreateResult(completedOutput!=null);
            OpenCreateResultButton.IsEnabled=completedOutput!=null;
            UpdateSplitSizeAvailability();
        }
        finally { restoringDraft=false; }
        ScheduleCreateScan();
        UpdateCreateSelectionUi();
    }
    private void UpdateCreateSelectionUi()
    {
        var included=vm.CreateSources.Count(row=>row.IsIncluded);
        if(CreateSummaryCount!=null) CreateSummaryCount.Text=$"{vm.CreateSources.Count:N0}개";
        if(CreateSummaryTotalCount!=null) CreateSummaryTotalCount.Text=$"총 {vm.CreateSources.Count:N0}개 항목";
        if(CreateSummarySize!=null) CreateSummarySize.Text=vm.CreateSources.Count==0 ? "원본 크기 —" : scannedBytes is long bytes ? EntryRow.FormatSize(bytes) : scanState.StartsWith("크기 확인 불가",StringComparison.Ordinal) ? "원본 확인 불가" : "원본 크기 계산 중";
        if(CreateOptionsPanel!=null) CreateOptionsPanel.IsEnabled=!vm.Busy;
        if(CreateSourceActions!=null) { CreateSourceActions.IsEnabled=!vm.Busy; Dispatcher.BeginInvoke(new Action(UpdateCreateHeaderLayout),DispatcherPriority.Loaded); }
        if(CreateFileGrid!=null) CreateFileGrid.IsEnabled=!vm.Busy;
        if(ToolbarRemoveSourceButton!=null) ToolbarRemoveSourceButton.IsEnabled=!vm.Busy && included>0;
        if(CreateAllSources!=null)
        {
            CreateAllSources.IsChecked=included==0 ? false : included==vm.CreateSources.Count ? true : null;
            CreateAllSources.IsEnabled=!vm.Busy && vm.CreateSources.Count>0;
        }
        if(CreateArchiveButton!=null)
            CreateArchiveButton.IsEnabled=included>0 && !vm.Busy && CanCreateExtension(SelectedCreateExtension()) && CreateOutputPath.Length>0;
    }
    private void CreateSourceChanged(object? sender,PropertyChangedEventArgs e)
    {
        if(e.PropertyName==nameof(CreateSourceRow.IsIncluded) && !restoringDraft && !updatingSourceChecks)
            ScheduleCreateScan();
    }
    private void CreateAllSources_Click(object sender,RoutedEventArgs e)
    {
        var include=vm.CreateSources.Any(row=>!row.IsIncluded);
        updatingSourceChecks=true;
        try { foreach(var row in vm.CreateSources) row.IsIncluded=include; }
        finally { updatingSourceChecks=false; }
        ScheduleCreateScan();
    }
    private void ScheduleCreateScan()
    {
        scanCancellation?.Cancel();
        var source=new CancellationTokenSource();
        scanCancellation=source;
        var paths=vm.CreateSources.Where(x=>x.IsIncluded).Select(x=>x.FullPath).ToArray();
        scanInputPaths=paths;
        scannedBytes=null;
        scannedItems=null;
        scanState=paths.Length==0 ? "입력 대기" : "입력 스캔 · 총 크기 계산 중";
        UpdateCreateSelectionUi();
        scanTask=ScanCreateSourcesAsync(paths,source);
    }
    private async Task ScanCreateSourcesAsync(string[] paths,CancellationTokenSource source)
    {
        try
        {
            var bytes=await Task.Run(()=> {
                long total=0; int count=0;
                var sizes=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);
                foreach(var root in paths)
                {
                    long rootBytes=0;
                    var pending=new Stack<string>();
                    pending.Push(root);
                    while(pending.Count>0)
                    {
                        source.Token.ThrowIfCancellationRequested();
                        if(++count>100000) throw new IOException("크기 계산 항목 한도 초과");
                        var path=pending.Pop();
                        var attributes=File.GetAttributes(path);
                        if((attributes & FileAttributes.ReparsePoint)!=0 && File.IsLink(path)) throw new IOException("링크 경로는 계산하지 않음");
                        if((attributes & FileAttributes.Directory)!=0)
                        {
                            foreach(var child in Directory.EnumerateFileSystemEntries(path))
                            {
                                source.Token.ThrowIfCancellationRequested();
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
            },source.Token);
            if(scanCancellation!=source) return;
            scannedBytes=bytes.Bytes;
            scannedItems=bytes.Items;
            scanState="총 "+EntryRow.FormatSize(scannedBytes.Value);
            foreach(var row in vm.CreateSources)
                if(bytes.Sizes.TryGetValue(row.FullPath,out var rootBytes)) row.SetScannedSize(rootBytes);
        }
        catch(OperationCanceledException) { return; }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or OverflowException)
        {
            if(scanCancellation!=source) return;
            scanState="크기 확인 불가 · "+ex.Message;
            foreach(var row in vm.CreateSources.Where(x=>x.IsIncluded)) row.SetScannedSize(null);
        }
        finally { if(scanCancellation==source) { scanCancellation=null; UpdateCreateSelectionUi(); } source.Dispose(); }
    }
    private void AddCreateFiles_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        var input=new OpenFileDialog { Title="압축할 파일 선택",Multiselect=true,CheckFileExists=true };
        if(input.ShowDialog(this)==true) ShowCreateExplorer(input.FileNames);
    }
    private void AddCreateFolder_Click(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog { Title="압축할 폴더 선택",Multiselect=true };
        if(vm.Busy || dialog.ShowDialog(this)!=true) return;
        ShowCreateExplorer(dialog.FolderNames);
    }
    private void RemoveCreateFiles_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        updatingSourceChecks=true;
        try { foreach(var row in vm.CreateSources.Where(x=>x.IsIncluded).ToArray()) vm.CreateSources.Remove(row); }
        finally { updatingSourceChecks=false; }
        ScheduleCreateScan();
    }
    private string CreateOutputPath => GetCreateOutputPath(out _);
    private string GetCreateOutputPath(out string hint)
    {
        hint="압축 파일을 저장할 전체 경로를 입력하세요.";
        var input=CreateOutputInput?.Text.Trim() ?? "";
        if(!FrameworkCompat.IsPathFullyQualified(input)) return "";
        try
        {
            var filename=Path.GetFileName(input);
            hint="Windows에서 사용할 수 있는 파일 이름을 입력하세요.";
            if(!IsValidWindowsName(filename) || string.IsNullOrWhiteSpace(Path.GetFileNameWithoutExtension(filename))) return "";
            hint="압축 형식에 맞는 확장자를 입력하세요.";
            if(ArchiveExtension(input)!=SelectedCreateExtension()) return "";
            var path=Path.GetFullPath(input);
            hint="";
            return path;
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or NotSupportedException) { return ""; }
    }
    private void SetCreateOutputPath(string path)
    {
        CreateOutputInput.Text=string.IsNullOrEmpty(Path.GetExtension(path)) ? path+SelectedCreateExtension() : path;
    }
    private void CreateDestination_Changed(object sender,TextChangedEventArgs e)
    {
        if(CreateDestinationHint==null) return;
        UpdatePathPreview(CreateOutputInput,CreateOutputPreview);
        GetCreateOutputPath(out var hint);
        CreateDestinationHint.Text=hint;
        CreateDestinationHint.Visibility=hint.Length==0 ? Visibility.Collapsed : Visibility.Visible;
        UpdateCreateSelectionUi();
    }
    private void CreateOutputPreview_SizeChanged(object sender,SizeChangedEventArgs e) => UpdatePathPreview(CreateOutputInput,CreateOutputPreview);
    private static void UpdatePathPreview(TextBox? input,TextBlock? preview)
    {
        if(input is null || preview is null) return;
        var path=input.Text.Trim();
        var width=preview.ActualWidth;
        if(width<=0 || path.Length==0)
        {
            preview.Text=path;
            return;
        }

        var typeface=new Typeface(preview.FontFamily,preview.FontStyle,preview.FontWeight,preview.FontStretch);
        var pixelsPerDip=VisualTreeHelper.GetDpi(preview).PixelsPerDip;
        bool Fits(string text) => new FormattedText(text,CultureInfo.CurrentUICulture,FlowDirection.LeftToRight,
            typeface,preview.FontSize,Brushes.Black,pixelsPerDip).WidthIncludingTrailingWhitespace<=width;

        preview.Text=ShortenPathPreview(path,Fits);
    }
    private static string ShortenPathPreview(string path,Func<string,bool> fits)
    {
        if(fits(path)) return path;

        const string ellipsis="…";
        var separator=Path.DirectorySeparatorChar.ToString();
        var root=Path.GetPathRoot(path) ?? "";
        var leafPath=FrameworkCompat.TrimEndingDirectorySeparator(path);
        var fileName=Path.GetFileName(leafPath);
        if(fileName.Length==0) return path;

        var directory=Path.GetDirectoryName(leafPath) ?? "";
        var rootSeparator=root.Length>0 && FrameworkCompat.IsPathFullyQualified(path) && !FrameworkCompat.EndsInDirectorySeparator(root) ? separator : "";
        var prefix=root+rootSeparator;
        var parentName=Path.GetFileName(directory);
        if(!string.IsNullOrEmpty(parentName))
        {
            prefix+=ellipsis+separator;
            var withParent=prefix+parentName+separator+fileName;
            if(fits(withParent)) return withParent;
        }
        if(fits(prefix+fileName)) return prefix+fileName;
        if(fits(fileName)) return fileName;

        var extension=fileName.EndsWith(".tar.gz",StringComparison.OrdinalIgnoreCase) ? fileName[^7..] : Path.GetExtension(fileName);
        var stem=fileName[..(fileName.Length-extension.Length)];
        var suffix=ellipsis+extension;
        if(!fits(prefix+suffix)) prefix="";
        if(!fits(prefix+suffix)) return fileName;

        var characters=StringInfo.ParseCombiningCharacters(stem);
        var low=0;
        var high=characters.Length;
        while(low<high)
        {
            var count=(low+high+1)/2;
            var end=count==characters.Length ? stem.Length : characters[count];
            if(fits(prefix+stem[..end]+suffix)) low=count;
            else high=count-1;
        }
        var endIndex=low==characters.Length ? stem.Length : characters[low];
        return prefix+stem[..endIndex]+suffix;
    }
    private static string ArchiveExtension(string path)
    {
        if(path.EndsWith(".tar.gz",StringComparison.OrdinalIgnoreCase) || path.EndsWith(".tgz",StringComparison.OrdinalIgnoreCase)) return ".tar.gz";
        return Path.GetExtension(path).ToLowerInvariant();
    }
    private static string DisplayArchiveExtension(string path) => path.EndsWith(".tar.gz",StringComparison.OrdinalIgnoreCase)
        ? ".tar.gz" : path.EndsWith(".zip.001",StringComparison.OrdinalIgnoreCase) ? ".zip.001"
        : path.EndsWith(".7z.001",StringComparison.OrdinalIgnoreCase) ? ".7z.001"
        : Path.GetExtension(path).ToLowerInvariant();
    private bool TrySelectedSplitSizeBytes(out long size)
    {
        size=0;
        if(CreateSplitSize.SelectedIndex!=3)
            return long.TryParse((CreateSplitSize.SelectedItem as ComboBoxItem)?.Tag as string,
                System.Globalization.NumberStyles.None,System.Globalization.CultureInfo.InvariantCulture,out size);
        var custom=CreateSplitCustom.Text.Trim();
        if(!long.TryParse(custom,System.Globalization.NumberStyles.None,
                System.Globalization.CultureInfo.InvariantCulture,out var megabytes) || megabytes is < 1 or > 65_536)
            return false;
        size=checked(megabytes*1024*1024);
        return true;
    }
    private void CreateSplitPreset_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(CreateSplitToggle!=null) CreateSplitToggle.IsChecked=((ComboBox)sender).SelectedIndex>0;
        if(CreateSplitCustom==null || e.AddedItems.Count==0) return;
        if(CreateSplitSize.SelectedIndex==3)
            Dispatcher.BeginInvoke(() => CreateSplitCustom.Focus(),DispatcherPriority.Input);
        else CreateSplitCustom.Clear();
    }
    private void CreateSplitToggle_Changed(object sender,RoutedEventArgs e)
    {
        if(CreateSplitSize==null) return;
        if(CreateSplitToggle.IsChecked==true && CreateSplitSize.SelectedIndex<=0) CreateSplitSize.SelectedIndex=1;
        else if(CreateSplitToggle.IsChecked!=true && CreateSplitSize.SelectedIndex>0) CreateSplitSize.SelectedIndex=0;
    }
    private void UpdateSplitSizeAvailability()
    {
        if(CreateSplitSize==null || CreateSplitCustom==null || CreateFormatCombo==null) return;
        var extension=SelectedCreateExtension();
        var enabled=extension is ".zip" or ".7z" || extension==".rar" && rarExecutable!=null;
        CreateSplitToggle.IsEnabled=enabled && extension!=".rar";
        CreateNoSplitOption.IsEnabled=extension!=".rar";
        CreateSplitSize.IsEnabled=enabled;
        CreateSplitCustom.IsEnabled=enabled;
        if(!enabled) { CreateSplitSize.SelectedIndex=0; CreateSplitCustom.Clear(); }
        else if(extension==".rar" && CreateSplitSize.SelectedIndex==0 && string.IsNullOrWhiteSpace(CreateSplitCustom.Text))
            CreateSplitSize.SelectedIndex=1;
        CreateSplitToggle.IsChecked=CreateSplitSize.SelectedIndex>0;
    }
    private static string FormatElapsed(TimeSpan elapsed) => elapsed.TotalHours>=1
        ? $"{(int)elapsed.TotalHours}시간 {elapsed.Minutes}분 {elapsed.Seconds}초"
        : elapsed.TotalMinutes>=1 ? $"{(int)elapsed.TotalMinutes}분 {elapsed.Seconds}초"
        : $"{Math.Max(0.1,elapsed.TotalSeconds):F1}초";
    private string SelectedCreateExtension() => (CreateFormatCombo?.SelectedItem as ListBoxItem)?.Tag as string ?? ".zip";
    private ArchiveCompressionLevel SelectedCompressionLevel =>
        CreateLevelCombo.SelectedValue is ArchiveCompressionLevel level ? level : ArchiveCompressionLevel.Balanced;

    private void UpdateCompressionLevels(string extension)
    {
        var options = CompressionLevelOptions.ForFormat(extension);
        CreateLevelCombo.ItemsSource = options.Choices;
        CreateLevelCombo.SelectedValue = ArchiveCompressionLevel.Balanced;
        CreateLevelCombo.IsEnabled = options.Choices.Count > 1;
        CreateLevelCombo.ToolTip = options.HelpText;
    }

    private void ClearCreateEncryption()
    {
        if(CreateEncryptToggle!=null) CreateEncryptToggle.IsChecked=false;
        CreatePassword?.Clear();
        HideCreatePassword();
    }
    private void CreateRecoverySelection_Changed(object sender,RoutedEventArgs e)=>UpdateRecoveryStatus();
    private bool syncingCreatePassword;
    private void HideCreatePassword()
    {
        if(CreatePasswordReveal!=null) CreatePasswordReveal.IsChecked=false;
        CreatePasswordVisible?.Clear();
    }
    private void CreatePasswordReveal_Changed(object sender,RoutedEventArgs e)
    {
        if(CreatePasswordVisible==null || CreatePassword==null) return;
        syncingCreatePassword=true;
        try
        {
            var reveal=CreatePasswordReveal.IsChecked==true;
            CreatePasswordVisible.Text=reveal ? CreatePassword.Password : string.Empty;
            CreatePasswordVisible.Visibility=reveal ? Visibility.Visible : Visibility.Collapsed;
            CreatePassword.Visibility=reveal ? Visibility.Collapsed : Visibility.Visible;
            CreatePasswordReveal.ToolTip=reveal ? "암호 숨기기" : "암호 표시";
        }
        finally { syncingCreatePassword=false; }
    }
    private void CreatePasswordVisible_Changed(object sender,TextChangedEventArgs e)
    {
        if(!syncingCreatePassword && CreatePasswordReveal?.IsChecked==true)
            CreatePassword.Password=CreatePasswordVisible.Text;
    }
    private void CreateEncryption_Changed(object sender,RoutedEventArgs e)
    {
        if(CreateFormatCombo==null) return;
        if(ReferenceEquals(sender,CreateEncryptToggle))
        {
            if(CreateEncryptToggle.IsChecked!=true)
            {
                CreatePassword?.Clear();
                HideCreatePassword();
            }
            UpdateRecoveryControls();
        }
    }
    private void CreateFormat_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(CreateOutputInput==null || CreateLevelCombo==null) return;
        UpdateSplitSizeAvailability();
        var extension=SelectedCreateExtension();
        UpdateCreateOtherFormatSelection();
        UpdateCompressionLevels(extension);
        if(extension!=".dimz") ClearCreateEncryption();
        if(!restoringDraft)
        {
            var current=CreateOutputInput.Text.Trim();
            if(current.Length>0 && !FrameworkCompat.EndsInDirectorySeparator(current))
            {
                var previous=ArchiveExtension(current);
                var suffixLength=current.EndsWith(".tar.gz",StringComparison.OrdinalIgnoreCase) ? 7 : Path.GetExtension(current).Length;
                CreateOutputInput.Text=previous==extension ? current : current[..(current.Length-suffixLength)]+extension;
            }
            CreateDestination_Changed(CreateFormatCombo,null!);
        }
    }
    private void CreateOtherFormats_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return;
        CreateOtherFormatMenu.PlacementTarget=CreateOtherFormatButton;
        CreateOtherFormatMenu.IsOpen=true;
    }
    private void CreateOtherFormat_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || sender is not MenuItem { Tag: string extension } || !CanCreateExtension(extension)) return;
        CreateFormatCombo.SelectedItem=CreateFormatCombo.Items.OfType<ListBoxItem>().Single(item=>Equals(item.Tag,extension));
    }
    private void UpdateCreateOtherFormatSelection()
    {
        if(CreateOtherFormatButton==null) return;
        var item=CreateFormatCombo.SelectedItem as ListBoxItem;
        var other=item?.Visibility==Visibility.Collapsed;
        CreateOtherFormatButton.Content=other ? $"{item!.Content} ▾" : "기타 형식 ▾";
        CreateOtherFormatButton.Tag=other && CanCreateExtension(SelectedCreateExtension()) ? "Selected" : null;
        foreach(var option in CreateOtherFormatMenu.Items.OfType<MenuItem>())
            option.IsChecked=other && Equals(option.Tag,item!.Tag);
    }
    private void BrowseCreateOutput_Click(object sender,RoutedEventArgs e)
    {
        var extension=SelectedCreateExtension();
        var dialog=new SaveFileDialog { Title="압축 파일 저장 위치 선택",DefaultExt=extension,Filter=$"{extension[1..].ToUpperInvariant()}|*{extension}",OverwritePrompt=false };
        var input=CreateOutputInput.Text.Trim();
        var folder=Path.GetDirectoryName(input) ?? "";
        var filename=Path.GetFileName(input);
        if(Directory.Exists(folder)) dialog.InitialDirectory=folder;
        if(IsValidWindowsName(filename)) dialog.FileName=filename;
        if(dialog.ShowDialog(this)==true) CreateOutputInput.Text=dialog.FileName;
    }
    private async void CreateArchiveFromExplorer_Click(object sender,RoutedEventArgs e)
    {
        await CreateSelectedSourcesAsync();
    }
    public async Task CreateSelectedSourcesAsync()
    {
        if(vm.Busy) return;
        var selected=vm.CreateSources.Where(x=>x.IsIncluded).ToArray();
        if(selected.Length==0) return;
        var output=CreateOutputPath;
        if(output.Length==0) { CreateOutputInput.Focus(); return; }
        if(!createExtensions.Contains(SelectedCreateExtension())) { Info("설정에서 선택한 압축 확장자를 사용해 주세요."); return; }
        if(!ArchiveExtension(output).Equals(SelectedCreateExtension(),StringComparison.OrdinalIgnoreCase)) { Info("선택한 압축 형식과 저장 파일 확장자를 일치시켜 주세요."); return; }
        if(!TrySelectedSplitSizeBytes(out var splitSizeBytes))
        {
            Info("분할 크기는 1~65,536 사이의 정수로 입력해 주세요. 단위는 MB입니다.");
            CreateSplitCustom.Focus();
            return;
        }
        if(ArchiveExtension(output)==".rar" && rarExecutable==null) { Info("RAR 분할 압축에는 사용자가 설치한 WinRAR의 Rar.exe가 필요합니다."); return; }
        if(ArchiveExtension(output)==".rar" && splitSizeBytes==0) { Info("RAR은 분할 크기를 선택해 주세요."); return; }
        if(splitSizeBytes>0 && ArchiveExtension(output) is not (".zip" or ".7z" or ".rar")) { Info("분할 압축 생성은 ZIP, 7Z, RAR에서만 지원합니다."); return; }
        if(selected.Any(x=>!File.Exists(x.FullPath) && !Directory.Exists(x.FullPath))) { Info("선택한 항목 중 찾을 수 없는 파일이 있습니다. 목록에서 제거한 뒤 다시 선택해 주세요."); return; }
        if(File.Exists(output)) { Info("같은 이름의 파일이 있습니다. 기존 파일을 보호하기 위해 다른 저장 위치를 선택해 주세요."); return; }
        try { _=Path.GetFullPath(output); }
        catch(Exception ex) when(ex is ArgumentException or NotSupportedException or PathTooLongException) { Info("압축 파일 저장 경로를 확인해 주세요."); return; }
        string? password=null;
        var useRecovery=CreateRecoveryCheck.IsChecked==true;
        if(CreateEncryptToggle.IsChecked==true)
        {
            password=CreatePassword.Password;
            if(password.Length<8 || string.IsNullOrWhiteSpace(password))
            {
                Info("DIMZ 암호는 8자 이상 입력해 주세요.");
                if(CreatePasswordReveal.IsChecked==true) CreatePasswordVisible.Focus();
                else CreatePassword.Focus();
                return;
            }
            var selectedKeyId=defaultRecoveryKeyId;
            RefreshRecoveryDefault();
            CreateRecoveryCheck.IsChecked=useRecovery && defaultRecoveryKey!=null;
            if(useRecovery && (recoveryConfigurationUnavailable || selectedKeyId==null || selectedKeyId!=defaultRecoveryKeyId))
            {
                Info(recoveryConfigurationUnavailable ? "복구키 설정을 읽지 못했습니다." : "기본 복구키가 변경되었습니다. 사용할 키를 다시 확인해 주세요.");
                return;
            }
        }
        DimzRecoveryKey? recoveryKey=null;
        try
        {
            if(password is not null && useRecovery && defaultRecoveryKeyId is { } keyId && recoveryKeys is not null)
                recoveryKey=recoveryKeys.Load(keyId);
            await CreateArchiveAsync(output,selected.Select(x=>x.FullPath).ToArray(),password,recoveryKey,splitSizeBytes);
        }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or InvalidDataException)
        {
            Info("기본 복구키를 사용할 수 없습니다. 복구키 관리에서 확인해 주세요.\n"+ex.Message);
        }
        finally { recoveryKey?.Dispose(); }
    }
    public async Task CreateArchiveAsync(string output,IEnumerable<string> inputs,string? password=null,DimzRecoveryKey? recoveryKey=null,long splitSizeBytes=0)
    {
        if(vm.Busy) return;
        if(recoveryKey is not null && password is null) throw new ArgumentException("복구키로 보호하려면 비밀번호가 필요합니다.",nameof(password));
        if(splitSizeBytes>0 && (password is not null || ArchiveExtension(output) is not (".zip" or ".7z" or ".rar")))
            throw new NotSupportedException("분할 압축 생성은 ZIP, 7Z, RAR에서만 지원합니다.");
        var snapshot=inputs.ToArray();
        var owner=createTab;
        var created=false;
        createRunning=true;
        completedOutput=null;
        completedRequestedOutput=null;
        if(owner!=null) owner.Draft.CompletedOutput=null;
        CreateProgressText.Text="압축 중 · 완료 전 전체 재해제·SHA-256 및 목록 검증을 수행합니다.";
        ShowCreateResult(false);
        var level=SelectedCompressionLevel;
        vm.Busy=true;
        UpdateCreateSelectionUi();
        cancellation=new();
        vm.Log("압축 만들기 중…");
        var dialog=new CreationProgressWindow(this,output,()=> { cancellation?.Cancel(); scanCancellation?.Cancel(); });
        dialog.Show();
        IsEnabled=false;
        dialog.Closed+=(_,_)=> { IsEnabled=true; Activate(); };
        var progress=new Progress<ArchiveCreationProgress>(value=> {
            if(!createRunning) return;
            dialog.Update(value);
            var text=value.Phase==ArchiveOperationPhase.Verifying ? "검증 중 · 전체 재해제·SHA-256·파일 및 폴더 목록 대조" : "압축 중 · 검증 전 임시 파일 작성";
            if(owner!=null) owner.Draft.Status=text;
            if(owner==null || vm.Active==owner) CreateProgressText.Text=text;
            vm.Message=text;
        });
        try
        {
            var inputScan=scanTask;
            if(!scanInputPaths.SequenceEqual(snapshot,StringComparer.OrdinalIgnoreCase))
            {
                scanCancellation?.Cancel();
                var source=new CancellationTokenSource();
                scanCancellation=source;
                scanInputPaths=snapshot;
                scannedBytes=null;
                scannedItems=null;
                scanState="입력 스캔 · 총 크기 계산 중";
                inputScan=ScanCreateSourcesAsync(snapshot,source);
                scanTask=inputScan;
            }
            await FrameworkCompat.WaitAsync(inputScan, cancellation.Token);
            if(scannedBytes is not long totalBytes || scannedItems is not long totalItems || totalItems<1)
                throw new InvalidDataException("압축 전 입력 크기를 확인하지 못해 예상 시간을 계산할 수 없습니다.\n"+scanState);
            dialog.SetInitialEstimate(CreationProgressWindow.EstimateTotalSeconds(ArchiveExtension(output),level,totalBytes,totalItems),totalBytes,totalItems,ArchiveExtension(output),level);
            await Dispatcher.Yield(DispatcherPriority.Render);
            cancellation.Token.ThrowIfCancellationRequested();
            dialog.StartOperation();
            var publishedOutput=output;
            if(splitSizeBytes>0 && ArchiveExtension(output)==".rar")
                publishedOutput=await engine.CreateSplitRarAsync(output,snapshot,splitSizeBytes,level,cancellation.Token,rarExecutable);
            else if(splitSizeBytes>0) publishedOutput=await engine.CreateSplitAsync(output,snapshot,splitSizeBytes,level,cancellation.Token,null,progress);
            else if(password is null) await engine.CreateAsync(output,snapshot,level,cancellation.Token,null,progress);
            else if(recoveryKey is null) await engine.CreateEncryptedDimzAsync(output,snapshot,password,level,cancellation.Token,null,progress);
            else await engine.CreateEncryptedDimzWithRecoveryAsync(output,snapshot,password,recoveryKey,level,cancellation.Token,null,progress);
            created=true;
            vm.Log("압축 만들기 완료");
            dialog.Finish("압축을 완료했습니다", "전체 재해제와 원본 대조를 통과했습니다.",()=>Open(publishedOutput));
            completedRequestedOutput=Path.GetFullPath(output);
            completedOutput=Path.GetFullPath(publishedOutput);
        }
        catch(OperationCanceledException)
        {
            vm.Log("압축 만들기 취소됨");
            dialog.Finish("압축이 취소되었습니다", "입력과 설정을 유지했습니다.");
        }
        catch(Exception ex)
        {
            vm.Log("압축 만들기 실패: "+ex.Message); OperationLog.Error("Main","압축 만들기 실패",ex);
            dialog.Finish("압축을 완료하지 못했습니다", ex.Message);
        }
        finally
        {
            cancellation.Dispose();
            cancellation=null;
            vm.Busy=false;
            UpdateCreateSelectionUi();
        }
        createRunning=false;
        var status=created ? "완료 · 전체 재해제 검증을 통과했습니다." : "실패 또는 취소 · 입력과 설정을 유지했습니다.";
        if(owner!=null)
        {
            owner.Draft.Status=status;
            if(created) owner.Draft.CompletedOutput=completedOutput;
        }
        if(owner==null || vm.Active==owner)
        {
            CreateProgressText.Text=status;
            if(created)
            {
                CreatePassword.Clear();
                HideCreatePassword();
                completedInputs=snapshot;
                completedLevel=level;
                completedSplitSizeBytes=splitSizeBytes;
                ShowCreateResult(true);
                OpenCreateResultButton.IsEnabled=true;
            }
        }
    }
    public Task ExtractArchiveAsync(ArchiveTabViewModel tab,string destination,IEnumerable<string>? selected=null)
        =>Run("압축 풀기",token=>tab.RecoveryCredential is { } recoveryKey
            ? engine.ExtractDimzWithRecoveryAsync(tab.FilePath,destination,recoveryKey,selected,false,token)
            : tab.DimzPassword is string password
                ? engine.ExtractEncryptedDimzAsync(tab.FilePath,destination,password,selected,false,token)
                : engine.ExtractAsync(tab.FilePath,destination,selected,false,token),()=>$"압축 풀기 완료 · {destination}");
    public Task AddFilesAsync(ArchiveTabViewModel tab,IEnumerable<string> files)
        =>Run("파일 추가",async token=> { await engine.AddAsync(tab.FilePath,files,token); await Reload(tab,token); });
    public Task DeleteEntriesAsync(ArchiveTabViewModel tab,IEnumerable<string> paths)
        =>Run("파일 삭제",async token=> { await engine.DeleteAsync(tab.FilePath,paths,token); await Reload(tab,token); });
    private string? inlineExtractResult;
    private string? workspaceExtractResult;
    private string workspaceExtractResultSummary="";
    private string defaultExtractWorkspacePath="";
    private string customExtractWorkspacePath="";
    private ScrollViewer? extractContentsScroll;
    private void ExtractContentsTree_Loaded(object sender, RoutedEventArgs e)
    {
        ExtractContentsTree.ApplyTemplate();
        extractContentsScroll = FindVisualChild<ScrollViewer>(ExtractContentsTree);
        if (extractContentsScroll is not null)
        {
            ExtractContentsHeader.SetBinding(WidthProperty,
                new Binding(nameof(ScrollViewer.ViewportWidth)) { Source = extractContentsScroll });
        }
    }
    private void ShowExtractWorkspace()
    {
        ArchiveExplorerPanel.Visibility=Visibility.Collapsed;
        ExtractWorkspacePanel.Visibility=Visibility.Visible;
    }
    private void ArchiveDetails_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || !vm.HasArchive) return;
        ShowArchiveExplorer();
    }
    private void ShowArchiveExplorer()
    {
        ExtractWorkspacePanel.Visibility=Visibility.Collapsed;
        ArchiveExplorerPanel.Visibility=Visibility.Visible;
        FileGrid.Focus();
    }
    private void PrepareExtractWorkspace(ArchiveTabViewModel tab)
    {
        extractContentsScroll?.ScrollToTop();
        ExtractOptionsScroll.ScrollToTop();
        defaultExtractWorkspacePath=Path.Combine(Path.GetDirectoryName(tab.FilePath)!,ExtractFolderName(tab.Title));
        customExtractWorkspacePath=defaultExtractWorkspacePath;
        ExtractWorkspaceSameLocation.IsChecked=true;
        ExtractPathInput.Text=defaultExtractWorkspacePath;
        ExtractWorkspaceStatus.Text=""; ExtractWorkspaceStatus.Foreground=(Brush)FindResource("Muted");
        ExtractWorkspaceStatus.ToolTip=null;
        workspaceExtractResult=null;
        workspaceExtractResultSummary="";
        ExtractWorkspaceShowDetails.Visibility=Visibility.Collapsed;
        ExtractWorkspaceOpenResult.Visibility=Visibility.Collapsed;
    }
    private void ShowIncompleteSplit(string path,SplitArchiveInfo splitInfo)
    {
        var incomplete=new ArchiveTabViewModel { FilePath=path, SplitInfo=splitInfo };
        Stamp(incomplete);
        ActivateExtractTab(incomplete);
    }
    private void ActivateExtractTab(ArchiveTabViewModel tab)
    {
        var keepDestination=vm.Active is { IsCreateDraft:false } active &&
            (active.IsIncompleteSplit || tab.IsIncompleteSplit) &&
            string.Equals(tab.FilePath,active.FilePath,StringComparison.OrdinalIgnoreCase) && ExtractWorkspaceSameLocation.IsChecked==false;
        var destination=ExtractPathInput.Text;
        vm.Active=tab;
        if(keepDestination)
        {
            ExtractWorkspaceSameLocation.IsChecked=false;
            ExtractPathInput.Text=destination;
        }
    }
    private async Task RefreshExtractArchiveAsync(ArchiveTabViewModel tab)
    {
        if(tab.IsIncompleteSplit)
        {
            await Open(tab.FilePath);
            return;
        }
        await Run("새로 고침",async token=>
        {
            if(tab.HasSplitInfo)
            {
                var splitInfo=await Task.Run(()=>SplitArchiveInfo.Read(tab.FilePath,token),token);
                token.ThrowIfCancellationRequested();
                if(splitInfo?.HasMissing==true)
                {
                    ShowIncompleteSplit(tab.FilePath,splitInfo);
                    return;
                }
                if(splitInfo is not null) tab.SplitInfo=splitInfo;
            }
            await Reload(tab,token);
        },completionMessage:()=>vm.Active?.IsIncompleteSplit==true ? "누락된 분할 파일이 있습니다." : "새로 고침 완료");
    }
    private void ExtractWorkspaceSameLocation_Changed(object sender,RoutedEventArgs e)
    {
        if(ExtractPathInput==null) return;
        ExtractPathInput.Text=ExtractWorkspaceSameLocation.IsChecked==true ? defaultExtractWorkspacePath : customExtractWorkspacePath;
    }
    private void ExtractWorkspacePath_Changed(object sender,TextChangedEventArgs e)
    {
        if(ExtractWorkspaceSameLocation?.IsChecked==false) customExtractWorkspacePath=ExtractPathInput.Text;
        UpdatePathPreview(ExtractPathInput,ExtractPathPreview);
        UpdateExtractWorkspaceInputs();
    }
    private void ExtractPathPreview_SizeChanged(object sender,SizeChangedEventArgs e) => UpdatePathPreview(ExtractPathInput,ExtractPathPreview);
    private string? GetExtractWorkspacePath()
    {
        try
        {
            var input=FrameworkCompat.TrimEndingDirectorySeparator(ExtractPathInput.Text.Trim());
            if(!FrameworkCompat.IsPathFullyQualified(input)) return null;
            if(!IsValidWindowsName(Path.GetFileName(input))) return null;
            var full=Path.GetFullPath(input);
            return string.IsNullOrEmpty(Path.GetDirectoryName(full)) ? null : full;
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }
    private void UpdateExtractWorkspaceInputs()
    {
        if(ExtractWorkspaceStart==null) return;
        var valid=GetExtractWorkspacePath()!=null;
        ExtractWorkspaceStart.IsEnabled=!vm.Busy && vm.HasArchive && valid;
        ExtractWorkspacePathError.Text="풀기 위치의 전체 경로와 폴더 이름을 확인하세요.";
        ExtractWorkspacePathError.Visibility=valid ? Visibility.Collapsed : Visibility.Visible;
    }
    private void ExtractWorkspaceBrowse_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || vm.Active is not { IsCreateDraft:false } tab) return;
        var picker=new OpenFolderDialog { Title="새 폴더를 만들 저장 위치 선택" };
        var current=GetExtractWorkspacePath();
        var parent=current==null ? Path.GetDirectoryName(tab.FilePath) : Path.GetDirectoryName(current);
        if(parent!=null && Directory.Exists(parent)) picker.InitialDirectory=parent;
        if(picker.ShowDialog(this)!=true) return;
        ExtractWorkspaceSameLocation.IsChecked=false;
        ExtractPathInput.Text=Path.Combine(picker.FolderName,current==null ? ExtractFolderName(tab.Title) : Path.GetFileName(current));
    }
    private async void ExtractWorkspaceStart_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || vm.Active is not { IsCreateDraft:false, IsIncompleteSplit:false } tab || GetExtractWorkspacePath() is not { } path) return;
        if(HasChanged(tab))
        {
            await Open(tab.FilePath);
            if(vm.Active is { IsCreateDraft:false })
                SetExtractionStatus(true,"압축 파일이 변경되었습니다. 목록과 풀기 위치를 확인한 뒤 다시 시작하세요.","");
            return;
        }
        await ExtractToUniqueDirectory(tab,path,null,"압축 풀기",workspace:true);
    }
    private void InlineExtractSelection_Changed(object sender,SelectionChangedEventArgs e)
    {
        if(InlineExtractSelected==null || FileGrid==null || vm.Busy) return;
        var count=FileGrid.SelectedItems.Count;
        InlineExtractSelected.Content=count>0 ? $"선택한 {count}개 항목" : "선택 항목";
        InlineExtractSelected.IsEnabled=count>0;
        UpdateInlineExtractInputs();
    }
    private void Extract(bool selected)
    {
        if(vm.Busy) return; var tab=RealTab(); if(tab==null) return;
        var count=FileGrid.SelectedItems.Count;
        if(selected && count==0) { Info("풀 항목을 선택해 주세요."); return; }
        var name=Path.GetFileName(tab.FilePath);
        InlineExtractArchive.Text="원본 · "+name;
        InlineExtractArchive.ToolTip=tab.FilePath;
        InlineExtractSelected.Content=count>0 ? $"선택한 {count}개 항목" : "선택 항목";
        InlineExtractSelected.IsEnabled=count>0;
        InlineExtractSelected.IsChecked=selected;
        InlineExtractAll.IsChecked=!selected;
        InlineExtractDestination.Text=Path.GetDirectoryName(tab.FilePath)!;
        InlineExtractFolderName.Text=ExtractFolderName(name);
        UpdateInlineExtractInputs();
        InlineExtractPanel.Visibility=Visibility.Visible;
        inlineExtractResult=null;
        InlineExtractStatus.Text="같은 이름의 파일이나 폴더가 있으면 (1)부터 번호를 붙입니다."; InlineExtractStatus.Foreground=(Brush)FindResource("Muted");
        InlineExtractResult.Text="";
        InlineExtractResultSummary.Visibility=Visibility.Collapsed;
        InlineExtractOpenResult.Visibility=Visibility.Collapsed;
        InlineExtractInputs.Visibility=Visibility.Visible;
        InlineExtractStart.Visibility=Visibility.Visible;
        vm.Message="";
    }
    private void Extract_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || RealTab()==null) return;
        if(!InlineExtractPanel.IsVisible || inlineExtractResult!=null) Extract(FileGrid.SelectedItems.Count>0);
        InlineExtractFolderName.Focus();
        InlineExtractFolderName.SelectAll();
    }
    private void ExtractSettings_Click(object sender,RoutedEventArgs e)=>Extract(false);
    private void InlineExtractScope_Changed(object sender,RoutedEventArgs e)=>UpdateInlineExtractInputs();
    private static bool IsValidWindowsName(string name)
    {
        if(string.IsNullOrWhiteSpace(name) || name.Length>255 || name.EndsWith(".", StringComparison.Ordinal) || name.EndsWith(" ", StringComparison.Ordinal) || name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            return false;
        var stem=name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if(stem is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$") return false;
        return !(stem.Length==4 && (stem.StartsWith("COM",StringComparison.Ordinal) || stem.StartsWith("LPT",StringComparison.Ordinal))
            && "123456789¹²³".Contains(stem[3]));
    }
    private string? GetInlineExtractDestination(out string message)
    {
        var parent=InlineExtractDestination.Text.Trim();
        var name=InlineExtractFolderName.Text;
        if(string.IsNullOrWhiteSpace(name))
        {
            message="새 폴더 이름을 입력하세요.";
            return null;
        }
        if(!IsValidWindowsName(name))
        {
            message="Windows에서 사용할 수 있는 폴더 이름을 입력하세요.";
            return null;
        }
        message="저장 위치를 선택하거나 전체 경로를 입력하세요.";
        try
        {
            if(!FrameworkCompat.IsPathFullyQualified(parent)) return null;
            var path=Path.Combine(Path.GetFullPath(parent),name);
            message="예정 경로  "+path;
            return path;
        }
        catch(Exception ex) when(ex is ArgumentException or IOException or NotSupportedException) { return null; }
    }
    private void InlineExtractDestination_Changed(object sender,TextChangedEventArgs e)=>UpdateInlineExtractInputs();
    private void UpdateInlineExtractInputs()
    {
        if(InlineExtractStart==null || InlineExtractPreview==null) return;
        var destination=GetInlineExtractDestination(out var message);
        InlineExtractPreview.Text=message;
        var selected=InlineExtractSelected.IsChecked==true;
        InlineExtractStart.Content=selected ? "선택 항목 풀기" : "전체 풀기";
        InlineExtractStart.IsEnabled=!vm.Busy && destination!=null && (!selected || FileGrid.SelectedItems.Count>0);
    }
    private void InlineExtractBrowse_Click(object sender,RoutedEventArgs e)
    {
        var picker=new OpenFolderDialog { Title="새 폴더를 만들 저장 위치 선택" };
        var parent=InlineExtractDestination.Text.Trim();
        if(Directory.Exists(parent)) picker.InitialDirectory=parent;
        if(picker.ShowDialog(this)==true)
            InlineExtractDestination.Text=picker.FolderName;
    }
    private void InlineExtractCancel_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy)
        {
            cancellation?.Cancel();
            InlineExtractStatus.Text="취소하는 중…";
            InlineExtractCancel.IsEnabled=false;
            return;
        }
        InlineExtractPanel.Visibility=Visibility.Collapsed;
        ArchiveInlineExtractButton.Focus();
    }
    private void InlineExtractOpenResult_Click(object sender,RoutedEventArgs e)
    {
        var workspace=ExtractWorkspacePanel.IsVisible;
        var result=workspace ? workspaceExtractResult : inlineExtractResult;
        if(result==null || !Directory.Exists(result))
        {
            SetExtractionStatus(workspace,"저장 폴더를 찾을 수 없습니다.","");
            return;
        }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(result) { UseShellExecute=true });
        }
        catch(Win32Exception ex)
        {
            SetExtractionStatus(workspace,"저장 폴더를 열지 못했습니다.",ex.Message);
        }
    }
    private async void InlineExtractStart_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy || RealTab() is not { } tab || !InlineExtractStart.IsEnabled) return;
        var destination=GetInlineExtractDestination(out _);
        if(destination==null) return;
        var paths=InlineExtractSelected.IsChecked==true ? FileGrid.SelectedItems.Cast<EntryRow>().Select(x=>x.Item.FullName).ToArray() : null;
        if(paths is { Length:0 }) { InlineExtractStatus.Text="목록에서 풀 항목을 선택하세요."; return; }
        await ExtractToUniqueDirectory(tab,destination,paths,"압축 풀기");
    }
    private async void QuickExtract_Click(object sender,RoutedEventArgs e)=>await ExtractOpenedArchive("빠른 풀기");
    private async Task ExtractOpenedArchive(string operation)
    {
        if(vm.Busy || RealTab() is not { } tab) return;
        Extract(false);
        var destination=GetInlineExtractDestination(out _);
        if(destination!=null) await ExtractToUniqueDirectory(tab,destination,null,operation);
    }
    private void SetExtractionStatus(bool workspace,string status,string detail)
    {
        // Success and failure are told apart by colour as well as by wording.
        var ink=(Brush)FindResource(status=="압축 풀기 완료" ? "SuccessInk" : status.Contains("못했습니다") || status.Contains("찾을 수 없습니다") ? "ButtonDangerInk" : "Muted");
        (workspace ? ExtractWorkspaceStatus : InlineExtractStatus).Foreground=ink;
        if(workspace)
        {
            ExtractWorkspaceStatus.Text=status=="압축 풀기 완료" ? "✓ "+status : status;
            ExtractWorkspaceStatus.ToolTip=detail.Length==0 ? status : status+"\n"+detail;
            return;
        }
        InlineExtractStatus.Text=status;
        InlineExtractResult.Text=detail;
    }
    private void ExtractWorkspaceShowDetails_Click(object sender,RoutedEventArgs e)
    {
        if(workspaceExtractResult is not { } result) return;
        var content=new TextBox
        {
            Name="ExtractWorkspaceResultSummary",
            Text="저장 위치"+Environment.NewLine+result+Environment.NewLine+Environment.NewLine+workspaceExtractResultSummary,
            IsReadOnly=true,
            TextWrapping=TextWrapping.Wrap,
            VerticalScrollBarVisibility=ScrollBarVisibility.Auto,
            VerticalContentAlignment=VerticalAlignment.Top
        };
        var close=new Button { Content="닫기", IsCancel=true, IsDefault=true, HorizontalAlignment=HorizontalAlignment.Right, Margin=new Thickness(0,10,0,0) };
        close.SetResourceReference(StyleProperty,"SecondaryButton");
        var panel=new DockPanel { Margin=new Thickness(16) };
        DockPanel.SetDock(close,Dock.Bottom);
        panel.Children.Add(close);
        panel.Children.Add(content);
        var dialog=new Window
        {
            Title="압축 풀기 결과",
            Owner=this,
            Content=panel,
            Width=520,
            Height=290,
            MinWidth=325,
            MinHeight=225,
            WindowStartupLocation=WindowStartupLocation.CenterOwner
        };
        dialog.SetResourceReference(BackgroundProperty,"Surface");
        dialog.SetResourceReference(ForegroundProperty,"Ink");
        NameScope.SetNameScope(dialog,new NameScope());
        dialog.RegisterName(content.Name,content);
        close.Click+=(_,_)=>dialog.DialogResult=false;
        dialog.ShowDialog();
    }
    private async Task ExtractToUniqueDirectory(ArchiveTabViewModel tab,string requested,IEnumerable<string>? selected,string operation,bool workspace=false)
    {
        if(vm.Busy) return;
        var selectedPaths=selected?.ToArray();
        var destination=requested;
        vm.Busy=true; UpdateCreateSelectionUi(); cancellation=new();
        SetExtractionStatus(workspace,"압축을 풀고 있습니다…","완료할 때까지 기다려 주세요.");
        if(workspace)
        {
            workspaceExtractResult=null;
            workspaceExtractResultSummary="";
            ExtractWorkspaceShowDetails.Visibility=Visibility.Collapsed;
            ExtractWorkspaceProgress.Visibility=Visibility.Visible;
            ExtractWorkspaceCancel.Visibility=Visibility.Visible;
            ExtractWorkspaceOpenResult.Visibility=Visibility.Collapsed;
            UpdateExtractWorkspaceInputs();
        }
        else
        {
            inlineExtractResult=null;
            InlineExtractResultSummary.Visibility=Visibility.Collapsed;
            InlineExtractPanel.Visibility=Visibility.Visible;
            InlineExtractProgress.Visibility=Visibility.Visible; InlineExtractOpenResult.Visibility=Visibility.Collapsed;
            InlineExtractStatusCard.BringIntoView();
            InlineExtractStart.IsEnabled=false; InlineExtractCancel.Content="취소"; InlineExtractCancel.IsEnabled=true;
            InlineExtractInputs.IsEnabled=false;
            FileGrid.IsEnabled=false;
        }
        vm.Log(operation+" 중…");
        try
        {
            var token=cancellation.Token;
            if(tab.HasSplitInfo)
            {
                var splitInfo=await Task.Run(()=>SplitArchiveInfo.Read(tab.FilePath,token),token);
                token.ThrowIfCancellationRequested();
                if(splitInfo?.HasMissing==true)
                {
                    ShowIncompleteSplit(tab.FilePath,splitInfo);
                    vm.Log("누락된 분할 파일이 있습니다.");
                    return;
                }
                if(splitInfo is not null) tab.SplitInfo=splitInfo;
            }
            var full=Path.GetFullPath(requested).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
            var parent=Path.GetDirectoryName(full);
            var name=Path.GetFileName(full);
            if(string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name)) throw new IOException("새 폴더로 사용할 경로를 선택해 주세요.");
            destination=full;
            for(var suffix=1; FrameworkCompat.PathExists(destination); suffix++)
            {
                token.ThrowIfCancellationRequested();
                destination=Path.Combine(parent,$"{name}({suffix})");
            }
            SetExtractionStatus(workspace,"압축을 풀고 있습니다…",destination);
            var operationWatch=System.Diagnostics.Stopwatch.StartNew();
            var progressBar=workspace ? ExtractWorkspaceProgress : InlineExtractProgress;
            TimeSpan? writingStarted=null;
            engine.ExtractionProgress=new Progress<ArchiveExtractionProgress>(progress=>
            {
                // A late report must not replace the result.
                if(!operationWatch.IsRunning || token.IsCancellationRequested) return;
                writingStarted??=operationWatch.Elapsed;
                var left=QuickOperationWindow.EstimateRemaining((operationWatch.Elapsed-writingStarted.Value).TotalSeconds,progress.Fraction);
                progressBar.IsIndeterminate=false;
                progressBar.Value=Math.Min(99,progress.Fraction*100);
                SetExtractionStatus(workspace,$"압축을 풀고 있습니다… {(int)progressBar.Value}%"+(left is { } seconds ? $" · 남은 약 {QuickOperationWindow.FormatEstimate(Math.Max(1,seconds))}" : ""),destination);
            });
            if(tab.RecoveryCredential is { } key) await engine.ExtractDimzWithRecoveryToNewDirectoryAsync(tab.FilePath,destination,key,selectedPaths,token);
            else if(tab.DimzPassword is string password) await engine.ExtractEncryptedDimzToNewDirectoryAsync(tab.FilePath,destination,password,selectedPaths,token);
            else await engine.ExtractToNewDirectoryAsync(tab.FilePath,destination,selectedPaths,token);
            operationWatch.Stop(); engine.ExtractionProgress=null;
            SetExtractionStatus(workspace,"압축 풀기 완료",destination);
            var extractedItems=tab.Items.Where(item=>selectedPaths==null || selectedPaths.Any(path=>
                item.FullName==path || path.EndsWith("/", StringComparison.Ordinal) && item.FullName.StartsWith(path,StringComparison.Ordinal))).ToArray();
            var extractedBytes=extractedItems.Where(item=>!item.IsDirectory).Sum(item=>item.Size);
            var summary=$"확장자 {DisplayArchiveExtension(tab.FilePath)} · 압축 해제 시간 {FormatElapsed(operationWatch.Elapsed)}\n"+
                $"{(tab.IsSplitPart ? "첫 조각" : "압축 파일")} {EntryRow.FormatSize(new FileInfo(tab.FilePath).Length)} → 해제 데이터 {EntryRow.FormatSize(extractedBytes)} ({extractedItems.Length:N0}개 항목)\n"+
                $"DIMZip 작업 한도 · 원본·해제 데이터 전체 {EntryRow.FormatSize(engine.Limits.MaxExpandedBytes)}, 단일 파일 {EntryRow.FormatSize(engine.Limits.MaxEntryBytes)}, 항목 {engine.Limits.MaxEntries:N0}개";
            if(workspace)
            {
                workspaceExtractResult=destination;
                workspaceExtractResultSummary=summary;
                ExtractWorkspaceShowDetails.Visibility=Visibility.Visible;
                ExtractWorkspaceOpenResult.Visibility=Visibility.Visible;
            }
            else
            {
                InlineExtractResultSummary.Text=summary;
                InlineExtractResultSummary.Visibility=Visibility.Visible;
                inlineExtractResult=destination;
                InlineExtractInputs.Visibility=Visibility.Collapsed;
                InlineExtractStart.Visibility=Visibility.Collapsed;
                InlineExtractOpenResult.Visibility=Visibility.Visible;
            }
            vm.Log($"{operation} 완료 · {destination}");
        }
        catch(OperationCanceledException) { SetExtractionStatus(workspace,"압축 풀기를 취소했습니다.",""); vm.Log(operation+" 취소됨"); }
        catch(Exception ex) { SetExtractionStatus(workspace,"압축을 풀지 못했습니다.",ex.Message); vm.Log(operation+" 실패: "+ex.Message); OperationLog.Error("Main",operation+" 실패",ex); }
        finally {
            engine.ExtractionProgress=null; ExtractWorkspaceProgress.IsIndeterminate=InlineExtractProgress.IsIndeterminate=true;
            cancellation.Dispose(); cancellation=null; vm.Busy=false; UpdateCreateSelectionUi();
            if(workspace)
            {
                ExtractWorkspaceProgress.Visibility=Visibility.Collapsed;
                ExtractWorkspaceCancel.Visibility=Visibility.Collapsed;
                UpdateExtractWorkspaceInputs();
            }
            else
            {
                InlineExtractProgress.Visibility=Visibility.Collapsed; InlineExtractCancel.Content="닫기"; InlineExtractCancel.IsEnabled=true;
                InlineExtractInputs.IsEnabled=true;
                FileGrid.IsEnabled=true;
                InlineExtractSelected.IsEnabled=FileGrid.SelectedItems.Count>0;
                UpdateInlineExtractInputs();
                InlineExtractStatusCard.BringIntoView();
            }
        }
    }
    private void ExtractSelected_Click(object sender,RoutedEventArgs e)=>Extract(true);
    private async void Add_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return; var tab=RealTab(); if(tab==null || !tab.CanModify) return;
        var files=new OpenFileDialog { Title="ZIP에 추가할 파일",Multiselect=true };
        if(files.ShowDialog(this)!=true) return;
        await AddFilesAsync(tab,files.FileNames);
    }
    private async void Delete_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return; var tab=RealTab(); if(tab==null || !tab.CanModify) return;
        var paths=FileGrid.SelectedItems.Cast<EntryRow>().Select(x=>x.Item.FullName).ToArray(); if(paths.Length==0) { Info("삭제할 항목을 선택해 주세요."); return; }
        if(MessageBox.Show(this,$"{paths.Length}개 항목을 압축 파일에서 삭제할까요?\n폴더를 선택하면 내부 파일도 삭제합니다. 전체 재해제 검증 후 교체하며, 이전 ZIP은 같은 폴더에 백업으로 남깁니다.","삭제 확인",MessageBoxButton.YesNo,MessageBoxImage.Warning)!=MessageBoxResult.Yes) return;
        await DeleteEntriesAsync(tab,paths);
    }
    private async void Test_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Busy) return; var tab=RealTab(); if(tab==null) return;
        if(await CheckArchiveAsync(tab)) Info(tab.IntegrityText,"검사 결과");
    }
    public async Task<bool> CheckArchiveAsync(ArchiveTabViewModel tab)
    {
        var completed=false;
        await Run("무결성 검사",async token=> {
            var original=tab.Items; tab.Items=original.Select(x=>x with { Integrity=IntegrityState.Checking }).ToList(); tab.Refresh();
            try
            {
                Stamp(tab);
                var result=tab.RecoveryCredential is { } recoveryKey
                    ? await engine.TestDimzWithRecoveryAsync(tab.FilePath,recoveryKey,token)
                    : tab.DimzPassword is string password
                        ? await engine.TestEncryptedDimzAsync(tab.FilePath,password,token)
                        : await engine.TestAsync(tab.FilePath,token);
                if(HasChanged(tab)) throw new IOException("검사 중 원본 파일이 변경되었습니다. 다시 검사해 주세요.");
                tab.Items=result.Items.ToList();
                completed=true;
            }
            catch { tab.Items=original.Select(x=>x with { Integrity=IntegrityState.Unknown }).ToList(); throw; }
            finally { tab.Refresh(); }
        });
        return completed;
    }
    private void Back_Click(object sender,RoutedEventArgs e) { var t=vm.Active; if(t?.HistoryIndex>0) t.Folder=t.History[--t.HistoryIndex]; }
    private void Forward_Click(object sender,RoutedEventArgs e) { var t=vm.Active; if(t!=null && t.HistoryIndex<t.History.Count-1) t.Folder=t.History[++t.HistoryIndex]; }
    private void Up_Click(object sender,RoutedEventArgs e) { var t=vm.Active; if(t==null) return; var trim=t.Folder.TrimEnd('/'); var i=trim.LastIndexOf('/'); t.Navigate(i<0 ? "" : trim[..(i+1)]); }
    private void ArchiveFolderTree_Changed(object sender,RoutedPropertyChangedEventArgs<object> e)
    {
        if(vm.Busy || vm.Active is not { IsCreateDraft:false } tab || e.NewValue is not ArchiveFolderNode node || node.Path==tab.Folder) return;
        tab.Search="";
        tab.Navigate(node.Path);
    }
    private void OpenEntry()
    {
        if(FileGrid.SelectedItem is not EntryRow row || vm.Active==null) return;
        if(row.Item.IsDirectory) { vm.Active.Search=""; vm.Active.Navigate(row.Item.FullName.TrimEnd('/')+"/"); }
        else Info("파일을 열려면 ‘선택 항목 풀기’로 안전한 위치에 해제한 후 실행해 주세요.");
    }
    private void File_DoubleClick(object sender,MouseButtonEventArgs e) { if(e.OriginalSource is DependencyObject source && FindParent<DataGridRow>(source)!=null) OpenEntry(); }
    private void ContextOpen_Click(object sender,RoutedEventArgs e)=>OpenEntry();
    private void Properties_Click(object sender,RoutedEventArgs e) { if(FileGrid.SelectedItem is EntryRow row) Info($"이름: {row.Item.FullName}\n크기: {row.Size}\n압축 크기: {row.Packed}\n수정 날짜: {row.Modified}\n상태: {row.Status}","항목 속성"); }
    private bool ConfirmLeaveDraft()
    {
        if(createTab==null) return true;
        var output=CreateOutputPath;
        var paths=vm.CreateSources.Where(row=>row.IsIncluded).Select(row=>row.FullPath);
        if(completedOutput!=null && output.Equals(completedRequestedOutput,StringComparison.OrdinalIgnoreCase)
            && SelectedCompressionLevel==completedLevel && TrySelectedSplitSizeBytes(out var selectedSplitSize)
            && selectedSplitSize==completedSplitSizeBytes && paths.SequenceEqual(completedInputs,StringComparer.OrdinalIgnoreCase)) return true;
        var draft=createTab.Draft;
        if(vm.CreateSources.Count==0 && output==draft.OutputPath && CreateFormatCombo.SelectedIndex==draft.FormatIndex
            && SelectedCompressionLevel==draft.Level && CreateSplitSize.SelectedIndex==0
            && string.IsNullOrWhiteSpace(CreateSplitCustom.Text) && CreateEncryptToggle.IsChecked!=true) return true;
        return new DraftExitWindow { Owner=this }.ShowDialog()==true;
    }
    private void CloseActive_Click(object sender,RoutedEventArgs e)
    {
        if(vm.Active is { } active) CloseWorkspace(active);
    }
    public void CloseWorkspace(ArchiveTabViewModel tab)
    {
        if(!vm.Busy && vm.Active==tab && ConfirmLeaveDraft()) vm.Active=null;
    }
    private void Cancel_Click(object sender,RoutedEventArgs e)
    {
        if(OpeningBanner.IsVisible)
        {
            OpeningLabel.Text="열기를 취소하는 중…";
            OpeningCancel.IsEnabled=false;
        }
        cancellation?.Cancel();
    }
    private async void Window_Drop(object sender,DragEventArgs e)
    {
        DropHint.Visibility=Visibility.Collapsed;
        if(vm.Busy || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        e.Handled=true;
        await ReceiveFiles(files);
    }
    // Dropped and pasted files take the same path.
    private bool AddsToCompression(string[] files)=>vm.Active?.IsCreateDraft==true || files.Any(Directory.Exists) || files.Any(x=>ArchiveExtension(x) is not (".zip" or ".apk" or ".dimz" or ".7z" or ".tar" or ".tar.gz" or ".rar" or ".gz" or ".bz2" or ".xz" or ".zst" or ".zstd")
            && !x.EndsWith(".zip.001",StringComparison.OrdinalIgnoreCase) && !x.EndsWith(".7z.001",StringComparison.OrdinalIgnoreCase));
    private async Task ReceiveFiles(string[] files)
    {
        if(files.Length==0) return;
        if(AddsToCompression(files)) ShowCreateExplorer(files);
        else if(files.Length==1) await Open(files[0]);
        else Info("압축 파일은 한 번에 하나씩 열어 주세요.");
    }
    private void Window_DragEnter(object sender,DragEventArgs e)
    {
        Window_DragOver(sender,e);
        if(e.Effects==DragDropEffects.None || e.Data.GetData(DataFormats.FileDrop) is not string[] files) return;
        var adds=AddsToCompression(files);
        DropHintTitle.Text=adds ? "놓으면 압축할 항목에 추가합니다" : files.Length==1 ? "놓으면 압축 파일을 엽니다" : "압축 파일은 하나씩 열 수 있습니다";
        DropHintDetail.Text=files.Length==1 ? Path.GetFileName(files[0].TrimEnd('\\')) : $"{files.Length:N0}개 항목";
        DropHint.Visibility=Visibility.Visible;
    }
    private void Window_DragOver(object sender,DragEventArgs e)
    {
        e.Effects=!vm.Busy && e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled=true;
    }
    private void Window_DragLeave(object sender,DragEventArgs e)
    {
        // Moving between child elements also raises this event while the pointer is still inside.
        var point=e.GetPosition(this);
        if(point.X<=0 || point.Y<=0 || point.X>=ActualWidth || point.Y>=ActualHeight) DropHint.Visibility=Visibility.Collapsed;
    }
    private void CreateFileGrid_KeyDown(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Delete || vm.Busy || CreateFileGrid.SelectedItems.Count==0) return;
        e.Handled=true;
        updatingSourceChecks=true;
        try { foreach(var row in CreateFileGrid.SelectedItems.OfType<CreateSourceRow>().ToArray()) vm.CreateSources.Remove(row); }
        finally { updatingSourceChecks=false; }
        ScheduleCreateScan();
    }
    private void ShowCreateResult(bool completed)
    {
        CreateResultPanel.Visibility=completed ? Visibility.Visible : Visibility.Collapsed;
        CreateProgressText.Foreground=(Brush)FindResource(completed ? "SuccessInk" : "Muted");
        CreateProgressText.FontWeight=completed ? FontWeights.SemiBold : FontWeights.Normal;
    }
    private async void OpenCreateResult_Click(object sender,RoutedEventArgs e)
    {
        if(completedOutput!=null) await Open(completedOutput);
    }
    private void OpenCreateLocation_Click(object sender,RoutedEventArgs e)
    {
        if(completedOutput!=null && File.Exists(completedOutput))
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe") { Arguments="/select,"+'"'+completedOutput+'"',UseShellExecute=true });
    }
    private static T? FindParent<T>(DependencyObject d) where T:DependencyObject { while(d!=null) { if(d is T t) return t; d=VisualTreeHelper.GetParent(d); } return null; }
    private static T? FindVisualChild<T>(DependencyObject parent) where T:DependencyObject
    {
        for (var index=0; index<VisualTreeHelper.GetChildrenCount(parent); index++)
        {
            var child=VisualTreeHelper.GetChild(parent,index);
            if (child is T match) return match;
            if (FindVisualChild<T>(child) is { } descendant) return descendant;
        }
        return null;
    }
    private void ExtractMenu_Opened(object sender,RoutedEventArgs e)
    {
        if(sender is not ContextMenu menu) return;
        foreach(var item in menu.Items.OfType<MenuItem>())
        {
            if(item.Name=="ExtractSelectedItem" || item.Tag as string=="ExtractSelected")
                item.IsEnabled=!vm.Busy && vm.HasArchive && FileGrid.SelectedItems.Count>0;
        }
    }
    private void ToolbarMenu_Click(object sender,RoutedEventArgs e)
    {
        if(sender is not Button { ContextMenu: { } menu } button) return;
        menu.PlacementTarget=button;
        menu.DataContext=vm;
        menu.IsOpen=true;
    }
    private void History_Click(object sender,RoutedEventArgs e)=>ShowList("작업 기록",vm.Logs.ToArray(),null);
    private void ShowList(string title,string[] entries,Action<string>? open)
    {
        var list=new ListBox { ItemsSource=entries.Length>0 ? entries : ["표시할 항목이 없습니다."],Margin=new(18),FontSize=13 };
        var dialog=new Window { Title=title,Owner=this,Width=650,Height=380,WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=list,Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink") };
        list.MouseDoubleClick+=(_,_)=> { if(open!=null && entries.Length>0 && list.SelectedItem is string path) { dialog.Close(); open(path); } }; dialog.ShowDialog();
    }
    private void Settings_Click(object sender,RoutedEventArgs e) => ShowSettings();

    private void ShowSettings()
    {
        var tabs=new TabControl { Margin=new Thickness(12) };
        var settingsWindow=new Window { Title="설정",Owner=this,Content=tabs,Width=560,Height=620,
            MinWidth=410,MinHeight=390,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink") };
        var extensions=new StackPanel { Margin=new Thickness(10,0,10,0) };
        var createChecks=new List<CheckBox>();
        var extractChecks=new List<CheckBox>();
        var installed=ArchiveIcons.Installed;
        Grid MakeRow()
        {
            var row=new Grid { MinHeight=36 };
            foreach(var width in new[]{1.3,1,1.25})
                row.ColumnDefinitions.Add(new ColumnDefinition { Width=new GridLength(width,GridUnitType.Star) });
            return row;
        }
        var headers=new[]{"파일 형식","압축 만들기","열기·압축 풀기"};
        var header=MakeRow();
        header.Margin=new Thickness(10,0,10+SystemParameters.VerticalScrollBarWidth,0);
        for(var column=0; column<headers.Length; column++)
        {
            var title=new TextBlock { Text=headers[column],FontWeight=FontWeights.SemiBold,
                VerticalAlignment=VerticalAlignment.Center,HorizontalAlignment=column==0?HorizontalAlignment.Left:HorizontalAlignment.Center,
                Margin=new Thickness(column==0?6:0,0,0,0) };
            Grid.SetColumn(title,column);
            header.Children.Add(title);
        }
        string[] formats=[".zip",".7z",".dimz",".tar",".tar.gz",".rar",".tgz",".gz",".bz2",".xz",".zst",".zstd",".zip.001",".7z.001",".apk"];
        foreach(var extension in formats)
        {
            var row=MakeRow();
            var label=extension.ToUpperInvariant();
            var format=extension.Substring(1);
            // Formats without an icon of their own show the icon of the format they are stored in.
            var iconFormat=format switch { "tar.gz"=>"tgz","zip.001" or "apk"=>"zip","7z.001"=>"7z",_=>format };
            if(ArchiveIcons.Formats.Contains(iconFormat))
            {
                using var stream=typeof(MainWindow).Assembly.GetManifestResourceStream($"ArchiveIcons.{iconFormat}.ico");
                var icon=new System.Windows.Media.Imaging.IconBitmapDecoder(stream,
                    System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad)
                    .Frames.First(frame=>frame.PixelWidth==32);
                row.Children.Add(new Image { Source=icon,Width=24,Height=24,HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(6,0,0,0) });
            }
            row.Children.Add(new TextBlock { Text=label,Margin=new Thickness(38,0,0,0),VerticalAlignment=VerticalAlignment.Center });
            for(int column=1; column<=2; column++)
            {
                bool creating=column==1;
                if(creating && extension is not (".zip" or ".7z" or ".dimz" or ".tar" or ".tar.gz" or ".rar"))
                {
                    var dash=new TextBlock { Text="—",Foreground=(Brush)FindResource("Muted"),ToolTip="압축 만들기 미지원",
                        HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center };
                    Grid.SetColumn(dash,column);
                    row.Children.Add(dash);
                    continue;
                }
                var check=new CheckBox { Tag=extension,IsChecked=(creating?createExtensions:extractExtensions).Contains(extension),
                    HorizontalAlignment=HorizontalAlignment.Center,VerticalAlignment=VerticalAlignment.Center,Cursor=Cursors.Hand };
                var name=label+" "+headers[column];
                check.ToolTip=creating && extension==".rar" ? "RAR 생성에는 WinRAR의 Rar.exe가 필요합니다." : name;
                ToolTipService.SetShowOnDisabled(check,true);
                System.Windows.Automation.AutomationProperties.SetName(check,name);
                Grid.SetColumn(check,column);
                (creating?createChecks:extractChecks).Add(check);
                row.Children.Add(check);
            }
            extensions.Children.Add(new Border { Child=row,BorderThickness=new Thickness(0,0,0,1),BorderBrush=Brushes.WhiteSmoke });
        }
        extensions.Children.Add(new TextBlock { Text="RAR 분할 압축 · WinRAR Rar.exe (외부 설치 필요)",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,10,0,6) });
        var rarPathInput=new TextBox { Text=rarExecutablePath ?? rarExecutable ?? "",MinWidth=140,Height=30,VerticalContentAlignment=VerticalAlignment.Center,
            ToolTip="Rar.exe를 직접 선택하거나 비워 두면 표준 WinRAR 설치 위치에서 찾습니다." };
        var rarBrowse=new Button { Style=(Style)FindResource("SecondaryButton"),Content="찾아보기…",Margin=new Thickness(6,0,0,0),Padding=new Thickness(9,3,9,3),Height=30 };
        var rarPathRow=new DockPanel();
        DockPanel.SetDock(rarBrowse,Dock.Right);
        rarPathRow.Children.Add(rarBrowse);
        rarPathRow.Children.Add(rarPathInput);
        extensions.Children.Add(rarPathRow);
        var rarStatus=new TextBlock { Foreground=(Brush)FindResource("Muted"),FontSize=11,Margin=new Thickness(0,5,0,12),TextWrapping=TextWrapping.Wrap };
        extensions.Children.Add(rarStatus);
        void RefreshRarChoice()
        {
            var path=rarPathInput.Text.Trim();
            var available=path.Length==0 ? ArchiveService.FindRarExecutable() : ArchiveService.FindRarExecutable(path);
            var rarCheck=createChecks.Single(x=>Equals(x.Tag,".rar"));
            rarCheck.IsEnabled=available!=null;
            if(available==null) rarCheck.IsChecked=false;
            rarStatus.Text=available==null ? "Rar.exe를 찾지 못했습니다. RAR 생성은 비활성화됩니다." : "RAR 분할 압축 생성 가능 · 설치된 Rar.exe를 사용합니다.";
        }
        rarPathInput.TextChanged+=(_,_)=>RefreshRarChoice();
        rarBrowse.Click+=(_,_)=>
        {
            var picker=new OpenFileDialog { Title="WinRAR Rar.exe 선택",Filter="RAR 실행 파일|Rar.exe|실행 파일|*.exe",CheckFileExists=true };
            if(picker.ShowDialog(settingsWindow)==true) rarPathInput.Text=picker.FileName;
        };
        RefreshRarChoice();
        var footer=new StackPanel { Margin=new Thickness(14,6,14,10) };
        var hint=new TextBlock { TextWrapping=TextWrapping.Wrap };
        footer.Children.Add(hint);
        Button? defaults=null;
        var applied=false;
        IEnumerable<string> SelectedIconFormats() => extractChecks.Where(check=>check.IsChecked==true)
            .Select(check=>((string)check.Tag).Substring(1)).Where(format=>ArchiveIcons.Formats.Contains(format));
        string[] PendingFormats() => SelectedIconFormats().Where(format=>!ArchiveIcons.IsDefault(format)).ToArray();
        bool UpdateIconHint()
        {
            if(!installed)
            {
                hint.Text="Windows 탐색기 아이콘은 설치본에서 기본 앱을 DIMZip으로 지정한 형식에 적용됩니다.";
                return false;
            }
            var pending=PendingFormats();
            hint.Text=applied
                ? pending.Length>0 ? "아직 연결되지 않은 형식이 있습니다. 적용을 다시 누르거나 Windows 기본 앱 설정에서 DIMZip을 선택하세요." : "선택한 연결을 확인했습니다."
                : "적용을 누르면 선택한 형식을 DIMZip에 등록합니다. 다른 앱이나 Windows가 처리하던 형식은 확인을 거쳐 DIMZip으로 바꿉니다.";
            if(pending.Length>0)
                hint.Text+="\nDIMZip에 연결되지 않은 형식 · "+FormatList(pending);
            if(defaults is not null)
                defaults.ToolTip=pending.Length>0 ? $"Windows 설정에서 .{pending[0].ToUpperInvariant()} 형식부터 DIMZip을 선택하세요." : null;
            return pending.Length>0;
        }
        settingsWindow.Activated+=(_,_)=>UpdateIconHint();
        foreach(var check in extractChecks) check.Click+=(_,_)=> { applied=false; UpdateIconHint(); };
        var controls=new DockPanel();
        footer.Children.Add(controls);
        var save=new Button { Style=(Style)FindResource("PrimaryButton"),FontWeight=FontWeights.SemiBold,Content="적용",Width=90,Height=34,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,8,0,0) };
        save.Click+=(_,_)=>
        {
            var chosenRarPath=rarPathInput.Text.Trim();
            var availableRar=chosenRarPath.Length==0 ? ArchiveService.FindRarExecutable() : ArchiveService.FindRarExecutable(chosenRarPath);
            if(chosenRarPath.Length>0 && availableRar==null) { MessageBox.Show(settingsWindow,"Rar.exe 경로를 확인해 주세요.","RAR 실행 파일"); return; }
            var chosenCreate=createChecks.Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var chosenExtract=extractChecks.Where(x=>x.IsChecked==true).Select(x=>(string)x.Tag).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(chosenCreate.Count==0 || chosenExtract.Count==0) { MessageBox.Show(settingsWindow,"압축 만들기와 열기·압축 풀기에서 각각 한 가지 이상 선택해 주세요.","확장자 선택"); return; }
            if(installed)
            {
                try
                {
                    var iconFormats=SelectedIconFormats().ToArray();
                    ArchiveIcons.Apply(iconFormats);
                }
                catch(Exception ex) { MessageBox.Show(settingsWindow,"확장자 적용 실패: "+ex.Message,"확장자 선택"); return; }
            }
            createExtensions=chosenCreate;
            extractExtensions=chosenExtract;
            rarExecutablePath=chosenRarPath.Length==0 ? null : Path.GetFullPath(chosenRarPath);
            rarExecutable=availableRar;
            ApplyCreateExtensions();
            UpdateSplitSizeAvailability();
            SaveSettings();
            applied=true;
            if(!UpdateIconHint()) { settingsWindow.Close(); return; }
            // Registration alone does not replace an app or Windows itself; that needs a separate confirmation.
            OfferDefaultApps(settingsWindow,PendingFormats());
            if(!UpdateIconHint()) settingsWindow.Close();
        };
        DockPanel.SetDock(save,Dock.Right);
        controls.Children.Add(save);
        if(installed)
        {
            defaults=new Button { Style=(Style)FindResource("SecondaryButton"),Height=34,Content="Windows 기본 앱 설정",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0),Padding=new Thickness(8,4,8,4) };
            defaults.Click+=(_,_)=>OpenWindowsDefaultApps(settingsWindow);
            controls.Children.Add(defaults);
        }
        UpdateIconHint();
        var body=new DockPanel();
        var footerBorder=new Border { BorderBrush=(Brush)FindResource("Line"),BorderThickness=new Thickness(0,1,0,0),Child=footer };
        DockPanel.SetDock(footerBorder,Dock.Bottom);
        body.Children.Add(footerBorder);
        var headerBar=new Border { Background=(Brush)FindResource("Panel"),Child=header };
        DockPanel.SetDock(headerBar,Dock.Top);
        body.Children.Add(headerBar);
        body.Children.Add(new ScrollViewer { Content=extensions,VerticalScrollBarVisibility=ScrollBarVisibility.Visible });
        tabs.Items.Add(new TabItem { Header="확장자 선택",Content=body });
        settingsWindow.ShowDialog();
    }
    private static string FormatList(IEnumerable<string> formats) => string.Join(", ",formats.Select(format=>"."+format.ToUpperInvariant()));

    // Shows the formats that still open with another app. Nothing changes until the user presses Apply.
    public Window CreateDefaultAppsNotice(Window owner,string[] formats,bool atStartup)
    {
        var panel=new StackPanel { Margin=new Thickness(20) };
        var notice=new Window { Title="확장자 연결",Owner=owner,Content=panel,Width=420,SizeToContent=SizeToContent.Height,ResizeMode=ResizeMode.NoResize,
            ShowInTaskbar=false,WindowStartupLocation=WindowStartupLocation.CenterOwner,
            Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink") };
        panel.Children.Add(new TextBlock { Text="DIMZip에 연결되지 않은 확장자가 있습니다",FontSize=15,FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text=FormatList(formats),FontWeight=FontWeights.SemiBold,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,12,0,12) });
        panel.Children.Add(new TextBlock { Text="적용을 누르면 이 확장자의 Windows 기본 앱을 DIMZip으로 바꿉니다. 설정에서 선택을 해제하면 되돌릴 수 있습니다.",
            Foreground=(Brush)FindResource("Muted"),TextWrapping=TextWrapping.Wrap });
        var hide=new CheckBox { Content="다시 알리지 않기",Margin=new Thickness(0,14,0,0),Visibility=atStartup?Visibility.Visible:Visibility.Collapsed };
        panel.Children.Add(hide);
        var buttons=new StackPanel { Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,18,0,0) };
        var later=new Button { Style=(Style)FindResource("SecondaryButton"),Content="나중에",Width=90,Height=34,IsCancel=true };
        var apply=new Button { Style=(Style)FindResource("PrimaryButton"),Content="적용",Width=90,Height=34,Margin=new Thickness(8,0,0,0),IsDefault=true };
        apply.Click+=(_,_)=>notice.DialogResult=true;
        buttons.Children.Add(later);
        buttons.Children.Add(apply);
        panel.Children.Add(buttons);
        notice.Closed+=(_,_)=> { if(atStartup && hide.IsChecked==true) { hideDefaultAppsNotice=true; SaveSettings(); } };
        return notice;
    }

    private void OfferDefaultApps(Window owner,string[] formats,bool atStartup=false)
    {
        if(formats.Length==0 || CreateDefaultAppsNotice(owner,formats,atStartup).ShowDialog()!=true) return;
        string[] failed;
        try
        {
            if(atStartup) ArchiveIcons.Apply(OpenFormats());
            failed=ArchiveIcons.SetDefaults(formats);
        }
        catch(Exception ex) { MessageBox.Show(owner,"확장자 연결 실패: "+ex.Message,"확장자 연결"); return; }
        if(failed.Length==0)
        {
            MessageBox.Show(owner,FormatList(formats)+" 형식을 DIMZip에 연결했습니다.","확장자 연결",MessageBoxButton.OK,MessageBoxImage.Information);
            return;
        }
        if(MessageBox.Show(owner,"Windows가 아래 형식의 변경을 받아들이지 않았습니다.\n\n"+FormatList(failed)
            +"\n\nWindows 기본 앱 설정에서 DIMZip을 직접 선택해 주세요. 설정을 열까요?","확장자 연결",
            MessageBoxButton.YesNo,MessageBoxImage.Warning)==MessageBoxResult.Yes)
            OpenWindowsDefaultApps(owner);
    }

    private string[] OpenFormats() => ArchiveIcons.Formats.Where(format=>extractExtensions.Contains("."+format)).ToArray();

    private void OfferDefaultAppsAtStartup()
    {
        if(!persistSettings || hideDefaultAppsNotice || vm.Busy || vm.Active!=null || !ArchiveIcons.Installed) return;
        OfferDefaultApps(this,OpenFormats().Where(format=>!ArchiveIcons.IsDefault(format)).ToArray(),atStartup:true);
    }
    private static void OpenWindowsDefaultApps(Window owner)
    {
        try
        {
            var info=new System.Diagnostics.ProcessStartInfo(GetWindowsDefaultAppsUri()) { UseShellExecute=true };
            System.Diagnostics.Process.Start(info);
        }
        catch(Exception ex)
        {
            MessageBox.Show(owner,ex.Message,"Windows 기본 앱 설정");
        }
    }
    private static string GetWindowsDefaultAppsUri()
    {
        const string defaultApps="ms-settings:defaultapps";
        const string registeredName="DIMZIP";
        try
        {
            using var version=Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            if(!int.TryParse(version?.GetValue("CurrentBuildNumber") as string,out var build)) return defaultApps;
            var revision=version?.GetValue("UBR") is int value ? value : 0;
            // Direct app links first shipped in the April 2023 cumulative updates for Windows 11.
            if(!(build>22621 || build==22621 && revision>=1555 || build==22000 && revision>=1817)) return defaultApps;
            using var registrations=Registry.LocalMachine.OpenSubKey(@"Software\RegisteredApplications");
            if(registrations?.GetValue(registeredName) is not string) return defaultApps;
            return defaultApps+"?registeredAppMachine="+Uri.EscapeDataString(registeredName);
        }
        catch(Exception exception) when(exception is System.Security.SecurityException or UnauthorizedAccessException or IOException)
        {
            return defaultApps;
        }
    }
    private void ShowProgramInformation()
    {
        var version=typeof(MainWindow).Assembly.GetName().Version?.ToString(3) ?? "버전 정보 없음";
        var program=new StackPanel { Margin=new Thickness(18) };
        program.Children.Add(new TextBlock { Text="DIMZip",FontSize=20,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,4) });
        program.Children.Add(new TextBlock { Text="버전 "+version,Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(0,0,0,20) });
        program.Children.Add(new TextBlock { Text="개인, 기업, 관공서 무료",FontSize=16,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,16) });
        program.Children.Add(new TextBlock { Text="지원 기능",FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,8) });
        program.Children.Add(new TextBlock { Text="ZIP  열기·검사·해제·편집·생성\n7Z  비암호 생성·열기·검사·해제\nDIMZ  생성·열기·검사·해제, 암호화와 개인 복구키\nTAR/TAR.GZ  생성·열기·해제\nRAR  열기·해제\nGZ·BZ2·XZ·ZSTD  단일 파일 열기·해제",TextWrapping=TextWrapping.Wrap,LineHeight=24 });
        program.Children.Add(new TextBlock { Text="설정 저장 위치  %LocalAppData%\\Dimzip",Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(0,20,0,0),TextWrapping=TextWrapping.Wrap });
        program.Children.Add(new TextBlock { Text="작업 로그 위치  %LocalAppData%\\Dimzip\\logs (날짜별 파일, 3개월 보관)",Foreground=(Brush)FindResource("Muted"),Margin=new Thickness(0,4,0,0),TextWrapping=TextWrapping.Wrap });

        var openSource=new StackPanel { Margin=new Thickness(18) };
        openSource.Children.Add(new TextBlock { Text="현재 사용하는 오픈소스",FontSize=17,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,16) });
        foreach(var (name,description,notice) in new[] {
            ("SharpCompress 0.50.11 · MIT", "7Z·TAR 처리와 DIMZ의 Zstandard 압축·해제", "SharpCompress-LICENSE.txt"),
            ("SharpZipLib 1.4.2 · MIT", "TAR 저장과 구조 검사", "SharpZipLib-LICENSE.txt"),
            ("BouncyCastle.Cryptography 2.6.2", "DIMZ 암호화와 복구키 처리", "BouncyCastle-LICENSE.txt"),
            (".NET 라이브러리 · Microsoft 배포 라이선스", "JSON 처리와 호환 라이브러리", "DotNet-LICENSE.txt"),
            ("WPF (.NET Framework 4.8.1) · MIT 소스 라이선스", "Windows 화면과 입력 처리", "WPF-LICENSE.txt") })
        {
            openSource.Children.Add(new TextBlock { Text=name,FontWeight=FontWeights.SemiBold,Margin=new Thickness(0,0,0,3) });
            openSource.Children.Add(new TextBlock { Text=description,Foreground=(Brush)FindResource("Muted"),TextWrapping=TextWrapping.Wrap });
            var noticeButton=new Button { Content="라이선스 전문 보기",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,5,0,16),Padding=new Thickness(10,4,10,4) };
            noticeButton.Click+=(_,_)=>ShowLicenseNotice(name,notice);
            openSource.Children.Add(noticeButton);
        }
        openSource.Children.Add(new TextBlock { Text="SharpCompress에는 ZstdSharp 기반 Zstandard 구현이 포함되어 있습니다.",TextWrapping=TextWrapping.Wrap });
        var thirdPartyButton=new Button { Content=".NET 제3자 고지 보기",HorizontalAlignment=HorizontalAlignment.Left,Margin=new Thickness(0,8,0,0),Padding=new Thickness(10,4,10,4) };
        thirdPartyButton.Click+=(_,_)=>ShowLicenseNotice(".NET 제3자 고지","DotNet-ThirdPartyNotices.txt");
        openSource.Children.Add(thirdPartyButton);

        var tabs=new TabControl { Margin=new Thickness(16) };
        tabs.Items.Add(new TabItem { Header="프로그램 정보",Content=new ScrollViewer { Content=program,VerticalScrollBarVisibility=ScrollBarVisibility.Auto } });
        tabs.Items.Add(new TabItem { Header="성능 테스트 결과",Content=new PerformanceResultsView() });
        tabs.Items.Add(new TabItem { Header="오픈소스 정보",Content=new ScrollViewer { Content=openSource,VerticalScrollBarVisibility=ScrollBarVisibility.Auto } });
        new Window { Title="DIMZip 정보",Owner=this,Content=tabs,Width=Math.Min(680,SystemParameters.WorkArea.Width),Height=Math.Min(520,SystemParameters.WorkArea.Height),MinWidth=380,MinHeight=320,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink") }.ShowDialog();
    }
    private void ShowLicenseNotice(string title,string fileName)
    {
        var path=Path.Combine(AppContext.BaseDirectory,fileName);
        if(!File.Exists(path)) { Info("라이선스 고지 파일을 찾을 수 없습니다: "+fileName,"오픈소스 정보"); return; }
        var content=new TextBox { Text=File.ReadAllText(path),IsReadOnly=true,TextWrapping=TextWrapping.Wrap,VerticalScrollBarVisibility=ScrollBarVisibility.Auto,HorizontalScrollBarVisibility=ScrollBarVisibility.Disabled,Margin=new Thickness(16) };
        new Window { Title=title,Owner=this,Content=content,Width=650,Height=520,MinWidth=400,MinHeight=300,WindowStartupLocation=WindowStartupLocation.CenterOwner,Background=(Brush)FindResource("Surface"),Foreground=(Brush)FindResource("Ink") }.ShowDialog();
    }
    private void ApplyCreateExtensions()
    {
        if(CreateFormatCombo==null) return;
        foreach(var item in CreateFormatCombo.Items.OfType<ListBoxItem>())
            item.IsEnabled=item.Tag is string extension && CanCreateExtension(extension);

        foreach(var item in CreateOtherFormatMenu.Items.OfType<MenuItem>())
            item.Visibility=item.Tag is string extension && CanCreateExtension(extension) ? Visibility.Visible : Visibility.Collapsed;
        CreateOtherFormatButton.Visibility=CreateOtherFormatMenu.Items.OfType<MenuItem>().Any(item=>item.Visibility==Visibility.Visible)
            ? Visibility.Visible : Visibility.Collapsed;
        UpdateCreateOtherFormatSelection();
        UpdateCreateSelectionUi();
    }
    private bool CanCreateExtension(string extension) => createExtensions.Contains(extension) && (extension!=".rar" || rarExecutable!=null);
    private void LoadSettings()
    {
        var maxWidth=Math.Max(MinWidth,SystemParameters.WorkArea.Width);
        var maxHeight=Math.Max(MinHeight,SystemParameters.WorkArea.Height);
        Width=FrameworkCompat.Clamp(Width,MinWidth,maxWidth);
        Height=FrameworkCompat.Clamp(Height,MinHeight,maxHeight);
        try
        {
            if(!File.Exists(StatePath)) return;
            var state=JsonSerializer.Deserialize<WindowSettings>(File.ReadAllText(StatePath));
            if(state==null) return;
            Width=FrameworkCompat.Clamp(state.Width,MinWidth,maxWidth);
            Height=FrameworkCompat.Clamp(state.Height,MinHeight,maxHeight);
            if(state.Left is double left && state.Top is double top && left>=SystemParameters.VirtualScreenLeft && top>=SystemParameters.VirtualScreenTop
                && left+Width<=SystemParameters.VirtualScreenLeft+SystemParameters.VirtualScreenWidth && top+Height<=SystemParameters.VirtualScreenTop+SystemParameters.VirtualScreenHeight)
            {
                WindowStartupLocation=WindowStartupLocation.Manual;
                Left=left;
                Top=top;
            }
            rarExecutablePath=state.RarExecutablePath;
            hideDefaultAppsNotice=state.HideDefaultAppsNotice;
            rarExecutable=ArchiveService.FindRarExecutable(rarExecutablePath);
            if(state.CreateExtensions is { Length: >0 }) createExtensions=state.CreateExtensions.Intersect(new[]{".zip",".7z",".dimz",".tar",".tar.gz",".rar"},StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(state.ExtractExtensions is { Length: >0 }) extractExtensions=state.ExtractExtensions.Intersect(new[]{".zip",".apk",".zip.001",".7z",".7z.001",".dimz",".tar",".tar.gz",".tgz",".rar",".gz",".bz2",".xz",".zst",".zstd"},StringComparer.OrdinalIgnoreCase).ToHashSet(StringComparer.OrdinalIgnoreCase);
            if(state.ExtractExtensionVersion<2) extractExtensions.UnionWith(new[]{".rar",".gz",".bz2",".xz",".zst",".zstd"});
            if(state.ExtractExtensionVersion<3) extractExtensions.UnionWith(new[]{".zip.001",".7z.001"});
            if(state.ExtractExtensionVersion<4) extractExtensions.Add(".apk");
            if(createExtensions.Count==0) createExtensions.Add(".zip");
            if(extractExtensions.Count==0) extractExtensions.Add(".zip");
            ApplyCreateExtensions();
            if(state.Maximized) WindowState=WindowState.Maximized;
        }
        catch(Exception ex) { vm.Log("설정 복원 실패: "+ex.Message); }
    }
    private void SaveSettings()
    {
        if(!persistSettings) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!); var temporary=StatePath+".tmp"; File.WriteAllText(temporary,JsonSerializer.Serialize(new WindowSettings { Width=RestoreBounds.IsEmpty ? Width : RestoreBounds.Width,Height=RestoreBounds.IsEmpty ? Height : RestoreBounds.Height,Left=RestoreBounds.IsEmpty ? Left : RestoreBounds.Left,Top=RestoreBounds.IsEmpty ? Top : RestoreBounds.Top,Maximized=WindowState==WindowState.Maximized,CreateExtensions=createExtensions.OrderBy(x=>x).ToArray(),ExtractExtensions=extractExtensions.OrderBy(x=>x).ToArray(),ExtractExtensionVersion=4,RarExecutablePath=rarExecutablePath,HideDefaultAppsNotice=hideDefaultAppsNotice })); if(File.Exists(StatePath)) File.Replace(temporary,StatePath,null); else File.Move(temporary,StatePath); }
        catch(Exception ex) { vm.Log("설정 저장 실패: "+ex.Message); }
    }
    private bool closeAfterOpening;
    private void Window_Closing(object? sender,CancelEventArgs e)
    {
        if(vm.Busy && OpeningBanner.IsVisible)
        {
            e.Cancel=true;
            closeAfterOpening=true;
            Cancel_Click(this,new RoutedEventArgs());
            return;
        }
        if(vm.Busy) { e.Cancel=true; if(MessageBox.Show(this,"작업이 진행 중입니다. 안전하게 취소할까요?\n취소 완료 후 창을 닫을 수 있습니다.","작업 진행 중",MessageBoxButton.YesNo)==MessageBoxResult.Yes) cancellation?.Cancel(); return; }
        if(!ConfirmLeaveDraft()) { e.Cancel=true; return; }
        vm.Active?.ClearCredentials();
        SaveSettings();
    }
    private void Minimize_Click(object sender,RoutedEventArgs e)=>WindowState=WindowState.Minimized;
    private void Maximize_Click(object sender,RoutedEventArgs e)=>WindowState=WindowState==WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void Close_Click(object sender,RoutedEventArgs e)=>Close();
    private void Window_KeyDown(object sender,KeyEventArgs e)
    {
        if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.O) { Open_Click(sender,e); e.Handled=true; }
        else if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.W) { CloseActive_Click(sender,e); e.Handled=true; }
        else if(Keyboard.Modifiers==ModifierKeys.Control && e.Key==Key.V && !vm.Busy && Keyboard.FocusedElement is not (System.Windows.Controls.Primitives.TextBoxBase or PasswordBox))
        {
            // Files copied in Explorer are received like dropped files. Text on the clipboard is ignored.
            string[] pasted=[];
            try { if(Clipboard.ContainsFileDropList()) pasted=Clipboard.GetFileDropList().Cast<string>().ToArray(); }
            catch(System.Runtime.InteropServices.ExternalException) { }
            if(pasted.Length>0) { e.Handled=true; _=ReceiveFiles(pasted); }
        }
        else if(Keyboard.Modifiers==ModifierKeys.Alt && e.SystemKey==Key.Left) Back_Click(sender,e);
        else if(Keyboard.Modifiers==ModifierKeys.Alt && e.SystemKey==Key.Right) Forward_Click(sender,e);
        else if(e.Key==Key.F5 && !vm.Busy && vm.Active is { IsCreateDraft:false } tab) _=RefreshExtractArchiveAsync(tab);
    }
    private void File_KeyDown(object sender,KeyEventArgs e) { if(e.Key==Key.Enter) { OpenEntry(); e.Handled=true; } else if(e.Key==Key.Delete) { Delete_Click(sender,e); e.Handled=true; } }
    private sealed class WindowSettings { public double Width { get; set; }=1320; public double Height { get; set; }=800; public double? Left { get; set; } public double? Top { get; set; } public bool Maximized { get; set; } public string[]? CreateExtensions { get; set; } public string[]? ExtractExtensions { get; set; } public int ExtractExtensionVersion { get; set; } public string? RarExecutablePath { get; set; } public bool HideDefaultAppsNotice { get; set; } }
}
