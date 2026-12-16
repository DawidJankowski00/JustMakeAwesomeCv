using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Platform;
using Microsoft.Extensions.Logging;
using AppTheme = Jmac.Desktop.Core.Settings.AppTheme;

namespace Jmac.Desktop;

public partial class App : Application
{
    private readonly AppShell _shell;
    private readonly TrayIcon _tray;
    private readonly ILogger<App> _logger;

    private readonly Jmac.Desktop.Core.Local.ILocalApi _localApi;

    public App(AppShell shell, BackgroundSync sync, UpdateChecks updates, TrayIcon tray, Jmac.Desktop.Core.Local.ILocalApi localApi, ILogger<App> logger)
    {
        InitializeComponent();
        _shell = shell;
        _localApi = localApi;
        _tray = tray;
        _logger = logger;
        sync.Start(Dispatcher);

        // The installed app checks for a new version now and every few hours, and downloads it in the background (it never throws).
        Dispatcher.Dispatch(async () => await updates.RunAsync(CancellationToken.None));
        UserAppTheme = MauiThemeApplier.ToMaui(InitialTheme);

        // Unexpected errors are logged (the log folder is in the app data directory).
        AppDomain.CurrentDomain.UnhandledException += (_, e) => AppLog.Unhandled(logger, e.ExceptionObject as Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => AppLog.Unhandled(logger, e.Exception);
    }

    /// <summary>The theme from the settings, read before the window opens.</summary>
    internal static AppTheme InitialTheme { get; set; }

    /// <summary>True when launched with <c>--minimized</c> (Start with Windows): starts hidden in the tray.</summary>
    internal static bool StartMinimized { get; set; }

    /// <summary>Answers later starts of the app with this data folder (Windows): they show this window and end.</summary>
    internal static Jmac.Desktop.Infrastructure.LocalApi.SingleInstance? Instance { get; set; }

    /// <summary>The page of the web app to open after the start (the app was started by its sign-in button).</summary>
    internal static string? WebAppAtStart { get; set; }

    protected override Window CreateWindow(IActivationState? activationState)
    {
        var window = new Window(_shell)
        {
            Title = Texts.Get("app.title"),
            Width = 1100,
            Height = 720,
            MinimumWidth = 720,
            MinimumHeight = 520,
        };

        // The tray icon once the window exists; it goes with the window.
        window.Created += (_, _) =>
        {
            try
            {
                _tray.Start();
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                AppLog.TrayFailed(_logger, exception);
            }

#if WINDOWS
            if (window.Handler?.PlatformView is Microsoft.UI.Xaml.Window winUiWindow)
            {
                _tray.KeepOnClose(winUiWindow.AppWindow);
                if (StartMinimized)
                {
                    winUiWindow.AppWindow.Hide();
                }
            }

            Instance?.ShowWith(() => Dispatcher.DispatchAsync(() =>
            {
                TrayIcon.ShowWindow();
                return Windows.Count > 0;
            }));
#endif
        };
        window.Destroying += (_, _) =>
        {
            // First: a start that comes while this app is ending opens its own window.
            Instance?.Dispose();
            _tray.Dispose();

            // The API this app started stops with it (asked first, ended after a few seconds); the Job Object ends it anyway
            // if the app is killed.
            try
            {
                Task.Run(() => _localApi.StopAsync(CancellationToken.None)).Wait(TimeSpan.FromSeconds(7));
            }
            catch (AggregateException exception)
            {
                AppLog.StopFailed(_logger, exception);
            }
        };
        return window;
    }
}

internal static partial class AppLog
{
    [LoggerMessage(Level = LogLevel.Error, Message = "Unhandled error.")]
    public static partial void Unhandled(ILogger logger, Exception? exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The local API could not be stopped cleanly.")]
    public static partial void StopFailed(ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The tray icon could not be shown; the app works without it.")]
    public static partial void TrayFailed(ILogger logger, Exception exception);
}
