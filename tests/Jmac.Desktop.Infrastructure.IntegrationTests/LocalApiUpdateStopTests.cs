using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Infrastructure.LocalApi;
using Jmac.Desktop.Infrastructure.Updates;
using Microsoft.Extensions.Logging.Abstractions;
using Velopack.Locators;
using Velopack.Sources;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Verifies that the local API is stopped gracefully before Velopack applies an update ("Restart now" or on
/// startup) and resumed if applying fails.
/// </summary>
public sealed class LocalApiUpdateStopTests : IDisposable
{
    private const string AppId = "JustMakeAwsomeCv";

    private static readonly string ApiDll = typeof(LocalApiUpdateStopTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _root = Directory.CreateTempSubdirectory("jmac-update-stop-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private (string Feed, string Packages) PrepareFeedDirs()
    {
        var feed = Directory.CreateDirectory(Path.Combine(_root, "feed")).FullName;
        var packages = Directory.CreateDirectory(Path.Combine(_root, "packages")).FullName;
        return (feed, packages);
    }

    [Fact]
    public async Task Apply_and_restart_stops_the_owned_real_api_before_applying_the_update()
    {
        var (feed, packages) = PrepareFeedDirs();
        Publish(feed, ("1.0.0", Package(feed, "1.0.0")), ("1.1.0", Package(feed, "1.1.0")));

        var port = FreePort();
        var dataDir = Directory.CreateDirectory(Path.Combine(_root, "data-owned")).FullName;
        var options = RealApiOptions(dataDir, port);

        await using var host = new LocalApiHost(options);
        var started = await host.StartAsync(Ct);
        Assert.Equal(LocalApiState.Ready, started.State);

        using var probe = new HttpLocalApiProbe();
        Assert.True((await probe.CheckLiveAsync(options.BaseAddress, Ct)).Reachable);

        var apiStop = new LocalApiUpdateStop(options, NullLogger.Instance, host);
        var appliedVersion = string.Empty;
        var apiReachableDuringApply = true;

        var updates = new VelopackUpdates(
            new SimpleFileSource(new DirectoryInfo(feed)),
            new TestVelopackLocator(AppId, "1.0.0", packages, logger: null),
            NullLogger.Instance,
            apiStop,
            apply: (_, asset) =>
            {
                appliedVersion = asset.Version.ToString();
                apiReachableDuringApply = probe.CheckLiveAsync(options.BaseAddress, CancellationToken.None)
                    .GetAwaiter()
                    .GetResult()
                    .Reachable;
            });

        var found = await updates.CheckAsync(Ct);
        Assert.Equal(new AvailableUpdate("1.1.0"), found);
        await updates.DownloadAsync(found!, progress: null, Ct);

        await updates.ApplyAndRestartAsync(found!, Ct);

        Assert.Equal("1.1.0", appliedVersion);
        Assert.False(apiReachableDuringApply, "The local API must already be stopped before Velopack applies the update.");
        Assert.Equal(LocalApiState.Stopped, host.Status.State);
    }

    [Fact]
    public async Task Stop_shuts_down_an_external_real_api_without_a_host()
    {
        var port = FreePort();
        var dataDir = Directory.CreateDirectory(Path.Combine(_root, "data-external")).FullName;
        var options = RealApiOptions(dataDir, port);

        var launcher = new SystemLocalApiProcessLauncher();
        await using var process = launcher.Start(new LocalApiLaunchSpec(
            ApiDll,
            dataDir,
            port,
            options.LogPath,
            options.ExtraEnvironment));

        using var probe = new HttpLocalApiProbe();
        var deadline = DateTimeOffset.UtcNow + TimeSpan.FromSeconds(45);
        while (!await probe.IsReadyAsync(options.BaseAddress, Ct))
        {
            Assert.True(DateTimeOffset.UtcNow < deadline, "External local API did not become ready in time.");
            await Task.Delay(100, Ct);
        }

        var apiStop = new LocalApiUpdateStop(options, NullLogger.Instance, host: null);
        var stopped = await apiStop.StopAsync(Ct);

        Assert.True(stopped);
        Assert.False((await probe.CheckLiveAsync(options.BaseAddress, Ct)).Reachable);
        using var exitCts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await process.WaitForExitAsync(exitCts.Token);
        Assert.True(process.HasExited);
    }

    [Fact]
    public async Task Apply_without_downloaded_update_throws_and_leaves_the_api_running()
    {
        var (feed, packages) = PrepareFeedDirs();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(true, "1.0.0") };
        var apiStop = new LocalApiUpdateStop(FastOptions(), NullLogger.Instance, host: null, probe);

        var updates = new VelopackUpdates(
            new SimpleFileSource(new DirectoryInfo(feed)),
            new TestVelopackLocator(AppId, "1.0.0", packages, logger: null),
            NullLogger.Instance,
            apiStop,
            apply: (_, _) => Assert.Fail("Apply must not run when nothing is downloaded."));

        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.ApplyAndRestartAsync(new AvailableUpdate("1.1.0"), Ct));
        Assert.Equal(0, probe.ShutdownCalls);
        Assert.True(probe.Live.Reachable);
    }

    [Fact]
    public async Task Failed_apply_resumes_the_owned_api()
    {
        var (feed, packages) = PrepareFeedDirs();
        Publish(feed, ("1.0.0", Package(feed, "1.0.0")), ("1.1.0", Package(feed, "1.1.0")));

        var options = FastOptions();
        var probe = new FakeProbe { Live = new LocalApiProbeResult(false, null), Ready = false };
        var launcher = new FakeLauncher
        {
            OnStart = () =>
            {
                probe.Live = new LocalApiProbeResult(true, "1.0.0");
                probe.Ready = true;
            },
        };
        probe.OnShutdown = () =>
        {
            probe.Live = new LocalApiProbeResult(false, null);
            probe.Ready = false;
            launcher.Current?.MarkExited(0);
        };

        await using var host = new LocalApiHost(options, launcher, probe);
        Assert.Equal(LocalApiState.Ready, (await host.StartAsync(Ct)).State);
        Assert.Equal(1, launcher.Starts);

        var apiStop = new LocalApiUpdateStop(options, NullLogger.Instance, host, probe);
        var updates = new VelopackUpdates(
            new SimpleFileSource(new DirectoryInfo(feed)),
            new TestVelopackLocator(AppId, "1.0.0", packages, logger: null),
            NullLogger.Instance,
            apiStop,
            apply: (_, _) => throw new InvalidOperationException("Simulated updater failure."));

        var found = await updates.CheckAsync(Ct);
        await updates.DownloadAsync(found!, progress: null, Ct);

        await Assert.ThrowsAsync<InvalidOperationException>(() => updates.ApplyAndRestartAsync(found!, Ct));

        Assert.Equal(LocalApiState.Ready, host.Status.State);
        Assert.Equal(2, launcher.Starts);
    }

    [Fact]
    public async Task Startup_stops_the_api_only_when_an_update_is_pending()
    {
        var (feed, packages) = PrepareFeedDirs();
        Publish(feed, ("1.0.0", Package(feed, "1.0.0")), ("1.1.0", Package(feed, "1.1.0")));

        var locator = new TestVelopackLocator(AppId, "1.0.0", packages, logger: null);
        var probe = new FakeProbe { Live = new LocalApiProbeResult(true, "1.0.0") };
        probe.OnShutdown = () => probe.Live = new LocalApiProbeResult(false, null);
        var apiStop = new LocalApiUpdateStop(FastOptions(), NullLogger.Instance, host: null, probe);

        // No pending update yet: startup leaves the running API untouched.
        var stoppedBeforeDownload = await UpdateStartup.StopLocalApiIfUpdatePendingAsync(locator, apiStop, Ct);
        Assert.False(stoppedBeforeDownload);
        Assert.Equal(0, probe.ShutdownCalls);
        Assert.True(probe.Live.Reachable);

        // Download 1.1.0 so Velopack marks it pending restart.
        var updates = new VelopackUpdates(new SimpleFileSource(new DirectoryInfo(feed)), locator, NullLogger.Instance);
        var found = await updates.CheckAsync(Ct);
        await updates.DownloadAsync(found!, progress: null, Ct);

        // Next start sees the pending update and stops the API before VelopackApp.Run().
        var stoppedWhenPending = await UpdateStartup.StopLocalApiIfUpdatePendingAsync(locator, apiStop, Ct);
        Assert.True(stoppedWhenPending);
        Assert.Equal(1, probe.ShutdownCalls);
        Assert.False(probe.Live.Reachable);
    }

    private static LocalApiOptions RealApiOptions(string dataDir, int port) => new()
    {
        DataDirectory = dataDir,
        Port = port,
        ExecutablePath = ApiDll,
        StartupTimeout = TimeSpan.FromSeconds(45),
        ShutdownTimeout = TimeSpan.FromSeconds(10),
        HealthPollInterval = TimeSpan.FromMilliseconds(100),
    };

    private LocalApiOptions FastOptions()
    {
        var dummyExe = Path.Combine(_root, "Jmac.Api.exe");
        if (!File.Exists(dummyExe))
        {
            File.WriteAllText(dummyExe, string.Empty);
        }

        return new LocalApiOptions
        {
            DataDirectory = _root,
            Port = 47892,
            ExecutablePath = dummyExe,
            ExpectedVersion = "1.0.0",
            StartupTimeout = TimeSpan.FromMilliseconds(300),
            HealthPollInterval = TimeSpan.FromMilliseconds(10),
            ShutdownTimeout = TimeSpan.FromMilliseconds(200),
        };
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private static string Package(string feed, string version)
    {
        var path = Path.Combine(feed, $"{AppId}-{version}-full.nupkg");
        using (var zip = ZipFile.Open(path, ZipArchiveMode.Create))
        {
            Write(zip, $"{AppId}.nuspec", $"""
                <?xml version="1.0" encoding="utf-8"?>
                <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                  <metadata>
                    <id>{AppId}</id>
                    <version>{version}</version>
                    <title>{AppId}</title>
                    <authors>{AppId}</authors>
                    <description>{AppId}</description>
                    <mainExe>Jmac.Desktop.exe</mainExe>
                  </metadata>
                </package>
                """);
            Write(zip, "lib/app/Jmac.Desktop.exe", $"app {version}");
        }

        return path;

        static void Write(ZipArchive zip, string name, string content)
        {
            using var writer = new StreamWriter(zip.CreateEntry(name).Open(), Encoding.UTF8);
            writer.Write(content);
        }
    }

    private static void Publish(string feed, params (string Version, string Path)[] packages)
    {
        var assets = packages.Select(package =>
        {
            var bytes = File.ReadAllBytes(package.Path);
            return new
            {
                PackageId = AppId,
                package.Version,
                Type = "Full",
                FileName = Path.GetFileName(package.Path),
#pragma warning disable CA5350 // Velopack feed format includes SHA-1 alongside SHA-256.
                SHA1 = Convert.ToHexString(SHA1.HashData(bytes)),
#pragma warning restore CA5350
                SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                Size = bytes.LongLength,
            };
        });
        var json = JsonSerializer.Serialize(new { Assets = assets });
        foreach (var channel in new[] { "win", "osx", "linux" })
        {
            File.WriteAllText(Path.Combine(feed, $"releases.{channel}.json"), json);
        }
    }

    private sealed class FakeProbe : ILocalApiProbe
    {
        public LocalApiProbeResult Live { get; set; } = new(false, null);

        public bool Ready { get; set; }

        public int ShutdownCalls { get; private set; }

        public Action? OnShutdown { get; set; }

        public Task<LocalApiProbeResult> CheckLiveAsync(Uri baseAddress, CancellationToken cancellationToken) =>
            Task.FromResult(Live);

        public Task<bool> IsReadyAsync(Uri baseAddress, CancellationToken cancellationToken) =>
            Task.FromResult(Ready);

        public Task<bool> RequestShutdownAsync(Uri baseAddress, string dataDirectory, CancellationToken cancellationToken)
        {
            ShutdownCalls++;
            OnShutdown?.Invoke();
            return Task.FromResult(true);
        }
    }

    private sealed class FakeLauncher : ILocalApiProcessLauncher
    {
        public int Starts { get; private set; }

        public FakeProcess? Current { get; private set; }

        public Action? OnStart { get; set; }

        public ILocalApiProcess Start(LocalApiLaunchSpec spec)
        {
            Starts++;
            Current = new FakeProcess(1000 + Starts);
            OnStart?.Invoke();
            return Current;
        }
    }

    private sealed class FakeProcess(int id) : ILocalApiProcess
    {
        private readonly TaskCompletionSource _exited = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Id { get; } = id;

        public bool HasExited { get; private set; }

        public int ExitCode { get; private set; }

        public event EventHandler? Exited;

        public void MarkExited(int exitCode)
        {
            if (HasExited)
            {
                return;
            }

            ExitCode = exitCode;
            HasExited = true;
            _exited.TrySetResult();
            Exited?.Invoke(this, EventArgs.Empty);
        }

        public Task WaitForExitAsync(CancellationToken cancellationToken) => _exited.Task.WaitAsync(cancellationToken);

        public void KillTree() => MarkExited(-1);

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
