using System.Windows;

namespace Dimzip.Desktop.Views;

public partial class ArchivePasswordWindow : Window
{
    private string? acceptedPassword;

    internal bool OpenWithRecovery { get; private set; }

    public ArchivePasswordWindow(string archiveName, string? recoveryKeyId = null)
    {
        InitializeComponent();
        ArchiveName.Text = archiveName;
        RecoveryUnlockButton.Visibility = recoveryKeyId is null ? Visibility.Collapsed : Visibility.Visible;
        Loaded += (_, _) => PasswordInput.Focus();
        Closed += (_, _) => PasswordInput.Clear();
    }

    internal string TakePassword()
    {
        var password = acceptedPassword ?? throw new InvalidOperationException();
        acceptedPassword = null;
        return password;
    }

    private void PasswordInput_Changed(object sender, RoutedEventArgs e)
    {
        if (UnlockButton is null) return;
        using var secret = PasswordInput.SecurePassword;
        UnlockButton.IsEnabled = secret.Length > 0;
    }

    private void Unlock_Click(object sender, RoutedEventArgs e)
    {
        if (!UnlockButton.IsEnabled) return;
        acceptedPassword = PasswordInput.Password;
        DialogResult = true;
    }

    private void RecoveryUnlock_Click(object sender, RoutedEventArgs e)
    {
        OpenWithRecovery = true;
        DialogResult = true;
    }
}
