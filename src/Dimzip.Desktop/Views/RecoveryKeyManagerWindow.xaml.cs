using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Controls;
using Dimzip.Core;
using Dimzip.Desktop.Services;

namespace Dimzip.Desktop.Views;

public partial class RecoveryKeyManagerWindow : Window
{
    private readonly RecoveryKeyStore store;
    private bool closed;

    public RecoveryKeyManagerWindow(RecoveryKeyStore store)
    {
        this.store = store;
        InitializeComponent();
        Loaded += (_, _) => Run(() => Refresh());
        Closed += (_, _) => closed = true;
    }

    public static DimzRecoveryKey? PromptForOneTimeKey(Window owner)
    {
        var dialog = new RecoveryKeyImportWindow(oneTime: true) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.TakeKey() : null;
    }

    private RecoveryKeyInfo? SelectedKey => KeyList.SelectedItem as RecoveryKeyInfo;

    private void Refresh(string? selectedId = null, string? message = null)
    {
        var keys = store.List();
        selectedId ??= SelectedKey?.Id;
        KeyList.ItemsSource = keys;
        KeyList.SelectedItem = keys.FirstOrDefault(item => item.Id == selectedId) ?? keys.FirstOrDefault();
        EmptyKeyList.Visibility = keys.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        var current = keys.SingleOrDefault(item => item.IsDefault);
        ClearDefaultKeyButton.IsEnabled = current is not null;
        DefaultSummary.Text = current is null ? "기본 키 없음" : $"기본 키  {current.Alias}";
        DefaultSummary.ToolTip = current?.Id;
        KeyCount.Text = $"등록된 복구키 {keys.Count}개";
        Status.Text = message ?? "";
        if (SelectedKey is { } selected) KeyList.ScrollIntoView(selected);
    }

    private async void Generate_Click(object sender, RoutedEventArgs e)
    {
        KeyContents.IsEnabled = false;
        Status.Text = "새 복구키를 만드는 중입니다…";
        try
        {
            using var key = await Task.Run(DimzRecoveryKey.Generate);
            if (closed) return;
            var backup = new RecoveryKeyBackupWindow(key) { Owner = this };
            if (backup.ShowDialog() != true)
            {
                Status.Text = "새 키 등록을 취소했습니다.";
                return;
            }
            var registered = store.Register(key, backup.Alias, backup.BackupConfirmed);
            Refresh(registered.Id, "새 키를 등록했습니다. 기본 키 사용은 별도로 지정할 수 있습니다.");
        }
        catch (Exception ex) when (CanReport(ex)) { if (!closed) Report(ex); }
        finally { if (!closed) KeyContents.IsEnabled = true; }
    }

    private void Import_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var dialog = new RecoveryKeyImportWindow(oneTime: false) { Owner = this };
        if (dialog.ShowDialog() != true) return;
        using var key = dialog.TakeKey();
        var registered = store.Register(key, "가져온 복구키");
        Refresh(registered.Id, "복구키가 목록에 있습니다. 필요하면 별칭을 바꿀 수 있습니다.");
    });

    private void KeyList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (KeyActions is null) return;
        var item = SelectedKey;
        KeyActions.IsEnabled = item is not null;
        AliasInput.Text = item?.Alias ?? "";
        DefaultKeyButton.IsEnabled = item is { IsDefault: false };
        BackupKeyButton.IsEnabled = item is not null;
        ConfirmBackupButton.IsEnabled = item is { BackupConfirmed: false };
    }

    private void Rename_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (SelectedKey is not { } key) return;
        store.SetAlias(key.Id, AliasInput.Text);
        Refresh(key.Id, "별칭을 저장했습니다.");
    });

    private void Default_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (SelectedKey is not { } key) return;
        var answer = MessageBox.Show(this,
            $"‘{key.Alias}’에 앞으로 만드는 모든 암호화 DIMZ의 복구 권한을 등록할까요?\n암호화된 기존 파일은 변경되지 않습니다.",
            "기본 복구키 지정", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
        if (answer != MessageBoxResult.Yes) return;
        store.SetDefault(key.Id);
        Refresh(key.Id, "선택한 키를 기본 키로 지정했습니다.");
    });

    private void ClearDefault_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        var current = KeyList.Items.OfType<RecoveryKeyInfo>().SingleOrDefault(item => item.IsDefault);
        if (current is null) return;
        if (MessageBox.Show(this, $"‘{current.Alias}’을 기본 키에서 해제할까요?\n기존 파일의 복구 권한은 유지됩니다.",
                "기본 복구키 해제", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        store.SetDefault(null);
        Refresh(message: "자동 등록을 해제했습니다. 이미 등록된 파일의 복구 권한은 유지됩니다.");
    });

    private void Backup_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (SelectedKey is not { } item) return;
        using var key = store.Load(item.Id);
        if (RecoveryKeyBackupWindow.SaveText(this, key.Id, key.Export()))
            Status.Text = "TXT를 저장했습니다. 별도의 안전한 장소에 보관한 뒤 백업을 확인하세요.";
    });

    private void ConfirmBackup_Click(object sender, RoutedEventArgs e) => Run(() =>
    {
        if (SelectedKey is not { } item) return;
        if (MessageBox.Show(this, "이 복구키를 별도의 안전한 장소에 백업했나요?", "복구키 백업 확인",
                MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        store.ConfirmBackup(item.Id);
        Refresh(item.Id, "백업 확인 상태를 저장했습니다.");
    });

    private void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (CanReport(ex)) { Report(ex); }
    }

    private void Report(Exception ex) => Status.Text = ex switch
    {
        CryptographicException => "현재 Windows 사용자로 복구키를 보호하거나 열 수 없습니다.",
        UnauthorizedAccessException => "복구키 저장소 또는 선택한 경로에 접근할 수 없습니다.",
        _ => ex.Message
    };

    internal static bool CanReport(Exception ex) =>
        ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException
            or InvalidOperationException or CryptographicException or ExternalException;
}
