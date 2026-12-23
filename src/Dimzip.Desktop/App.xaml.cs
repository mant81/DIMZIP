using System.Windows;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.Views;

namespace Dimzip.Desktop;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow is not null) return;

        var args = e.Args;
        var quickOperation = args.Length > 0 &&
            (ExplorerArchiveOperation.IsCommand(args[0], ExplorerArchiveOperation.CreateCommand) ||
             ExplorerArchiveOperation.IsCommand(args[0], ExplorerArchiveOperation.ExtractCommand));
        MainWindow = quickOperation ? new QuickOperationWindow(args) : new MainWindow();
        MainWindow.Show();
    }
}
