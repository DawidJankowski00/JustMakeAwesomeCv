using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;
using Jmac.Desktop.Infrastructure;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.Data;
using Jmac.Desktop.Platform;
using Jmac.Desktop.Views;
using Microsoft.Extensions.Logging;
using Serilog;

namespace Jmac.Desktop;

/// <summary>The build's settings (embedded appsettings.json).</summary>
/// <param name="UpdateUrl">Where the installed app looks for new versions (set by the release build); null: no updates.</param>
/// <param name="UpdateCheckHours">How often the running app looks for a new version (default 6, at least 1).</param>
/// <param name="LocalEdition">The app starts its own API on 127.0.0.1 and signs in with this computer's key.</param>
/// <param name="LocalApiPort">The local API's port (default 47820).</param>
internal sealed record BuildSettings(
    Uri ApiBaseUrl, Uri? WebBaseUrl = null, string? UpdateUrl = null, bool LocalEdition = false, int? LocalApiPort = null, double? UpdateCheckHours = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(BuildSettings))]
internal sealed partial class BuildSettingsContext : JsonSerializerContext;

public static class MauiProgram
{
    public static MauiApp CreateMauiApp()
    {
        // The same folder the local MCP server reads (moved here once from where earlier versions kept it); JMAC_DATA_DIR points a
        // development or test run at another folder, so it never touches the user's data.
        var dataFolder = Environment.GetEnvironmentVariable("JMAC_DATA_DIR") is { Length: > 0 } custom
            ? new DataFolderResult(custom, DataFolderState.Current) { IsUsual = false }
            : DataFolder.Default.Prepare();
        var dataDirectory = dataFolder.Directory;
        var build = ReadBuildSettings();
        var localPort = build.LocalApiPort ?? Jmac.Desktop.Infrastructure.LocalApi.LocalApiOptions.DefaultPort;
        var localUrl = new Uri($"http://127.0.0.1:{localPort.ToString(CultureInfo.InvariantCulture)}/");
        var options = new DesktopOptions
        {
            DataDirectory = dataDirectory,
            // The local edition talks to its own API, which also serves the web app.
            ApiBaseUrl = build.LocalEdition ? localUrl : build.ApiBaseUrl,
            WebBaseUrl = build.LocalEdition ? localUrl : build.WebBaseUrl,
            LocalEdition = build.LocalEdition,
            LocalApiPort = localPort,
            // Development: a built Jmac.Api.dll instead of the api/ folder of the installed app.
            LocalApiExecutable = Environment.GetEnvironmentVariable("JMAC_LOCAL_API_EXE"),
            UpdateUrl = build.UpdateUrl,
#if DEBUG
            // Debug builds talk to the local API, which has the development sign-in.
            DevelopmentSignIn = true,
#endif
        };

        var builder = MauiApp.CreateBuilder();
        builder.UseMauiApp<App>();

        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.Information()
            .MinimumLevel.Override("Microsoft.EntityFrameworkCore", Serilog.Events.LogEventLevel.Warning)
            // Request addresses (with storage signatures) are never written to the log.
            .MinimumLevel.Override("System.Net.Http.HttpClient", Serilog.Events.LogEventLevel.Warning)
            .WriteTo.File(Path.Combine(dataDirectory, "logs", "desktop-.log"), rollingInterval: RollingInterval.Day, retainedFileCountLimit: 7, formatProvider: CultureInfo.InvariantCulture)
            .CreateLogger();
        builder.Logging.AddSerilog(Log.Logger, dispose: true);
        if (dataFolder.State != DataFolderState.Current)
        {
            Log.Information("Data folder {Directory}: {State}. {Problem}", dataFolder.Directory, dataFolder.State, dataFolder.Problem);
        }

        builder.Services.AddDesktopInfrastructure(options);
        builder.Services.AddSingleton<INavigator, ShellNavigator>();
        builder.Services.AddSingleton<INetworkStatus, MauiNetworkStatus>();
        builder.Services.AddSingleton<IThemeApplier, MauiThemeApplier>();
        builder.Services.AddSingleton<IDesktopShell, MauiDesktopShell>();
        builder.Services.AddSingleton<IFileChooser, MauiFileChooser>();
        builder.Services.AddSingleton<Jmac.Desktop.Core.Local.IUserConfirmation, MauiUserConfirmation>();
        builder.Services.AddSingleton<Jmac.Desktop.Core.Files.IRecycleBin, SystemRecycleBin>();
        // The tray icon and the new offer it starts from the clipboard.
        builder.Services.AddSingleton<Jmac.Desktop.Core.Offers.NewOfferDraft>();
        builder.Services.AddSingleton<CloseToTray>();
        builder.Services.AddSingleton<TrayIcon>();
        // Reminders to follow up as system notifications (the app's own: the MCP server never shows any).
        builder.Services.AddSingleton<SystemNotifications>();
        builder.Services.AddSingleton<Jmac.Desktop.Core.Offers.ISystemNotifications>(provider => provider.GetRequiredService<SystemNotifications>());
        builder.Services.AddSingleton<Jmac.Desktop.Core.Offers.FollowUpNotifier>();
        // Looks for a new version while the app runs.
        builder.Services.AddSingleton(Jmac.Desktop.Core.Updates.UpdateSchedule.FromHours(build.UpdateCheckHours));
        builder.Services.AddSingleton<Jmac.Desktop.Core.Updates.IAppWindow, MauiAppWindow>();
        builder.Services.AddSingleton<Jmac.Desktop.Core.Updates.UpdateChecks>();

        builder.Services.AddTransient<StartupViewModel>();
        builder.Services.AddTransient<StartupPage>();
        builder.Services.AddTransient<FirstRunViewModel>();
        builder.Services.AddTransient<FirstRunPage>();
        builder.Services.AddTransient<SignInViewModel>();
        // One offer list for the whole app: adding an offer selects it there.
        builder.Services.AddSingleton<OffersViewModel>();
        builder.Services.AddTransient<NewOfferViewModel>();
        builder.Services.AddSingleton<BackgroundSync>();
        builder.Services.AddTransient<OffersPage>();
        builder.Services.AddTransient<NewOfferPage>();
        builder.Services.AddTransient<StartViewModel>();
        builder.Services.AddSingleton<SettingsLink>();
        builder.Services.AddTransient<SettingsViewModel>();
        builder.Services.AddTransient<PartVersionsViewModel>();
        builder.Services.AddTransient<SignInPage>();
        builder.Services.AddTransient<StartPage>();
        builder.Services.AddTransient<SettingsPage>();
        builder.Services.AddTransient<MySkillsViewModel>();
        builder.Services.AddTransient<MySkillsPage>();
        builder.Services.AddTransient<MainCvsViewModel>();
        builder.Services.AddTransient<MainCvsPage>();
        builder.Services.AddTransient<ImportViewModel>();
        builder.Services.AddTransient<ImportPage>();
        builder.Services.AddTransient<CommandPaletteViewModel>();
        builder.Services.AddTransient<CommandPalettePage>();
        builder.Services.AddSingleton<AppShell>();

        var app = builder.Build();
        Prepare(app.Services, options);
        app.Services.GetRequiredService<Jmac.Desktop.Core.Local.PendingWebApp>().Set(App.WebAppAtStart);
        if (options.LocalEdition && dataFolder.IsUsual)
        {
            RegisterWebAppProtocol(app.Services);
        }

        StartNotifications(app.Services);
        return app;
    }

