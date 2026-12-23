using System.Windows;

namespace Dimzip.Desktop.Views;

public partial class DraftExitWindow : Window
{
    public DraftExitWindow()
    {
        InitializeComponent();
        Loaded += (_, _) => KeepEditingButton.Focus();
    }

    private void KeepEditing_Click(object sender, RoutedEventArgs e) => DialogResult = false;

    private void DiscardDraft_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
