using Avalonia;

namespace VaultTube.Desktop;

internal static class Program
{
    private static volatile bool _exiting;

    /// <summary>Called once the main window starts closing.</summary>
    public static void MarkExiting() => _exiting = true;

    [STAThread]
    public static int Main(string[] args)
    {
        // On Linux, Avalonia's D-Bus connection can throw while it is torn down at shutdown ("A task was
        // canceled" from Tmds.DBus). It is harmless once the app is closing, so end quietly instead of crashing.
        AppDomain.CurrentDomain.UnhandledException += (_, _) =>
        {
            if (_exiting) Environment.Exit(0);
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            if (_exiting) e.SetObserved();
        };

        // Tools VaultTube installed (or ships with) are found by everything it starts, libmpv's yt-dlp hook included.
        VaultTube.Core.Services.ToolLocator.AddToolsToProcessPath();

        var exitCode = BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

        _exiting = true;
        Environment.Exit(exitCode);
        return exitCode;
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
