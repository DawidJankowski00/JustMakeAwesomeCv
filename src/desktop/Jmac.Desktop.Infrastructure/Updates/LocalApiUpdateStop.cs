using Jmac.Desktop.Infrastructure.LocalApi;
using Microsoft.Extensions.Logging;

namespace Jmac.Desktop.Infrastructure.Updates;

/// <summary>
/// Stops the local API gracefully before an update is applied or the app is uninstalled, so Velopack can replace
/// the version folder without killing the API mid-write.
/// </summary>
public sealed partial class LocalApiUpdateStop
{
    private readonly LocalApiOptions _options;
    private readonly ILogger _logger;
    private readonly LocalApiHost? _host;
    private readonly ILocalApiProbe? _probe;
    private readonly TimeProvider _time;

    public LocalApiUpdateStop(LocalApiOptions options, ILogger<LocalApiUpdateStop> logger, LocalApiHost? host = null)
        : this(options, logger, host, probe: null, time: null)
    {
    }

    internal LocalApiUpdateStop(
        LocalApiOptions options,
        ILogger logger,
        LocalApiHost? host = null,
        ILocalApiProbe? probe = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(logger);
        _options = options;
        _logger = logger;
        _host = host;
        _probe = probe;
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// Stops any owned local API process and, if another instance is still listening on the configured port,
    /// asks it to shut down gracefully and waits up to <see cref="LocalApiOptions.ShutdownTimeout"/>.
    /// Returns <see langword="true"/> when no local API answers on the port; <see langword="false"/> if it did not
    /// stop in time (the caller still proceeds, and Velopack terminates leftover processes in the install folder).
    /// </summary>
    public async Task<bool> StopAsync(CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            await _host.StopAsync(cancellationToken);
        }

        HttpLocalApiProbe? ownedProbe = null;
        var probe = _probe;
        if (probe is null)
        {
            ownedProbe = new HttpLocalApiProbe();
            probe = ownedProbe;
        }

        try
        {
            var baseAddress = _host?.BaseAddress ?? _options.BaseAddress;
            var port = _host?.Port ?? _options.Port;
            var live = await probe.CheckLiveAsync(baseAddress, cancellationToken);
            if (!live.Reachable)
            {
                return true;
            }

            _ = await probe.RequestShutdownAsync(baseAddress, _options.DataDirectory, cancellationToken);

            var deadline = _time.GetUtcNow() + _options.ShutdownTimeout;
            while (true)
            {
                var check = await probe.CheckLiveAsync(baseAddress, cancellationToken);
                if (!check.Reachable)
                {
                    return true;
                }

                var remaining = deadline - _time.GetUtcNow();
                if (remaining <= TimeSpan.Zero)
                {
                    Log.ShutdownTimedOut(_logger, port);
                    return false;
                }

                var delay = remaining < _options.HealthPollInterval ? remaining : _options.HealthPollInterval;
                await Task.Delay(delay, _time, cancellationToken);
            }
        }
        finally
        {
            ownedProbe?.Dispose();
        }
    }

    /// <summary>Starts the owned local API again when applying an update failed before the app exited.</summary>
    public async Task ResumeAsync(CancellationToken cancellationToken = default)
    {
        if (_host is not null)
        {
            await _host.StartAsync(cancellationToken);
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Warning, Message = "The local API on port {Port} did not stop in time before the update; continuing anyway.")]
        public static partial void ShutdownTimedOut(ILogger logger, int port);
    }
}
