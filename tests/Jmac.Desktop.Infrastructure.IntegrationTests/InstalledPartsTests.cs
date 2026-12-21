using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.LocalApi;
using Jmac.Desktop.Infrastructure.Mcp;
using Jmac.Desktop.Infrastructure.Updates;
using Jmac.SharedKernel.Local;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The versions read from real files in an app folder and a data folder, and from a server's own answer.</summary>
public sealed class InstalledPartsTests : IDisposable
{
    private static readonly DateTime First = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    private readonly string _root = Directory.CreateTempSubdirectory("jmac-parts-").FullName;
    private readonly WireMockServer _server = WireMockServer.Start();
    private readonly FakeUpdates _updates = new() { CurrentVersion = "1.4.0" };
    private readonly FakeAdmin _admin = new();
    private readonly DesktopOptions _options;
    private readonly ExtensionSetup _extension;
    private readonly McpServerSetup _mcp;

    public InstalledPartsTests()
    {
        _options = new DesktopOptions
        {
            DataDirectory = Path.Combine(_root, "data"),
            McpServerDirectory = Path.Combine(_root, "app", "mcp"),
            ExtensionDirectory = Path.Combine(_root, "app", "extension"),
        };
        _extension = new ExtensionSetup(_options);
        _mcp = new McpServerSetup(_options);
        _admin.Clients.Add(Client(LocalClientKind.Extension));
        ServerAnswers("1.4.0+abc");
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string InstalledManifest => Path.Combine(_options.DataDirectory, "extension", "manifest.json");

    public void Dispose()
    {
        _server.Dispose();
        _extension.Dispose();
        _mcp.Dispose();
        Directory.Delete(_root, recursive: true);
    }

    private static LocalClientItem Client(LocalClientKind kind, DateTimeOffset? revoked = null) =>
        new(Guid.CreateVersion7(), kind, "Test", null, DateTimeOffset.UnixEpoch, DateTimeOffset.UnixEpoch, revoked);

    private void ServerAnswers(string version)
    {
        _server.Reset();
        _server.Given(Request.Create().WithPath("/health/live").UsingGet())
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("X-Jmac-Version", version));
    }

    /// <summary>The extension and MCP server that come with a version of the app.</summary>
    private void Ship(string version, DateTime written)
    {
        Directory.CreateDirectory(_options.ExtensionDirectory);
        var manifest = Path.Combine(_options.ExtensionDirectory, "manifest.json");
        File.WriteAllText(manifest, $$"""{"manifest_version":3,"version":"{{version}}"}""");
        File.SetLastWriteTimeUtc(manifest, written);
        BuiltVersion.Copy(
            typeof(LocalDataPaths).Assembly.Location, Path.Combine(_options.McpServerDirectory, McpServerSetup.ExecutableName), version, written);
    }

    /// <summary>By address, as the app does: "localhost" tries IPv6 first, which can outlast the probe's timeout.</summary>
    private Uri ServerAddress => new($"http://127.0.0.1:{_server.Port}/");

    private async Task<IReadOnlyList<PartVersion>> ReadAsync(bool localEdition = true) =>
        await new InstalledParts(
            _updates, _options, new FakeLocalApi(ServerAddress, localEdition), _extension, _mcp, _admin,
            new LocalApiOptions { DataDirectory = _options.DataDirectory, ExpectedVersion = "1.4.0+abc" })
        {
            // Longer than the app waits: on a busy machine the test server may need more than those 3 seconds.
            AnswerTimeout = TimeSpan.FromSeconds(60),
        }.ReadAsync(Ct);

    private async Task<PartVersion> ReadAsync(AppPart part) => Assert.Single(await ReadAsync(), found => found.Part == part);

    [Fact]
    public async Task Every_part_of_one_release_has_the_same_version()
    {
        Ship("1.4.0", First);

        Assert.Equal(
            [
                new PartVersion(AppPart.App, PartState.Current, "1.4.0"),
                new PartVersion(AppPart.Server, PartState.Current, "1.4.0"),
                new PartVersion(AppPart.Extension, PartState.Current, "1.4.0"),
                new PartVersion(AppPart.Mcp, PartState.Current, "1.4.0"),
            ],
            await ReadAsync());
    }

    [Fact]
    public async Task A_downloaded_update_waits_for_the_restart()
    {
        _updates.Downloaded = new AvailableUpdate("1.5.0");

        Assert.Equal(new PartVersion(AppPart.App, PartState.Waiting, "1.4.0", "1.5.0"), await ReadAsync(AppPart.App));
    }

    [Fact]
    public async Task A_server_of_another_version_or_none_is_told_apart()
    {
        ServerAnswers("1.3.0+abc");
        Assert.Equal(new PartVersion(AppPart.Server, PartState.Behind, "1.3.0", "1.4.0"), await ReadAsync(AppPart.Server));

        _server.Reset();
        Assert.Equal(new PartVersion(AppPart.Server, PartState.NotRunning, null), await ReadAsync(AppPart.Server));
    }

