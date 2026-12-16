using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Updates;

/// <summary>A newer version found on the update source.</summary>
public sealed record AvailableUpdate(string Version);

/// <summary>The app's updates: the installer's update source (Velopack).</summary>
/// <remarks>
/// Check and download throw when the source cannot be read (no network, a missing or broken feed); the caller says so and
/// tries again later.
/// </remarks>
public interface IAppUpdates
{
    /// <summary>The app was installed by its installer (a build run from the IDE or a copied folder cannot update itself).</summary>
    bool IsInstalled { get; }

    /// <summary>This build has an update source.</summary>
    bool HasSource { get; }

    /// <summary>The installed version; null when not installed.</summary>
    string? CurrentVersion { get; }

    /// <summary>An update downloaded earlier and not applied yet (it is applied when the app starts next).</summary>
    AvailableUpdate? Downloaded { get; }

    /// <summary>A newer version on the update source; null: this one is the latest.</summary>
    Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken);

    /// <summary>Downloads the update (a delta from this version when the source has one); progress in percent.</summary>
    Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken);

    /// <summary>Stops background helpers, closes the app, applies the downloaded update and starts the new version.</summary>
    Task ApplyAndRestartAsync(AvailableUpdate update, CancellationToken cancellationToken);
}

/// <summary>The update settings of this computer.</summary>
public sealed class UpdateSettings(ISettingsStore store)
{
    private const string AutomaticKey = "updates.automatic";

    /// <summary>Check and download at start-up and while the app runs (on by default).</summary>
    public async Task<bool> GetAutomaticAsync(CancellationToken cancellationToken) =>
        await store.GetAsync(AutomaticKey, cancellationToken) != "off";

    public Task SetAutomaticAsync(bool automatic, CancellationToken cancellationToken) =>
        store.SetAsync(AutomaticKey, automatic ? null : "off", cancellationToken);
}

public enum UpdateState
{
    /// <summary>Not installed by the installer: a development build.</summary>
    NotInstalled,

    /// <summary>This build has no update source.</summary>
    NoSource,

    Idle,
    Checking,
    UpToDate,
    Downloading,

    /// <summary>Downloaded: applied at the next start, or now with a restart.</summary>
    Ready,
    Failed,
}

/// <summary>
/// The app's updates for the settings page and the banner: at start-up and then every few hours (<see cref="UpdateChecks"/>, unless turned off) it checks the update source
/// and downloads a newer version in the background; the update is applied when the app starts next, or at once with
/// "Restart now". One check runs at a time; a failure is shown, never thrown.
/// </summary>
public sealed partial class AppUpdater(IAppUpdates updates, UpdateSettings settings) : ObservableObject
{
    private AvailableUpdate? _ready;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status), nameof(IsReady), nameof(IsBusy))]
    [NotifyCanExecuteChangedFor(nameof(CheckCommand), nameof(RestartCommand))]
    public partial UpdateState State { get; private set; } = Initial(updates);

    /// <summary>The version found or downloaded.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial string? Version { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(Status))]
    public partial int Progress { get; private set; }

    /// <summary>The installed version, or "development build".</summary>
    public string CurrentVersion => updates.CurrentVersion is { } version
        ? Texts.Format("updates.version", version)
        : Texts.Get("updates.development");

    public string Status => Texts.Format($"updates.status.{State}", Version ?? string.Empty, Progress);

    public bool IsReady => State == UpdateState.Ready;

    public bool IsBusy => State is UpdateState.Checking or UpdateState.Downloading;

    /// <summary>
    /// At start-up and at every later automatic check: an update downloaded earlier is shown; otherwise a check and download, unless turned off. It never throws
    /// (it runs on its own at start): a failure is shown like a failed check.
    /// </summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (!CanCheck())
            {
                return;
            }

            if (updates.Downloaded is { } downloaded)
            {
                Ready(downloaded);
                return;
            }

            var automatic = await settings.GetAutomaticAsync(cancellationToken);
            // "Check now" may have started while the setting was read: one check at a time.
            if (automatic && CanCheck())
            {
                await CheckAsync(cancellationToken);
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The app is closing.
        }
        catch (Exception)
        {
            State = UpdateState.Failed;
        }
    }

    /// <summary>Checks the update source and downloads a newer version.</summary>
    [RelayCommand(CanExecute = nameof(CanCheck))]
    private async Task CheckAsync(CancellationToken cancellationToken)
    {
        State = UpdateState.Checking;
        Version = null;
        Progress = 0;
        try
        {
            var update = await updates.CheckAsync(cancellationToken);
            if (update is null)
            {
                State = UpdateState.UpToDate;
                return;
            }

            Version = update.Version;
            State = UpdateState.Downloading;
            // Created here, so the progress comes back on this (the page's) thread.
            await updates.DownloadAsync(update, new Progress<int>(percent => Progress = Math.Clamp(percent, 0, 100)), cancellationToken);
            Ready(update);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            State = UpdateState.Idle;
        }
        catch (Exception)
        {
            // No network (a timeout too), a broken feed or download: said on the page, checked again at the next turn
            // or with "Check now".
            State = UpdateState.Failed;
        }
    }

    private bool CanCheck() => State is UpdateState.Idle or UpdateState.UpToDate or UpdateState.Failed;

    /// <summary>Applies the downloaded update now: stops the local API, closes the app and starts the new version.</summary>
    [RelayCommand(CanExecute = nameof(IsReady))]
    private async Task RestartAsync(CancellationToken cancellationToken)
    {
        if (_ready is null)
        {
            return;
        }

        try
        {
            await updates.ApplyAndRestartAsync(_ready, cancellationToken);
        }
        catch (Exception)
        {
            // The downloaded package is gone (an antivirus, a cleanup) or the updater did not start: "Check now" downloads
            // it again.
            _ready = null;
            State = UpdateState.Failed;
        }
    }

    private static UpdateState Initial(IAppUpdates updates)
    {
        if (!updates.IsInstalled)
        {
            return UpdateState.NotInstalled;
        }

        return updates.HasSource ? UpdateState.Idle : UpdateState.NoSource;
    }

    private void Ready(AvailableUpdate update)
    {
        _ready = update;
        Version = update.Version;
        Progress = 100;
        State = UpdateState.Ready;
    }
}
