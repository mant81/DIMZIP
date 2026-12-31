using System.IO;
using System.IO.Compression;
using Dimzip.Core;
using System.Windows;
using System.Windows.Shell;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Dimzip.Desktop;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.Views;
using Dimzip.Desktop.ViewModels;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args) => SmokeDesktop.Run(args,RunChecks);

    private static int RunChecks(string[] args)
    {
        var logFolder=Path.Combine(Path.GetTempPath(),"dimzip-ui-log-"+Guid.NewGuid().ToString("N"));
        Environment.SetEnvironmentVariable("DIMZIP_LOG_DIR",logFolder);
        var app=new App(); app.InitializeComponent();
        SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(Dispatcher.CurrentDispatcher));
        MainWindow? window=null;
        var temporary=Path.Combine(Path.GetTempPath(),"dimzip-ui-"+Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temporary);
        try
        {
            var recoveryStore=new RecoveryKeyStore(Path.Combine(temporary,"recovery-vault"));
            string? nextArchive=null;
            var archivePickerCalls=0;
            window=new MainWindow(false,recoveryStore,()=>
            {
                archivePickerCalls++;
                var selectedPath=nextArchive;
                nextArchive=null;
                return selectedPath;
            }) { ShowActivated=false };
            int count=0;
            void Check(bool condition,string name) { if(!condition) throw new Exception(name); Console.WriteLine("PASS: "+name); count++; }
            var suggestExplorerOutput=typeof(MainWindow).GetMethod("SuggestExplorerCreateOutput",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Static)
                ?? throw new Exception("Explorer compression destination helper is missing");
            string SuggestedExplorerOutput(params string[] paths)=>(string)(suggestExplorerOutput.Invoke(null,new object?[]{paths})
                ?? throw new Exception("Explorer compression destination was not returned"));
            var explorerFolder=Directory.CreateDirectory(Path.Combine(temporary,"Explorer destination")).FullName;
            var explorerFile=Path.Combine(explorerFolder,"installer.exe"); File.WriteAllText(explorerFile,"installer");
            var selectedFolder=Directory.CreateDirectory(Path.Combine(explorerFolder,"selected folder")).FullName;
            Check(SuggestedExplorerOutput(explorerFile)==Path.Combine(explorerFolder,"installer.zip"),
                "Explorer custom compression proposes the selected file's containing folder and filename");
            Check(SuggestedExplorerOutput(selectedFolder)==Path.Combine(explorerFolder,"selected folder.zip"),
                "Explorer custom compression proposes the parent folder for a selected folder");
            var nestedFile=Path.Combine(selectedFolder,"nested.txt"); File.WriteAllText(nestedFile,"nested");
            Check(SuggestedExplorerOutput(nestedFile,selectedFolder)==Path.Combine(explorerFolder,"nested.zip"),
                "Explorer custom compression keeps nested selections outside selected source folders");
            var vm=(MainViewModel)window.DataContext;
            app.MainWindow=window;
            window.Width=1320; window.Height=800; window.Show(); Pump(); window.UpdateLayout();
            var grid=(DataGrid)window.FindName("FileGrid");
            var empty=(Grid)window.FindName("EmptyState");
            var startOpen=(Button)window.FindName("ExtractButton");
            var startCreate=(Button)window.FindName("NewArchiveButton"); var startGuide=(FrameworkElement)window.FindName("StartGuide");
            var more=(Button)window.FindName("MoreToolbarButton");
            var extract=(Button)window.FindName("ExtractButton");
            var archiveInlineExtract=(Button)window.FindName("ArchiveInlineExtractButton");
            var quickOptions=window.FindName("MoreToolbarButton") as Button ?? throw new Exception("Quick extraction menu button is missing");
            var quickExtract=window.FindName("QuickExtractItem") as MenuItem ?? throw new Exception("Quick extraction menu item is missing");
            var toolbar=(FrameworkElement)window.FindName("WorkspaceToolbar");
            var archiveStatus=(FrameworkElement)window.FindName("ArchiveStatusBar");
            var test=(Button)window.FindName("TestButton");
            var archiveSearch=(TextBox)window.FindName("ArchiveSearch");
            var extractTree=(TreeView)window.FindName("ExtractContentsTree");
            var archiveBrowser=extractTree.ContextMenu.Items.OfType<MenuItem>().Single();
            var titleElements=new[]{"MainTitleBar","MainTitleLogo","MainTitleName","MainTitleControls"}
                .Select(name=>(FrameworkElement)window.FindName(name)).ToArray();
            var titleButtons=new[]{"WorkspaceSettingsButton","MainHelpButton","MainMinimizeButton","MainMaximizeButton","MainCloseButton"}
                .Select(name=>(Button)window.FindName(name)).ToArray();
            Rect[] TitleBounds() => titleElements.Concat<FrameworkElement>(titleButtons).Select(Bounds).ToArray();
            var navigation=new[]{"NewArchiveButton","ExtractButton","SecureArchiveButton","RecoveryKeysButton"}
                .Select(name=>(Button)window.FindName(name)).ToArray();
            void CheckActiveNavigation(Button activeButton, string mode)
            {
                Check(((Border)toolbar).Background==app.Resources["Surface"]
                    && activeButton.Background==app.Resources["Accent"]
                    && activeButton.Foreground is SolidColorBrush ink && ink.Color==Colors.White
                    && navigation.All(button=>button.Height==40 && button.FontSize==16),
                    $"{mode} uses the shared white toolbar and blue active tab");
            }
            void CheckNavigation(string mode)
            {
                foreach (var width in new[]{760d,900d,1320d})
                {
                    window.Width=width; Pump(); window.UpdateLayout();
                    var bounds=navigation.Select(button=>button.TransformToAncestor(window)
                        .TransformBounds(new Rect(button.RenderSize))).ToArray();
                    Check(navigation.All(button=>button.IsVisible && button.ActualWidth>0)
                        && bounds.All(rect=>rect.Left>=0 && rect.Right<=window.ActualWidth)
                        && bounds.Zip(bounds.Skip(1),(first,second)=>first.Right<=second.Left+1).All(clear=>clear),
                        $"{mode} navigation stays in one row at {width}px");
                }
            }
            void ShowArchiveDetails()
            {
                if (extractTree.IsVisible)
                {
                    archiveBrowser.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
                    Pump();
                }
            }
            Check(vm.Active==null && grid.Items.Count==0 && app.Windows.OfType<MainWindow>().Count()==1,
                "Startup has one workspace with no injected files or tabs");
            if(!empty.IsVisible || !window.AllowDrop || !toolbar.IsVisible || !startOpen.IsVisible || !startCreate.IsVisible || archiveStatus.IsVisible)
                throw new Exception($"Startup visibility mismatch: window={window.IsVisible}, home={empty.IsVisible}, drop={window.AllowDrop}, toolbar={toolbar.IsVisible}, open={startOpen.IsVisible}, create={startCreate.IsVisible}, status={archiveStatus.IsVisible}");
            Check(true,"Startup offers open and create actions with file drop support");
            Check(!quickOptions.IsVisible && !test.IsEnabled && !archiveSearch.IsEnabled,"Archive commands are disabled without a real archive");
            var output=Path.GetFullPath(args.FirstOrDefault() ?? "artifacts/main-window.png"); Directory.CreateDirectory(Path.GetDirectoryName(output)!);
            Render(window,output);
            var help=(Button)window.FindName("MainHelpButton");
            WithPrompt<Window>(()=>help.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),prompt=>
            {
                try
                {
                    var tabs=(TabControl)prompt.Content;
                    var helpTabs=tabs.Items.OfType<TabItem>().ToArray();
                    Check(helpTabs[0].IsSelected && helpTabs[0].Content is DependencyObject helpContent
                        && TextElement.GetForeground(helpContent) is SolidColorBrush { Color: var helpInk } && helpInk!=Colors.White
                        && TextElement.GetFontWeight(helpContent)==FontWeights.Normal,
                        "Text inside the selected help tab is not drawn in the tab header's white");
                    Check(helpTabs.Select(tab=>tab.Header as string).SequenceEqual(["프로그램 정보","성능 테스트 결과","오픈소스 정보"]),
                        "Help places the performance results immediately left of open source information");
                    tabs.SelectedItem=helpTabs[1];
                    Pump(); prompt.UpdateLayout();
                    var viewer=(FlowDocumentScrollViewer)helpTabs[1].Content;
                    using var resource=typeof(MainWindow).Assembly.GetManifestResourceStream("DIMZIP_PERFORMANCE_RESULTS.md")
                        ?? throw new InvalidOperationException("Performance results are not embedded in the desktop assembly.");
                    using var reader=new StreamReader(resource);
                    var markdown=reader.ReadToEnd();
                    var metricLine=markdown.Split('\n').Single(line=>line.StartsWith("| ZIP 압축 소요 시간",StringComparison.Ordinal));
                    var expectedCells=metricLine.Split('|').Select(cell=>cell.Trim()).Where(cell=>cell.Length!=0).ToArray();
                    var resultTables=viewer.Document.Blocks.OfType<Table>().ToArray();
                    Check(resultTables.Length==2,"The performance report renders both Markdown tables as document tables");
                    var firstTableRows=resultTables[0].RowGroups.SelectMany(group=>group.Rows).ToArray();
                    static string[] ReadCells(TableRow row)=>row.Cells.Select(cell=>new TextRange(cell.ContentStart,cell.ContentEnd).Text.Trim()).ToArray();
                    var text=new TextRange(viewer.Document.ContentStart,viewer.Document.ContentEnd).Text;
                    Check(viewer.IsVisible
                        && ReadCells(firstTableRows[0]).SequenceEqual(["측정 항목","DIMZip","반디집","알집"])
                        && firstTableRows.Select(ReadCells).Any(cells=>cells.SequenceEqual(expectedCells))
                        && text.Contains("측정 조건") && text.Contains("무결성 판정"),
                        "The visible performance report shows both tables and measured values from the embedded Markdown");
                    Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"performance-results.png"));
                    prompt.Width=prompt.MinWidth;
                    prompt.Height=prompt.MinHeight;
                    Pump(); prompt.UpdateLayout();
                    var tabBounds=helpTabs.Select(tab=>tab.TransformToAncestor(tabs).TransformBounds(new Rect(tab.RenderSize))).ToArray();
                    Check(viewer.IsVisible && tabBounds.All(bounds=>bounds.Width>0 && bounds.Right<=tabs.ActualWidth+1)
                        && tabBounds.Zip(tabBounds.Skip(1),(first,second)=>first.Right<=second.Left+1).All(clear=>clear),
                        "Help tabs remain accessible on one row in the minimum-size dialog");
                    Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"performance-results-minimum.png"));
                    tabs.SelectedItem=helpTabs[2];
                    Pump(); prompt.UpdateLayout();
                    Check(helpTabs[2].Content is ScrollViewer { IsVisible:true,Content:StackPanel openSource }
                        && openSource.Children.OfType<TextBlock>().Any(block=>block.Text.Contains("SharpCompress")),
                        "The open source tab stays reachable after viewing performance results");
                }
                finally { prompt.Close(); }
            });
            Check(vm.Active==null && empty.IsVisible,"Reading performance results leaves the startup workspace intact");
            var shellDirectory=Path.Combine(temporary,"Explorer commands");
            Directory.CreateDirectory(shellDirectory);
            var shellSource=Path.Combine(shellDirectory,"source file.txt");
            var shellBytes=TestData.RandomBytes(4096);
            File.WriteAllBytes(shellSource,shellBytes);
            var occupiedZip=Path.Combine(shellDirectory,"source file.txt.zip");
            File.WriteAllText(occupiedZip,"keep existing ZIP");
            void CheckShellOperation(string[] arguments,string expectedStatus,string? imageName=null)
            {
                var progress=new QuickOperationWindow(arguments) { ShowActivated=false };
                progress.Show();
                Await(progress.Completion);
                Pump();
                try
                {
                    var status=(TextBlock)progress.FindName("StatusText");
                    var bar=(ProgressBar)progress.FindName("OperationProgress");
                    var close=(Button)progress.FindName("ActionButton");
                    Check(status.Text==expectedStatus && !bar.IsIndeterminate && bar.Value==100
                        && close.IsEnabled && (string)close.Content=="닫기"
                        && app.Windows.OfType<MainWindow>().Single()==window,
                        "Explorer command completes in its standalone status window");
                    if(imageName is not null) Render(progress,Path.Combine(Path.GetDirectoryName(output)!,imageName));
                }
                finally { progress.Close(); }
            }
            CheckShellOperation(["--quick-create",".zip",shellSource],"압축을 완료했습니다.","explorer-create-status.png");
            var shellZip=Directory.GetFiles(shellDirectory,"*.zip").Single(path=>path!=occupiedZip);
            Check(Path.GetFileName(shellZip)=="source file.txt (2).zip","Explorer quick ZIP keeps the selected filename and leaves the existing output intact");            // Several selected items: one archive each, or one archive for all of them.
            var batchDirectory=Directory.CreateDirectory(Path.Combine(temporary,"묶음 폴더")).FullName;
            var batchFirst=Path.Combine(batchDirectory,"첫째.txt"); var batchSecond=Path.Combine(batchDirectory,"second.bin");
            var batchFolder=Directory.CreateDirectory(Path.Combine(batchDirectory,"하위")).FullName;
            var batchFirstBytes=TestData.RandomBytes(3000); var batchSecondBytes=TestData.RandomBytes(5000); var batchInnerBytes=TestData.RandomBytes(700);
            File.WriteAllBytes(batchFirst,batchFirstBytes); File.WriteAllBytes(batchSecond,batchSecondBytes); File.WriteAllBytes(Path.Combine(batchFolder,"inner.dat"),batchInnerBytes);
            byte[] ZipEntryBytes(string archive,string entry)
            {
                using var zip=ZipFile.OpenRead(archive);
                using var data=zip.GetEntry(entry)!.Open();
                using var copy=new MemoryStream(); data.CopyTo(copy); return copy.ToArray();
            }
            CheckShellOperation(["--quick-create-each",".zip",batchFirst,batchSecond,batchFolder],"압축을 완료했습니다.","explorer-create-each.png");
            Check(Directory.GetFiles(batchDirectory,"*.zip").Select(Path.GetFileName).OrderBy(name=>name,StringComparer.Ordinal)
                    .SequenceEqual(new[]{"second.bin.zip","첫째.txt.zip","하위.zip"}.OrderBy(name=>name,StringComparer.Ordinal))
                && ZipEntryBytes(Path.Combine(batchDirectory,"첫째.txt.zip"),"첫째.txt").SequenceEqual(batchFirstBytes)
                && ZipEntryBytes(Path.Combine(batchDirectory,"second.bin.zip"),"second.bin").SequenceEqual(batchSecondBytes)
                && ZipEntryBytes(Path.Combine(batchDirectory,"하위.zip"),"하위/inner.dat").SequenceEqual(batchInnerBytes),
                "Explorer compress-each makes one verified ZIP beside every selected item");
            CheckShellOperation(["--quick-create-all",".zip",batchFirst,batchSecond,batchFolder],"압축을 완료했습니다.","explorer-create-all.png");
            var bundleZip=Path.Combine(batchDirectory,"묶음 폴더.zip");
            using(var bundle=ZipFile.OpenRead(bundleZip))
                Check(bundle.Entries.Select(entry=>entry.FullName).OrderBy(name=>name,StringComparer.Ordinal)
                        .SequenceEqual(new[]{"second.bin","첫째.txt","하위/","하위/inner.dat"}.OrderBy(name=>name,StringComparer.Ordinal)),
                    "Explorer compress-together stores every selected item in one ZIP named after their folder");
            Check(ZipEntryBytes(bundleZip,"첫째.txt").SequenceEqual(batchFirstBytes) && ZipEntryBytes(bundleZip,"하위/inner.dat").SequenceEqual(batchInnerBytes)
                && File.ReadAllBytes(batchFirst).SequenceEqual(batchFirstBytes) && File.ReadAllBytes(batchSecond).SequenceEqual(batchSecondBytes),
                "Explorer compress-together restores the selected bytes and leaves the sources unchanged");
            CheckShellOperation(["--quick-create-all",".zip",batchFirst,batchSecond],"압축을 완료했습니다.");
            Check(File.Exists(Path.Combine(batchDirectory,"묶음 폴더 (2).zip")) && new FileInfo(bundleZip).Length>0,
                "A second compress-together keeps the earlier archive and numbers the new one");
            CheckShellOperation(["--quick-create-each",".7z",batchFirst,batchFolder],"압축을 완료했습니다.");
            CheckShellOperation(["--quick-create-all",".7z",batchFirst,batchSecond,batchFolder],"압축을 완료했습니다.","explorer-create-all-7z.png");
            var sevenEach=Path.Combine(batchDirectory,"하위.7z"); var sevenAll=Path.Combine(batchDirectory,"묶음 폴더.7z");
            var sevenEngine=new ArchiveService();
            var sevenAllOut=Path.Combine(temporary,"batch-7z-all"); var sevenEachOut=Path.Combine(temporary,"batch-7z-each");
            Await(sevenEngine.ExtractToNewDirectoryAsync(sevenAll,sevenAllOut)); Await(sevenEngine.ExtractToNewDirectoryAsync(sevenEach,sevenEachOut));
            Check(File.Exists(Path.Combine(batchDirectory,"첫째.txt.7z"))
                && File.ReadAllBytes(Path.Combine(sevenEachOut,"하위","inner.dat")).SequenceEqual(batchInnerBytes)
                && File.ReadAllBytes(Path.Combine(sevenAllOut,"첫째.txt")).SequenceEqual(batchFirstBytes)
                && File.ReadAllBytes(Path.Combine(sevenAllOut,"second.bin")).SequenceEqual(batchSecondBytes)
                && File.ReadAllBytes(Path.Combine(sevenAllOut,"하위","inner.dat")).SequenceEqual(batchInnerBytes),
                "Explorer compress-each and compress-together also make 7Z archives that restore the selected bytes");
            var batchMissing=new QuickOperationWindow(["--quick-create-each",".zip",batchFirst,Path.Combine(batchDirectory,"없는 파일.txt")]) { ShowActivated=false };
            batchMissing.Show(); Await(batchMissing.Completion); Pump();
            try
            {
                Check(!((TextBlock)batchMissing.FindName("StatusText")).Text.Contains("완료") && !File.Exists(Path.Combine(batchDirectory,"첫째.txt (2).zip")),
                    "Compress-each refuses the whole selection when an item is missing");
            }
            finally { batchMissing.Close(); }
            var video=Path.Combine(temporary,"영상 복사본.mp4");
            var chunk=new byte[1024*1024];
            var randomVideo=new Random(721);
            using(var videoStream=File.Create(video))
                for(var i=0;i<32;i++) { randomVideo.NextBytes(chunk); videoStream.Write(chunk,0,chunk.Length); }
            var quickVideo=new QuickOperationWindow(["--quick-create",".zip",video]) { ShowActivated=false };
            var videoBar=(ProgressBar)quickVideo.FindName("OperationProgress");
            var videoStatus=(TextBlock)quickVideo.FindName("StatusText");
            var videoBytes=(TextBlock)quickVideo.FindName("TransferText");
            var videoRemaining=(TextBlock)quickVideo.FindName("RemainingText");
            var sawBytes=false;
            var sawRemainingEstimate=false;
            videoBar.ValueChanged+=(_,change)=>
            {
                if(!sawBytes && change.NewValue is >0 and <100 && !videoBar.IsIndeterminate
                    && videoStatus.Text=="압축하는 중…" && videoBytes.Text.Contains(" / "))
                {
                    sawBytes=true;
                    quickVideo.Dispatcher.BeginInvoke(new Action(()=>
                    {
                        Check(quickVideo.WindowState==WindowState.Minimized &&
                            quickVideo.TaskbarItemInfo.ProgressState==TaskbarItemProgressState.Normal &&
                            quickVideo.TaskbarItemInfo.ProgressValue==videoBar.Value/100d,
                            "Minimized taskbar tracks measured ZIP progress");
                        sawRemainingEstimate=videoRemaining.IsVisible
                            && (videoRemaining.Text.StartsWith("남은 약 ",StringComparison.Ordinal) || videoRemaining.Text=="남은 1초 이내");
                        Check(sawRemainingEstimate,
                            "Explorer quick compression shows an input-size ETA beside elapsed time");
                        quickVideo.WindowState=WindowState.Normal;
                        quickVideo.UpdateLayout();
                        Render(quickVideo,Path.Combine(Path.GetDirectoryName(output)!,"quick-video-progress.png"));
                    }));
                }
            };
            quickVideo.Show();
            quickVideo.WindowState=WindowState.Minimized;
            Check(quickVideo.ResizeMode==ResizeMode.CanMinimize && quickVideo.ShowInTaskbar &&
                quickVideo.WindowState==WindowState.Minimized, "Explorer progress can minimize to the taskbar");
            Await(quickVideo.Completion); Pump();
            Check(quickVideo.WindowState==WindowState.Normal, "Explorer progress restores after receiving compressed bytes while minimized");
            Check(sawBytes && videoBar.Value==100 && File.Exists(video+".zip"),
                "Explorer ZIP shows measured single-file byte progress before verification and completes");
            Check(sawRemainingEstimate && !videoRemaining.IsVisible,
                "Explorer ZIP hides its ETA after verified completion");
            Check(quickVideo.TaskbarItemInfo.ProgressValue==1 && quickVideo.TaskbarItemInfo.Overlay!=null &&
                quickVideo.TaskbarItemInfo.Description.Contains("완료"), "Taskbar shows verified completion");
            quickVideo.Close();
            using(var videoZip=ZipFile.OpenRead(video+".zip"))
            using(var restored=videoZip.Entries.Single().Open())
            using(var original=File.OpenRead(video))
            using(var sha=System.Security.Cryptography.SHA256.Create())
                Check(sha.ComputeHash(restored).SequenceEqual(sha.ComputeHash(original)),
                    "Explorer ZIP restores the full video fixture byte for byte");
            var videoFolder = Directory.CreateDirectory(Path.Combine(temporary, "영상 폴더")).FullName;
            File.Copy(video, Path.Combine(videoFolder, "large.mp4"));
            var folderWindow = new QuickOperationWindow(["--quick-create", ".zip", videoFolder]) { ShowActivated=false };
            var folderBar = (ProgressBar)folderWindow.FindName("OperationProgress");
            var folderEta = (TextBlock)folderWindow.FindName("RemainingText");
            var folderStatus = (TextBlock)folderWindow.FindName("StatusText");
            var measuredFolder = false;
            folderBar.ValueChanged += (_, change) =>
            {
                if (change.NewValue is > 0 and < 99 && !folderBar.IsIndeterminate &&
                    folderStatus.Text == "압축하는 중…" && folderEta.IsVisible &&
                    folderEta.Text.StartsWith("남은 ") && !folderEta.Text.Contains("계산 중"))
                    measuredFolder = true;
            };
            folderWindow.Show();
            Await(folderWindow.Completion); Pump();
            Check(measuredFolder && folderBar.Value == 100 && File.Exists(videoFolder + ".zip"),
                "Explorer folder ZIP displays overall byte progress and ETA while compressing its first file");
            folderWindow.Close();
            var unpack = new QuickOperationWindow(["--quick-extract", "folder", videoFolder + ".zip"]) { ShowActivated = false };
            var currentBar = (ProgressBar)unpack.FindName("FileProgress");
            var sawCurrentFile = false;
            currentBar.ValueChanged += (_, change) =>
            {
                if (change.NewValue is > 0 and < 100 &&
                    ((TextBlock)unpack.FindName("FileLabel")).Text == "현재 파일" &&
                    ((TextBlock)unpack.FindName("DetailText")).Text == "large.mp4")
                    sawCurrentFile = true;
            };
            unpack.Show();
            Await(unpack.Completion); Pump();
            Check(sawCurrentFile && currentBar.Value == 100,
                "Explorer extraction shows the current filename and bytes before the first file finishes");
            unpack.Close();
            // A non-media input exercises LZMA2, not the MP4 Copy shortcut.
            var cancelSource=Path.Combine(temporary,"cancel-large.bin");
            File.Copy(video,cancelSource);
            var cancelWindow=new QuickOperationWindow(["--quick-create",".7z",cancelSource]) { ShowActivated=false };
            var cancelStatus=(TextBlock)cancelWindow.FindName("StatusText");
            var cancelAction=(Button)cancelWindow.FindName("ActionButton");
            var cancelBar=(ProgressBar)cancelWindow.FindName("OperationProgress");
            var cancelRemaining=(TextBlock)cancelWindow.FindName("RemainingText");
            cancelWindow.Show();
            WaitUntil(()=>cancelStatus.Text=="압축하는 중…" && cancelBar.Value>0 && cancelBar.Value<100);
            Check(cancelRemaining.IsVisible,"Explorer 7Z shows an estimated remaining time during compression");
            var stopWatch=System.Diagnostics.Stopwatch.StartNew();
            cancelAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(!cancelAction.IsEnabled && !cancelBar.IsVisible && cancelStatus.Text=="취소 중…",
                "Cancel immediately stops progress feedback during single-file LZMA2 compression");
            Check(!cancelRemaining.IsVisible,"Explorer progress hides the ETA while cancelling");
            Await(cancelWindow.Completion);
            stopWatch.Stop();
            Check(cancelStatus.Text=="작업을 취소했습니다." && cancelAction.IsEnabled
                && !Directory.EnumerateFiles(temporary,"cancel-large.bin.7z*").Any()
                && File.ReadAllBytes(cancelSource).SequenceEqual(File.ReadAllBytes(video)),
                $"7Z cancel preserves source and removes staged output in {stopWatch.ElapsedMilliseconds} ms");
            Check(cancelWindow.TaskbarItemInfo.ProgressState==TaskbarItemProgressState.None &&
                cancelWindow.TaskbarItemInfo.Overlay!=null && cancelWindow.TaskbarItemInfo.Description.Contains("취소"),
                "Cancelled taskbar clears progress and shows cancellation");
            cancelWindow.Close();
            var remaining=typeof(QuickOperationWindow).GetMethod("EstimateRemaining",System.Reflection.BindingFlags.Static|System.Reflection.BindingFlags.NonPublic)!;
            double? Left(double spent,double fraction)=>(double?)remaining.Invoke(null,[spent,fraction]);
            Check(Left(1,.5)==null && Left(10,.5)==10 && Left(300,.5)==300 && Left(20,1)==0,
                "Extraction remaining time follows measured progress and grows when progress stalls");
            var shellZipHash=TestData.HashData(File.ReadAllBytes(shellZip));
            var occupiedFolder=Directory.CreateDirectory(Path.Combine(shellDirectory,Path.GetFileNameWithoutExtension(shellZip))).FullName;
            var occupiedFile=Path.Combine(occupiedFolder,"keep.txt");
            File.WriteAllText(occupiedFile,"keep existing folder");
            CheckShellOperation(["--quick-extract","folder",shellZip],"압축 풀기를 완료했습니다.","explorer-extract-status.png");
            var extractedShellFolder=Directory.GetDirectories(shellDirectory).Single(path=>path!=occupiedFolder);
            Check(File.ReadAllBytes(Path.Combine(extractedShellFolder,Path.GetFileName(shellSource))).SequenceEqual(shellBytes)
                && File.ReadAllText(occupiedZip)=="keep existing ZIP" && File.ReadAllText(occupiedFile)=="keep existing folder"
                && File.ReadAllBytes(shellSource).SequenceEqual(shellBytes)
                && TestData.HashData(File.ReadAllBytes(shellZip)).SequenceEqual(shellZipHash),
                "Explorer create and extraction round trip avoids collisions and preserves both inputs");
            var shellHere=Directory.CreateDirectory(Path.Combine(shellDirectory,"here")).FullName;
            var hereArchive=Path.Combine(shellHere,"direct.zip");
            File.Copy(shellZip,hereArchive);
            var directFile=Path.Combine(shellHere,Path.GetFileName(shellSource));
            CheckShellOperation(["--quick-extract","here",hereArchive],"압축 풀기를 완료했습니다.");
            Check(File.ReadAllBytes(directFile).SequenceEqual(shellBytes) && !Directory.Exists(Path.Combine(shellHere,"direct")),
                "Explorer extract-here publishes a verified file beside the archive");

            CheckShellOperation(["--quick-extract","smart",hereArchive],"압축 풀기를 완료했습니다.");
            Check(File.ReadAllBytes(directFile).SequenceEqual(shellBytes)
                && File.ReadAllBytes(Path.Combine(shellHere,"direct",Path.GetFileName(shellSource))).SequenceEqual(shellBytes),
                "Explorer smart extraction uses a named folder when a root entry already exists");

            var smartArchive=Path.Combine(shellHere,"smart.zip");
            using(var smart=ZipFile.Open(smartArchive,ZipArchiveMode.Create))
                smart.CreateEntryFromFile(shellSource,"폴더/원본.txt");
            CheckShellOperation(["--quick-extract","smart",smartArchive],"압축 풀기를 완료했습니다.");
            Check(!Directory.Exists(Path.Combine(shellHere,"smart"))
                && File.ReadAllBytes(Path.Combine(shellHere,"폴더","원본.txt")).SequenceEqual(shellBytes),
                "Explorer smart extraction puts an existing archive root alongside the archive");

            var multiArchive=Path.Combine(shellHere,"multi.zip");
            using(var multi=ZipFile.Open(multiArchive,ZipArchiveMode.Create))
            {
                multi.CreateEntryFromFile(shellSource,"one.txt");
                multi.CreateEntryFromFile(shellSource,"two.txt");
            }
            CheckShellOperation(["--quick-extract","smart",multiArchive],"압축 풀기를 완료했습니다.");
            Check(Directory.GetFiles(Path.Combine(shellHere,"multi")).Length==2 && !File.Exists(Path.Combine(shellHere,"one.txt")),
                "Explorer smart extraction groups multiple archive roots under a new folder");

            var invalidShellZip=Path.Combine(shellDirectory,"damaged.zip");
            File.WriteAllBytes(invalidShellZip,shellBytes);
            var failedShellOperation=new QuickOperationWindow(["--quick-extract",invalidShellZip]) { ShowActivated=false };
            failedShellOperation.Show();
            Await(failedShellOperation.Completion);
            Pump();
            try
            {
                Check(failedShellOperation.TaskbarItemInfo.ProgressState==TaskbarItemProgressState.Error &&
                    failedShellOperation.TaskbarItemInfo.Overlay!=null, "Failed extraction shows taskbar error");
                var status=(TextBlock)failedShellOperation.FindName("StatusText");
                var bar=(ProgressBar)failedShellOperation.FindName("OperationProgress");
                Check(!status.Text.Contains("완료") && !bar.IsIndeterminate && bar.Value<100
                    && !Directory.Exists(Path.Combine(shellDirectory,"damaged"))
                    && File.ReadAllBytes(invalidShellZip).SequenceEqual(shellBytes),
                    "A damaged Explorer extraction reports failure without publishing output or changing its archive");
            }
            finally { failedShellOperation.Close(); }
            window.Width=1041; window.Height=787; Pump(); window.UpdateLayout();
            var homeTitleBounds=TitleBounds();
            Check(titleButtons.All(button=>
            {
                var bounds=Bounds(button);
                var hit=window.InputHitTest(new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2)) as DependencyObject;
                return button.IsVisible && System.Windows.Shell.WindowChrome.GetIsHitTestVisibleInChrome(button)
                    && hit is not null && (ReferenceEquals(hit,button) || button.IsAncestorOf(hit));
            }),"The startup page exposes all shared title bar buttons to pointer and window chrome input");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"shared-title-home.png"));
            window.Width=760; window.Height=520; Pump(); window.UpdateLayout();
            var startOpenBounds=startOpen.TransformToAncestor(window).TransformBounds(new Rect(startOpen.RenderSize)); var startGuideBounds=startGuide.TransformToAncestor(window).TransformBounds(new Rect(startGuide.RenderSize));
            var startCreateBounds=startCreate.TransformToAncestor(window).TransformBounds(new Rect(startCreate.RenderSize));
            Check(startOpen.IsVisible && startCreate.IsVisible && startOpenBounds.Top>=36 && startCreateBounds.Right<=window.ActualWidth && startGuide.IsVisible && startGuideBounds.Top>=startOpenBounds.Bottom && startGuideBounds.Bottom<=window.ActualHeight && startGuideBounds.Left>=0 && startGuideBounds.Right<=window.ActualWidth && window.FindName("StartOpenButton")==null && window.FindName("StartCreateButton")==null,"The start screen shows only guidance below the top actions at 760x520");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"startup-small.png"));
            window.Width=1320; window.Height=800; Pump(); window.UpdateLayout();

            // All displayed entries are loaded from real ZIPs in this test-only directory.
            var readme=Path.Combine(temporary,"README.md"); File.WriteAllText(readme,"실제 파일로 생성·열기·검사·해제 검증");
            var source=Path.Combine(temporary,"src"); Directory.CreateDirectory(source); File.WriteAllText(Path.Combine(source,"main.cs"),"class RealFile { }");
            var zipPath=Path.Combine(temporary,"project.zip");
            startCreate.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            window.Width=1041; window.Height=787; Pump(); window.UpdateLayout();
            Check(TitleBounds().SequenceEqual(homeTitleBounds) && app.Windows.OfType<MainWindow>().Single()==window,
                "Compression opens in the same window with identical title bar geometry");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"shared-title-compression.png"));
            CheckNavigation("Compression");
            CheckActiveNavigation(navigation[0],"Compression");
            Check(vm.Active?.IsCreateDraft==true && vm.CreateSources.Count==0 && !test.IsEnabled,"Create entry opens an empty workspace without enabling archive commands");
            var emptyDraft=vm.Active!;
            var formats=(ListBox)window.FindName("CreateFormatCombo");
            var levels=(ComboBox)window.FindName("CreateLevelCombo");
            string[] ReadLevelLabels()
            {
                levels.IsDropDownOpen=true; Pump();
                try
                {
                    return Enumerable.Range(0,levels.Items.Count).Select(index=>
                    {
                        var row=(ComboBoxItem)levels.ItemContainerGenerator.ContainerFromIndex(index);
                        return FindVisualChild<TextBlock>(row)?.Text ?? throw new Exception("Missing compression level label");
                    }).ToArray();
                }
                finally { levels.IsDropDownOpen=false; Pump(); }
            }
            Check(Equals(levels.SelectedValue,ArchiveCompressionLevel.Balanced)
                && ReadLevelLabels().SequenceEqual(["기본 · 균형","빠르게 · 압축률 낮음","높게 · 압축률 높음"]),
                "ZIP shows clear relative compression levels and initially selects the balanced encoder");
            formats.SelectedIndex=1; Pump();
            Check(!levels.IsEnabled && levels.Items.Count==1
                && levels.Text=="기본 · 고정" && Equals(levels.SelectedValue,ArchiveCompressionLevel.Balanced),
                "7Z exposes only its fixed encoder level");
            var selectedFormat=FindVisualChild<Border>((ListBoxItem)formats.SelectedItem);
            Check(selectedFormat?.BorderBrush is null or SolidColorBrush { Color.A: 0 }
                && selectedFormat?.Background is not null,
                "The selected compression format has a fill and no visible border");
            formats.SelectedIndex=0; Pump();
            window.ShowCreateExplorer([readme,source],zipPath); Pump();
            var createGrid=(DataGrid)window.FindName("CreateFileGrid");
            Check(((FrameworkElement)window.FindName("CreateExplorerPanel")).IsVisible && createGrid.Items.Count==2 && !File.Exists(zipPath),"Selected files and folders appear in the main explorer before archive creation");
            var sourceCount=(TextBlock)window.FindName("CreateSummaryCount");
            var sourceSize=(TextBlock)window.FindName("CreateSummarySize");
            WaitUntil(()=>!sourceSize.Text.Contains("계산 중"));
            var totalSize=new FileInfo(readme).Length+new FileInfo(Path.Combine(source,"main.cs")).Length;
            Check(sourceCount.IsVisible && sourceSize.IsVisible
                && sourceSize.Text.Contains(EntryRow.FormatSize(totalSize)),
                "Folder source scan shows the total size of actual inputs in the list footer");
            var verifyCreate=(CheckBox)window.FindName("CreateVerifyCheck");
            Check(verifyCreate.IsChecked==true && !verifyCreate.IsEnabled,
                "Archive creation always runs the required verification");
            levels.SelectedIndex=1;
            var shellSecond=Path.Combine(temporary,"공백 문서.txt"); File.WriteAllText(shellSecond,"shell input");
            var shellFolder=Path.Combine(temporary,"빈 폴더"); Directory.CreateDirectory(shellFolder);
            window.ShowCreateExplorer([shellSecond,shellFolder]); Pump();
            Check(vm.Active==emptyDraft && vm.CreateSources.Count==4,"Mixed files and folders are added to the same new-archive workspace");
            vm.CreateSources[3].IsIncluded=false;
            vm.CreateSources.RemoveAt(2);
            var createPathEditor=(TextBox)window.FindName("CreateOutputInput");
            var createPathPreview=(TextBlock)window.FindName("CreateOutputPreview");
            var createLocation=(FrameworkElement)window.FindName("CreateLocationCard");
            string DisplayedCreatePath() => createPathEditor.Text;
            Check(DisplayedCreatePath()==zipPath && Equals(levels.SelectedValue,ArchiveCompressionLevel.Fast),"Adding and removing sources preserves path and compression level");
            Check(createPathPreview.TextWrapping==TextWrapping.NoWrap && createPathEditor.TextWrapping==TextWrapping.NoWrap,
                "The output path preview and editor both stay on one line");
            window.Width=828; window.Height=913; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-reference-size.png"));
            window.Width=1402; window.Height=1122; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-wide.png"));
            window.Width=936; window.Height=641; Pump(); window.UpdateLayout();
            var visibleMainFormats=formats.Items.OfType<ListBoxItem>().Where(item=>item.IsVisible).ToArray();
            Check(visibleMainFormats.Select(item=>item.Content?.ToString()).SequenceEqual(["ZIP","7Z","DIMZ"])
                && visibleMainFormats.All(item=>Math.Abs(Bounds(item).Top-Bounds(visibleMainFormats[0]).Top)<1)
                && !((FrameworkElement)window.FindName("CreateEncryptionPanel")).IsVisible,
                "Common archive formats fit a single row and ZIP omits its inactive password editor");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-clean-936.png"));
            window.Width=1041; window.Height=787; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-1041.png"));
            var shortDestination=Path.Combine(Path.GetPathRoot(temporary)!,"archives","project.zip");
            createPathEditor.Text=shortDestination; Pump();
            Check(createPathPreview.Text==shortDestination,"A short destination is displayed without shortening");
            var readableFolder=Path.Combine(temporary,"Documents and project archives","Longer destination folder");
            var readableDestination=Path.Combine(readableFolder,"installer-package-4_4_198.zip");
            createPathEditor.Text=readableDestination; Pump(); window.UpdateLayout();
            Check(createPathPreview.Text.Contains('…')
                && createPathPreview.Text.StartsWith(Path.GetPathRoot(readableDestination)!,StringComparison.OrdinalIgnoreCase)
                && createPathPreview.Text.EndsWith(Path.GetFileName(readableDestination),StringComparison.Ordinal)
                && DisplayedCreatePath()==readableDestination && Equals(createPathEditor.ToolTip,readableDestination),
                "A long destination shows its root and filename with the full path retained for editing and hover");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-destination-1041.png"));
            vm.Busy=true; Pump();
            Check(!createPathEditor.IsEnabled && !((Button)window.FindName("BrowseCreateOutputButton")).IsEnabled,
                "Compression destination editing and browsing are disabled during work");
            vm.Busy=false; Pump();
            createPathEditor.Text="relative.zip"; Pump();
            Check(!((Button)window.FindName("CreateArchiveButton")).IsEnabled
                && ((TextBlock)window.FindName("CreateDestinationHint")).IsVisible,
                "A relative destination remains invalid while editing the displayed fields");
            createPathEditor.Text=zipPath;
            window.Width=1320; window.Height=800; Pump();
            var cancelled=false;
            var progressPreview=new CreationProgressWindow(window,zipPath,()=>cancelled=true);
            progressPreview.Show(); Pump();
            var progressHeights=new List<double> { progressPreview.ActualHeight };
            void RecordProgressHeight() { Pump(); progressPreview.UpdateLayout(); progressHeights.Add(progressPreview.ActualHeight); }
            progressPreview.Update(new ArchiveCreationProgress(ArchiveOperationPhase.Compressing,null,0,null));
            RecordProgressHeight();
            progressPreview.Update(new ArchiveCreationProgress(ArchiveOperationPhase.Compressing,"README.md",1,4,50,100));
            RecordProgressHeight();
            Render(progressPreview,Path.Combine(Path.GetDirectoryName(output)!,"creation-progress.png"));
            Check(((TextBlock)progressPreview.FindName("Count")).Text.Contains("1 / 4") && ((TextBlock)progressPreview.FindName("FilePercent")).Text=="현재 파일 50%"
                && ((TextBlock)progressPreview.FindName("Phase")).Text.StartsWith("전체 ")
                && ((TextBlock)progressPreview.FindName("FileBytes")).Text==$"{50:N1} B / {100:N1} B","Progress distinguishes processed items and current file bytes");
            ((Button)progressPreview.FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            progressPreview.Update(new ArchiveCreationProgress(ArchiveOperationPhase.Verifying,"README.md",1,1));
            Check(cancelled && ((TextBlock)progressPreview.FindName("Heading")).Text=="취소 중","Cancellation ignores late progress until the operation finishes");
            RecordProgressHeight();
            progressPreview.Finish("압축을 완료하지 못했습니다",string.Join(" ",Enumerable.Repeat("링크(심볼릭 링크·연결 폴더)는 압축하거나 풀 위치로 쓸 수 없습니다: C:\\긴 경로\\하위 폴더\\link",4)));
            RecordProgressHeight();
            Render(progressPreview,Path.Combine(Path.GetDirectoryName(output)!,"creation-progress-failed.png"));
            Check(progressHeights[0]>0 && progressHeights.All(height=>height==progressHeights[0]),
                "The in-app progress window keeps one height while preparing, compressing, cancelling and showing a long error");
            ((Button)progressPreview.FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var missingOutput=Path.Combine(temporary,"missing-output.zip");
            Await(window.CreateArchiveAsync(missingOutput,[Path.Combine(temporary,"missing-input")])); Pump();
            var failedDialog=window.OwnedWindows.OfType<CreationProgressWindow>().Single();
            Check(!window.IsEnabled && ((TextBlock)failedDialog.FindName("Heading")).Text=="압축을 완료하지 못했습니다" && !File.Exists(missingOutput),"Failed creation shows its error and preserves the workspace until confirmation");
            ((Button)failedDialog.FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Await(window.CreateSelectedSourcesAsync()); Pump();
            var creationDialog=window.OwnedWindows.OfType<CreationProgressWindow>().Single();
            var dialogHeading=(TextBlock)creationDialog.FindName("Heading");
            var dialogAction=(Button)creationDialog.FindName("Action");
            Check(!window.IsEnabled && creationDialog.IsVisible && dialogHeading.Text=="압축을 완료했습니다" && (string)dialogAction.Content=="확인","Creation displays a completion confirmation after verified publication");
            dialogAction.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(window.IsEnabled,"Confirming the result returns control to the workspace");
            var openResult=(Button)window.FindName("OpenCreateResultButton");
            Check(File.Exists(zipPath) && vm.Active==emptyDraft && openResult.IsVisible && openResult.IsEnabled,"Creation keeps its completion actions visible until the result is opened");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"create-tab.png"));
            var removeSelected=(Button)window.FindName("ToolbarRemoveSourceButton"); var sourcesHeader=(FrameworkElement)window.FindName("CreateSourcesPanel");
            var sourcesTitle=(FrameworkElement)window.FindName("CreateSourcesTitle");
            foreach(var headerWidth in new[]{640d,700,760,828,900,1000,1100,1320})
            {
                window.Width=headerWidth; Pump(); window.UpdateLayout(); Pump(); window.UpdateLayout();
                var headerBounds=sourcesHeader.TransformToAncestor(window).TransformBounds(new Rect(sourcesHeader.RenderSize));
                var removeBounds=removeSelected.TransformToAncestor(window).TransformBounds(new Rect(removeSelected.RenderSize));
                var titleBounds=sourcesTitle.TransformToAncestor(window).TransformBounds(new Rect(sourcesTitle.RenderSize));
                // Hit testing sees what is really drawn: a clipped edge of the button is not there to be hit.
                bool Drawn(Point point)
                {
                    for(var hit=VisualTreeHelper.HitTest(window,point)?.VisualHit;hit!=null;hit=VisualTreeHelper.GetParent(hit)) if(hit==removeSelected) return true;
                    return false;
                }
                var removeMiddle=(removeBounds.Top+removeBounds.Bottom)/2;
                Check(removeSelected.IsVisible && Drawn(new Point(removeBounds.Right-2,removeMiddle)) && Drawn(new Point(removeBounds.Left+2,removeMiddle))
                    && removeBounds.Right<=headerBounds.Right-1 && removeBounds.Left>=headerBounds.Left+1
                    && (removeBounds.Top>=titleBounds.Bottom-.5 || removeBounds.Left>=titleBounds.Right-.5),
                    $"The remove-selected button is fully visible beside or below the heading at window width {headerWidth}");
                if(headerWidth==828) Render(window,Path.Combine(Path.GetDirectoryName(output)!,"create-header-828.png"));
            }
            window.Width=1320; Pump(); window.UpdateLayout();
            openResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            var first=vm.Active ?? throw new Exception("Create result did not open its real ZIP output");
            Check(first.FilePath==zipPath && first.Items.Count==3,"Opening the verified result shows only the checked compression sources");
            Check(first.Items.All(x=>x.Integrity==IntegrityState.NotChecked),"Newly opened data has no fabricated inspection status");
            var extractWorkspace=(FrameworkElement)window.FindName("ExtractWorkspacePanel");
            var extractPath=(TextBox)window.FindName("ExtractPathInput");
            var extractLocation=(FrameworkElement)window.FindName("ExtractLocationCard");
            var extractPathPreview=(TextBlock)window.FindName("ExtractPathPreview");
            var extractBrowse=(Button)window.FindName("ExtractWorkspaceBrowse");
            var extractStart=(Button)window.FindName("ExtractWorkspaceStart");
            var extractArchiveName=(TextBlock)window.FindName("ExtractArchiveName");
            var extractArchiveSummary=(TextBlock)window.FindName("ExtractArchiveSummary");
            var extractHeading=(FrameworkElement)window.FindName("ExtractContentsTitleGroup");
            var sameLocation=(CheckBox)window.FindName("ExtractWorkspaceSameLocation");
            var overwrite=(CheckBox)window.FindName("ExtractWorkspaceOverwrite");
            var changeArchive=(Button)window.FindName("ExtractWorkspaceChangeFile");
            var splitInfo=(FrameworkElement)window.FindName("ExtractSplitInfo");
            Check(extractWorkspace.IsVisible && extractTree.Items.Count==2 && !grid.IsVisible,
                "Opening a real archive displays the extraction workspace and actual archive tree");
            Check(changeArchive.IsVisible && changeArchive.IsEnabled && !splitInfo.IsVisible,
                "Ordinary archives can be changed from the workspace and show no split information");
            var changePickerCalls=archivePickerCalls;
            changeArchive.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(archivePickerCalls==changePickerCalls+1 && vm.Active==first && extractWorkspace.IsVisible,
                "Canceling file change preserves the current extraction workspace");
            Check(extractArchiveName.IsVisible && extractArchiveName.Text==Path.GetFileName(zipPath)
                && extractArchiveSummary.Text=="ZIP 파일 · "+EntryRow.FormatSize(new FileInfo(zipPath).Length)
                && Equals(extractArchiveName.ToolTip,zipPath),"The extraction contents header shows the archive name, format and actual size");
            Check(sameLocation.IsChecked==true && extractPath.Text.TrimEnd(Path.DirectorySeparatorChar)==Path.Combine(temporary,"project")
                && extractStart.IsEnabled && !overwrite.IsEnabled,"Extraction defaults beside the original and keeps overwrite disabled");
            window.Width=1041; window.Height=787; Pump(); window.UpdateLayout();
            Check(TitleBounds().SequenceEqual(homeTitleBounds) && app.Windows.OfType<MainWindow>().Single()==window,
                "Extraction opens in the same window with identical title bar geometry");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"shared-title-extraction.png"));
            vm.Busy=true; Pump();
            Check(!extractPath.IsEnabled && !extractBrowse.IsEnabled && !extractStart.IsEnabled,
                "The separate extraction destination card and action are disabled during work");
            vm.Busy=false; Pump();
            CheckNavigation("Extraction");
            CheckActiveNavigation(extract,"Extraction");
            window.Width=1536; window.Height=1024; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-wide.png"));
            window.Width=831; window.Height=914; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-reference-size.png"));
            window.Width=760; window.Height=520; Pump(); window.UpdateLayout();
            var referenceStartBounds=extractStart.TransformToAncestor(window).TransformBounds(new Rect(extractStart.RenderSize));
            Check(extractStart.IsVisible && referenceStartBounds.Top>=0 && referenceStartBounds.Bottom<=window.ActualHeight
                && referenceStartBounds.Right<=window.ActualWidth,"Extraction start stays accessible at 760x520");
            Check(extractStart.ActualHeight>=40 && referenceStartBounds.Left>=Bounds(extractTree).Right,
                "The compact extraction action remains large enough to click and stays in the right column");
            window.Width=1320; window.Height=800; Pump();
            var referenceDestination=Path.Combine(temporary,"workspace-extracted");
            sameLocation.IsChecked=false;
            extractPath.Text=referenceDestination;
            var archiveHash=TestData.HashData(File.ReadAllBytes(zipPath));
            extractStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(()=>!vm.Busy); Pump();
            Check(File.ReadAllBytes(Path.Combine(referenceDestination,"README.md")).SequenceEqual(File.ReadAllBytes(readme))
                && archiveHash.SequenceEqual(TestData.HashData(File.ReadAllBytes(zipPath))),"Extraction workspace restores original bytes and preserves the archive");
            var resultDetails=(Button)window.FindName("ExtractWorkspaceShowDetails");
            var workspaceSummary="";
            WithPrompt<Window>(()=>resultDetails.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),prompt=>
            {
                workspaceSummary=((TextBox)prompt.FindName("ExtractWorkspaceResultSummary")).Text;
                prompt.Close();
            });
            Check(workspaceSummary.Contains(referenceDestination)
                && workspaceSummary.Contains("압축 파일 "+EntryRow.FormatSize(new FileInfo(zipPath).Length))
                && workspaceSummary.Contains("해제 데이터 "+EntryRow.FormatSize(totalSize))
                && workspaceSummary.Contains("확장자 .zip · 압축 해제 시간")
                && workspaceSummary.Contains("전체 64.0 GB"),
                "Extraction details report the full destination, extension, elapsed time, sizes and the work limit");
            ShowArchiveDetails();
            Check(grid.Items.Count==2 && grid.Columns.Count==5 && !empty.IsVisible,"WPF displays the actual ZIP root in five columns");
            Check(extract.IsEnabled && test.IsEnabled,"Real archive enables extraction and inspection");
            var pickerCalls=archivePickerCalls;
            extract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(archivePickerCalls==pickerCalls+1 && grid.IsVisible && vm.Active==first,
                "The extraction tab opens the picker and canceling preserves the current workspace");
            nextArchive=zipPath;
            extract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(archivePickerCalls==pickerCalls+2 && extractWorkspace.IsVisible && vm.Active==first,
                "Choosing the current file from the extraction picker returns to its extraction workspace");
            var unsupportedPath=Path.Combine(temporary,"unsupported.txt");
            File.WriteAllText(unsupportedPath,"unsupported input");
            nextArchive=unsupportedPath;
            string? unsupportedMessage=null;
            WithPrompt<ArchiveOpenErrorWindow>(()=>
            {
                extract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                WaitUntil(()=>!vm.Busy);
            },prompt=>
            {
                unsupportedMessage=((TextBlock)prompt.FindName("ErrorDetailsText")).Text;
                prompt.UpdateLayout();
                Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"archive-open-error.png"));
                ((Button)prompt.FindName("AcknowledgeButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(unsupportedMessage is not null && unsupportedMessage.Contains("DIMZ")
                && unsupportedMessage.Contains("TAR.GZ") && !unsupportedMessage.Contains("DIMZ v1")
                && vm.Active==first && File.ReadAllText(unsupportedPath)=="unsupported input",
                "Unsupported input shows current formats in the themed error dialog and preserves the open work");
            Await(window.OpenArchiveAsync(zipPath)); Check(vm.Active==first,"Opening the same archive retains the active archive");
            ShowArchiveDetails();

            archiveSearch.SetCurrentValue(TextBox.TextProperty,"main"); Pump();
            Check(archiveSearch.IsEnabled && first.Rows.Single().Name=="main.cs","Search finds nested real archive files");
            archiveSearch.SetCurrentValue(TextBox.TextProperty,""); Pump();
            first.Navigate("src/"); Pump(); Check(first.Rows.Single().Name=="main.cs","Folder navigation reads actual archived paths");
            var otherInput=Path.Combine(temporary,"second.bin"); File.WriteAllBytes(otherInput,TestData.RandomBytes(4096));
            var otherPath=Path.Combine(temporary,"other.zip");
            Await(new ArchiveService().CreateAsync(otherPath,[otherInput]));
            nextArchive=otherPath;
            extract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            Check(extractWorkspace.IsVisible && vm.Active?.FilePath==otherPath,
                "The extraction picker loads a different archive from the current workspace");
            ShowArchiveDetails();
            Check(vm.Active?.FilePath==otherPath && grid.Items.Count==1,"Opening another archive replaces the workspace and updates its file list");
            Await(window.ProcessArgumentsAsync([zipPath])); Pump();
            Check(vm.Active?.FilePath==zipPath && grid.IsVisible && grid.Items.Count>0 && !extractWorkspace.IsVisible
                && !Directory.Exists(Path.Combine(temporary,"project")),
                "Explorer double-click displays archive rows without extracting");
            CheckActiveNavigation(extract,"Archive browser");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"archive-browser-toolbar.png"));
            Await(window.ProcessArgumentsAsync(["--open-archive",zipPath])); Pump();
            Check(vm.Active?.FilePath==zipPath && grid.IsVisible && !extractWorkspace.IsVisible,
                "Explorer open command shows the archive browser directly");
            Await(window.ProcessArgumentsAsync(["--extract-settings",zipPath])); Pump();
            Check(extractWorkspace.IsVisible && !Directory.Exists(Path.Combine(temporary,"project")),
                "Explorer extraction settings command opens options without extracting");
            ShowArchiveDetails();
            first=vm.Active!;
            Check(first.Folder=="" && first.Search=="","Newly opened archive starts at the root with a clear search");
            grid.SelectedItem=first.Rows[0];
            var selected=first.Rows[0].Item.FullName;
            first.Refresh(); Pump();
            Check(grid.SelectedItems.Cast<EntryRow>().Any(x=>x.Item.FullName==selected),"Refreshing actual file rows preserves selection");
            grid.UnselectAll();

            Await(window.CheckArchiveAsync(first)); Pump(); Check(first.Items.All(x=>x.Integrity==IntegrityState.Passed),"Inspection command verifies actual archive data");
            Check(first.IntegrityText=="무결성 검사 통과","Status bar reflects completed actual verification");
            var destination=Path.Combine(temporary,"extracted"); Await(window.ExtractArchiveAsync(first,destination));
            Check(File.ReadAllBytes(readme).SequenceEqual(File.ReadAllBytes(Path.Combine(destination,"README.md"))) && File.ReadAllText(Path.Combine(destination,"src","main.cs"))==File.ReadAllText(Path.Combine(source,"main.cs")),"Extract command restores source bytes and nested contents");
            ((MenuItem)window.FindName("ExtractSettingsItem")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
            var inline=(FrameworkElement)window.FindName("InlineExtractPanel");
            var inlineSelected=(RadioButton)window.FindName("InlineExtractSelected");
            var inlineDestination=(TextBox)window.FindName("InlineExtractDestination");
            var inlineFolderName=(TextBox)window.FindName("InlineExtractFolderName");
            var inlinePreview=(TextBlock)window.FindName("InlineExtractPreview");
            var inlineStart=(Button)window.FindName("InlineExtractStart");
            var inlineCancel=(Button)window.FindName("InlineExtractCancel");
            Check(inline.IsVisible && !inlineSelected.IsEnabled && !window.OwnedWindows.OfType<ExtractionOptionsWindow>().Any(),
                "Extraction settings appear in the main window without a modal");
            Check(inlineDestination.Text==temporary && inlineFolderName.Text=="project" && inlinePreview.Text.EndsWith(Path.Combine(temporary,"project"),StringComparison.Ordinal),"Inline extraction defaults to a named folder beside the archive");
            Check(inlineStart.IsEnabled,"Default extraction destination enables the start button");
            window.UpdateLayout(); Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-inline.png"));
            window.Width=760; window.Height=520; Pump(); window.UpdateLayout();
            var extractBounds=inlineStart.TransformToAncestor(window).TransformBounds(new Rect(inlineStart.RenderSize));
            Check(inlineStart.IsVisible && extractBounds.Bottom<=window.ActualHeight-28 && extractBounds.Right<=window.ActualWidth,
                "Extraction start remains at the bottom and accessible in a small window");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-inline-small.png"));
            var destinationBounds=inlineDestination.TransformToAncestor(window).TransformBounds(new Rect(inlineDestination.RenderSize));
            var folderBounds=inlineFolderName.TransformToAncestor(window).TransformBounds(new Rect(inlineFolderName.RenderSize));
            var statusCard=(FrameworkElement)window.FindName("InlineExtractStatusCard");
            var statusBounds=statusCard.TransformToAncestor(window).TransformBounds(new Rect(statusCard.RenderSize));
            var inlineBounds=inline.TransformToAncestor(window).TransformBounds(new Rect(inline.RenderSize));
            var listBounds=grid.TransformToAncestor(window).TransformBounds(new Rect(grid.RenderSize));
            Check(inlineBounds.Top>=listBounds.Bottom && inlineBounds.Width>=window.ActualWidth-30 && destinationBounds.Width>=200 && folderBounds.Width>=120,
                "Extraction settings use the full workspace width below the file list");
            Check(destinationBounds.Bottom<=statusBounds.Top && folderBounds.Bottom<=statusBounds.Top && folderBounds.Height>0, "Destination and folder name remain visible above extraction status in a small window");
            Check(statusCard.IsVisible && statusBounds.Right<=extractBounds.Left && statusBounds.Top>=0,
                "Extraction status remains visible beside the action buttons in a small window");
            window.Width=1320; window.Height=800; Pump();
            var canceledOutput=Path.Combine(temporary,"canceled-extraction");
            inlineFolderName.Text=Path.GetFileName(canceledOutput);
            inlineCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(!Directory.Exists(canceledOutput) && !vm.Busy,"Canceling settings creates no destination and starts no operation");
            Directory.CreateDirectory(Path.Combine(temporary,"selected-extraction"));
            File.WriteAllText(Path.Combine(temporary,"selected-extraction","keep.txt"),"keep");
            grid.SelectedItem=first.Rows.Single(x=>x.Name=="README.md"); Pump();
            ((MenuItem)window.FindName("ExtractSettingsItem")).RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); Pump();
            inlineSelected.IsChecked=true;
            grid.UnselectAll(); Pump();
            Check(inlineSelected.IsChecked==true && !inlineStart.IsEnabled,
                "Clearing selected entries never changes extraction to the whole archive");
            grid.SelectedItem=first.Rows.Single(x=>x.Name=="README.md"); Pump();
            var selectedOutput=Path.Combine(temporary,"selected-extraction");
            inlineFolderName.Text=Path.GetFileName(selectedOutput);
            inlineStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(vm.Busy && ((FrameworkElement)window.FindName("InlineExtractProgress")).IsVisible,
                "Extraction visibly reports ongoing work in the main window");
            WaitUntil(()=>!vm.Busy); Pump();
            Check(File.ReadAllBytes(Path.Combine(selectedOutput+"(1)","README.md")).SequenceEqual(File.ReadAllBytes(readme))
                && !Directory.Exists(Path.Combine(selectedOutput+"(1)","src")) && File.ReadAllText(Path.Combine(selectedOutput,"keep.txt"))=="keep",
                "Selected extraction preserves the existing folder and restores only selected data");
            Check(((FrameworkElement)window.FindName("InlineExtractOpenResult")).IsVisible,
                "Completed extraction keeps an open-result action visible");
            Check(((TextBlock)window.FindName("InlineExtractResultSummary")).Text.Contains("해제 데이터 "+EntryRow.FormatSize(new FileInfo(readme).Length)),
                "Selected extraction result reports only the selected file size");
            grid.UnselectAll();
            window.Width=760; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-result-small.png"));
            var quickBounds=quickOptions.TransformToAncestor(window).TransformBounds(new Rect(quickOptions.RenderSize));
            quickOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(quickOptions.IsVisible && quickOptions.IsEnabled && quickOptions.ContextMenu.IsOpen && quickExtract.IsEnabled && quickBounds.Right<=window.ActualWidth,"Quick extraction stays available in a narrow archive window");
            var selectedExtract=(MenuItem)window.FindName("ExtractSelectedItem");
            Check(!selectedExtract.IsEnabled,"Selected extraction is unavailable when no entries are selected");
            quickOptions.ContextMenu.IsOpen=false;
            grid.SelectedItem=first.Rows[0]; Pump();
            quickOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(selectedExtract.IsEnabled,"Selecting an entry enables the explicit selected-extraction command");
            quickOptions.ContextMenu.IsOpen=false;
            grid.UnselectAll();
            quickOptions.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(!selectedExtract.IsEnabled,"Clearing the selection disables selected extraction again");
            var archivedBytes=File.ReadAllBytes(zipPath);
            quickExtract.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); quickOptions.ContextMenu.IsOpen=false; WaitUntil(()=>!vm.Busy);
            var quickDestination=Path.Combine(temporary,"project");
            Check(File.ReadAllBytes(Path.Combine(quickDestination,"README.md")).SequenceEqual(File.ReadAllBytes(readme)) && File.Exists(Path.Combine(quickDestination,"src","main.cs")) && vm.Message.EndsWith(quickDestination,StringComparison.Ordinal),"Quick extraction restores the whole archive to a sibling folder and reports its location");
            File.WriteAllText(Path.Combine(quickDestination,"README.md"),"keep existing");
            File.WriteAllText(Path.Combine(temporary,"project(1)"),"keep neighboring file");
            quickExtract.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); quickOptions.ContextMenu.IsOpen=false; WaitUntil(()=>!vm.Busy);
            Check(File.ReadAllText(Path.Combine(quickDestination,"README.md"))=="keep existing" && File.ReadAllText(Path.Combine(temporary,"project(1)"))=="keep neighboring file" && File.ReadAllBytes(Path.Combine(temporary,"project(2)","README.md")).SequenceEqual(File.ReadAllBytes(readme)) && archivedBytes.SequenceEqual(File.ReadAllBytes(zipPath)),"Quick extraction skips occupied folders and files and preserves the archive");
            archiveInlineExtract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Pump();
            var toolbarDestination=Path.Combine(temporary,"toolbar-extraction");
            Check(inline.IsVisible && !vm.Busy && !Directory.Exists(Path.Combine(temporary,"project(3)")),
                "Toolbar opens extraction settings without writing to disk");
            Check(((RadioButton)window.FindName("InlineExtractAll")).IsChecked==true && Path.Combine(inlineDestination.Text,inlineFolderName.Text)==quickDestination,
                "Toolbar shows the whole-archive scope and suggested destination before extraction");
            inlineFolderName.Text=Path.GetFileName(toolbarDestination);
            archiveInlineExtract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(Path.Combine(inlineDestination.Text,inlineFolderName.Text)==toolbarDestination && !Directory.Exists(toolbarDestination),
                "Reopening the visible setup preserves the destination edit without starting extraction");
            inlineStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(vm.Busy && ((FrameworkElement)window.FindName("InlineExtractProgress")).IsVisible,
                "Confirming the chosen destination starts extraction with visible progress");
            WaitUntil(()=>!vm.Busy); Pump();
            Check(File.ReadAllBytes(Path.Combine(toolbarDestination,"README.md")).SequenceEqual(File.ReadAllBytes(readme))
                && File.Exists(Path.Combine(toolbarDestination,"src","main.cs"))
                && vm.Message.EndsWith(toolbarDestination,StringComparison.Ordinal),
                "Confirming toolbar extraction restores the whole archive to the chosen folder and reports it");
            archiveInlineExtract.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var occupiedParent=Path.Combine(temporary,"project(1)");
            inlineDestination.Text=occupiedParent;
            inlineFolderName.Text="child";
            inlineStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            Check(inline.IsVisible && !((FrameworkElement)window.FindName("InlineExtractOpenResult")).IsVisible
                && File.ReadAllText(occupiedParent)=="keep neighboring file" && archivedBytes.SequenceEqual(File.ReadAllBytes(zipPath)),
                "An unusable extraction destination keeps setup available and preserves the original files");
            inlineCancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            window.Width=1320; Pump();
            Await(window.AddFilesAsync(first,[otherInput])); Pump();
            Check(first.Items.Any(x=>x.Name=="second.bin") && first.Items.All(x=>x.Integrity==IntegrityState.NotChecked),"Add command updates actual ZIP and resets stale verification");
            Await(window.DeleteEntriesAsync(first,["second.bin"])); Pump();
            Check(!first.Items.Any(x=>x.Name=="second.bin") && Directory.GetFiles(temporary,"project.dimzip-backup-*.zip").Length==2,"Delete command updates actual ZIP while retaining original backups");
            Await(window.CheckArchiveAsync(first)); Pump();
            Await(window.OpenArchiveAsync(otherPath)); Pump();
            using(var zip=ZipFile.Open(zipPath,ZipArchiveMode.Update)) { using var writer=new StreamWriter(zip.CreateEntry("new.txt").Open()); writer.Write("external update"); }
            Await(window.OpenArchiveAsync(zipPath)); Pump();
            first=vm.Active!;
            Check(first.Items.Count==4 && first.Items.All(x=>x.Integrity==IntegrityState.NotChecked),"Reopening a modified archive shows current entries and an unchecked state");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"main-window-open.png"));
            var dimzPath=Path.Combine(temporary,"selected.dimz"); formats.SelectedIndex=2;
            window.ShowCreateExplorer([readme],dimzPath); Pump();
            Check(((DataGrid)window.FindName("CreateFileGrid")).Items.Count==1 && !File.Exists(dimzPath),"DIMZ format selection keeps the real source in the main explorer before writing");
            levels.SelectedIndex=2;
            Check(Equals(levels.SelectedValue,ArchiveCompressionLevel.Smallest)
                && ReadLevelLabels().SequenceEqual(["기본 · 균형","빠르게 · 압축률 낮음","높게 · 압축률 높음"]),
                "DIMZ shows relative levels and selects the high compression encoder");
            Await(window.CreateSelectedSourcesAsync()); Pump();
            ((Button)window.OwnedWindows.OfType<CreationProgressWindow>().Single().FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(File.ReadAllBytes(dimzPath)[8]==2 && File.ReadAllBytes(dimzPath)[9]==0,"DIMZ creation from the UI writes the Zstandard-based version 2 format");
            openResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            var dimzTab=vm.Active ?? throw new Exception("DIMZ create did not open its output");
            Check(dimzTab.FilePath==dimzPath && !dimzTab.CanModify,"Created DIMZ opens in a read-only archive tab");
            Await(window.CheckArchiveAsync(dimzTab)); Pump(); Check(dimzTab.Items.All(x=>x.Integrity==IntegrityState.Passed),"DIMZ tab verifies actual payload and entry integrity");
            var dimzOut=Path.Combine(temporary,"dimz-ui-extract"); Await(window.ExtractArchiveAsync(dimzTab,dimzOut));
            Check(File.ReadAllText(Path.Combine(dimzOut,"README.md"))==File.ReadAllText(readme),"DIMZ tab safely extracts original selected files");

            var securedPath=Path.Combine(temporary,"secured.dimz");
            const string archivePassword="테스트용-passphrase-34";
            window.ShowCreateExplorer([readme,source],securedPath); Pump();
            var encrypt=(CheckBox)window.FindName("CreateEncryptToggle");
            encrypt.IsChecked=true; Pump();
            ((PasswordBox)window.FindName("CreatePassword")).Password=archivePassword;
            Check(encrypt.IsEnabled && ((PasswordBox)window.FindName("CreatePassword")).IsVisible,
                "DIMZ encryption activates the single password field");
            var reveal=(System.Windows.Controls.Primitives.ToggleButton)window.FindName("CreatePasswordReveal");
            var visiblePassword=(TextBox)window.FindName("CreatePasswordVisible");
            reveal.IsChecked=true; Pump();
            Check(visiblePassword.IsVisible && !((PasswordBox)window.FindName("CreatePassword")).IsVisible
                && visiblePassword.Text==archivePassword,"Eye reveals the existing password in the same input area");
            visiblePassword.Text=archivePassword+"x";
            Check(((PasswordBox)window.FindName("CreatePassword")).Password==archivePassword+"x",
                "Editing the revealed password updates the encryption password");
            visiblePassword.Text=archivePassword;
            reveal.IsChecked=false; Pump();
            Check(!visiblePassword.IsVisible && visiblePassword.Text.Length==0
                && ((PasswordBox)window.FindName("CreatePassword")).IsVisible,
                "Hiding password clears the plain text control and restores masked input");
            var formerWidth=window.Width;
            var formerHeight=window.Height;
            window.Width=900;
            window.Height=600;
            Pump();
            window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"page-encrypted-setup.png"));
            window.Width=formerWidth;
            window.Height=formerHeight;
            Await(window.CreateSelectedSourcesAsync()); Pump();
            ((Button)window.OwnedWindows.OfType<CreationProgressWindow>().Single().FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(new ArchiveService().IsEncryptedDimz(securedPath),
                "Compression settings publish an authenticated encrypted DIMZ");
            var beforeUnlock=vm.Active;
            AnswerArchivePassword(window,securedPath,null);
            Check(ReferenceEquals(vm.Active,beforeUnlock),"Canceling unlock keeps the existing workspace and hides archive entries");
            AnswerArchivePassword(window,securedPath,archivePassword);
            var securedTab=vm.Active ?? throw new Exception("Encrypted DIMZ did not open");
            Check(securedTab.FilePath==securedPath && securedTab.Items.Count>=2
                && securedTab.Items.All(item=>item.Integrity==IntegrityState.NotChecked),
                "Correct password shows genuine entries with an unchecked integrity state");
            Await(window.CheckArchiveAsync(securedTab));
            Check(securedTab.Items.All(item=>item.Integrity==IntegrityState.Passed),"Integrity action authenticates and verifies encrypted DIMZ contents");
            var securedOut=Path.Combine(temporary,"secured-ui-extract");
            Await(window.ExtractArchiveAsync(securedTab,securedOut));
            Check(File.ReadAllBytes(Path.Combine(securedOut,"README.md")).SequenceEqual(File.ReadAllBytes(readme))
                && File.Exists(Path.Combine(securedOut,"src","main.cs")),"Encrypted DIMZ extraction restores original files");

            using var personalKey=DimzRecoveryKey.Generate();
            recoveryStore.Register(personalKey,"개인 테스트 키");
            var recoverablePath=Path.Combine(temporary,"recoverable.dimz");
            window.ShowCreateExplorer([readme],recoverablePath); Pump();
            encrypt.IsChecked=true; Pump();
            var recoveryStatus=(TextBlock)window.FindName("CreateRecoveryStatus");
            var useKey=(CheckBox)window.FindName("CreateRecoveryCheck");
            var manageKey=(Button)window.FindName("CreateManageRecoveryButton");
            Check(!useKey.IsEnabled && useKey.IsChecked==false && recoveryStatus.Text.Contains("등록 1개"),
                "A registered key without a default is visible but not applied");
            WithPrompt<RecoveryKeyManagerWindow>(()=>manageKey.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),dialog=>
            {
                dialog.UpdateLayout();
                Render(dialog,Path.Combine(Path.GetDirectoryName(output)!,"recovery-manager.png"));
                recoveryStore.SetDefault(personalKey.Id);
                dialog.Close();
            });
            Pump();
            Check(useKey.IsEnabled && useKey.IsChecked==true && recoveryStatus.Text.Contains("개인 테스트 키"),
                "Returning from key management shows the chosen default alias");
            useKey.IsChecked=false;
            Check(recoveryStatus.Text.Contains("사용 안 함"),"Opting out removes the automatic recovery indication");
            useKey.IsChecked=true;
            using(var storedKey=recoveryStore.Load(personalKey.Id))
                Check(storedKey.Id==personalKey.Id && recoveryStore.List().Single().IsDefault,
                    "Personal recovery key is retained in the Windows user vault and selected as default");
            Check(recoveryStatus.IsVisible && recoveryStatus.Text.Contains("자동 적용"),
                "Default personal recovery key is selected automatically for new encrypted DIMZ files");
            ((PasswordBox)window.FindName("CreatePassword")).Password=archivePassword;
            Await(window.CreateSelectedSourcesAsync()); Pump();
            ((Button)window.OwnedWindows.OfType<CreationProgressWindow>().Single().FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(new ArchiveService().GetDimzRecoveryKeyId(recoverablePath)==personalKey.Id,
                "Encrypted DIMZ retains the selected personal recovery recipient");
            AnswerArchivePassword(window,recoverablePath,null,useRecovery:true);
            var recoveredTab=vm.Active ?? throw new Exception("Recovery key did not open DIMZ");
            Check(recoveredTab.FilePath==recoverablePath && recoveredTab.Items.Count==1
                && recoveredTab.Items.All(item=>item.Integrity==IntegrityState.NotChecked),
                "Recovery-key open shows the archive only after unlocking and starts at unchecked");
            Await(window.CheckArchiveAsync(recoveredTab));
            Check(recoveredTab.Items.All(item=>item.Integrity==IntegrityState.Passed),
                "Recovery-key credentials also work for the actual integrity action");
            var recoveredOut=Path.Combine(temporary,"recovery-ui-extract");
            Await(window.ExtractArchiveAsync(recoveredTab,recoveredOut));
            Check(File.ReadAllBytes(Path.Combine(recoveredOut,"README.md")).SequenceEqual(File.ReadAllBytes(readme)),
                "Recovery-key extraction restores the original bytes with no password input");

            var tarPath=Path.Combine(temporary,"자료.tar.gz");
            window.ShowCreateExplorer([readme],tarPath); Pump();
            Check(formats.SelectedIndex==4 && DisplayedCreatePath()==tarPath && levels.IsEnabled
                && ReadLevelLabels().SequenceEqual(["기본 · 균형","빠르게 · 압축률 낮음","높게 · 압축률 높음"]),
                "TAR.GZ output selects the matching format and relative compression levels");
            var otherFormatsButton=(Button)window.FindName("CreateOtherFormatButton");
            var otherFormatsMenu=otherFormatsButton.ContextMenu!;
            var otherTarChoice=otherFormatsMenu.Items.OfType<MenuItem>().Single(item=>Equals(item.Tag,".tar"));
            otherFormatsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(otherFormatsMenu.IsOpen && otherTarChoice.IsVisible,
                "Other formats exposes TAR through the compression workspace menu");
            otherTarChoice.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            otherFormatsMenu.IsOpen=false; Pump();
            Check(DisplayedCreatePath()==Path.Combine(temporary,"자료.tar") && !levels.IsEnabled
                && levels.Items.Count==1 && levels.Text=="무압축" && Equals(levels.SelectedValue,ArchiveCompressionLevel.Balanced),
                "Switching TAR.GZ to TAR replaces the whole extension and displays the uncompressed setting");
            otherFormatsButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            otherFormatsMenu.Items.OfType<MenuItem>().Single(item=>Equals(item.Tag,".tar.gz"))
                .RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
            otherFormatsMenu.IsOpen=false; Pump();
            Check(DisplayedCreatePath()==tarPath && createPathPreview.Text.EndsWith(Path.GetFileName(tarPath),StringComparison.Ordinal) && levels.IsEnabled,
                "Switching TAR to TAR.GZ restores the compound extension in the destination and displayed path");
            window.ShowCreateExplorer([],Path.Combine(temporary,"자료.tgz")); formats.SelectedIndex=0; Pump();
            Check(DisplayedCreatePath()==Path.Combine(temporary,"자료.zip"),"Switching from a TGZ alias replaces its whole extension");
            formats.SelectedIndex=4; Pump();
            Check(DisplayedCreatePath()==tarPath,"Switching back to TAR.GZ restores its compound extension");
            Await(window.CreateSelectedSourcesAsync()); Pump();
            ((Button)window.OwnedWindows.OfType<CreationProgressWindow>().Single().FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            Check(File.Exists(tarPath),"Creating TAR.GZ through the UI publishes the archive");
            openResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            var tarTab=vm.Active ?? throw new Exception("TAR.GZ output did not open");
            Check(tarTab.FilePath==tarPath && !tarTab.CanModify && tarTab.Items.All(x=>x.Integrity==IntegrityState.NotChecked),"TAR.GZ opens read-only with unchecked status");
            Await(window.CheckArchiveAsync(tarTab)); Pump();
            Check(tarTab.Items.Any(x=>x.Integrity==IntegrityState.Unknown) && tarTab.IntegrityText=="무결성 확인 불가","TAR without per-file checksums reports inconclusive integrity");
            var tarOut=Path.Combine(temporary,"tar-ui-extract"); Await(window.ExtractArchiveAsync(tarTab,tarOut));
            Check(File.ReadAllBytes(Path.Combine(tarOut,"README.md")).SequenceEqual(File.ReadAllBytes(readme)),"TAR.GZ extraction restores the original bytes");
            var apkPath=Path.Combine(temporary,"sample.APK");
            using(var apk=ZipFile.Open(apkPath,ZipArchiveMode.Create))
                apk.CreateEntryFromFile(readme,"assets/readme.txt");
            Await(window.OpenArchiveAsync(apkPath)); Pump();
            var apkTab=vm.Active ?? throw new Exception("APK did not open");
            Check(apkTab.FilePath==apkPath && apkTab.FileFormat=="APK" && !apkTab.CanModify
                && apkTab.Items.All(x=>x.Integrity==IntegrityState.NotChecked),"APK opens read-only and unchecked");
            var apkOut=Path.Combine(temporary,"apk-ui-extract");
            Await(window.ExtractArchiveAsync(apkTab,apkOut));
            Check(File.ReadAllBytes(Path.Combine(apkOut,"assets","readme.txt")).SequenceEqual(File.ReadAllBytes(readme)),
                "APK extraction restores nested files");
            var browserPath=Path.Combine(temporary,"web-project.zip");
            using(var browserArchive=ZipFile.Open(browserPath,ZipArchiveMode.Create))
            {
                foreach(var folder in new[]{"app","components","hooks","lib","public","styles"})
                {
                    using(var content=new StreamWriter(browserArchive.CreateEntry($"{folder}/nested/example.txt").Open()))
                        content.WriteLine($"Example content in {folder}");
                    for(var index=1; index<=3; index++)
                        browserArchive.CreateEntry($"{folder}/file-{index}.txt");
                }
                foreach(var file in new[]{".gitignore","components.json","next.config.mjs","package.json","pnpm-lock.yaml","postcss.config.mjs","tsconfig.json"})
                {
                    using var content=new StreamWriter(browserArchive.CreateEntry(file).Open());
                    content.WriteLine($"Example content for {file}");
                }
            }
            window.Width=885; window.Height=598;
            Await(window.OpenArchiveAsync(browserPath)); Pump(); window.UpdateLayout();
            var extractColumns=(FrameworkElement)window.FindName("ExtractContentsHeader");
            for(var ancestor=VisualTreeHelper.GetParent(extractTree); ancestor!=null; ancestor=VisualTreeHelper.GetParent(ancestor))
                if(ancestor is ScrollViewer) throw new Exception("The extraction workspace must not wrap the content tree in an outer scroll viewer.");
            foreach(var size in new[]{new Size(831,914),new Size(760,520),new Size(window.MinWidth,window.MinHeight)})
            {
                window.Width=size.Width; window.Height=size.Height; Pump(); window.UpdateLayout();
                var treeScroll=FindVisualChild<ScrollViewer>(extractTree) ?? throw new Exception("Extraction content scrolling is missing.");
                treeScroll.ScrollToTop(); Pump(); window.UpdateLayout();
                var pinned=new FrameworkElement[]{extractPath,sameLocation,overwrite,extractStart,extractArchiveName,extractArchiveSummary,changeArchive};
                var pinnedBounds=pinned.Select(Bounds).ToArray();
                var treeBounds=Bounds(extractTree);
                var headingBounds=Bounds(extractHeading);
                var archiveNameBounds=Bounds(extractArchiveName);
                var archiveSummaryBounds=Bounds(extractArchiveSummary);
                var extractPathBounds=Bounds(extractPath);
                Check(treeScroll.ScrollableHeight>0 && treeScroll.ViewportHeight>0
                    && treeScroll.ComputedVerticalScrollBarVisibility==Visibility.Visible
                    && Math.Abs(extractColumns.ActualWidth-treeScroll.ViewportWidth)<1
                    && pinned.All(control=>control.IsVisible) && pinnedBounds.All(rect=>new Rect(window.RenderSize).Contains(rect))
                    && Bounds(extractArchiveName).Bottom<=treeBounds.Top
                    && Bounds(extractArchiveSummary).Bottom<=treeBounds.Top
                    && extractArchiveName.Text==Path.GetFileName(browserPath),
                    $"Extraction list and fixed controls fit at {size.Width}x{size.Height}");
                Check(archiveNameBounds.Bottom<=headingBounds.Top && archiveSummaryBounds.Bottom<=headingBounds.Top
                    && archiveNameBounds.Width>0 && extractPathBounds.Top>=treeBounds.Bottom
                    && extractPathBounds.Left<treeBounds.Right && extractPathBounds.Right<=Bounds(extractStart).Left
                    && Bounds(extractLocation).Contains(extractPathBounds)
                    && extractPath.TextWrapping==TextWrapping.NoWrap && extractPathPreview.TextWrapping==TextWrapping.NoWrap,
                    $"Archive summary stays above the tree and the one-line destination is pinned below it at {size.Width}x{size.Height}");
                treeScroll.ScrollToBottom(); Pump(); window.UpdateLayout();
                Check(treeScroll.VerticalOffset>0 && pinned.Select(Bounds).SequenceEqual(pinnedBounds),
                    $"Only the extraction content tree moves at {size.Width}x{size.Height}");
                Render(window,Path.Combine(Path.GetDirectoryName(output)!,$"extraction-scrolled-{size.Width}.png"));
            }
            window.Width=885; window.Height=598; Pump();
            ShowArchiveDetails(); window.UpdateLayout();
            var lastRootRow=grid.ItemContainerGenerator.ContainerFromIndex(12) as DataGridRow;
            var browserBounds=grid.TransformToAncestor(window).TransformBounds(new Rect(grid.RenderSize));
            var lastRootRowBottom=lastRootRow?.TransformToAncestor(window).TransformBounds(new Rect(lastRootRow.RenderSize)).Bottom;
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"archive-browser-885.png"));
            if(grid.Items.Count!=13 || lastRootRowBottom is null || lastRootRowBottom>browserBounds.Bottom-2)
                throw new Exception($"Archive browser at 885x598 has {grid.Items.Count} entries, grid {browserBounds}, final row bottom {lastRootRowBottom}.");
            Check(true,"All thirteen root items fit in the archive browser at 885x598");
            window.Width=1320; window.Height=800;
            var tgzPath=Path.Combine(temporary,"자료.tgz"); File.Copy(tarPath,tgzPath);
            Await(window.OpenArchiveAsync(tgzPath)); Pump();
            ShowArchiveDetails();
            Check(vm.Active?.FilePath==tgzPath && vm.Active.CanModify==false,"TGZ alias opens read-only");
            more.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            var close=more.ContextMenu.Items.OfType<MenuItem>().Single(item=>Equals(item.Header,"현재 작업 닫기"));
            close.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent)); more.ContextMenu.IsOpen=false; Pump();
            Check(vm.Active==null && empty.IsVisible && startOpen.IsVisible && startCreate.IsVisible && toolbar.IsVisible,"Closing the active workspace restores the start actions and file drop support");
            Check(window.FindName("StartRecentPanel")==null && window.FindName("StartRecentList")==null && !more.ContextMenu.Items.OfType<MenuItem>().Any(item=>Equals(item.Header,"최근 파일") || Equals(item.Header,"즐겨찾기")),"Recent files and favorites are not offered anywhere");
            Check(!((FrameworkElement)window.FindName("DropHint")).IsVisible,"The drop hint stays hidden until files are dragged over the window");
            window.Width=800; window.Height=560; Pump(); window.UpdateLayout(); Render(window,Path.Combine(Path.GetDirectoryName(output)!,"main-window-small.png"));
            Check(empty.IsVisible && empty.ActualWidth>0,"Empty start screen remains usable at small size");
            window.Width=760; window.Height=520; Await(window.ProcessArgumentsAsync(["--create",readme])); Pump(); window.UpdateLayout();
            var startButton=(Button)window.FindName("CreateArchiveButton");
            var startBounds=startButton.TransformToAncestor(window).TransformBounds(new Rect(startButton.RenderSize));
            Check(startButton.IsVisible && new Rect(window.RenderSize).Contains(startBounds),
                "Create start button fits completely at 760x520");
            var sourceList=(DataGrid)window.FindName("CreateFileGrid");
            var options=(FrameworkElement)window.FindName("CreateOptionsPanel");
            var createSettingsPanel=(FrameworkElement)window.FindName("CreateSettingsPanel");
            var createSettingsScroll=(ScrollViewer)window.FindName("CreateSettingsScroll");
            var addFile=(Button)window.FindName("CreateListAddFileButton");
            var addFolder=(Button)window.FindName("CreateListAddFolderButton");
            var removeSources=(Button)window.FindName("ToolbarRemoveSourceButton");
            var browseOutput=(Button)window.FindName("BrowseCreateOutputButton");
            var browseGlyph=FindVisualChild<System.Windows.Shapes.Path>(browseOutput) ?? throw new Exception("Save location folder icon is missing");
            var outputInput=(TextBox)window.FindName("CreateOutputInput");
            Rect Bounds(FrameworkElement element) => element.TransformToAncestor(window).TransformBounds(new Rect(element.RenderSize));
            for(var ancestor=VisualTreeHelper.GetParent(sourceList); ancestor!=null; ancestor=VisualTreeHelper.GetParent(ancestor))
                if(ancestor is ScrollViewer) throw new Exception("The compression workspace must not wrap the file list in an outer scroll viewer.");
            Check(addFile.IsVisible && Bounds(addFile).Top>=Bounds(toolbar).Bottom,
                "A new draft opens with the source actions visible even in a small window");
            var settings=window.FindName("WorkspaceSettingsButton") as Button ?? throw new Exception("Workspace settings button is missing");
            int iconCount=0;
            window.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                var dialog=window.OwnedWindows.OfType<Window>().Single(w=>w.Title=="설정");
                try
                {
                    var tabs=(TabControl)dialog.Content;
                    var extensions=tabs.Items.OfType<TabItem>().Single();
                    var panel=(DockPanel)extensions.Content;
                    Check(extensions.IsSelected && TextElement.GetForeground(panel) is SolidColorBrush { Color: var settingsInk }
                        && settingsInk==((SolidColorBrush)app.Resources["Ink"]).Color && TextElement.GetFontWeight(panel)==FontWeights.Normal,
                        "Text inside the selected settings tab keeps the normal dark colour and weight");
                   var list=(StackPanel)panel.Children.OfType<ScrollViewer>().Single().Content;
                    dialog.UpdateLayout();
                    var rows=list.Children.OfType<Border>().Select(b=>(Grid)b.Child).ToArray();
                    iconCount=rows.Sum(row=>row.Children.OfType<Image>().Count(i=>i.Source is BitmapSource {PixelWidth:32}));
                    var zip=rows.Select(row=>row.Children.OfType<CheckBox>().Where(c=>Equals(c.Tag,".zip")).ToArray()).Single(pair=>pair.Length>0);
                    var original=zip[1].IsChecked;
                    zip[0].IsChecked=!zip[0].IsChecked;
                    Check(rows.Length==15 && Grid.GetColumn(zip[0])==1 && Grid.GetColumn(zip[1])==2 && zip[1].IsChecked==original,
                        "One row per format keeps create and open choices independent");
                    zip[0].IsChecked=!zip[0].IsChecked;
                    Render(dialog,Path.Combine(Path.GetDirectoryName(output)!,"archive-icon-settings.png"));
                }
                finally { dialog.Close(); }
            }));
            settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Check(iconCount==15,"Settings shows an icon on all fifteen format rows without opening Windows Settings");
            var hash=(string)typeof(MainWindow).Assembly.GetType("Dimzip.Desktop.Services.UserChoiceHash")!.GetMethod("Compute")!
                .Invoke(null,[".7z","S-1-5-21-1111111111-2222222222-3333333333-1001","DIMZIP.Archive.7z",133780000200000000L])!;
            Check(hash=="+YAEof4g1S4=","Default-app hash keeps the value format verified against Windows records");
            var notice=window.CreateDefaultAppsNotice(window,["7z","tar","rar"],atStartup:true);
            notice.ShowActivated=false;
            notice.Show();
            Pump();
            var noticePanel=(StackPanel)notice.Content;
            Check(noticePanel.Children.OfType<TextBlock>().Any(x=>x.Text==".7Z, .TAR, .RAR")
                && noticePanel.Children.OfType<CheckBox>().Single() is { IsVisible:true,IsChecked:false }
                && noticePanel.Children.OfType<StackPanel>().Single().Children.OfType<Button>().Select(x=>x.Content).SequenceEqual(["나중에","적용"]),
                "Unlinked formats are listed with Later and Apply before anything changes");
            Render(notice,Path.Combine(Path.GetDirectoryName(output)!,"default-apps-notice.png"));
            notice.Close();
            var installedStart=new MainWindow(false,startupArgs:["--extension-settings"]) { ShowActivated=false };
            var iconsSelected=false;
            installedStart.Dispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle,new Action(()=>
            {
                var dialog=installedStart.OwnedWindows.OfType<Window>().SingleOrDefault(w=>w.Title=="설정");
                iconsSelected=dialog?.Content is TabControl { SelectedItem:TabItem { Header:"확장자 선택" } };
                dialog?.Close();
            }));
            installedStart.Show();
            Pump();
            Check(iconsSelected,"Installer launch opens extension selection with inline icons");
            installedStart.Close();
            var settingsBounds=settings.TransformToAncestor(window).TransformBounds(new Rect(settings.RenderSize));
            Check(settings.IsVisible && settings.IsEnabled && new Rect(window.RenderSize).Contains(settingsBounds),
                "Narrow draft keeps the settings command accessible");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"create-tab-small.png"));
            var listInputs=Enumerable.Range(1,36).Select(index=>Path.Combine(temporary,$"scroll-source-{index:D2}.txt")).ToArray();
            foreach(var path in listInputs) File.WriteAllText(path,"Source list scrolling check");
            window.ShowCreateExplorer(listInputs);
            foreach(var size in new[]{new Size(1402,1122), new Size(1041,787), new Size(828,913), new Size(760,520)})
            {
                window.Width=size.Width; window.Height=size.Height; Pump(); window.UpdateLayout();
                var sourceScroll=(ScrollViewer)sourceList.Template.FindName("DG_ScrollViewer",sourceList);
                sourceScroll.ScrollToTop(); Pump(); window.UpdateLayout();
                var optionsBounds=Bounds(options);
                var actionBounds=Bounds(startButton);
                var addBounds=Bounds(addFile);
                var pathBounds=Bounds(outputInput);
                var browseBounds=Bounds(browseOutput);
                var browseGlyphBounds=Bounds(browseGlyph);
                var rightCardBounds=Bounds(createSettingsPanel);
                var locationBounds=Bounds(createLocation);
                var createSourceListBounds=Bounds(sourceList);
                Check(new Rect(window.RenderSize).Contains(actionBounds) && rightCardBounds.Contains(actionBounds)
                    && new[]{addFile,addFolder,removeSources}.All(button=>new Rect(window.RenderSize).Contains(Bounds(button))
                        && Bounds(button).Bottom<=Bounds(sourceList).Top+1)
                    && locationBounds.Contains(pathBounds) && locationBounds.Contains(browseBounds)
                    && locationBounds.Top>=createSourceListBounds.Bottom && locationBounds.Right<=rightCardBounds.Left
                    && pathBounds.Right<=browseBounds.Left,
                    $"Compression keeps the one-line destination below the list and start on the right at {size.Width}x{size.Height}");
                Check(browseOutput.Padding==new Thickness(0) && browseBounds.Contains(browseGlyphBounds)
                    && browseGlyphBounds.Width<=24 && browseGlyphBounds.Height<=24,
                    $"Save location folder icon stays centered and unclipped at {size.Width}x{size.Height}");
                Check(sourceScroll.ScrollableHeight>0 && Bounds(sourceList).Height>0
                    && sourceScroll.ViewportHeight>0 && Bounds(sourceList).Right<=Bounds(createSettingsPanel).Left
                    && Bounds(createSettingsScroll).Bottom<=actionBounds.Top+1,
                    $"Compression has independent file scrolling and a fixed action at {size.Width}x{size.Height}");
                sourceScroll.ScrollToBottom(); Pump(); window.UpdateLayout();
                Check(sourceScroll.VerticalOffset>0 && Bounds(options)==optionsBounds
                    && Bounds(startButton)==actionBounds && Bounds(addFile)==addBounds && Bounds(outputInput)==pathBounds,
                    $"Compression settings, save action and source controls stay fixed at {size.Width}x{size.Height}");
                Render(window,Path.Combine(Path.GetDirectoryName(output)!,$"compression-scrolled-{size.Width}.png"));
            }
            window.Width=window.MinWidth; window.Height=window.MinHeight;
            formats.SelectedIndex=2;
            encrypt.IsChecked=true;
            Pump(); window.UpdateLayout();
            var passwordInput=(PasswordBox)window.FindName("CreatePassword");
            passwordInput.BringIntoView(); Pump(); window.UpdateLayout();
            var smallestListScroll=(ScrollViewer)sourceList.Template.FindName("DG_ScrollViewer",sourceList);
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"compression-encrypted-minimum.png"));
            Check(passwordInput.IsVisible && Bounds(createSettingsScroll).Contains(Bounds(passwordInput))
                && FindVisualChild<ScrollContentPresenter>(smallestListScroll) is { } fileRowsViewport
                && fileRowsViewport.ActualHeight>=sourceList.RowHeight && Bounds(createSettingsScroll).Bottom<=Bounds(startButton).Top+1
                && Bounds(startButton).Bottom<=window.ActualHeight,
                "The minimum-size compression workspace fits DIMZ password settings, files and start action");
            encrypt.IsChecked=false;
            formats.SelectedIndex=0;
            window.Width=760; window.Height=520;
            smallestListScroll.ScrollToTop();
            window.ShowCreateExplorer([],Path.Combine(temporary,"unsaved-draft.zip"));
            var unsavedDraft=vm.Active!;
            var unsavedPath=DisplayedCreatePath();
            var unsavedSourceCount=vm.CreateSources.Count;
            void WithPrompt<TWindow>(Action trigger,Action<TWindow> respond) where TWindow:Window
            {
                var prompted=false;
                var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
                timer.Tick+=(_,_)=>
                {
                    if(window.OwnedWindows.OfType<TWindow>().SingleOrDefault() is not { IsVisible:true } prompt) return;
                    timer.Stop();
                    prompted=true;
                    respond(prompt);
                };
                timer.Start();
                try { trigger(); }
                finally { timer.Stop(); }
                if(!prompted) throw new Exception($"The {typeof(TWindow).Name} dialog did not open.");
            }
            var safeDefault=false;
            WithPrompt<DraftExitWindow>(()=>Await(window.OpenArchiveAsync(browserPath)),prompt=>
            {
                var keepEditing=(Button)prompt.FindName("KeepEditingButton");
                var discardDraft=(Button)prompt.FindName("DiscardDraftButton");
                safeDefault=keepEditing.IsDefault && keepEditing.IsCancel && !discardDraft.IsDefault;
                prompt.UpdateLayout();
                Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"draft-exit.png"));
                keepEditing.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(safeDefault && vm.Active==unsavedDraft && DisplayedCreatePath()==unsavedPath && vm.CreateSources.Count==unsavedSourceCount,
                "The safe default keeps inputs and settings when opening a different archive");
            var workspaceFrame=(Border)window.FindName("WindowFrame");
            var lightCanvas=(Brush)app.Resources["WorkspaceCanvas"];
            var settingsUsesLightPalette=false;
            WithPrompt<Window>(()=>settings.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)),prompt=>
            {
                prompt.UpdateLayout();
                settingsUsesLightPalette=prompt.Background==app.Resources["Surface"]
                    && FindVisualChild<CheckBox>(prompt)!=null;
                Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"settings.png"));
                prompt.Close();
            });
            Check(settingsUsesLightPalette && workspaceFrame.Background==lightCanvas,
                "The compression workspace and settings use the light palette without a theme switch");
            WithPrompt<DraftExitWindow>(window.Close,prompt=>
            {
                prompt.UpdateLayout();
                Render(prompt,Path.Combine(Path.GetDirectoryName(output)!,"draft-exit-close.png"));
                ((Button)prompt.FindName("CloseDialogButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            });
            Check(window.IsVisible && vm.Active==unsavedDraft && DisplayedCreatePath()==unsavedPath && vm.CreateSources.Count==unsavedSourceCount,
                "Dismissing the draft confirmation cancels app closing and preserves the input and settings");
            WithPrompt<DraftExitWindow>(()=>window.CloseWorkspace(unsavedDraft),prompt=>
                ((Button)prompt.FindName("DiscardDraftButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Check(vm.Active==null && File.Exists(readme) && !File.Exists(unsavedPath),
                "Confirming draft close clears the workspace and preserves the source file");
            Pump();
            Check(empty.IsVisible && ((SolidColorBrush)app.Resources["Surface"]).Color==Colors.White,
                "The start screen uses the light theme resources");
            window.Width=760; window.Height=520;
            Await(window.OpenArchiveAsync(browserPath)); Pump(); window.UpdateLayout();
            Check(extractWorkspace.IsVisible && workspaceFrame.Background==lightCanvas
                && new Rect(window.RenderSize).Contains(Bounds(extractStart)),"The light extraction workspace keeps the primary action visible at 760x520");
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-small.png"));
            window.Width=1320; window.Height=800;
            var splitInput=Path.Combine(temporary,"split-input.bin");
            File.WriteAllBytes(splitInput,TestData.RandomBytes(2_300_000));
            var splitHash=TestData.HashData(File.ReadAllBytes(splitInput));
            var splitArchive=Path.Combine(temporary,"example-windows-installer-4_4_198.zip");
            window.ShowCreateExplorer([splitInput],splitArchive); Pump();
            var splitChoice=(ComboBox)window.FindName("CreateSplitSize");
            var customSplit=(TextBox)window.FindName("CreateSplitCustom");
            var splitToggle=(CheckBox)window.FindName("CreateSplitToggle");
            Check(splitToggle.IsEnabled && splitToggle.IsChecked==false && splitChoice.SelectedIndex==0,
                "A new ZIP draft starts with splitting switched off");
            splitToggle.IsChecked=true; Pump();
            Check(splitChoice.IsEnabled && customSplit.IsEnabled && splitChoice.Items.Count==4 && !customSplit.IsVisible
                && splitToggle.IsChecked==true && ((ComboBoxItem)splitChoice.SelectedItem).Content?.ToString()=="100 MB",
                "ZIP compression shows the preset without an inactive custom input");
            splitChoice.SelectedIndex=3; Pump();
            Check(customSplit.IsVisible,"Choosing custom split size reveals the MB input");
            customSplit.Text="1";
            splitToggle.IsChecked=false; Pump();
            Check(splitChoice.SelectedIndex==0 && !customSplit.IsVisible && customSplit.Text.Length==0,
                "Turning off splitting clears the custom size and restores the no-split preset");
            splitChoice.SelectedIndex=1; Pump();
            Check(!customSplit.IsVisible && customSplit.Text.Length==0,
                "Choosing a preset hides and clears the previous custom split size");
            splitChoice.SelectedIndex=3; Pump();
            customSplit.Text="1";
            Await(window.CreateSelectedSourcesAsync()); Pump();
            var splitDialog=window.OwnedWindows.OfType<CreationProgressWindow>().Single();
            Check(((TextBlock)splitDialog.FindName("Heading")).Text=="압축을 완료했습니다"
                && File.Exists(Path.ChangeExtension(splitArchive,".z01")) && File.Exists(Path.ChangeExtension(splitArchive,".z02")) && File.Exists(splitArchive),
                "Custom 1 MB split size publishes verified numbered ZIP volumes");
            ((Button)splitDialog.FindName("Action")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); Pump();
            openResult.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            Check(vm.Active?.FilePath==splitArchive && vm.Active.Items.Any(x=>x.Name=="split-input.bin"),
                "Opening the completed split result reads its final ZIP and real entry list");
            window.Width=1044; window.Height=791; Pump(); window.UpdateLayout();
            var splitExtracted=Path.Combine(temporary,"Documents for extraction testing","example-windows-installer-4_4_198");
            sameLocation.IsChecked=false; extractPath.Text=splitExtracted; Pump();
            Check(extractPathPreview.Text.EndsWith(Path.GetFileName(splitExtracted),StringComparison.Ordinal)
                && Equals(extractPath.ToolTip,splitExtracted),
                "The extraction destination preview preserves its final folder and exposes the full path");
            extractStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); WaitUntil(()=>!vm.Busy); Pump();
            Check(File.Exists(Path.Combine(splitExtracted,"split-input.bin"))
                && TestData.HashData(File.ReadAllBytes(Path.Combine(splitExtracted,"split-input.bin"))).SequenceEqual(splitHash),
                "Split ZIP extraction restores the original file bytes through the main workspace");
            var optionsScroll=(ScrollViewer)window.FindName("ExtractOptionsScroll");
            window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-complete-1044.png"));
            Check(optionsScroll.ComputedVerticalScrollBarVisibility!=Visibility.Visible
                && optionsScroll.ScrollableHeight<1 && new Rect(window.RenderSize).Contains(Bounds(extractStart)),
                "The settings and fixed action stay visible after split extraction at 1044x791");
            var missingSplitFolder=Path.Combine(temporary,"missing-volume");
            Directory.CreateDirectory(missingSplitFolder);
            var missingSplit=Path.Combine(missingSplitFolder,Path.GetFileName(splitArchive));
            File.Copy(Path.ChangeExtension(splitArchive,".z01"),Path.ChangeExtension(missingSplit,".z01"));
            File.Copy(splitArchive,missingSplit);
            var missingFirstHash=TestData.HashData(File.ReadAllBytes(Path.ChangeExtension(missingSplit,".z01")));
            nextArchive=missingSplit;
            changeArchive.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(()=>!vm.Busy); Pump(); window.UpdateLayout();
            var missingRow=(FrameworkElement)window.FindName("ExtractSplitMissingRow");
            var findPart=(Button)window.FindName("ExtractSplitFindButton");
            Check(vm.Active?.FilePath==missingSplit && splitInfo.IsVisible && missingRow.IsVisible
                && vm.Active.SplitMissingText?.Contains(Path.GetFileName(Path.ChangeExtension(missingSplit,".z02")))==true
                && findPart.IsEnabled && !extractStart.IsEnabled && extractTree.Items.Count==0,
                "A confirmed missing split part is shown and blocks extraction without inventing contents");
            window.Width=1536; window.Height=1024; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-missing-volume.png"));
            window.Width=window.MinWidth; window.Height=window.MinHeight; Pump(); window.UpdateLayout();
            Render(window,Path.Combine(Path.GetDirectoryName(output)!,"extraction-missing-volume-small.png"));
            var findPartBounds=Bounds(findPart);
            var optionsBoundsAtMinimum=Bounds(optionsScroll);
            Check(optionsBoundsAtMinimum.Contains(findPartBounds) && findPartBounds.Bottom<=Bounds(extractStart).Top,
                $"The missing-volume repair action is visible at minimum size (action {findPartBounds}, options {optionsBoundsAtMinimum})");
            File.Copy(Path.ChangeExtension(splitArchive,".z02"),Path.ChangeExtension(missingSplit,".z02"));
            nextArchive=Path.ChangeExtension(missingSplit,".z02");
            findPart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(()=>!vm.Busy); Pump();
            Check(extractStart.IsEnabled && !missingRow.IsVisible && extractTree.Items.Count==1
                && missingFirstHash.SequenceEqual(TestData.HashData(File.ReadAllBytes(Path.ChangeExtension(missingSplit,".z01")))),
                "Finding the restored part reopens its set and preserves the original volume");
            var interruptedDestination=Path.Combine(temporary,"split-ui-incomplete-output");
            sameLocation.IsChecked=false;
            extractPath.Text=interruptedDestination;
            File.Move(Path.ChangeExtension(missingSplit,".z02"),missingSplit+".z02.moved");
            extractStart.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            WaitUntil(()=>!vm.Busy); Pump();
            Check(missingRow.IsVisible && !extractStart.IsEnabled && extractTree.Items.Count==0
                && extractPath.Text==interruptedDestination && !Directory.Exists(interruptedDestination),
                "Losing a volume after opening blocks publication and preserves the chosen destination text");
            window.ShowCreateExplorer([],Path.Combine(temporary,"fresh-split-settings.zip")); Pump();
            Check(splitChoice.SelectedIndex==0 && customSplit.Text.Length==0,
                "A new compression draft clears the previous job's custom split size");
            splitChoice.SelectedIndex=1; Pump();
            var freshDraft=vm.Active ?? throw new Exception("New split draft was not activated");
            WithPrompt<DraftExitWindow>(()=>window.CloseWorkspace(freshDraft),prompt=>
                ((Button)prompt.FindName("KeepEditingButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent)));
            Check(vm.Active==freshDraft,
                "Changing only the split size asks before discarding a new draft");
            string logText;
            using(var logReader=new StreamReader(new FileStream(Directory.GetFiles(logFolder,"*.log").Single(),FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete)))
                logText=logReader.ReadToEnd();
            var logLines=logText.Split('\n');
            Check(Path.GetFileName(Directory.GetFiles(logFolder,"*.log").Single())==DateTime.Now.ToString("yyyy-MM-dd")+".log"
                && logLines.Any(line=>line.Contains(" INFO ") && line.Contains("Create") && line.Contains("시작") && line.Contains("source file.txt"))
                && logLines.Any(line=>line.Contains("Create") && line.Contains("완료") && line.Contains(" ms"))
                && logLines.Any(line=>line.Contains("Extract") && line.Contains("시작") && line.Contains("->"))
                && logLines.Any(line=>line.Contains("Extract") && line.Contains("완료")),
                "Compression and extraction write start and completion lines to the dated log file");
            Check(logLines.Any(line=>line.Contains("ERROR") && line.Contains("Explorer") && line.Contains("실패") && line.Contains("damaged.zip"))
                && logText.Contains("   at ")|logText.Contains("   위치: ")
                && logLines.Any(line=>line.Contains(" WARN ") && line.Contains("취소") && line.Contains("cancel-large.bin")),
                "A failed operation is logged with its stack and a cancelled one with its source");
            Check(!logText.Contains(OperationLog.DefaultFolder) && OperationLog.Folder==logFolder,
                "Checks write their log to a temporary folder, not the user's log folder");
            Console.WriteLine($"All {count} desktop checks passed."); return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
        finally
        {
            // A failed assertion can leave a test-only draft active.
            if(window?.DataContext is MainViewModel vm) vm.Active=null;
            window?.Close();
            app.Shutdown();
            OperationLog.Stop();
            Directory.Delete(temporary,true);
            if(Directory.Exists(logFolder)) Directory.Delete(logFolder,true);
        }
    }
    private static void Pump()=>Dispatcher.CurrentDispatcher.Invoke(()=>{},DispatcherPriority.ApplicationIdle);
    private static T? FindVisualChild<T>(DependencyObject parent) where T:DependencyObject
    {
        for(var i=0;i<VisualTreeHelper.GetChildrenCount(parent);i++)
        {
            var child=VisualTreeHelper.GetChild(parent,i);
            if(child is T match) return match;
            if(FindVisualChild<T>(child) is { } descendant) return descendant;
        }
        return null;
    }
    private static void WaitUntil(Func<bool> condition) { var deadline=DateTime.UtcNow.AddSeconds(15); while(!condition()) { if(DateTime.UtcNow>deadline) throw new TimeoutException("UI action timed out"); Pump(); Thread.Sleep(1); } }
    private static void Await(Task task) { WaitUntil(()=>task.IsCompleted); task.GetAwaiter().GetResult(); }
    private static void AnswerArchivePassword(MainWindow window,string path,string? password,bool useRecovery=false)
    {
        bool prompted=false;
        var timer=new DispatcherTimer { Interval=TimeSpan.FromMilliseconds(20) };
        timer.Tick+=(_,_) =>
        {
            if(window.OwnedWindows.OfType<ArchivePasswordWindow>().SingleOrDefault() is not { IsVisible: true } prompt) return;
            timer.Stop();
            prompted=true;
            if(useRecovery)
                ((Button)prompt.FindName("RecoveryUnlockButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            else if(password is null) prompt.DialogResult=false;
            else
            {
                ((PasswordBox)prompt.FindName("PasswordInput")).Password=password;
                ((Button)prompt.FindName("UnlockButton")).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            }
        };
        timer.Start();
        try { Await(window.OpenArchiveAsync(path)); Pump(); }
        finally { timer.Stop(); }
        if(!prompted) throw new Exception("The encrypted archive did not request its password.");
    }
    private static void Render(Window window,string path)
    {
        var bitmap=new RenderTargetBitmap((int)window.ActualWidth,(int)window.ActualHeight,96,96,PixelFormats.Pbgra32); bitmap.Render(window);
        var encoder=new PngBitmapEncoder(); encoder.Frames.Add(BitmapFrame.Create(bitmap)); using var file=File.Create(path); encoder.Save(file);
    }
}
