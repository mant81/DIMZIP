using System.Windows;

namespace Dimzip.Desktop.Views;

public partial class ArchiveOpenErrorWindow : Window
{
    public ArchiveOpenErrorWindow(string message)
    {
        InitializeComponent();
        ErrorDetailsText.Text = message;
        Loaded += (_, _) => AcknowledgeButton.Focus();
    }

    private void Acknowledge_Click(object sender, RoutedEventArgs e) => Close();
}
