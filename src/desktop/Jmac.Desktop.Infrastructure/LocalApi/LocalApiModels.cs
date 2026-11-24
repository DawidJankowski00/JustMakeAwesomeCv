using System.Reflection;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>Lifecycle state of the local API process shown to the desktop UI.</summary>
public enum LocalApiState
{
    Stopped,
    Starting,
    Ready,
    Restarting,
    Failed,
}

/// <summary>Why the local API could not start or stay running.</summary>
public enum LocalApiFailureKind
{
    None,
    ExecutableNotFound,
    PortInUse,
    StartupTimeout,
    CrashLoop,
    OlderInstanceRefusedShutdown,
    LaunchFailed,
}

/// <summary>
/// Snapshot of the local API host state for the UI (always includes the log path for troubleshooting).
/// When <paramref name="ReusedExisting"/> is true, the host attached to an already-running API of the same version
/// that is owned externally (it is neither watched for crashes nor stopped by <see cref="LocalApiHost.StopAsync"/>).
/// </summary>
public sealed record LocalApiStatus(
    LocalApiState State,
    Uri BaseAddress,
    string LogPath,
    LocalApiFailureKind Failure = LocalApiFailureKind.None,
    string? Message = null,
    bool ReusedExisting = false);

/// <summary>Configuration of <see cref="LocalApiHost"/>.</summary>
public sealed class LocalApiOptions
{
    public const int DefaultPort = 47820;

    /// <summary>Exit code returned by the local API when its configured TCP port is already in use.</summary>
    public const int PortInUseExitCode = 3;

    /// <summary>User data folder shared with the API (<c>server/jmac.db</c>, <c>server/local-client.key</c>, <c>server/logs/</c>).</summary>
    public required string DataDirectory { get; init; }

    /// <summary>Loopback TCP port the local API listens on (1–65535).</summary>
    public int Port { get; init; } = DefaultPort;

    /// <summary>
    /// Optional path to the API executable (<c>Jmac.Api.exe</c> / <c>Jmac.Api</c>) or assembly (<c>Jmac.Api.dll</c>).
    /// When null, <see cref="ResolveExecutablePath"/> searches next to the app (<c>api/</c>).
    /// </summary>
    public string? ExecutablePath { get; init; }

    /// <summary>Base directory searched for <c>api/Jmac.Api(.exe|.dll)</c> when <see cref="ExecutablePath"/> is omitted.</summary>
    public string AppDirectory { get; init; } = AppContext.BaseDirectory;

    /// <summary>
    /// Expected version reported in the API's <c>X-Jmac-Version</c> header on <c>/health/live</c>.
    /// A running API with the same version is reused; a different version is asked to shut down first.
    /// </summary>
    public string? ExpectedVersion { get; init; } = DefaultVersion();

    /// <summary>Additional environment variables passed to the launched API process (development and tests).</summary>
    public IReadOnlyDictionary<string, string>? ExtraEnvironment { get; init; }

    /// <summary>Longest wait for <c>/health/ready</c> after launching the API.</summary>
    public TimeSpan StartupTimeout { get; init; } = TimeSpan.FromSeconds(20);

    /// <summary>Delay between health probes while waiting for readiness or shutdown.</summary>
    public TimeSpan HealthPollInterval { get; init; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Longest wait for graceful shutdown via <c>POST /api/v1/local/shutdown</c> before killing the process tree.</summary>
    public TimeSpan ShutdownTimeout { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>How many consecutive crash restarts are attempted before reporting <see cref="LocalApiFailureKind.CrashLoop"/>.</summary>
    public int MaxCrashRestarts { get; init; } = 3;

    /// <summary>Backoff delays before each consecutive crash restart.</summary>
    public IReadOnlyList<TimeSpan> CrashBackoff { get; init; } =
    [
        TimeSpan.FromSeconds(1),
        TimeSpan.FromSeconds(3),
        TimeSpan.FromSeconds(8),
    ];

    /// <summary>How long the API must stay healthy after starting before the consecutive crash counter resets.</summary>
    public TimeSpan HealthyResetWindow { get; init; } = TimeSpan.FromSeconds(30);

    public Uri BaseAddress => new($"http://127.0.0.1:{Port}/");

    public string LogPath => Path.Combine(DataDirectory, "server", "logs", "api.log");

    public string? ResolveExecutablePath()
    {
        if (!string.IsNullOrWhiteSpace(ExecutablePath))
        {
            return File.Exists(ExecutablePath) ? Path.GetFullPath(ExecutablePath) : null;
        }

        var apiDir = Path.Combine(AppDirectory, "api");
        string[] candidates = OperatingSystem.IsWindows()
            ? [Path.Combine(apiDir, "Jmac.Api.exe"), Path.Combine(apiDir, "Jmac.Api.dll")]
            : [Path.Combine(apiDir, "Jmac.Api"), Path.Combine(apiDir, "Jmac.Api.dll")];

        return candidates.FirstOrDefault(File.Exists);
    }

    private static string? DefaultVersion() =>
        typeof(LocalApiOptions).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(LocalApiOptions).Assembly.GetName().Version?.ToString();
}

/// <summary>Parameters used to start one local API child process.</summary>
public sealed record LocalApiLaunchSpec(
    string ExecutablePath,
    string DataDirectory,
    int Port,
    string LogPath,
    IReadOnlyDictionary<string, string>? ExtraEnvironment);

/// <summary>Result of probing <c>/health/live</c> on the local API port.</summary>
public sealed record LocalApiProbeResult(bool Reachable, string? Version);

/// <summary>Abstraction of a running local API child process (implemented by OS processes and test doubles).</summary>
public interface ILocalApiProcess : IAsyncDisposable
{
    int Id { get; }

    bool HasExited { get; }

    int ExitCode { get; }

    event EventHandler? Exited;

    Task WaitForExitAsync(CancellationToken cancellationToken);

    void KillTree();
}

/// <summary>Starts the local API child process.</summary>
public interface ILocalApiProcessLauncher
{
    ILocalApiProcess Start(LocalApiLaunchSpec spec);
}

/// <summary>Health and graceful-shutdown HTTP calls against the local API.</summary>
public interface ILocalApiProbe
{
    Task<LocalApiProbeResult> CheckLiveAsync(Uri baseAddress, CancellationToken cancellationToken);

    Task<bool> IsReadyAsync(Uri baseAddress, CancellationToken cancellationToken);

    Task<bool> RequestShutdownAsync(Uri baseAddress, string dataDirectory, CancellationToken cancellationToken);
}
