using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using System.Windows.Media;
using System.Windows.Shell;
using Dimzip.Core;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.ViewModels;

namespace Dimzip.Desktop.Views;

public partial class QuickOperationWindow : Window
{
    private readonly string[] arguments;
    private readonly bool extracting;
    private readonly ArchiveService engine = new();
    private readonly CancellationTokenSource cancellation = new();
    private readonly TaskCompletionSource<bool> completion = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly Stopwatch elapsed = new();
    private readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool finished;
    private bool creatingFolder;
    private int displayedStage;
    private string estimateExtension = "";
    private long? estimatedBytes;
    private long estimatedItems = 1;
    private int estimatedStage;
    private TimeSpan estimateStageStarted;
    private TimeSpan estimateUpdatedAt;
    private double? remainingAtUpdate;
    private double? estimatedExtractionSeconds;
    private bool extractionEstimateUnavailable;
    private long extractionSourceBytes;
    private bool succeeded;

    public QuickOperationWindow(string[] arguments)
    {
        InitializeComponent();
        this.arguments = arguments.ToArray();
        extracting = this.arguments.Length > 0 &&
            ExplorerArchiveOperation.IsCommand(this.arguments[0], ExplorerArchiveOperation.ExtractCommand);
        if (extracting) TimingPanel.Tag = "Extracting";
        Title = extracting ? "DIMZIP · 압축 풀기" : "DIMZIP · 압축하기";
        TaskbarItemInfo = new TaskbarItemInfo { ProgressState = TaskbarItemProgressState.Indeterminate, Description = Title };
        Loaded += Start;
        clock.Tick += (_, _) => RefreshElapsed();
    }

    private void ReportTaskbar(double? percent = null)
    {
        TaskbarItemInfo.ProgressState = percent.HasValue
            ? TaskbarItemProgressState.Normal : TaskbarItemProgressState.Indeterminate;
        TaskbarItemInfo.ProgressValue = (percent ?? 0) / 100d;
        TaskbarItemInfo.Description = $"{Title} · {StatusText.Text} {PercentText.Text}".TrimEnd();
    }

    private void ShowResult(TaskbarItemProgressState state, Brush color, string symbol)
    {
        var drawing = new DrawingGroup();
        using (var context = drawing.Open())
        {
            context.DrawEllipse(color, new Pen(Brushes.White, 1), new Point(8, 8), 7.5, 7.5);
            var pen = new Pen(Brushes.White, 2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            context.DrawGeometry(null, pen, Geometry.Parse(symbol));
        }
        TaskbarItemInfo.ProgressState = state;
        TaskbarItemInfo.ProgressValue = state == TaskbarItemProgressState.None ? 0 : 1;
        TaskbarItemInfo.Overlay = new DrawingImage(drawing);
        TaskbarItemInfo.Description = $"{Title} · {StatusText.Text}";
    }

    public Task Completion => completion.Task;

    private async void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        elapsed.Start();
        clock.Start();
        RefreshElapsed();
        var token = cancellation.Token;
        try
        {
            var (operation, sourceBytes) = await Task.Run(() =>
            {
                var prepared = ExplorerArchiveOperation.Prepare(arguments, token);
                var bytes = prepared.Extracting && IsSplitExtractionSource(prepared.Source)
                    ? null : TryReadSourceBytes(prepared.Source);
                return (prepared, bytes);
            }, token);
            token.ThrowIfCancellationRequested();
            var destination = operation.Destination;
            ShowDestination(destination);
            if (operation.Extracting)
            {
                extractionEstimateUnavailable = sourceBytes is null && operation.ExtractMode != ExplorerExtractMode.Smart;
                estimateExtension = Path.GetExtension(operation.Source).ToLowerInvariant();
                if (operation.Source.EndsWith(".zip.001", StringComparison.OrdinalIgnoreCase)) estimateExtension = ".zip.001";
                if (operation.Source.EndsWith(".7z.001", StringComparison.OrdinalIgnoreCase)) estimateExtension = ".7z.001";
                if (sourceBytes is long bytes)
                {
                    extractionSourceBytes = bytes;
                    estimatedExtractionSeconds = CreationProgressWindow.EstimateExtractionSeconds(estimateExtension, bytes, 1);
                }
                StatusText.Text = "압축 푸는 중…";
                RefreshElapsed();
                ReportTaskbar();
                destination = await ExtractAsync(operation, token);
            }
            else
            {
                StatusText.Text = "압축하는 중…";
                ReportTaskbar();
                creatingFolder = sourceBytes is null && Directory.Exists(operation.Source);
                estimateExtension = Path.GetExtension(operation.Destination);
                estimatedBytes = sourceBytes;
                if (sourceBytes is long bytes)
                    SetRemainingEstimate(CreationProgressWindow.EstimateTotalSeconds(estimateExtension,
                        ArchiveCompressionLevel.Balanced, bytes, estimatedItems));
                RefreshElapsed();
                await engine.CreateQuickAsync(operation.Destination, operation.Source, token, new Progress<ArchiveCreationProgress>(ShowCreationProgress));
            }
            Finish(extracting ? "압축 풀기를 완료했습니다." : "압축을 완료했습니다.", destination, true);
        }
        catch (OperationCanceledException)
        {
            Finish("작업을 취소했습니다.", cancelled: true);
        }
        catch (Exception exception)
        {
            Finish(extracting ? "압축을 풀지 못했습니다." : "압축하지 못했습니다.", exception.Message);
        }
        finally
        {
            cancellation.Dispose();
            completion.TrySetResult(true);
        }
    }

