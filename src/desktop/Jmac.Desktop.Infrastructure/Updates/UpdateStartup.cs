using Jmac.Desktop.Infrastructure.LocalApi;
using Microsoft.Extensions.Logging.Abstractions;
using Velopack;
using Velopack.Locators;

namespace Jmac.Desktop.Infrastructure.Updates;

/// <summary>
/// Hooks run in the desktop entry point before <see cref="VelopackApp.Run"/> and before uninstall so a running
/// local API is stopped gracefully before Velopack swaps or removes the version folder.
/// </summary>
public static class UpdateStartup
{
    /// <summary>
    /// If Velopack has an update ready to apply on this start, stops the local API gracefully before
    /// <see cref="VelopackApp.Run"/> launches the updater. Velopack hook invocations (such as <c>--veloapp-*</c>)
    /// return immediately when no update is pending. Best-effort: never throws.
    /// </summary>
    public static void StopLocalApiIfUpdatePending(string? dataDirectory = null, int? port = null)
    {
        try
        {
            var apiStop = CreateStop(dataDirectory, port);
            _ = Task.Run(() => StopLocalApiIfUpdatePendingAsync(locator: null, apiStop, CancellationToken.None))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception)
        {
            // Startup must never fail because the pre-update shutdown probe failed; Velopack still applies the update.
        }
    }

    /// <summary>Removes the app's web address and stops the local API gracefully during Velopack's uninstall hook. Best-effort: never throws.</summary>
    public static void StopLocalApiBeforeUninstall(string? dataDirectory = null, int? port = null)
    {
        try
        {
            new WebAppProtocol().Unregister();
        }
        catch (Exception)
        {
            // Uninstall must continue; a leftover address then says that its program is gone.
        }

        try
        {
            var apiStop = CreateStop(dataDirectory, port);
            _ = Task.Run(() => apiStop.StopAsync(CancellationToken.None))
                .GetAwaiter()
                .GetResult();
        }
        catch (Exception)
        {
            // Uninstall must continue even if the local API cannot be reached.
        }
    }

    internal static async Task<bool> StopLocalApiIfUpdatePendingAsync(
        IVelopackLocator? locator,
        LocalApiUpdateStop apiStop,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(apiStop);

        UpdateManager manager;
        try
        {
            manager = new UpdateManager(new VelopackUpdates.NoSource(), new UpdateOptions(), locator);
        }
        catch (Exception)
        {
            // Not installed by Velopack (development build).
            return false;
        }

        if (!manager.IsInstalled || manager.UpdatePendingRestart is null)
        {
            return false;
        }

        await apiStop.StopAsync(cancellationToken);
        return true;
    }

    private static LocalApiUpdateStop CreateStop(string? dataDirectory, int? port)
    {
        var effectiveDir = dataDirectory;
        if (string.IsNullOrWhiteSpace(effectiveDir))
        {
            var envDir = Environment.GetEnvironmentVariable("JMAC_DATA_DIR");
            effectiveDir = string.IsNullOrWhiteSpace(envDir) ? DesktopPaths.CurrentDataDirectory() : envDir;
        }

        var effectivePort = port ?? ResolveConfiguredPort(effectiveDir);
        return new LocalApiUpdateStop(
            new LocalApiOptions
            {
                DataDirectory = effectiveDir,
                Port = effectivePort,
            },
            NullLogger<LocalApiUpdateStop>.Instance);
    }

    private static int ResolveConfiguredPort(string dataDirectory)
    {
        var connection = SharedConnection.Read(dataDirectory);
        return connection?.ApiBaseUrl is { IsLoopback: true, Port: >= 1024 and <= 65535 } uri
            ? uri.Port
            : LocalApiOptions.DefaultPort;
    }
}
