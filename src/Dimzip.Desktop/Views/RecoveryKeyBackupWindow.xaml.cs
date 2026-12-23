using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using Dimzip.Core;
using Microsoft.Win32;

namespace Dimzip.Desktop.Views;

public partial class RecoveryKeyBackupWindow : Window
{
    private readonly string keyId;
    private string? keyText;

    public RecoveryKeyBackupWindow(DimzRecoveryKey key)
    {
        InitializeComponent();
        keyId = key.Id;
        keyText = key.Export();
        SecretPreview.Text = keyText;
        SecretPreview.CommandBindings.Add(new CommandBinding(ApplicationCommands.Copy, (_, e) => e.Handled = true,
            (_, e) => { e.Handled = true; e.CanExecute = false; }));
        Closed += (_, _) =>
        {
            SecretPreview.Clear();
            keyText = null;
        };
    }

    public string Alias => AliasInput.Text.Trim();
    public bool BackupConfirmed => ConfirmBackup.IsChecked == true;

    private void Copy_Click(object sender, RoutedEventArgs e)
    {
        if (keyText is null) return;
        try
        {
            Clipboard.SetText(keyText);
            Status.Text = "복구키를 복사했습니다. 다른 앱도 클립보드에 접근할 수 있습니다.";
        }
        catch (Exception ex) when (RecoveryKeyManagerWindow.CanReport(ex)) { Status.Text = "클립보드에 복사할 수 없습니다."; }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (keyText is null) return;
        try
        {
            if (SaveText(this, keyId, keyText))
                Status.Text = "TXT를 저장했습니다. 안전한 장소에 보관한 뒤 백업을 확인하세요.";
        }
        catch (Exception ex) when (RecoveryKeyManagerWindow.CanReport(ex)) { Status.Text = ex.Message; }
    }

    internal static bool SaveText(Window owner, string id, string text)
    {
        var dialog = new SaveFileDialog
        {
            Title = "개인 복구키 TXT 저장",
            Filter = "복구키 TXT (*.txt)|*.txt",
            DefaultExt = ".txt",
            AddExtension = true,
            OverwritePrompt = false,
            FileName = id + ".txt"
        };
        if (dialog.ShowDialog(owner) != true) return false;
        if (MessageBox.Show(owner, "선택한 위치에 평문 복구키를 저장할까요?\n이 TXT가 유출되면 해당 키에 등록된 DIMZ 파일을 열 수 있습니다.",
                "평문 복구키 저장 확인", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes)
            return false;
        if (FrameworkCompat.PathExists(dialog.FileName))
            throw new IOException("같은 이름의 파일이 이미 있습니다. 다른 이름을 선택하세요.");

        using var stream = new FileStream(dialog.FileName, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        byte[] utf8 = Encoding.UTF8.GetBytes(text);
        try
        {
            stream.Write(utf8, 0, utf8.Length);
            stream.Flush(flushToDisk: true);
        }
        finally { Array.Clear(utf8, 0, utf8.Length); }
        return true;
    }

    private void Complete_Click(object sender, RoutedEventArgs e)
    {
        if (Alias.Length == 0 || Alias.Any(char.IsControl))
        {
            Status.Text = "복구키 별칭을 한 줄로 입력하세요.";
            AliasInput.Focus();
            return;
        }
        DialogResult = true;
    }
}
