using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using Dimzip.Core;
using Dimzip.Desktop.Services;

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

    public QuickOperationWindow(string[] arguments)
    {
        InitializeComponent();
        this.arguments = arguments.ToArray();
        extracting = this.arguments.Length > 0 &&
            ExplorerArchiveOperation.IsCommand(this.arguments[0], ExplorerArchiveOperation.ExtractCommand);
        Title = extracting ? "DIMZIP · 압축 풀기" : "DIMZIP · 압축하기";
        Loaded += Start;
        clock.Tick += (_, _) => RefreshElapsed();
    }

    public Task Completion => completion.Task;

    private async void Start(object sender, RoutedEventArgs e)
    {
        Loaded -= Start;
        elapsed.Start();
        clock.Start();
        var token = cancellation.Token;
        try
        {
            var operation = await Task.Run(() => ExplorerArchiveOperation.Prepare(arguments, token), token);
            token.ThrowIfCancellationRequested();
            var destination = operation.Destination;
            ShowDestination(destination);
            if (operation.Extracting)
            {
                StatusText.Text = "압축 푸는 중…";
                destination = await ExtractAsync(operation, token);
            }
            else
            {
                StatusText.Text = "압축하는 중…";
                await engine.CreateAsync(operation.Destination, [operation.Source], ArchiveCompressionLevel.Balanced, token,
                    progress: null, detailedProgress: new Progress<ArchiveCreationProgress>(ShowCreationProgress));
            }
            Finish(extracting ? "압축 풀기를 완료했습니다." : "압축을 완료했습니다.", destination, true);
        }
        catch (OperationCanceledException)
        {
            Finish("작업을 취소했습니다.");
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

    private void ShowCreationProgress(ArchiveCreationProgress progress)
    {
        if (finished || cancellation.IsCancellationRequested) return;
        StatusText.Text = progress.Phase == ArchiveOperationPhase.Verifying ? "무결성 검증 중…" : "압축하는 중…";
        if (progress.TotalItems is not > 0)
        {
            OperationProgress.IsIndeterminate = true;
            PercentText.Text = "";
            return;
        }

        var completed = (double)progress.CompletedItems;
        if (progress.CurrentBytes is > 0 && progress.TotalBytes is > 0 && progress.CurrentBytes < progress.TotalBytes)
            completed += (double)progress.CurrentBytes.Value / progress.TotalBytes.Value;
        var percent = FrameworkCompat.Clamp((int)(completed / progress.TotalItems.Value * 100), 0, 99);
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Value = percent;
        PercentText.Text = $"{percent}%";
    }

    private void Finish(string status, string detail = "", bool succeeded = false)
    {
        finished = true;
        clock.Stop();
        elapsed.Stop();
        RefreshElapsed();
        StatusText.Text = status;
        DetailText.Text = detail;
        DetailText.ToolTip = detail;
        OperationProgress.IsIndeterminate = false;
        OperationProgress.Value = succeeded ? 100 : 0;
        PercentText.Text = succeeded ? "100%" : "";
        ActionButton.Content = "닫기";
        ActionButton.IsEnabled = true;
        ActionButton.IsDefault = true;
    }

    private void RefreshElapsed()
    {
        var time = elapsed.Elapsed;
        ElapsedText.Text = time.TotalHours >= 1 ? $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}" : time.ToString(@"mm\:ss");
    }

    private void RequestCancellation()
    {
        if (cancellation.IsCancellationRequested) return;
        ActionButton.IsEnabled = false;
        StatusText.Text = "취소 중…";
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
