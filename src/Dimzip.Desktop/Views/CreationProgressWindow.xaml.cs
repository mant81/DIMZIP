using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;
using Dimzip.Core;

namespace Dimzip.Desktop.Views;

public partial class CreationProgressWindow : Window
{
    private readonly Action cancel;
    private readonly Stopwatch elapsed = Stopwatch.StartNew();
    private readonly DispatcherTimer elapsedTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool finished;
    private Func<Task>? openOutput;
    private bool cancelling;
    private ArchiveOperationPhase? etaPhase;
    private TimeSpan phaseStarted;
    private TimeSpan operationStarted;
    private int etaStageNumber;
    private double? initialEstimateSeconds;
    private long inputBytes;
    private long inputItems;
    private string outputExtension=".zip";
    private ArchiveCompressionLevel compressionLevel=ArchiveCompressionLevel.Balanced;
    private bool operationStartedFlag;
    private bool measuredPhaseEstimate;

    public CreationProgressWindow(Window owner, string output, Action cancel)
    {
        InitializeComponent();
        Owner = owner;
        this.cancel = cancel;
        Destination.Text = output;
        Destination.ToolTip = output;
        Phase.Text = "입력 크기 확인 중";
        Detail.Text = "압축 예상 시간 계산 중…";
        elapsedTimer.Tick += (_, _) => RefreshClock();
        elapsedTimer.Start();
    }

    public void SetInitialEstimate(double seconds, long bytes, long items, string extension, ArchiveCompressionLevel level)
    {
        if (finished || cancelling) return;
        initialEstimateSeconds = seconds;
        inputBytes = bytes;
        inputItems = items;
        outputExtension = extension;
        compressionLevel = level;
        Phase.Text = "압축 예상 시간";
        Count.Text = $"{items:N0}개 항목 · {FormatBytes(bytes)}";
        Remaining.Text = $"전체 예상 남은 시간: 약 {FormatDuration(seconds)} · 보수적 모델 추정";
        Detail.Text = "입력 크기·항목 수·압축 형식·수준을 기준으로 계산했습니다. 실제 처리 속도에 따라 달라질 수 있습니다.";
    }

    public void StartOperation()
    {
        if (finished || cancelling) return;
        operationStarted = elapsed.Elapsed;
        operationStartedFlag = true;
        Phase.Text = "압축 준비 중";
        Detail.Text = "실제 처리 속도에 따라 남은 시간을 갱신합니다.";
        RefreshClock();
    }

    public void Update(ArchiveCreationProgress progress)
    {
        if (finished || cancelling) return;
        var phaseStartedEvent = progress.StageNumber != etaStageNumber || progress.Phase != etaPhase;
        if (phaseStartedEvent)
        {
            etaPhase = progress.Phase;
            etaStageNumber = progress.StageNumber;
            phaseStarted = elapsed.Elapsed;
            measuredPhaseEstimate = false;
        }
        var verifying = progress.Phase == ArchiveOperationPhase.Verifying;
        Heading.Text = verifying ? "압축 파일 검증 중" : "압축 만들기";
        Phase.Text = verifying ? "전체 재해제 및 원본 대조" : "압축 중";
        Detail.Text = progress.CurrentItem == null ? "항목을 준비하고 있습니다." : "현재 항목 · " + progress.CurrentItem;
        Detail.ToolTip = progress.CurrentItem;
        var totalItems = progress.TotalItems is > 0 ? progress.TotalItems : inputItems;
        if (totalItems > 0)
        {
            Progress.IsIndeterminate = false;
            double itemProgress = progress.CompletedItems;
            if (progress.CurrentBytes is > 0 && progress.TotalBytes is > 0 && progress.CurrentBytes < progress.TotalBytes)
                itemProgress += (double)progress.CurrentBytes.Value / progress.TotalBytes.Value;
            Progress.Value = FrameworkCompat.Clamp(itemProgress / totalItems.Value * 100, 0, 100);
            Count.Text = $"{progress.CompletedItems:N0} / {totalItems:N0} 항목 ({Progress.Value:F0}%)";
        }
        else
        {
            Progress.IsIndeterminate = true;
            Count.Text = "";
        }
        if (progress.TotalBytes is > 0 && progress.CurrentBytes.HasValue)
        {
            FileProgress.Visibility = Visibility.Visible;
            FileProgress.Value = FrameworkCompat.Clamp((double)progress.CurrentBytes.Value / progress.TotalBytes.Value * 100, 0, 100);
            FilePercent.Text = $"{FileProgress.Value:F0}%";
            FilePercent.Visibility = Visibility.Visible;
        }
        else
        {
            FileProgress.Visibility = Visibility.Collapsed;
            FilePercent.Visibility = Visibility.Collapsed;
        }
        UpdateRemaining(progress);
    }