    /// <summary>
    /// Before the first page: the local database is up to date, and the language and API address come from
    /// the user's settings (the texts and the API client read them when they are created).
    /// </summary>
    private static void Prepare(IServiceProvider services, DesktopOptions options)
    {
        var (settings, savedPort) = Task.Run(async () =>
        {
            await services.MigrateLocalDatabaseAsync(CancellationToken.None);
            var loaded = await services.GetRequiredService<SettingsService>().LoadAsync(CancellationToken.None);
            var port = await services.GetRequiredService<Jmac.Desktop.Core.Local.LocalPortSettings>().GetPortAsync(options.LocalApiPort, CancellationToken.None);
            return (loaded, port);
        }).GetAwaiter().GetResult();

        var culture = settings.Culture(CultureInfo.CurrentUICulture);
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        CultureInfo.CurrentUICulture = culture;
        var effectiveLocalUrl = new Uri($"http://127.0.0.1:{savedPort.ToString(CultureInfo.InvariantCulture)}/");
        if (options.LocalEdition)
        {
            services.GetRequiredService<Jmac.Desktop.Infrastructure.LocalApi.LocalApiHost>().SetInitialPort(savedPort);
        }

        // The local edition ignores a server address saved by an earlier build.
        services.GetRequiredService<ApiEndpoint>().BaseUrl = options.LocalEdition ? effectiveLocalUrl : settings.ApiBaseUrl;
        App.InitialTheme = settings.Theme;

        try
        {
            // The local MCP server talks to the same local API.
            SharedConnection.From(options.LocalEdition ? effectiveLocalUrl : settings.ApiBaseUrl).Save(options.DataDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The app works without it; the server then works on the local data only.
        }

        // The MCP server and unpacked browser extension that came with this version replace the installed copies in the background.
        _ = Task.Run(async () =>
        {
            try
            {
                await services.GetRequiredService<Jmac.Desktop.Core.Mcp.IMcpServerSetup>().InstallAsync(CancellationToken.None);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                // Tried again when the settings page opens, and at the next start; the log says what happened.
                StartLog.McpInstallFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger("Jmac.Desktop"), exception);
            }

            try
            {
                await services.GetRequiredService<Jmac.Desktop.Core.Local.IExtensionSetup>().InstallAsync(CancellationToken.None);
            }
            catch (Exception exception) when (exception is not OutOfMemoryException)
            {
                StartLog.ExtensionInstallFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger("Jmac.Desktop"), exception);
            }
        });
    }

    /// <summary>The web app's sign-in button opens this app (not in development and test runs on another data folder).</summary>
    private static void RegisterWebAppProtocol(IServiceProvider services)
    {
        try
        {
            new Jmac.Desktop.Infrastructure.LocalApi.WebAppProtocol().Register();
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            // The web app still opens from the settings and the tray.
            StartLog.ProtocolFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger("Jmac.Desktop"), exception);
        }
    }

    /// <summary>Clicks on notifications open their offer, also the click that started the app.</summary>
    private static void StartNotifications(IServiceProvider services)
    {
        try
        {
            services.GetRequiredService<SystemNotifications>().Start();
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The app works without notifications: the reminders stay marked in the offer list.
            StartLog.NotificationsFailed(services.GetRequiredService<ILoggerFactory>().CreateLogger("Jmac.Desktop"), exception);
        }
    }

    private static BuildSettings ReadBuildSettings()
    {
        using var stream = typeof(MauiProgram).Assembly.GetManifestResourceStream("appsettings.json")
            ?? throw new InvalidOperationException("appsettings.json is not embedded.");
        return JsonSerializer.Deserialize(stream, BuildSettingsContext.Default.BuildSettings)
            ?? throw new InvalidOperationException("appsettings.json is empty.");
    }
}

/// <summary>What the start logs.</summary>
internal static partial class StartLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "The app could not be registered for the web app's sign-in button.")]
    public static partial void ProtocolFailed(Microsoft.Extensions.Logging.ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The MCP server for Claude could not be installed; tried again later.")]
    public static partial void McpInstallFailed(Microsoft.Extensions.Logging.ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The browser extension folder could not be updated; tried again later.")]
    public static partial void ExtensionInstallFailed(Microsoft.Extensions.Logging.ILogger logger, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "System notifications could not be set up; the reminders stay in the offer list.")]
    public static partial void NotificationsFailed(Microsoft.Extensions.Logging.ILogger logger, Exception exception);
}
