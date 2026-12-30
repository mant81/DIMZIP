using System.Windows;
using Dimzip.Desktop.Services;
using Dimzip.Desktop.Views;

namespace Dimzip.Desktop;

public partial class App : Application
{
    // Read the archive listing in parallel with WPF resource and window initialization.
    private readonly string[] startupArgs = Environment.GetCommandLineArgs().Skip(1).ToArray();
    private InitialListing? startupListing;

    public App()
    {
        // DIMZIP_LOG_DIR moves the log, so tests never write into the user's folder.
        Dimzip.Core.OperationLog.Start(Environment.GetEnvironmentVariable("DIMZIP_LOG_DIR"));
        DispatcherUnhandledException += (_, e) => Dimzip.Core.OperationLog.Error("App", "처리하지 못한 오류", e.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, e) => { if (e.ExceptionObject is Exception error) Dimzip.Core.OperationLog.Error("App", "처리하지 못한 오류", error); };
        startupListing = InitialListing.Start(startupArgs);
    }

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
             ExplorerArchiveOperation.IsCommand(args[0], ExplorerArchiveOperation.ExtractCommand) ||
             ExplorerArchiveOperation.IsBatchCreate(args));
        MainWindow = quickOperation ? new QuickOperationWindow(args) : new MainWindow();
        MainWindow.Show();
    }
}
