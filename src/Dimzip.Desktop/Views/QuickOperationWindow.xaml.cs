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
    private TimeSpan? extractionStarted;
    private double extractionFraction;
    private bool succeeded;
    // The taskbar button shows the window title, so the percent goes first.
    private string titleAction;
    private string titleName = "";

    public QuickOperationWindow(string[] arguments)
    {
        InitializeComponent();
        this.arguments = arguments.ToArray();
        extracting = this.arguments.Length > 0 &&
            ExplorerArchiveOperation.IsCommand(this.arguments[0], ExplorerArchiveOperation.ExtractCommand);
        titleAction = extracting ? "압축 풀기" : "압축하기";
        Title = TitleBase;
        TaskbarItemInfo = new TaskbarItemInfo { ProgressState = TaskbarItemProgressState.Indeterminate, Description = Title };
        Loaded += Start;
        clock.Tick += (_, _) => RefreshElapsed();
    }

    private string TitleBase => titleName.Length > 0 ? $"{titleAction} {titleName} - DIMZip" : $"{titleAction} - DIMZip";

    private void ReportTaskbar(double? percent = null)
    {
        Title = percent.HasValue ? $"{percent:0}% {TitleBase}" : TitleBase;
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
        OperationLog.Info("Explorer", "시작 " + string.Join(" | ", arguments));
        try
        {
            if (ExplorerArchiveOperation.IsBatchCreate(arguments))
            {
                await CreateBatchAsync(token);
                return;
            }
            var (operation, sourceBytes) = await Task.Run(() =>
            {
                var prepared = ExplorerArchiveOperation.Prepare(arguments, token);
                var bytes = prepared.Extracting ? null : TryReadSourceBytes(prepared.Source);
                return (prepared, bytes);
            }, token);
            token.ThrowIfCancellationRequested();
            var destination = operation.Destination;
            titleName = Path.GetFileName(operation.Extracting ? operation.Source : destination);
            ShowDestination(destination);
            if (operation.Extracting)
            {
                engine.ExtractionProgress = new Progress<ArchiveExtractionProgress>(ShowExtractionProgress);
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
                await PrepareEstimateAsync([operation.Source], token, sourceBytes);
                await engine.CreateQuickAsync(operation.Destination, operation.Source, token, new Progress<ArchiveCreationProgress>(ShowCreationProgress));
            }
            Finish(extracting ? "압축 풀기를 완료했습니다." : "압축을 완료했습니다.", destination, true);
            OperationLog.Info("Explorer", $"완료 {destination} · {elapsed.ElapsedMilliseconds:N0} ms");
        }
        catch (OperationCanceledException)
        {
            Finish("작업을 취소했습니다.", cancelled: true);
            OperationLog.Warn("Explorer", $"취소 {string.Join(" | ", arguments)} · {elapsed.ElapsedMilliseconds:N0} ms");
        }
        catch (Exception exception)
        {
            Finish(extracting ? "압축을 풀지 못했습니다." : "압축하지 못했습니다.", exception.Message);
            OperationLog.Error("Explorer", $"실패 {string.Join(" | ", arguments)} · {elapsed.ElapsedMilliseconds:N0} ms · 단계 {StatusLogStage}", exception);
        }
        finally
        {
            cancellation.Dispose();
            completion.TrySetResult(true);
        }
    }

    // Several items selected in Explorer: one archive each, or one archive for all.
    private async Task CreateBatchAsync(CancellationToken token)
    {
        var each = ExplorerArchiveOperation.IsCommand(arguments[0], ExplorerArchiveOperation.CreateEachCommand);
        var extension = arguments[1];
        var sources = await Task.Run(() => ExplorerArchiveOperation.BatchSources(arguments), token);
        StatusText.Text = "압축하는 중…";
        ReportTaskbar();
        if (!each)
        {
            var output = await Task.Run(() => ExplorerArchiveOperation.BundleOutputPath(sources, extension, token), token);
            titleName = Path.GetFileName(output);
            ShowDestination(output);
            creatingFolder = true;
            estimateExtension = extension;
            await PrepareEstimateAsync(sources, token);
            await engine.CreateAsync(output, sources, ArchiveCompressionLevel.Balanced, token, null,
                new Progress<ArchiveCreationProgress>(ShowCreationProgress));
            Finish("압축을 완료했습니다.", output, true);
            OperationLog.Info("Explorer", $"완료 묶어 압축 {sources.Length:N0}개 -> {output} · {elapsed.ElapsedMilliseconds:N0} ms");
            return;
        }

        batchCount = sources.Length;
        var failures = new List<string>();
        string? lastOutput = null;
        for (batchIndex = 0; batchIndex < batchCount; batchIndex++)
        {
            token.ThrowIfCancellationRequested();
            var source = sources[batchIndex];
            titleName = Path.GetFileName(source);
            try
            {
                var output = await Task.Run(() => ExplorerArchiveOperation.QuickCreateOutputPath(source, extension, token), token);
                ShowDestination(output);
                await engine.CreateQuickAsync(output, source, token, new Progress<ArchiveCreationProgress>(ShowBatchProgress));
                lastOutput = output;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                // The other items are independent archives, so one failure does not stop them.
                failures.Add($"{Path.GetFileName(source)}: {exception.Message}");
                OperationLog.Error("Explorer", "개별 압축 실패 " + source, exception);
            }
        }
        titleName = $"{batchCount:N0}개 항목";
        var folder = Path.GetDirectoryName(sources[0]) ?? "";
        if (failures.Count == 0)
        {
            Finish("압축을 완료했습니다.", $"압축 파일 {batchCount:N0}개를 만들었습니다 · {folder}", true, openPath: batchCount == 1 ? lastOutput : folder);
            OperationLog.Info("Explorer", $"완료 개별 압축 {batchCount:N0}개 · {elapsed.ElapsedMilliseconds:N0} ms");
        }
        else
        {
            Finish(failures.Count == batchCount ? "압축하지 못했습니다." : "일부 항목을 압축하지 못했습니다.",
                $"성공 {batchCount - failures.Count:N0}개 · 실패 {failures.Count:N0}개\n" + string.Join("\n", failures));
            OperationLog.Warn("Explorer", $"개별 압축 성공 {batchCount - failures.Count:N0}개 · 실패 {failures.Count:N0}개 · {elapsed.ElapsedMilliseconds:N0} ms");
        }
    }

    private int batchIndex;
    private int batchCount;

    // An item's stages (write, read back, and for 7Z a source check first) count as equal parts of it.
    private void ShowBatchProgress(ArchiveCreationProgress progress)
    {
        if (finished || cancellation.IsCancellationRequested) return;
        var verifying = progress.Phase == ArchiveOperationPhase.Verifying;
        var checkingSource = !verifying && arguments[1] == ".7z" && progress.StageNumber == 1;
        titleAction = verifying ? "무결성 검증" : checkingSource ? "원본 확인" : "압축하기";
        StatusText.Text = $"{(verifying ? "무결성 검증 중…" : checkingSource ? "원본 확인 중…" : "압축하는 중…")} ({batchIndex + 1:N0}/{batchCount:N0})";
        var stages = CreationProgressWindow.EstimateStageCount(arguments[1]);
        var hasFileSize = progress.TotalBytes is > 0 && progress.CurrentBytes.HasValue;
        var fileFraction = hasFileSize ? FrameworkCompat.Clamp((double)progress.CurrentBytes!.Value / progress.TotalBytes!.Value, 0d, 1d) : 0;
        var stageFraction = progress.TotalItems is > 0
            ? FrameworkCompat.Clamp((progress.CompletedItems + (fileFraction < 1 ? fileFraction : 0)) / progress.TotalItems.Value, 0d, 1d)
            : fileFraction;
        var itemFraction = (FrameworkCompat.Clamp(progress.StageNumber - 1, 0, stages - 1) + stageFraction) / stages;
        var percent = Math.Max((int)OperationProgress.Value, FrameworkCompat.Clamp((int)((batchIndex + itemFraction) * 100 / batchCount), 0, 99));
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Value = percent;
        PercentText.Text = $"{percent}%";
        var filePercent = (int)(fileFraction * 100);
        FileProgress.Value = filePercent;
        FilePercentText.Text = hasFileSize ? $"{filePercent}%" : "";
        TransferText.Text = $"항목 {batchIndex + 1:N0} / {batchCount:N0}";
        TransferText.Visibility = Visibility.Visible;
        if (progress.CurrentItem is { Length: > 0 } name)
        {
            DetailText.Text = name;
            DetailText.ToolTip = name;
            lastItem = name;
        }
        if (EstimateRemaining(elapsed.Elapsed.TotalSeconds, percent / 100d) is { } left) SetRemainingEstimate(left);
        ReportTaskbar(percent);
    }

    private async Task PrepareEstimateAsync(string[] paths, CancellationToken token, long? bytes = null)
    {
        if (!bytes.HasValue)
        {
            StatusText.Text = "전체 크기 계산 중…";
            try
            {
                var scan = await Task.Run(() => CreationInputScan.Measure(paths, token), token);
                bytes = scan.Bytes;
                estimatedItems = scan.Items;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or OverflowException)
            {
                // Let the archive engine report the precise source error if the optional scan fails.
            }
            StatusText.Text = "압축하는 중…";
        }
        token.ThrowIfCancellationRequested();
        estimatedBytes = bytes;
        if (bytes.HasValue)
            SetRemainingEstimate(CreationProgressWindow.EstimateTotalSeconds(estimateExtension,
                ArchiveCompressionLevel.Balanced, bytes.Value, estimatedItems));
        RefreshElapsed();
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

    private string lastItem = "";
    // The file being handled when the operation failed.
    private string StatusLogStage => lastItem.Length > 0 ? $"{titleAction} · {lastItem}" : titleAction;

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

    // Percent and remaining time come only from work already done on this drive.
    private void ShowExtractionProgress(ArchiveExtractionProgress progress)
    {
        if (finished || cancellation.IsCancellationRequested) return;
        var now = elapsed.Elapsed;
        extractionStarted ??= now;
        var percent = Math.Max((int)OperationProgress.Value, FrameworkCompat.Clamp((int)(progress.Fraction * 100), 0, 99));
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Value = percent;
        PercentText.Text = $"{percent}%";
        if (progress.CurrentFile is { Length: > 0 } name)
        {
            FileLabel.Text = progress.Verifying ? "저장 검증" : "현재 파일";
            DetailText.Text = Path.GetFileName(name);
            DetailText.ToolTip = name;
            lastItem = name;
            double fraction = progress.FileBytes > 0 ? (double)progress.CurrentBytes / progress.FileBytes : 0;
            FileProgress.Value = FrameworkCompat.Clamp(100 * fraction, 0d, 100d);
            FilePercentText.Text = $"{(int)FileProgress.Value}%";
            TransferText.Text = $"{EntryRow.FormatSize(progress.CurrentBytes)} / {EntryRow.FormatSize(progress.FileBytes)} · 확인 {progress.CompletedFiles:N0}/{progress.TotalFiles:N0}개";
            TransferText.Visibility = Visibility.Visible;
        }
        extractionFraction = Math.Max(extractionFraction, progress.Fraction);
        ReportTaskbar(percent);
    }

    private void ShowCreationProgress(ArchiveCreationProgress progress)
    {
        if (finished || cancellation.IsCancellationRequested) return;
        StatusText.Text = progress.Phase == ArchiveOperationPhase.Verifying ? "무결성 검증 중…" :
            arguments[1] == ".7z" && progress.StageNumber == 1 ? "원본 확인 중…" : "압축하는 중…";
        titleAction = progress.Phase == ArchiveOperationPhase.Verifying ? "무결성 검증" :
            arguments[1] == ".7z" && progress.StageNumber == 1 ? "원본 확인" : "압축하기";
        var current = progress.CurrentBytes ?? 0;
        var accumulated = EntryRow.FormatSize(progress.CompletedBytes + current);

        var hasFileSize = progress.TotalBytes is > 0 && progress.CurrentBytes.HasValue;
        var fileFraction = hasFileSize ? (double)current / progress.TotalBytes!.Value : 0;
        var fileSize = progress.TotalBytes is long size
            ? $"{EntryRow.FormatSize(current)} / {EntryRow.FormatSize(size)}" : "";
        var folder = creatingFolder || progress.TotalItems is > 1 || progress.CompletedBytes > 0 ||
            progress.CurrentItem?.IndexOfAny(['/', '\\']) >= 0;
        var totalItems = progress.TotalItems ?? (estimatedBytes.HasValue ? estimatedItems : 0);
        var fraction = estimatedBytes is > 0
            ? (progress.CompletedBytes + (double)current) / estimatedBytes.Value
            : totalItems > 0 ? (progress.CompletedItems + (fileFraction < 1 ? fileFraction : 0)) / totalItems
            : fileFraction;
        fraction = FrameworkCompat.Clamp(fraction, 0d, 1d);
        UpdateCreationEstimate(progress, fraction);

        TransferText.Text = !folder ? fileSize : fileSize.Length == 0
            ? $"누적 {accumulated}" : $"현재 파일 {fileSize} · 누적 {accumulated}";
        TransferText.Visibility = TransferText.Text.Length > 0 ? Visibility.Visible : Visibility.Hidden;
        if (progress.CurrentItem is { Length: > 0 } name)
        {
            DetailText.Text = name;
            DetailText.ToolTip = name;
            lastItem = name;
        }
        var filePercent = hasFileSize ? FrameworkCompat.Clamp((int)(fileFraction * 100), 0, 100) : 0;
        FileProgress.Value = filePercent;
        FilePercentText.Text = hasFileSize ? $"{filePercent}%" : "";

        if (!estimatedBytes.HasValue && totalItems <= 0 && (folder || !hasFileSize))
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
        var percent = FrameworkCompat.Clamp((int)(fraction * 100), 0, 99);
        OperationProgress.IsIndeterminate = false;
        percent = Math.Max((int)OperationProgress.Value, percent);
        OperationProgress.Value = percent;
        PercentText.Text = $"{percent}%";
        ReportTaskbar(percent);
    }

    private void UpdateCreationEstimate(ArchiveCreationProgress progress, double fraction)
    {
        var stage = progress.StageNumber;
        if (stage <= 0) return;
        if (estimatedStage != stage)
        {
            estimatedStage = stage;
            estimateStageStarted = elapsed.Elapsed;
        }

        if (progress.TotalItems is > 0) estimatedItems = progress.TotalItems.Value;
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

    private void Finish(string status, string detail = "", bool succeeded = false, bool cancelled = false, string? openPath = null)
    {
        finished = true;
        this.succeeded = succeeded;
        TransferText.Visibility = Visibility.Hidden;
        FileProgress.Visibility = Visibility.Visible;
        FileProgress.Value = succeeded ? 100 : 0;
        FilePercentText.Text = succeeded ? "100%" : "";
        titleAction = extracting ? "압축 풀기" : "압축하기";
        Title = succeeded ? "100% " + TitleBase : (cancelled ? "취소됨 · " : "실패 · ") + TitleBase;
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
        // The next thing the user wants: see the result, or see why it failed.
        followUpPath = succeeded ? openPath ?? detail : cancelled ? null : OperationLog.TodayFile;
        if (followUpPath is { Length: > 0 })
        {
            FollowUpButton.Content = succeeded ? "폴더 열기" : "로그 보기";
            FollowUpButton.ToolTip = succeeded ? "탐색기에서 결과 위치를 엽니다." : "오류가 기록된 오늘의 로그 파일을 엽니다.";
            FollowUpButton.Visibility = Visibility.Visible;
        }
        if (!succeeded && !cancelled) DetailText.Foreground = (Brush)FindResource("ButtonDangerInk");
        ActionButton.Focus();
    }

    private string? followUpPath;

    private void FollowUp_Click(object sender, RoutedEventArgs e)
    {
        if (followUpPath is not { Length: > 0 } path) return;
        try
        {
            if (succeeded && File.Exists(path))
                Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = "/select,\"" + path + "\"", UseShellExecute = true });
            else if (File.Exists(path) || Directory.Exists(path))
                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            else if (Path.GetDirectoryName(path) is { } parent && Directory.Exists(parent))
                Process.Start(new ProcessStartInfo(parent) { UseShellExecute = true });
        }
        catch (Exception exception) when (exception is Win32Exception or IOException or InvalidOperationException)
        {
            OperationLog.Warn("Explorer", "열지 못함 " + path + " · " + exception.Message);
        }
    }

    private void Window_PreviewKeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        // Esc closes a finished window only. A running operation is never cancelled by a stray key.
        if (e.Key != System.Windows.Input.Key.Escape || !finished) return;
        e.Handled = true;
        Close();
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
        }
        if (finished || cancellation.IsCancellationRequested)
        {
            RemainingText.Visibility = Visibility.Collapsed;
            return;
        }

        RemainingText.Visibility = Visibility.Visible;
        if (extracting)
        {
            // Recalculated every second, so the estimate grows when the drive slows down.
            RemainingText.Text = EstimateRemaining(extractionStarted is { } started ? (time - started).TotalSeconds : 0, extractionFraction) is { } left
                ? left < 1 ? "남은 1초 이내" : $"남은 약 {FormatEstimate(left)}" : "남은 시간 계산 중…";
            return;
        }
        if (remainingAtUpdate is not double estimate)
        {
            RemainingText.Text = "남은 시간 계산 중…";
            return;
        }

        var seconds = Math.Max(0, estimate - (time - estimateUpdatedAt).TotalSeconds);
        RemainingText.Text = seconds < 1 ? "남은 1초 이내" : $"남은 약 {FormatEstimate(seconds)}";
    }

    internal static double? EstimateRemaining(double spentSeconds, double fraction) =>
        spentSeconds < 2 || fraction < .02 ? null : spentSeconds * (1 - Math.Min(1, fraction)) / fraction;

    internal static string FormatEstimate(double seconds)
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
        FileProgress.Visibility = Visibility.Hidden;
        PercentText.Text = FilePercentText.Text = "";
        Title = TitleBase;
        StatusText.Text = "취소 중…";
        RemainingText.Visibility = Visibility.Collapsed;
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