    private static long? TryReadSourceBytes(string source)
    {
        try
        {
            return File.Exists(source) ? new FileInfo(source).Length : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static bool IsSplitExtractionSource(string source)
    {
        var extension = Path.GetExtension(source).ToLowerInvariant();
        return extension == ".001" ||
            extension == ".zip" && File.Exists(Path.ChangeExtension(source, ".z01")) ||
            extension == ".rar" && (File.Exists(Path.ChangeExtension(source, ".r00")) ||
                System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(source), @"\.part[0-9]+\.rar$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase));
    }

    private void ShowDestination(string destination)
    {
        var name = Path.GetFileName(destination);
        DetailText.Text = name.Length > 0 ? name : destination;
        DetailText.ToolTip = destination;
    }

    private async Task<string> ExtractAsync(ExplorerArchiveOperation operation, CancellationToken token)
    {
        var source = operation.Source;
        var (password, recoveryId) = await RequestExtractionCredentialAsync(source, token);
        using var key = recoveryId is null ? null : await LoadRecoveryKeyAsync(recoveryId, token);
        if (recoveryId is not null)
        {
            if (key is null) throw new OperationCanceledException(token);
            if (!string.Equals(key.Id, recoveryId, StringComparison.Ordinal))
                throw new InvalidDataException("이 DIMZ에 등록된 복구키와 일치하지 않습니다.");
        }

        var destination = operation.Destination;
        var newFolder = operation.ExtractMode == ExplorerExtractMode.Folder;
        if (operation.ExtractMode == ExplorerExtractMode.Smart)
        {
            var document = key is not null ? await engine.OpenDimzWithRecoveryAsync(source, key, token)
                : password is not null ? await engine.OpenEncryptedDimzAsync(source, password, token)
                : await engine.OpenAsync(source, token);
            var expandedBytes = document.Items.Where(item => !item.IsDirectory).Sum(item => (double)Math.Max(0, item.Size));
            var estimatedWork = Math.Max(extractionSourceBytes, (long)Math.Min(engine.Limits.MaxExpandedBytes, expandedBytes));
            estimatedExtractionSeconds = elapsed.Elapsed.TotalSeconds + CreationProgressWindow.EstimateExtractionSeconds(estimateExtension,
                estimatedWork, Math.Max(1, document.Items.Count));
            RefreshElapsed();
            destination = await Task.Run(() => SmartDestination(operation, document, token), token);
            newFolder = destination != operation.Destination;
            ShowDestination(destination);
        }

        if (key is not null)
            await (newFolder ? engine.ExtractDimzWithRecoveryToNewDirectoryAsync(source, destination, key, token)
                : engine.ExtractDimzWithRecoveryAsync(source, destination, key, cancellationToken: token));
        else if (password is not null)
            await (newFolder ? engine.ExtractEncryptedDimzToNewDirectoryAsync(source, destination, password, token)
                : engine.ExtractEncryptedDimzAsync(source, destination, password, cancellationToken: token));
        else
            await (newFolder ? engine.ExtractToNewDirectoryAsync(source, destination, token)
                : engine.ExtractAsync(source, destination, cancellationToken: token));
        return destination;
    }

    private static string SmartDestination(ExplorerArchiveOperation operation, ArchiveDocument document, CancellationToken token)
    {
        var roots = document.Items.Select(item =>
        {
            var separator = item.FullName.AsSpan().IndexOfAny('/', '\\');
            return separator < 0 ? item.FullName : item.FullName[..separator];
        }).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray();
        if (roots.Length == 1 && !FrameworkCompat.PathExists(Path.Combine(operation.Destination, roots[0])))
            return operation.Destination;
        return ExplorerArchiveOperation.UniqueExtractionFolder(operation.Source, token);
    }

    private async Task<(string? Password, string? RecoveryId)> RequestExtractionCredentialAsync(string source, CancellationToken token)
    {
        if (!source.EndsWith(".dimz", StringComparison.OrdinalIgnoreCase) ||
            !await Task.Run(() => engine.IsEncryptedDimz(source), token))
            return (null, null);

        var recoveryId = await Task.Run(() => engine.GetDimzRecoveryKeyId(source), token);
        token.ThrowIfCancellationRequested();
        var prompt = new ArchivePasswordWindow(Path.GetFileName(source), recoveryId) { Owner = this };
        if (prompt.ShowDialog() != true) throw new OperationCanceledException(token);
        return prompt.OpenWithRecovery
            ? (null, recoveryId ?? throw new InvalidDataException("이 DIMZ에 등록된 복구키가 없습니다."))
            : (prompt.TakePassword(), null);
    }

    private async Task<DimzRecoveryKey?> LoadRecoveryKeyAsync(string recoveryId, CancellationToken token)
    {
        try
        {
            return await Task.Run(() => new RecoveryKeyStore().Load(recoveryId), token);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException
            or JsonException or InvalidDataException)
        {
            token.ThrowIfCancellationRequested();
            return RecoveryKeyManagerWindow.PromptForOneTimeKey(this);
        }
    }

    private void ShowCreationProgress(ArchiveCreationProgress progress)
    {
        if (finished || cancellation.IsCancellationRequested) return;
        StatusText.Text = progress.Phase == ArchiveOperationPhase.Verifying ? "무결성 검증 중…" :
            arguments[1] == ".7z" && progress.StageNumber == 1 ? "원본 확인 중…" : "압축하는 중…";
        var current = progress.CurrentBytes ?? 0;
        var accumulated = EntryRow.FormatSize(progress.CompletedBytes + current);
        var hasTotalItems = progress.TotalItems is > 0;
        var hasFileSize = progress.TotalBytes is > 0 && progress.CurrentBytes.HasValue;
        var fileFraction = hasFileSize ? (double)current / progress.TotalBytes!.Value : 0;
        var fileSize = progress.TotalBytes is long size
            ? $"{EntryRow.FormatSize(current)} / {EntryRow.FormatSize(size)}" : "";
        var folder = creatingFolder || progress.TotalItems is > 1 || progress.CompletedBytes > 0 ||
            progress.CurrentItem?.IndexOfAny(['/', '\\']) >= 0;
        UpdateCreationEstimate(progress, fileFraction, hasFileSize, folder);

        TransferText.Text = !folder ? fileSize : fileSize.Length == 0
            ? $"누적 {accumulated}" : $"현재 파일 {fileSize} · 누적 {accumulated}";
        TransferText.Visibility = TransferText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (progress.CurrentItem is { Length: > 0 } name)
        {
            DetailText.Text = name;
            DetailText.ToolTip = name;
        }

        if (!hasTotalItems && (folder || !hasFileSize))
        {
            OperationProgress.IsIndeterminate = true;
            PercentText.Text = "";
            ReportTaskbar();
            return;
        }

        if (displayedStage != progress.StageNumber)
        {
            displayedStage = progress.StageNumber;
            OperationProgress.Value = 0;
        }
        var fraction = fileFraction;
        if (progress.TotalItems is > 1 || !hasFileSize)
        {
            var completed = progress.CompletedItems + (fileFraction < 1 ? fileFraction : 0);
            fraction = completed / progress.TotalItems!.Value;
        }
        var percent = FrameworkCompat.Clamp((int)(fraction * 100), 0, 99);
        OperationProgress.IsIndeterminate = false;
        percent = Math.Max((int)OperationProgress.Value, percent);
        OperationProgress.Value = percent;
        PercentText.Text = $"{percent}%";
        ReportTaskbar(percent);
    }

    private void UpdateCreationEstimate(ArchiveCreationProgress progress, double fileFraction, bool hasFileSize, bool folder)
    {
        var stage = progress.StageNumber;
        if (stage <= 0) return;
        if (estimatedStage != stage)
        {
            estimatedStage = stage;
            estimateStageStarted = elapsed.Elapsed;
        }

        var fraction = folder || !hasFileSize ? 0 : fileFraction;
        if (progress.TotalItems is long totalItems && totalItems > 0)
        {
            estimatedItems = totalItems;
            if (folder || !hasFileSize)
                fraction = (progress.CompletedItems + (fileFraction < 1 ? fileFraction : 0)) / totalItems;
        }
        fraction = FrameworkCompat.Clamp(fraction, 0d, 1d);
        if (!folder && progress.TotalBytes is long fileBytes)
            estimatedBytes ??= fileBytes;
        if (folder && fraction > 0)
        {
            var readBytes = (double)progress.CompletedBytes + (progress.CurrentBytes ?? 0);
            if (readBytes > 0 || estimatedBytes is null)
                estimatedBytes = (long)Math.Min(engine.Limits.MaxExpandedBytes, readBytes / fraction);
        }
        if (estimatedBytes is not long bytes) return;

        var elapsedInStage = (elapsed.Elapsed - estimateStageStarted).TotalSeconds;
        const ArchiveCompressionLevel level = ArchiveCompressionLevel.Balanced;
        var modeledStage = CreationProgressWindow.EstimateStageSeconds(estimateExtension, level, bytes, estimatedItems, stage);
        var currentRemaining = elapsedInStage >= 1 && fraction >= .03
            ? elapsedInStage * (1 - fraction) / fraction
            : Math.Max(0, modeledStage * (1 - fraction) - (fraction == 0 ? elapsedInStage : 0));
        var later = CreationProgressWindow.EstimateSecondsAfterStage(estimateExtension, level, bytes, estimatedItems, stage);
        SetRemainingEstimate(currentRemaining + later);
        RefreshElapsed();
    }

    private void SetRemainingEstimate(double seconds)
    {
        remainingAtUpdate = seconds;
        estimateUpdatedAt = elapsed.Elapsed;
    }

    private void Finish(string status, string detail = "", bool succeeded = false, bool cancelled = false)
    {
        finished = true;
        this.succeeded = succeeded;
        TransferText.Visibility = Visibility.Collapsed;
        clock.Stop();
        elapsed.Stop();
        RefreshElapsed();
        StatusText.Text = status;
        DetailText.Text = detail;
        DetailText.ToolTip = detail;
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Visibility = Visibility.Visible;
        OperationProgress.Value = succeeded ? 100 : 0;
        PercentText.Text = succeeded ? "100%" : "";
        if (succeeded)
            ShowResult(TaskbarItemProgressState.Normal, Brushes.SeaGreen, "M4,8 L7,11 L12,5");
        else if (cancelled)
            ShowResult(TaskbarItemProgressState.None, Brushes.DimGray, "M4,8 L12,8");
        else
            ShowResult(TaskbarItemProgressState.Error, Brushes.Firebrick, "M5,5 L11,11 M11,5 L5,11");
        ActionButton.Content = "닫기";
        ActionButton.IsEnabled = true;
        ActionButton.IsDefault = true;
    }

    private void RefreshElapsed()
    {
        var time = elapsed.Elapsed;
        ElapsedText.Text = time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : time.ToString(@"mm\:ss");
        if (extracting)
        {
            ElapsedText.Text = finished && succeeded
                ? $"실제 {(time.TotalSeconds < 10 ? $"{time.TotalSeconds:0.0}초" : ElapsedText.Text)}"
                : $"경과 {ElapsedText.Text}";
            EstimatedExtractionText.Visibility = !finished || succeeded ? Visibility.Visible : Visibility.Collapsed;
            EstimatedExtractionText.Text = estimatedExtractionSeconds is double extractionEstimate
                ? $"예상 약 {FormatEstimate(extractionEstimate)}"
                : finished || extractionEstimateUnavailable ? "예상 시간 확인 불가" : "예상 시간 계산 중…";
            return;
        }
        if (finished || cancellation.IsCancellationRequested)
        {
            RemainingText.Visibility = Visibility.Collapsed;
            return;
        }

        RemainingText.Visibility = Visibility.Visible;
        if (remainingAtUpdate is not double estimate)
        {
            RemainingText.Text = "남은 시간 계산 중…";
            return;
        }

        var seconds = Math.Max(0, estimate - (time - estimateUpdatedAt).TotalSeconds);
        RemainingText.Text = seconds < 1 ? "남은 1초 이내" : $"남은 약 {FormatEstimate(seconds)}";
    }

    private static string FormatEstimate(double seconds)
    {
        var duration = TimeSpan.FromSeconds(Math.Ceiling(seconds));
        if (duration.TotalHours >= 1) return $"{(int)duration.TotalHours}시간 {duration.Minutes}분";
        if (duration.TotalMinutes >= 1) return $"{duration.Minutes}분 {duration.Seconds}초";
        return $"{duration.Seconds}초";
    }

    private void RequestCancellation()
    {
        if (finished || cancellation.IsCancellationRequested) return;
        ActionButton.IsEnabled = false;
        clock.Stop();
        elapsed.Stop();
        RefreshElapsed();
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Visibility = Visibility.Hidden;
        PercentText.Text = "";
        StatusText.Text = "취소 중…";
        RemainingText.Visibility = Visibility.Collapsed;
        EstimatedExtractionText.Visibility = Visibility.Collapsed;
        TaskbarItemInfo.ProgressState = TaskbarItemProgressState.None;
        TaskbarItemInfo.Description = $"{Title} · {StatusText.Text}";
        cancellation.Cancel();
    }

    private void Action_Click(object sender, RoutedEventArgs e)
    {
        if (finished) Close();
        else RequestCancellation();
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (finished) return;
        e.Cancel = true;
        RequestCancellation();
    }
}
