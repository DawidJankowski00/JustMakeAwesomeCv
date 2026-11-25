using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Infrastructure.LocalApi;
using Microsoft.Extensions.Logging;
using Velopack;
using Velopack.Locators;
using Velopack.Logging;
using Velopack.Sources;

namespace Jmac.Desktop.Infrastructure.Updates;

/// <summary>
/// The app's updates through Velopack: the installer's update source (a public GitHub repository's releases, a web
/// folder or a local folder, from the build's settings), checked and downloaded by the app; a downloaded update is applied
/// by Velopack when the app starts next (or at once with a restart).
/// </summary>
public sealed partial class VelopackUpdates : IAppUpdates
{
    private readonly IUpdateSource? _source;
    private readonly IVelopackLocator? _locator;
    private readonly ILogger _logger;
    private readonly LocalApiUpdateStop? _apiStop;
    private readonly Action<UpdateManager, VelopackAsset> _apply;
    private readonly Lazy<UpdateManager?> _manager;
    private UpdateInfo? _found;

    public VelopackUpdates(DesktopOptions options, ILogger<VelopackUpdates> logger, LocalApiUpdateStop? apiStop = null)
        : this(
            UpdateSources.Create(options?.UpdateUrl),
            locator: null,
            logger,
            apiStop ?? DefaultApiStop(options, logger),
            apply: null)
    {
        if (_source is null && !string.IsNullOrWhiteSpace(options?.UpdateUrl))
        {
            Log.UnusableSource(logger);
        }
    }

    /// <param name="source">Where releases are read from; null: none in this build.</param>
    /// <param name="locator">Where the installed app is (tests); null: Velopack finds it.</param>
    /// <param name="logger">Failures are logged; the page only says that the check failed.</param>
    /// <param name="apiStop">Stops the local API before applying the update (and resumes it if applying fails).</param>
    /// <param name="apply">Test seam replacing <see cref="UpdateManager.ApplyUpdatesAndRestart(VelopackAsset, string[])"/>.</param>
    internal VelopackUpdates(
        IUpdateSource? source,
        IVelopackLocator? locator,
        ILogger logger,
        LocalApiUpdateStop? apiStop = null,
        Action<UpdateManager, VelopackAsset>? apply = null)
    {
        _source = source;
        _locator = locator;
        _logger = logger;
        _apiStop = apiStop;
        _apply = apply ?? DefaultApply;
        _manager = new Lazy<UpdateManager?>(Create);
    }

    public bool IsInstalled => _manager.Value?.IsInstalled ?? false;

    public bool HasSource => _source is not null;

    public string? CurrentVersion => IsInstalled ? _manager.Value?.CurrentVersion?.ToString() : null;

    public AvailableUpdate? Downloaded =>
        IsInstalled && _manager.Value?.UpdatePendingRestart is { } pending ? new AvailableUpdate(pending.Version.ToString()) : null;

    public async Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
    {
        var manager = Manager();
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            _found = await manager.CheckForUpdatesAsync();
        }
        catch (Exception exception)
        {
            Log.CheckFailed(_logger, exception);
            throw;
        }

