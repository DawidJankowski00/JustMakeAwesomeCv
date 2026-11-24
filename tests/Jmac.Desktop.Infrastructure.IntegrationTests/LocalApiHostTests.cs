using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Infrastructure.LocalApi;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Unit tests with process/probe abstractions (single-instance reuse, older-version shutdown, startup timeout,
/// port-in-use, crash loop with 3 restarts, graceful stop + kill fallback) and a real-process test against
/// the built <c>Jmac.Api</c>.
/// </summary>
public sealed class LocalApiHostTests(ApiFactory factory) : IClassFixture<ApiFactory>, IDisposable
{
    private static readonly string ApiDll = typeof(LocalApiHostTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _tempDir = Directory.CreateTempSubdirectory("jmac-local-api-host-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private string CreateDummyExe()
    {
        var path = Path.Combine(_tempDir, "Jmac.Api.exe");
        File.WriteAllText(path, string.Empty);
        return path;
    }

    private LocalApiOptions FastOptions(
        string? executablePath = null,
        string? expectedVersion = "1.0.0",
        int port = 47891,
        TimeSpan? startupTimeout = null,
        TimeSpan? shutdownTimeout = null) => new()
        {
            DataDirectory = _tempDir,
            Port = port,
            ExecutablePath = executablePath ?? CreateDummyExe(),
            ExpectedVersion = expectedVersion,
            StartupTimeout = startupTimeout ?? TimeSpan.FromMilliseconds(300),
            HealthPollInterval = TimeSpan.FromMilliseconds(10),
            ShutdownTimeout = shutdownTimeout ?? TimeSpan.FromMilliseconds(200),
            MaxCrashRestarts = 3,
            CrashBackoff = [TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10), TimeSpan.FromMilliseconds(10)],
            HealthyResetWindow = TimeSpan.FromSeconds(30),
        };

    [Fact]
    public async Task Reuses_running_instance_when_version_matches()
    {
        var launcher = new FakeLauncher();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(true, "1.2.3"), Ready = true };
        await using var host = new LocalApiHost(FastOptions(expectedVersion: "1.2.3"), launcher, probe);

        var status = await host.StartAsync(Ct);

        Assert.Equal(LocalApiState.Ready, status.State);
        Assert.True(status.ReusedExisting);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task Shuts_down_older_instance_before_starting_new_one()
    {
        var launcher = new FakeLauncher();
        var probe = new FakeProbe
        {
            Live = new LocalApiProbeResult(true, "1.0.0"),
            Ready = false,
            OnShutdown = p => p.Live = new LocalApiProbeResult(false, null),
        };
        launcher.OnStart = _ => probe.Ready = true;

        await using var host = new LocalApiHost(FastOptions(expectedVersion: "2.0.0"), launcher, probe);
        var status = await host.StartAsync(Ct);

        Assert.Equal(LocalApiState.Ready, status.State);
        Assert.False(status.ReusedExisting);
        Assert.Equal(1, probe.ShutdownCalls);
        Assert.Equal(1, launcher.Starts);
    }

    [Fact]
    public async Task Fails_when_older_instance_refuses_to_shut_down()
    {
        var launcher = new FakeLauncher();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(true, "1.0.0"), Ready = true };

        await using var host = new LocalApiHost(FastOptions(expectedVersion: "2.0.0"), launcher, probe);
        var status = await host.StartAsync(Ct);

        Assert.Equal(LocalApiState.Failed, status.State);
        Assert.Equal(LocalApiFailureKind.OlderInstanceRefusedShutdown, status.Failure);
        Assert.Equal(1, probe.ShutdownCalls);
        Assert.Equal(0, launcher.Starts);
    }

    [Fact]
    public async Task Times_out_and_kills_process_when_health_ready_never_succeeds()
    {
        var launcher = new FakeLauncher();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(false, null), Ready = false };

        await using var host = new LocalApiHost(FastOptions(startupTimeout: TimeSpan.FromMilliseconds(120)), launcher, probe);
        var status = await host.StartAsync(Ct);

        Assert.Equal(LocalApiState.Failed, status.State);
        Assert.Equal(LocalApiFailureKind.StartupTimeout, status.Failure);
        var started = Assert.Single(launcher.Spawned);
        Assert.True(started.Killed);
    }

    [Fact]
    public async Task Reports_port_in_use_immediately_when_api_exits_with_port_in_use_code()
    {
        var launcher = new FakeLauncher
        {
            OnStart = process => process.SimulateExit(LocalApiOptions.PortInUseExitCode),
        };
        var probe = new FakeProbe { Live = new LocalApiProbeResult(false, null), Ready = false };

        await using var host = new LocalApiHost(FastOptions(), launcher, probe);
        var status = await host.StartAsync(Ct);

        Assert.Equal(LocalApiState.Failed, status.State);
        Assert.Equal(LocalApiFailureKind.PortInUse, status.Failure);
        Assert.Equal(1, launcher.Starts);
    }

    [Fact]
    public async Task Restarts_three_times_after_crashes_then_reports_crash_loop()
    {
        var launcher = new FakeLauncher();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(false, null), Ready = true };
        var transitions = new ConcurrentQueue<LocalApiState>();
        var readyCount = 0;
        var failed = new TaskCompletionSource<LocalApiStatus>(TaskCreationOptions.RunContinuationsAsynchronously);

        await using var host = new LocalApiHost(FastOptions(), launcher, probe);
        host.StatusChanged += (_, status) =>
        {
            transitions.Enqueue(status.State);
            if (status.State == LocalApiState.Ready)
            {
                Interlocked.Increment(ref readyCount);
            }
            else if (status.State == LocalApiState.Failed)
            {
                failed.TrySetResult(status);
            }
        };

        var initial = await host.StartAsync(Ct);
        Assert.Equal(LocalApiState.Ready, initial.State);

        // Crash the initial process and each of the 3 restarted processes (4 crashes total → CrashLoop).
        for (var crash = 0; crash < 4; crash++)
        {
            var expectedStarts = crash + 1;
            await WaitUntilAsync(() => launcher.Spawned.Count >= expectedStarts && Volatile.Read(ref readyCount) >= expectedStarts, TimeSpan.FromSeconds(5));
            launcher.Spawned[crash].SimulateExit(exitCode: 1);
        }

        var finalStatus = await failed.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        Assert.Equal(LocalApiState.Failed, finalStatus.State);
        Assert.Equal(LocalApiFailureKind.CrashLoop, finalStatus.Failure);
        Assert.False(string.IsNullOrWhiteSpace(finalStatus.LogPath));
        Assert.Equal(4, launcher.Starts);
        Assert.Contains(LocalApiState.Restarting, transitions);
    }

    [Fact]
    public async Task Graceful_stop_uses_shutdown_endpoint_and_kills_only_on_timeout()
    {
        // Case 1: process exits cleanly when /local/shutdown is called → KillTree is NOT needed.
        var launcher1 = new FakeLauncher();
        var probe1 = new FakeProbe
        {
            Live = new LocalApiProbeResult(false, null),
            Ready = true,
            OnShutdown = _ => launcher1.Spawned[0].SimulateExit(0),
        };
        await using (var host1 = new LocalApiHost(FastOptions(), launcher1, probe1))
        {
            Assert.Equal(LocalApiState.Ready, (await host1.StartAsync(Ct)).State);
            await host1.StopAsync(Ct);
            Assert.Equal(LocalApiState.Stopped, host1.Status.State);
            Assert.Equal(1, probe1.ShutdownCalls);
            Assert.False(launcher1.Spawned[0].Killed);
        }

        // Case 2: process ignores /local/shutdown → KillTree IS called after ShutdownTimeout.
        var launcher2 = new FakeLauncher();
        var probe2 = new FakeProbe { Live = new LocalApiProbeResult(false, null), Ready = true };
        await using (var host2 = new LocalApiHost(FastOptions(shutdownTimeout: TimeSpan.FromMilliseconds(100)), launcher2, probe2))
        {
            Assert.Equal(LocalApiState.Ready, (await host2.StartAsync(Ct)).State);
            await host2.StopAsync(Ct);
            Assert.Equal(LocalApiState.Stopped, host2.Status.State);
            Assert.Equal(1, probe2.ShutdownCalls);
            Assert.True(launcher2.Spawned[0].Killed);
        }
    }

    [Fact]
    public async Task Starts_real_local_api_reuses_same_version_and_stops_cleanly_leaving_no_process_behind()
    {
        var port = FreePort();
        var dataDir = Path.Combine(_tempDir, "real-api-data");
        Directory.CreateDirectory(dataDir);

        var options = new LocalApiOptions
        {
            DataDirectory = dataDir,
            Port = port,
            ExecutablePath = ApiDll,
            ExpectedVersion = null,
            StartupTimeout = TimeSpan.FromSeconds(45),
            ShutdownTimeout = TimeSpan.FromSeconds(10),
            ExtraEnvironment = new Dictionary<string, string>
            {
                ["Database__MigrateOnStartup"] = "false",
                ["ConnectionStrings__jmacdb"] = factory.AppConnectionString,
                ["ConnectionStrings__jmacdb-migrations"] = factory.AdminConnectionString,
                ["ConnectionStrings__blobs"] = factory.BlobsConnectionString,
                ["PdfRenderer__BaseUrl"] = factory.PdfRenderer.Url!,
            },
        };

        var trackingLauncher = new TrackingRealLauncher();
        await using var host = new LocalApiHost(options, trackingLauncher);

        var status = await host.StartAsync(Ct);
        Assert.Equal(LocalApiState.Ready, status.State);
        Assert.False(status.ReusedExisting);
        Assert.True(File.Exists(status.LogPath));
        var childPid = Assert.Single(trackingLauncher.StartedPids);

        // Verify the real API answers /health/live with X-Jmac-Version, and a second LocalApiHost reuses it.
        using var probe = new HttpLocalApiProbe();
        var live = await probe.CheckLiveAsync(options.BaseAddress, Ct);
        Assert.True(live.Reachable);
        Assert.False(string.IsNullOrWhiteSpace(live.Version));

        var secondOptions = new LocalApiOptions
        {
            DataDirectory = dataDir,
            Port = port,
            ExecutablePath = ApiDll,
            ExpectedVersion = live.Version,
            StartupTimeout = TimeSpan.FromSeconds(10),
        };
        var secondLauncher = new FakeLauncher();
        await using var secondHost = new LocalApiHost(secondOptions, secondLauncher);
        var reused = await secondHost.StartAsync(Ct);
        Assert.Equal(LocalApiState.Ready, reused.State);
        Assert.True(reused.ReusedExisting);
        Assert.Equal(0, secondLauncher.Starts);

        // Stop the primary host: graceful shutdown stops the real API and leaves no process behind.
        await host.StopAsync(Ct);
        Assert.Equal(LocalApiState.Stopped, host.Status.State);
        Assert.False((await probe.CheckLiveAsync(options.BaseAddress, Ct)).Reachable);
        Assert.False(IsProcessAlive(childPid));
    }

    [Fact]
    public async Task Closing_job_object_terminates_real_local_api_and_frees_port()
    {
        Assert.SkipWhen(!OperatingSystem.IsWindows(), "Windows Job Objects are only available on Windows.");

        var port = FreePort();
        var dataDir = Path.Combine(_tempDir, "job-object-api-data");
        Directory.CreateDirectory(dataDir);
        var logPath = Path.Combine(dataDir, "server", "logs", "api.log");

        var launcher = new SystemLocalApiProcessLauncher();
        var spec = new LocalApiLaunchSpec(
            ApiDll,
            dataDir,
            port,
            logPath,
            new Dictionary<string, string>
            {
                ["Database__MigrateOnStartup"] = "false",
                ["ConnectionStrings__jmacdb"] = factory.AppConnectionString,
                ["ConnectionStrings__jmacdb-migrations"] = factory.AdminConnectionString,
                ["ConnectionStrings__blobs"] = factory.BlobsConnectionString,
                ["PdfRenderer__BaseUrl"] = factory.PdfRenderer.Url!,
            });

        var process = launcher.Start(spec);
        var childPid = process.Id;
        try
        {
            using var probe = new HttpLocalApiProbe();
            var baseAddress = new Uri($"http://127.0.0.1:{port}/");
            await WaitUntilAsync(() => probe.IsReadyAsync(baseAddress, Ct).GetAwaiter().GetResult(), TimeSpan.FromSeconds(45));
            Assert.True(IsProcessAlive(childPid));

            // Dispose only the wrapper (closing the Windows Job Object handle) without KillTree or /local/shutdown.
            await process.DisposeAsync();

            var exited = await WaitUntilConditionAsync(() => !IsProcessAlive(childPid), TimeSpan.FromSeconds(5));
            Assert.True(exited, $"Child API process (PID {childPid}) stayed alive after the Windows Job Object closed.");

            var portFreed = await WaitUntilConditionAsync(() => TryBindPort(port), TimeSpan.FromSeconds(5));
            Assert.True(portFreed, $"Port {port} was still held after the Windows Job Object closed.");
        }
        finally
        {
            if (IsProcessAlive(childPid))
            {
                try
                {
                    using var orphan = Process.GetProcessById(childPid);
                    orphan.Kill(entireProcessTree: true);
                    orphan.WaitForExit(3000);
                }
                catch (ArgumentException)
                {
                    // Already exited.
                }
            }
        }
    }

    private static bool TryBindPort(int port)
    {
        try
        {
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();
            listener.Stop();
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
    }

    private static async Task<bool> WaitUntilConditionAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50, Ct);
        }

        return condition();
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static bool IsProcessAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.HasExited;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
    {
        var deadline = Stopwatch.StartNew();
        while (deadline.Elapsed < timeout)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(15, Ct);
        }

        Assert.True(condition(), $"Condition was not met within {timeout}.");
    }

    private sealed class TrackingRealLauncher : ILocalApiProcessLauncher
    {
        private readonly SystemLocalApiProcessLauncher _inner = new();

        public List<int> StartedPids { get; } = [];

        public ILocalApiProcess Start(LocalApiLaunchSpec spec)
        {
            var process = _inner.Start(spec);
            StartedPids.Add(process.Id);
            return process;
        }
    }

    private sealed class FakeLauncher : ILocalApiProcessLauncher
    {
        public List<FakeProcess> Spawned { get; } = [];

        public int Starts => Spawned.Count;

        public Action<FakeProcess>? OnStart { get; set; }

        public ILocalApiProcess Start(LocalApiLaunchSpec spec)
        {
            var process = new FakeProcess(Spawned.Count + 1000);
            Spawned.Add(process);
            OnStart?.Invoke(process);
            return process;
        }
    }

    private sealed class FakeProcess(int id) : ILocalApiProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _hasExited;

        public int Id { get; } = id;

        public bool HasExited => Volatile.Read(ref _hasExited) == 1;

        public int ExitCode { get; private set; }

        public bool Killed { get; private set; }

        public event EventHandler? Exited;

        public Task WaitForExitAsync(CancellationToken cancellationToken) =>
            _exited.Task.WaitAsync(cancellationToken);

        public void KillTree()
        {
            Killed = true;
            SimulateExit(-1);
        }

        public void SimulateExit(int exitCode)
        {
            if (Interlocked.Exchange(ref _hasExited, 1) == 1)
            {
                return;
            }

            ExitCode = exitCode;
            _exited.TrySetResult();
            Exited?.Invoke(this, EventArgs.Empty);
        }

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private sealed class FakeProbe : ILocalApiProbe
    {
        public LocalApiProbeResult Live { get; set; } = new(false, null);

        public bool Ready { get; set; }

        public int ShutdownCalls { get; private set; }

        public Action<FakeProbe>? OnShutdown { get; set; }

        public Task<LocalApiProbeResult> CheckLiveAsync(Uri baseAddress, CancellationToken cancellationToken) =>
            Task.FromResult(Live);

        public Task<bool> IsReadyAsync(Uri baseAddress, CancellationToken cancellationToken) =>
            Task.FromResult(Ready);

        public Task<bool> RequestShutdownAsync(Uri baseAddress, string dataDirectory, CancellationToken cancellationToken)
        {
            ShutdownCalls++;
            OnShutdown?.Invoke(this);
            return Task.FromResult(true);
        }
    }
}
