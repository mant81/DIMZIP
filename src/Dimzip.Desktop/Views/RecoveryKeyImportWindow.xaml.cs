using System.IO;
using System.Windows;
using Dimzip.Core;
using Microsoft.Win32;

namespace Dimzip.Desktop.Views;

public partial class RecoveryKeyImportWindow : Window
{
    private DimzRecoveryKey? accepted;

    public RecoveryKeyImportWindow(bool oneTime)
    {
        InitializeComponent();
        Title = Heading.Text = oneTime ? "복구키 일회성 사용" : "기존 복구키 가져오기";
        Explanation.Text = oneTime
            ? "이 아카이브에 등록한 복구키를 선택하세요. 이 키는 등록하지 않으며 현재 아카이브에만 사용합니다."
            : "이전에 저장한 복구키를 가져옵니다. 등록된 키는 현재 Windows 계정으로 보호됩니다.";
        ImportPastedKeyButton.Content = oneTime ? "이 키로 열기" : "가져오기";
        Closed += (_, _) => KeyInput.Clear();
    }

    internal DimzRecoveryKey TakeKey()
    {
        var key = accepted ?? throw new InvalidOperationException("가져온 복구키를 찾을 수 없습니다.");
        accepted = null;
        return key;
    }

    private void SelectFile_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "복구키 TXT 선택", Filter = "복구키 TXT (*.txt)|*.txt|모든 파일 (*.*)|*.*" };
        if (dialog.ShowDialog(this) != true) return;
        TryImport(() =>
        {
            using var stream = File.OpenRead(dialog.FileName);
            if (stream.Length is <= 0 or > DimzRecoveryKey.MaxTextLength * 4)
                throw new InvalidDataException("복구키 TXT의 크기가 올바르지 않습니다.");
            using var reader = new StreamReader(stream);
            return reader.ReadToEnd();
        });
    }

    private void PasteInput_Click(object sender, RoutedEventArgs e) => TryImport(() => KeyInput.Password);

    private void TryImport(Func<string> getText)
    {
        try { accepted = DimzRecoveryKey.Import(getText()); }
        catch (Exception ex) when (RecoveryKeyManagerWindow.CanReport(ex))
        {
            Status.Text = ex is IOException or UnauthorizedAccessException
                ? "선택한 복구키 파일을 읽을 수 없습니다."
                : "올바른 DIMZIP 복구키가 아닙니다. 원본 TXT 또는 전체 키를 다시 선택하세요.";
            return;
        }
        DialogResult = true;
    }

    private void KeyInput_Changed(object sender, RoutedEventArgs e)
    {
        if (ImportPastedKeyButton is null) return;
        using var password = KeyInput.SecurePassword;
        ImportPastedKeyButton.IsEnabled = password.Length != 0;
    }
}