    public void Finish(string heading, string detail, Func<Task>? openOutput = null)
    {
        finished = true;
        Heading.Text = heading;
        Phase.Text = "";
        Count.Text = "";
        Progress.IsIndeterminate = false;
        Progress.Visibility = Visibility.Collapsed;
        FileProgress.Visibility = Visibility.Collapsed;
        FilePercent.Visibility = Visibility.Collapsed;
        Remaining.Text = "";
        elapsedTimer.Stop();
        Detail.Text = detail;
        Detail.TextWrapping = TextWrapping.Wrap;
        Detail.TextTrimming = TextTrimming.None;
        Detail.ToolTip = detail;
        Action.Content = "확인";
        Action.IsEnabled = true;
        this.openOutput = openOutput;
        OpenOutputButton.Visibility = openOutput == null ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OpenOutput_Click(object sender, RoutedEventArgs e)
    {
        if (openOutput == null) return;
        Close();
        await openOutput();
    }

    private void UpdateRemaining(ArchiveCreationProgress progress)
    {
        var elapsedPhase = elapsed.Elapsed - phaseStarted;
        double fraction;
        if (inputBytes > 0)
        {
            var completed = progress.CompletedBytes + Math.Max(0, progress.CurrentBytes ?? 0);
            fraction = FrameworkCompat.Clamp((double)completed / inputBytes, 0, 1);
        }
        else if (inputItems > 0)
        {
            var completed = (double)progress.CompletedItems;
            if (progress.TotalBytes is > 0 && progress.CurrentBytes is >= 0 && progress.CurrentBytes < progress.TotalBytes)
                completed += (double)progress.CurrentBytes.Value / progress.TotalBytes.Value;
            fraction = FrameworkCompat.Clamp(completed / inputItems, 0, 1);
        }
        else fraction = 0;

        if (elapsedPhase.TotalSeconds >= 1 && fraction > 0)
        {
            var remaining = elapsedPhase.TotalSeconds * (1 - fraction) / fraction;
            remaining += EstimateModelAfterStage(progress.StageNumber);
            Remaining.Text = remaining < 1
                ? "전체 예상 남은 시간: 1초 이내 · 실측+모델"
                : $"전체 예상 남은 시간: 약 {FormatDuration(remaining)} · 현재 단계 실측+이후 단계 모델";
            measuredPhaseEstimate = true;
        }
        else if (initialEstimateSeconds.HasValue && operationStartedFlag)
        {
            var spent = (elapsed.Elapsed - operationStarted).TotalSeconds;
            var remaining = etaStageNumber > 0
                ? Math.Max(0, EstimateModelFromStage(etaStageNumber) - (elapsed.Elapsed - phaseStarted).TotalSeconds)
                : Math.Max(0, initialEstimateSeconds.Value - spent);
            Remaining.Text = remaining < 1
                ? "전체 예상 남은 시간: 1초 이내 · 모델 추정"
                : $"전체 예상 남은 시간: 약 {FormatDuration(remaining)} · 모델 추정";
        }
        else Remaining.Text = "전체 예상 남은 시간 계산 중…";
    }

    private void RefreshClock()
    {
        Elapsed.Text = $"경과 시간: {FormatDuration(elapsed.Elapsed.TotalSeconds)}";
        if (!finished && !cancelling && initialEstimateSeconds.HasValue && operationStartedFlag && !measuredPhaseEstimate)
        {
            var spent = (elapsed.Elapsed - operationStarted).TotalSeconds;
            var remaining = etaStageNumber > 0
                ? Math.Max(0, EstimateModelFromStage(etaStageNumber) - (elapsed.Elapsed - phaseStarted).TotalSeconds)
                : Math.Max(0, initialEstimateSeconds.Value - spent);
            Remaining.Text = remaining < 1
                ? "전체 예상 남은 시간: 1초 이내 · 모델 추정"
                : $"전체 예상 남은 시간: 약 {FormatDuration(remaining)} · 모델 추정";
        }
    }

    public static double EstimateTotalSeconds(string extension,ArchiveCompressionLevel level,long bytes,long items)
    {
        // MiB/s values below are conservative planning assumptions, not measured DIMZIP benchmarks.
        const double mib = 1024d*1024d;
        var data = bytes/mib;
        var stages = StageCount(extension);
        double seconds = 1.5;
        for (var stage=1;stage<=stages;stage++) seconds+=EstimateModelStage(extension,level,bytes,items,stage);
        return Math.Max(1,seconds);
    }

    internal static int EstimateStageCount(string extension) => StageCount(extension);

    internal static double EstimateExtractionSeconds(string extension,long bytes,long items)
    {
        var (model,stage)=extension switch
        {
            ".zip" or ".apk" or ".zip.001" => (".zip",2),
            ".7z" or ".7z.001" => (".7z",4),
            ".dimz" => (".dimz",4),
            ".tar" => (".tar",4),
            _ => (".tar.gz",3)
        };
        return 1+EstimateModelStage(model,ArchiveCompressionLevel.Balanced,bytes,items,stage);
    }

    internal static double EstimateStageSeconds(string extension,ArchiveCompressionLevel level,long bytes,long items,int stage) =>
        stage is >=1 && stage<=StageCount(extension) ? EstimateModelStage(extension,level,bytes,items,stage) : 0;

    internal static double EstimateSecondsAfterStage(string extension,ArchiveCompressionLevel level,long bytes,long items,int stage)
    {
        double seconds=0;
        for(var remaining=stage+1;remaining<=StageCount(extension);remaining++)
            seconds+=EstimateModelStage(extension,level,bytes,items,remaining);
        return seconds;
    }

    private double EstimateModelFromStage(int stage)
    {
        var stages = StageCount(outputExtension);
        double seconds = 0;
        for (var i = stage; i <= stages; i++) seconds += EstimateModelStage(outputExtension,compressionLevel,inputBytes,inputItems,i);
        return seconds;
    }

    private double EstimateModelAfterStage(int stage) => EstimateModelFromStage(stage + 1);

    private static int StageCount(string extension) => extension switch
    {
        ".zip"=>2,
        ".dimz" or ".7z" or ".tar" or ".tar.gz"=>4,
        _=>1
    };

    private static double EstimateModelStage(string extension,ArchiveCompressionLevel level,long bytes,long items,int stage)
    {
        const double mib=1024d*1024d;
        var data=bytes/mib;
        var zipRate=level switch { ArchiveCompressionLevel.Fast=>60d,ArchiveCompressionLevel.Smallest=>12d,_=>30d };
        var dimzRate=level switch { ArchiveCompressionLevel.Fast=>50d,ArchiveCompressionLevel.Smallest=>10d,_=>30d };
        var gzipRate=level switch { ArchiveCompressionLevel.Fast=>50d,ArchiveCompressionLevel.Smallest=>14d,_=>28d };
        return extension switch
        {
            ".zip" when stage==1=>data/zipRate+items*0.002,
            ".zip" when stage==2=>data/100d+items*0.002,
            ".7z" when stage==1=>data/100d+items*0.002,
            ".7z" when stage==2=>data/10d+items*0.003,
            ".7z" when stage==3=>0.1,
            ".7z" when stage==4=>data/100d+items*0.003,
            ".dimz" when stage==1=>data/160d+items*0.001,
            ".dimz" when stage==2=>data/100d+items*0.002,
            ".dimz" when stage==3=>data/dimzRate+items*0.001,
            ".dimz" when stage==4=>data/100d+items*0.002,
            ".tar" when stage==1=>data/100d+items*0.002,
            ".tar" when stage==2=>data/100d+items*0.001,
            ".tar" when stage==3=>data/100d+items*0.003,
            ".tar" when stage==4=>data/100d+items*0.002,
            ".tar.gz" when stage==1=>data/100d+items*0.002,
            ".tar.gz" when stage==2=>data/gzipRate+items*0.002,
            ".tar.gz" when stage==3=>data/30d+data/100d+items*0.004,
            ".tar.gz" when stage==4=>data/100d+items*0.003,
            _=>0
        };
    }

    private static string FormatDuration(double seconds)
    {
        var total = Math.Max(0, (long)Math.Ceiling(seconds));
        var hours = total / 3600;
        var minutes = total % 3600 / 60;
        var remainingSeconds = total % 60;
        if (hours > 0) return $"{hours}시간 {minutes}분";
        if (minutes > 0) return $"{minutes}분 {remainingSeconds}초";
        return $"{Math.Max(1, remainingSeconds)}초";
    }

    private static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double value = bytes;
        var unit = 0;
        while (value >= 1024 && unit < units.Length - 1) { value /= 1024; unit++; }
        return $"{value:N1} {units[unit]}";
    }

    private void RequestCancel()
    {
        if (finished || cancelling) return;
        cancelling = true;
        Action.IsEnabled = false;
        elapsedTimer.Stop();
        elapsed.Stop();
        RefreshClock();
        Progress.IsIndeterminate = false;
        Progress.Visibility = Visibility.Collapsed;
        FileProgress.Visibility = Visibility.Collapsed;
        FilePercent.Visibility = Visibility.Collapsed;
        Phase.Text = "";
        Count.Text = "";
        Remaining.Text = "";
        Detail.ToolTip = null;
        Heading.Text = "취소 중";
        Detail.Text = "현재 작업을 안전하게 중단하고 있습니다.";
        cancel();
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (finished) Close();
        else RequestCancel();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (finished) return;
        e.Cancel = true;
        if (Action.IsEnabled) RequestCancel();
    }
}
