using System.ComponentModel;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Manages the local API process for the desktop app: single-instance reuse or older-version shutdown,
/// asynchronous startup with <c>/health/ready</c> wait, crash-restart with backoff, and graceful shutdown
/// via <c>POST /api/v1/local/shutdown</c> with a process-tree kill fallback.
/// </summary>
public sealed class LocalApiHost : IAsyncDisposable
{
    private readonly LocalApiOptions _options;
    private readonly ILocalApiProcessLauncher _launcher;
    private readonly ILocalApiProbe _probe;
    private readonly bool _ownsProbe;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _gate = new(1, 1);

    private int _port;
    private CancellationTokenSource _lifetime = new();
    private ILocalApiProcess? _process;
    private LocalApiStatus _status;
    private DateTimeOffset? _lastReadyAt;
    private int _consecutiveCrashes;
    private int _stopping;
    private int _disposed;

    public LocalApiHost(
        LocalApiOptions options,
        ILocalApiProcessLauncher? launcher = null,
        ILocalApiProbe? probe = null,
        TimeProvider? time = null)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (string.IsNullOrWhiteSpace(options.DataDirectory))
        {
            throw new ArgumentException("The data directory is required.", nameof(options));
        }

        if (options.Port is <= 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(options), "Port must be between 1 and 65535.");
        }

        _options = options;
        _launcher = launcher ?? new SystemLocalApiProcessLauncher();
        if (probe is not null)
        {
            _probe = probe;
            _ownsProbe = false;
        }
        else
        {
            _probe = new HttpLocalApiProbe();
            _ownsProbe = true;
        }

        _time = time ?? TimeProvider.System;
        _port = _options.Port;
        _status = new LocalApiStatus(LocalApiState.Stopped, BaseAddress, _options.LogPath);
    }

    public int Port => Volatile.Read(ref _port);

    public Uri BaseAddress => new($"http://127.0.0.1:{Port}/");

    public LocalApiStatus Status => Volatile.Read(ref _status);

    public event EventHandler<LocalApiStatus>? StatusChanged;

    /// <summary>Applies a persisted port before the first <see cref="StartAsync"/> call.</summary>
    public void SetInitialPort(int port)
    {
        if (port is <= 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(port), "Port must be between 1 and 65535.");
        }

        Volatile.Write(ref _port, port);
        if (Status.State == LocalApiState.Stopped)
        {
            SetStatus(new LocalApiStatus(LocalApiState.Stopped, BaseAddress, _options.LogPath));
        }
    }

    /// <summary>Stops the local API on its current port and starts it on <paramref name="newPort"/>; rolls back if starting fails.</summary>
    public async Task<LocalApiStatus> ChangePortAsync(int newPort, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (newPort is <= 0 or > 65535)
        {
            throw new ArgumentOutOfRangeException(nameof(newPort), "Port must be between 1 and 65535.");
        }

        var previousPort = Port;
        if (newPort == previousPort && Status.State == LocalApiState.Ready)
        {
            return Status;
        }

        await StopAsync(cancellationToken);
        Volatile.Write(ref _port, newPort);
        var started = await StartAsync(cancellationToken);
        if (started.State == LocalApiState.Ready)
        {
            return started;
        }

        Volatile.Write(ref _port, previousPort);
        _ = await StartAsync(CancellationToken.None);
        return started;
    }

    /// <summary>
    /// Ensures the local API is running and ready on <see cref="LocalApiOptions.BaseAddress"/>.
    /// Safe to call asynchronously from the UI startup path; never blocks the calling thread.
    /// </summary>
    public async Task<LocalApiStatus> StartAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (Status.State == LocalApiState.Ready && (_process is { HasExited: false } || Status.ReusedExisting))
            {
                return Status;
            }

            Volatile.Write(ref _stopping, 0);
            _consecutiveCrashes = 0;
            ResetLifetime();
            SetStatus(new LocalApiStatus(LocalApiState.Starting, BaseAddress, _options.LogPath));

            // 1. Single-instance check: reuse an already-running API of the same version, or ask an older one to stop.
            var existing = await _probe.CheckLiveAsync(BaseAddress, cancellationToken);
            if (existing.Reachable)
            {
                if (IsSameVersion(existing.Version, _options.ExpectedVersion))
                {
                    if (await WaitForReadyAsync(process: null, cancellationToken))
                    {
                        var reused = new LocalApiStatus(LocalApiState.Ready, BaseAddress, _options.LogPath, ReusedExisting: true);
                        SetStatus(reused);
                        return reused;
                    }

                    return Fail(LocalApiFailureKind.StartupTimeout, "An existing local API did not become ready in time.");
                }

                var stoppedOld = await StopExistingInstanceAsync(cancellationToken);
                if (!stoppedOld)
                {
                    return Fail(
                        LocalApiFailureKind.OlderInstanceRefusedShutdown,
                        $"Another version of the local API ({existing.Version ?? "unknown"}) is still using port {Port}.");
                }
            }

            // 2. Launch our own process and wait for /health/ready.
            return await LaunchAndWaitAsync(cancellationToken);
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>
    /// Stops the owned local API process gracefully via <c>POST /api/v1/local/shutdown</c>,
    /// killing its process tree if it does not exit within <see cref="LocalApiOptions.ShutdownTimeout"/>.
    /// </summary>
    public async Task StopAsync(CancellationToken cancellationToken = default)
    {
        if (Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        Volatile.Write(ref _stopping, 1);
        await _lifetime.CancelAsync();

        await _gate.WaitAsync(cancellationToken);
        try
        {
            await StopOwnedProcessCoreAsync(cancellationToken);
            SetStatus(new LocalApiStatus(LocalApiState.Stopped, BaseAddress, _options.LogPath));
        }
        finally
        {
            _gate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 1)
        {
            return;
        }

        Volatile.Write(ref _stopping, 1);
        await _lifetime.CancelAsync();

        await _gate.WaitAsync(CancellationToken.None);
        try
        {
            await StopOwnedProcessCoreAsync(CancellationToken.None);
            SetStatus(new LocalApiStatus(LocalApiState.Stopped, BaseAddress, _options.LogPath));
        }
        finally
        {
            _gate.Release();
        }

        _lifetime.Dispose();
        _gate.Dispose();
        if (_ownsProbe && _probe is IDisposable disposableProbe)
        {
            disposableProbe.Dispose();
        }
    }

    private async Task<LocalApiStatus> LaunchAndWaitAsync(CancellationToken cancellationToken)
    {
        var executable = _options.ResolveExecutablePath();
        if (executable is null)
        {
            return Fail(LocalApiFailureKind.ExecutableNotFound, "The local API executable was not found.");
        }

        ILocalApiProcess process;
        try
        {
            var spec = new LocalApiLaunchSpec(
                executable,
                _options.DataDirectory,
                Port,
                _options.LogPath,
                _options.ExtraEnvironment);
            process = _launcher.Start(spec);
        }
        catch (Exception exception) when (exception is IOException or Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return Fail(LocalApiFailureKind.LaunchFailed, exception.Message);
        }

        var ready = await WaitForReadyAsync(process, cancellationToken);
        if (ready)
        {
            _process = process;
            _lastReadyAt = _time.GetUtcNow();
            process.Exited += OnProcessExited;
            if (process.HasExited)
            {
                process.Exited -= OnProcessExited;
                _process = null;
                var earlyCode = process.ExitCode;
                await process.DisposeAsync();
                return earlyCode == LocalApiOptions.PortInUseExitCode
                    ? Fail(LocalApiFailureKind.PortInUse, $"Port {Port} is already used by another program.")
                    : Fail(LocalApiFailureKind.LaunchFailed, $"The local API exited immediately with code {earlyCode}.");
            }

            var status = new LocalApiStatus(LocalApiState.Ready, BaseAddress, _options.LogPath, ReusedExisting: false);
            SetStatus(status);
            return status;
        }

        // Not ready: inspect whether it exited early or timed out.
        if (process.HasExited)
        {
            var exitCode = process.ExitCode;
            await process.DisposeAsync();
            return exitCode == LocalApiOptions.PortInUseExitCode
                ? Fail(LocalApiFailureKind.PortInUse, $"Port {Port} is already used by another program.")
                : Fail(LocalApiFailureKind.LaunchFailed, $"The local API exited with code {exitCode} before becoming ready.");
        }

        process.KillTree();
        await process.DisposeAsync();
        return Fail(LocalApiFailureKind.StartupTimeout, $"The local API did not become ready within {_options.StartupTimeout.TotalSeconds:0} seconds.");
    }

    private async Task<bool> WaitForReadyAsync(ILocalApiProcess? process, CancellationToken cancellationToken)
    {
        var deadline = _time.GetUtcNow() + _options.StartupTimeout;
        while (true)
        {
            if (process is { HasExited: true })
            {
                return false;
            }

            if (await _probe.IsReadyAsync(BaseAddress, cancellationToken))
            {
                return true;
            }

            var remaining = deadline - _time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var delay = remaining < _options.HealthPollInterval ? remaining : _options.HealthPollInterval;
            await Task.Delay(delay, _time, cancellationToken);
        }
    }

    private async Task<bool> StopExistingInstanceAsync(CancellationToken cancellationToken)
    {
        _ = await _probe.RequestShutdownAsync(BaseAddress, _options.DataDirectory, cancellationToken);
        var deadline = _time.GetUtcNow() + _options.ShutdownTimeout;
        while (true)
        {
            var probe = await _probe.CheckLiveAsync(BaseAddress, cancellationToken);
            if (!probe.Reachable)
            {
                return true;
            }

            var remaining = deadline - _time.GetUtcNow();
            if (remaining <= TimeSpan.Zero)
            {
                return false;
            }

            var delay = remaining < _options.HealthPollInterval ? remaining : _options.HealthPollInterval;
            await Task.Delay(delay, _time, cancellationToken);
        }
    }

    private async Task StopOwnedProcessCoreAsync(CancellationToken cancellationToken)
    {
        var process = _process;
        _process = null;
        if (process is null)
        {
            return;
        }

        process.Exited -= OnProcessExited;
        try
        {
            if (!process.HasExited)
            {
                using var shutdownTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                shutdownTimeout.CancelAfter(_options.ShutdownTimeout);

                _ = await _probe.RequestShutdownAsync(BaseAddress, _options.DataDirectory, shutdownTimeout.Token);

                try
                {
                    await process.WaitForExitAsync(shutdownTimeout.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    process.KillTree();
                }
            }
        }
        finally
        {
            if (!process.HasExited)
            {
                process.KillTree();
            }

            await process.DisposeAsync();
        }
    }

    private void OnProcessExited(object? sender, EventArgs args)
    {
        if (Volatile.Read(ref _stopping) == 1 || Volatile.Read(ref _disposed) == 1)
        {
            return;
        }

        if (sender is ILocalApiProcess crashed)
        {
            _ = Task.Run(() => HandleCrashAsync(crashed), CancellationToken.None);
        }
    }

    private async Task HandleCrashAsync(ILocalApiProcess crashed)
    {
        try
        {
            var token = _lifetime.Token;
            await _gate.WaitAsync(token);
            try
            {
                if (Volatile.Read(ref _stopping) == 1 || Volatile.Read(ref _disposed) == 1 || !ReferenceEquals(_process, crashed))
                {
                    return;
                }

                crashed.Exited -= OnProcessExited;
                _process = null;
                var exitCode = crashed.HasExited ? crashed.ExitCode : -1;
                await crashed.DisposeAsync();

                if (exitCode == LocalApiOptions.PortInUseExitCode)
                {
                    Fail(LocalApiFailureKind.PortInUse, $"Port {Port} is already used by another program.");
                    return;
                }

                if (_lastReadyAt is { } readyAt && _time.GetUtcNow() - readyAt >= _options.HealthyResetWindow)
                {
                    _consecutiveCrashes = 0;
                }

                while (Volatile.Read(ref _stopping) == 0 && Volatile.Read(ref _disposed) == 0)
                {
                    _consecutiveCrashes++;
                    if (_consecutiveCrashes > _options.MaxCrashRestarts)
                    {
                        Fail(
                            LocalApiFailureKind.CrashLoop,
                            $"The local API stopped unexpectedly {_options.MaxCrashRestarts} times. See the log for details.");
                        return;
                    }

                    SetStatus(new LocalApiStatus(
                        LocalApiState.Restarting,
                        BaseAddress,
                        _options.LogPath,
                        Message: $"Restarting the local API (attempt {_consecutiveCrashes} of {_options.MaxCrashRestarts})."));

                    var backoff = BackoffForAttempt(_consecutiveCrashes);
                    if (backoff > TimeSpan.Zero)
                    {
                        await Task.Delay(backoff, _time, token);
                    }

                    var result = await LaunchAndWaitAsync(token);
                    if (result.State == LocalApiState.Ready)
                    {
                        return;
                    }

                    if (result.Failure == LocalApiFailureKind.PortInUse)
                    {
                        return;
                    }
                }
            }
            finally
            {
                _gate.Release();
            }
        }
        catch (Exception exception) when (exception is OperationCanceledException or ObjectDisposedException)
        {
            // Host is stopping or disposed.
        }
    }

    private TimeSpan BackoffForAttempt(int attempt)
    {
        if (_options.CrashBackoff.Count == 0)
        {
            return TimeSpan.Zero;
        }

        var index = Math.Clamp(attempt - 1, 0, _options.CrashBackoff.Count - 1);
        return _options.CrashBackoff[index];
    }

    private static bool IsSameVersion(string? runningVersion, string? expectedVersion) =>
        !string.IsNullOrWhiteSpace(runningVersion)
        && (string.IsNullOrWhiteSpace(expectedVersion)
            || string.Equals(runningVersion, expectedVersion, StringComparison.OrdinalIgnoreCase));

    private void ResetLifetime()
    {
        var previous = _lifetime;
        _lifetime = new CancellationTokenSource();
        previous.Dispose();
    }

    private LocalApiStatus Fail(LocalApiFailureKind kind, string message)
    {
        var status = new LocalApiStatus(LocalApiState.Failed, BaseAddress, _options.LogPath, kind, message);
        SetStatus(status);
        return status;
    }

    private void SetStatus(LocalApiStatus next)
    {
        Volatile.Write(ref _status, next);
        StatusChanged?.Invoke(this, next);
    }
}

/// <summary>DI registration helper for the desktop app to host the local API process.</summary>
public static class LocalApiHostExtensions
{
    public static IServiceCollection AddLocalApiHost(this IServiceCollection services, LocalApiOptions options)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(options);
        services.AddSingleton(options);
        services.AddSingleton<LocalApiHost>();
        services.AddSingleton<Updates.LocalApiUpdateStop>();
        return services;
    }
}