    [Fact]
    public async Task Parts_this_build_does_not_have_are_not_installed()
    {
        var parts = await ReadAsync();

        Assert.Equal(new PartVersion(AppPart.Extension, PartState.NotInstalled, null), parts.Single(p => p.Part == AppPart.Extension));
        Assert.Equal(new PartVersion(AppPart.Mcp, PartState.NotInstalled, null), parts.Single(p => p.Part == AppPart.Mcp));

        // A build that talks to a server starts none of its own.
        Assert.DoesNotContain(await ReadAsync(localEdition: false), part => part.Part == AppPart.Server);
    }

    [Fact]
    public async Task The_parts_in_the_data_folder_follow_the_app()
    {
        Ship("1.4.0", First);
        await ReadAsync();

        Ship("1.5.0", First.AddDays(1));

        Assert.Equal(new PartVersion(AppPart.Extension, PartState.Current, "1.5.0"), await ReadAsync(AppPart.Extension));
        Assert.Equal(new PartVersion(AppPart.Mcp, PartState.Current, "1.5.0"), await ReadAsync(AppPart.Mcp));
    }

    [Fact]
    public async Task Parts_that_are_held_open_stay_behind_until_the_next_read()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps an open file from being replaced.");
        Ship("1.4.0", First);
        await ReadAsync();
        Ship("1.5.0", First.AddDays(1));

        var server = McpServerSetup.InstalledServer(_options.DataDirectory);
        await using (new FileStream(InstalledManifest, FileMode.Open, FileAccess.Read, FileShare.Read))
        await using (new FileStream(server, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(new PartVersion(AppPart.Extension, PartState.Behind, "1.4.0", "1.5.0"), await ReadAsync(AppPart.Extension));
            Assert.Equal(new PartVersion(AppPart.Mcp, PartState.Behind, "1.4.0", "1.5.0"), await ReadAsync(AppPart.Mcp));
        }

        Assert.Equal(new PartVersion(AppPart.Extension, PartState.Current, "1.5.0"), await ReadAsync(AppPart.Extension));
        Assert.Equal(new PartVersion(AppPart.Mcp, PartState.Current, "1.5.0"), await ReadAsync(AppPart.Mcp));
    }

    [Fact]
    public async Task A_server_claude_still_runs_waits_for_claude_to_restart()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Only Windows keeps the program of a running server.");
        Ship("1.4.0", First);
        await ReadAsync();
        Ship("1.5.0", First.AddDays(1));

        // As a running program: it can be moved aside, but not deleted.
        var aside = McpServerSetup.InstalledServer(_options.DataDirectory) + ".old";
        await _mcp.InstallAsync(Ct);
        Assert.False(File.Exists(aside));
        await File.WriteAllTextAsync(aside, "the server before", Ct);
        await using (new FileStream(aside, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.Equal(new PartVersion(AppPart.Mcp, PartState.Waiting, "1.5.0"), await ReadAsync(AppPart.Mcp));
        }

        Assert.Equal(new PartVersion(AppPart.Mcp, PartState.Current, "1.5.0"), await ReadAsync(AppPart.Mcp));
    }

    [Fact]
    public async Task An_extension_without_a_browser_says_so_only_when_that_is_known()
    {
        Ship("1.4.0", First);
        _admin.Clients.Clear();
        _admin.Clients.Add(Client(LocalClientKind.Browser));
        _admin.Clients.Add(Client(LocalClientKind.Extension, revoked: DateTimeOffset.UnixEpoch));

        Assert.Equal(PartState.NotConnected, (await ReadAsync(AppPart.Extension)).State);

        _admin.Failure = new ApiUnavailableException("No server.");
        Assert.Equal(PartState.Current, (await ReadAsync(AppPart.Extension)).State);
    }

    private sealed class FakeUpdates : IAppUpdates
    {
        public bool IsInstalled => true;

        public bool HasSource => true;

        public string? CurrentVersion { get; init; }

        public AvailableUpdate? Downloaded { get; set; }

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task ApplyAndRestartAsync(AvailableUpdate update, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeLocalApi(Uri address, bool enabled) : ILocalApi
    {
        public bool Enabled => enabled;

        public string LogPath => string.Empty;

        public int Port => address.Port;

        public Uri BaseAddress => address;

        public Task<LocalApiStart> StartAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task StopAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalApiStart> ChangePortAsync(int port, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    private sealed class FakeAdmin : ILocalAdminClient
    {
        public List<LocalClientItem> Clients { get; } = [];

        public Exception? Failure { get; set; }

        public Task<IReadOnlyList<LocalClientItem>> ListClientsAsync(CancellationToken cancellationToken) =>
            Failure is { } failure
                ? Task.FromException<IReadOnlyList<LocalClientItem>>(failure)
                : Task.FromResult<IReadOnlyList<LocalClientItem>>([.. Clients]);

        public Task<LocalBrowserTicket> CreateBrowserTicketAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalPairingCode> CreatePairingCodeAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task RevokeClientAsync(Guid clientId, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<int> SignOutEverywhereAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<IReadOnlyList<LocalBackupItem>> ListBackupsAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalBackupItem> CreateBackupAsync(CancellationToken cancellationToken) => throw new NotSupportedException();
    }
}
