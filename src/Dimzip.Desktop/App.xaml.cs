using System.Windows;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.Views;

namespace Dimzip.Desktop;

public partial class App : Application
{
    // Read the archive listing in parallel with WPF resource and window initialization.
    private readonly string[] startupArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
    private InitialListing? startupListing;

    public App() => startupListing = InitialListing.Start(startupArgs);

    internal InitialListing? TakeStartupListing(string[] args)
        => args.SequenceEqual(startupArgs) ? Interlocked.Exchange(ref startupListing, null) : null;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (MainWindow is not null) return;

        var args = e.Args;
        if (args.Length == 1 && args[0] == "--release-defaults")
        {
            var released = 0;
            try { ArchiveIcons.ReleaseDefaults(); }
            catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or System.IO.IOException) { released = 1; }
            Shutdown(released);
            return;
        }
        var quickOperation = args.Length > 0 &&
            (ExplorerArchiveOperation.IsCommand(args[0], ExplorerArchiveOperation.CreateCommand) ||
             ExplorerArchiveOperation.IsCommand(args[0], ExplorerArchiveOperation.ExtractCommand));
        MainWindow = quickOperation ? new QuickOperationWindow(args) : new MainWindow();
        MainWindow.Show();
    }
}
