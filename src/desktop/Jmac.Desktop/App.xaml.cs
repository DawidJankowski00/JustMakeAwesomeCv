using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Platform;
using Microsoft.Extensions.Logging;
using AppTheme = Jmac.Desktop.Core.Settings.AppTheme;

namespace Jmac.Desktop;

public partial class App : Application
{
    private readonly AppShell _shell;

    public App(AppShell shell, BackgroundSync sync, AppUpdater updater, ILogger<App> logger)
    {
        InitializeComponent();
        _shell = shell;
        sync.Start(Dispatcher);

        // The installed app checks for a new version and downloads it in the background (it never throws).
        Dispatcher.Dispatch(async () => await updater.StartAsync(CancellationToken.None));
        UserAppTheme = MauiThemeApplier.ToMaui(InitialTheme);

        // Unexpected errors are logged (the log folder is in the app data directory).
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Unhandled(logger, e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Unhandled(logger, e.Exception);
    }

    /// <summary>The theme from the settings, read before the window opens.</summary>
    internal static AppTheme InitialTheme { get; set; }

    protected override Window CreateWindow(IActivationState? activationState) => new(_shell)
    {
        Title = Texts.Get("app.title"),
        Width = 1100,
        Height = 720,
        MinimumWidth = 720,
        MinimumHeight = 520,
    };
}

internal static partial class AppLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled error.")]
    public static partial void Unhandled(ILogger logger, Exception? exception);
}