        cancellationToken.ThrowIfCancellationRequested();
        return _found is null ? null : new AvailableUpdate(_found.TargetFullRelease.Version.ToString());
    }

    public async Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        var manager = Manager();
        var found = _found is not null && _found.TargetFullRelease.Version.ToString() == update.Version
            ? _found
            : throw new InvalidOperationException("Check for updates before downloading one.");
        // Velopack copies from a folder without looking at the token: a cancelled download keeps nothing.
        cancellationToken.ThrowIfCancellationRequested();
        try
        {
            await manager.DownloadUpdatesAsync(found, percent => progress?.Report(percent), cancellationToken);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            Log.DownloadFailed(_logger, update.Version, exception);
            throw;
        }
    }

    public async Task ApplyAndRestartAsync(AvailableUpdate update, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(update);
        var manager = Manager();
        // Only the downloaded release of that version: never whatever Velopack finds (or nothing).
        var pending = manager.UpdatePendingRestart;
        if (pending is null || pending.Version.ToString() != update.Version)
        {
            Log.NotDownloaded(_logger, update.Version);
            throw new InvalidOperationException("The downloaded update is gone: check for updates again.");
        }

        if (_apiStop is not null)
        {
            await _apiStop.StopAsync(cancellationToken);
        }

        try
        {
            _apply(manager, pending);
        }
        catch (Exception)
        {
            if (_apiStop is not null)
            {
                try
                {
                    await _apiStop.ResumeAsync(CancellationToken.None);
                }
                catch (Exception resumeException)
                {
                    Log.ResumeFailed(_logger, resumeException);
                }
            }

            throw;
        }
    }

    private static void DefaultApply(UpdateManager manager, VelopackAsset pending) =>
        manager.ApplyUpdatesAndRestart(pending);

    private static LocalApiUpdateStop? DefaultApiStop(DesktopOptions? options, ILogger logger) =>
        string.IsNullOrWhiteSpace(options?.DataDirectory)
            ? null
            : new LocalApiUpdateStop(new LocalApiOptions { DataDirectory = options.DataDirectory }, logger);

    private UpdateManager Manager() =>
        IsInstalled && _manager.Value is { } manager && _source is not null
            ? manager
            : throw new InvalidOperationException("Updates need the installed app and an update source.");

    private UpdateManager? Create()
    {
        try
        {
            // Without a source the manager still says whether the app is installed (and which version).
            return new UpdateManager(_source ?? new NoSource(), new UpdateOptions(), _locator);
        }
        catch (Exception exception)
        {
            // Not run by Velopack (a development build): no updates.
            Log.NotInstalled(_logger, exception);
            return null;
        }
    }

    /// <summary>Stands in when the build has no update source; never asked (<see cref="HasSource"/> is false).</summary>
    internal sealed class NoSource : IUpdateSource
    {
        public Task<VelopackAssetFeed> GetReleaseFeed(IVelopackLogger logger, string? appId, string channel, Guid? stagingId = null, VelopackAsset? latestLocalRelease = null) =>
            throw new InvalidOperationException("This build has no update source.");

        public Task DownloadReleaseEntry(IVelopackLogger logger, VelopackAsset releaseEntry, string localFile, Action<int> progress, CancellationToken cancelToken = default) =>
            throw new InvalidOperationException("This build has no update source.");
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The update address of this build cannot be used; updates are off.")]
        public static partial void UnusableSource(ILogger logger);

        [LoggerMessage(Level = LogLevel.Information, Message = "The app was not installed by its installer; updates are off.")]
        public static partial void NotInstalled(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Checking for updates failed.")]
        public static partial void CheckFailed(ILogger logger, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Version {Version} is no longer downloaded; it was not applied.")]
        public static partial void NotDownloaded(ILogger logger, string version);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Downloading version {Version} failed.")]
        public static partial void DownloadFailed(ILogger logger, string version, Exception exception);

        [LoggerMessage(Level = LogLevel.Warning, Message = "Restarting the local API after a failed update apply failed.")]
        public static partial void ResumeFailed(ILogger logger, Exception exception);
    }
}

/// <summary>The update source from the build's update address.</summary>
internal static class UpdateSources
{
    /// <summary>
    /// <c>https://github.com/owner/repo</c>: that (public) repository's releases; another https address: a web folder with
    /// Velopack's release files; an absolute folder path on this computer: that folder (testing an update). Anything else (plain http, a
    /// network share, a relative path): none, so updates never come over an unprotected connection.
    /// </summary>
    public static IUpdateSource? Create(string? address)
    {
        if (string.IsNullOrWhiteSpace(address) || !Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        if (uri.IsFile)
        {
            // A folder on this computer only: a network share (file://server/share) would be read over SMB, unprotected.
            return uri.IsUnc ? null : new SimpleFileSource(new DirectoryInfo(uri.LocalPath));
        }

        if (uri.Scheme != Uri.UriSchemeHttps || !string.IsNullOrEmpty(uri.Query) || !string.IsNullOrEmpty(uri.UserInfo))
        {
            return null;
        }

        if (!uri.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase))
        {
            return new SimpleWebSource(uri);
        }

        // A repository's public releases: no token in the app.
        return uri.AbsolutePath.Trim('/').Split('/') is [{ Length: > 0 } owner, { Length: > 0 } repository]
            ? new GithubSource($"https://github.com/{owner}/{repository}", accessToken: null, prerelease: false)
            : null;
    }
}
