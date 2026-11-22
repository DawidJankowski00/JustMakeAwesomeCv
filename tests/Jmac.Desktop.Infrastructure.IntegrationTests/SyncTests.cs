using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Sync;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>A network that the test turns off and on.</summary>
internal sealed class SwitchableNetwork : INetworkStatus
{
    public bool IsOnline { get; set; } = true;
}

/// <summary>One desktop app: its own local database file, signed in as the test's user.</summary>
internal sealed class DesktopApp : IAsyncDisposable
{
    private DesktopApp(string folder, ServiceProvider services)
    {
        Folder = folder;
        Services = services;
    }

    public string Folder { get; }

    public ServiceProvider Services { get; }

    public SwitchableNetwork Network => (SwitchableNetwork)Services.GetRequiredService<INetworkStatus>();

    public OfferSync Sync => Services.GetRequiredService<OfferSync>();

    public IOfferStore Store => Services.GetRequiredService<IOfferStore>();

    public IPendingChanges Queue => Services.GetRequiredService<IPendingChanges>();

    public IOfferClient Client => Services.GetRequiredService<IOfferClient>();

    public static async Task<DesktopApp> StartAsync(
        ApiFactory factory, string token, string? folder, CancellationToken cancellationToken, Action<IServiceCollection>? replace = null)
    {
        folder ??= Directory.CreateTempSubdirectory("jmac-desktop-").FullName;
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = folder,
            DefaultWorkingFolder = Path.Combine(folder, "work"),
            ApiBaseUrl = factory.Server.BaseAddress,
        });
        services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new ApiServerHandlers(factory.Server));
        services.AddSingleton<IAuthService>(new TokenAuth(token));
        services.AddSingleton<INetworkStatus, SwitchableNetwork>();
        replace?.Invoke(services);
        var provider = services.BuildServiceProvider();
        await provider.MigrateLocalDatabaseAsync(cancellationToken);
        return new DesktopApp(folder, provider);
    }

    /// <summary>Closes the app; the local database stays for the next start.</summary>
    public async ValueTask DisposeAsync()
    {
        await Services.DisposeAsync();
        SqliteConnection.ClearAllPools();
    }
}

/// <summary>
/// Offline work and sync against the real API: two desktop apps of the same user, each with its own local
/// SQLite file, and the web app changing the same offers.
/// </summary>
public sealed class SyncTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"desktop-sync-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly List<string> _folders = [];
    private DesktopApp _laptop = null!;
    private DesktopApp _desktop = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _laptop = await StartAsync();
        _desktop = await StartAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _laptop.DisposeAsync();
        await _desktop.DisposeAsync();
        foreach (var folder in _folders)
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<DesktopApp> StartAsync(string? folder = null)
    {
        var app = await DesktopApp.StartAsync(factory, _token, folder, Ct);
        if (folder is null)
        {
            _folders.Add(app.Folder);
        }

        return app;
    }

    private static NewOffer Offer(string title, string? url = null, Guid? id = null) =>
        new(url, title, "Acme Sync", "Gdańsk", WorkMode.Remote, "We need C#.", StageId.Applied, id);

    /// <summary>The web app of the same user.</summary>
    private HttpClient Web()
    {
        var web = factory.CreateClient();
        web.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        return web;
    }

    [Fact]
    public async Task Changes_made_offline_survive_a_restart_and_reach_the_other_computer()
    {
        _laptop.Network.IsOnline = false;
        var created = await _laptop.Sync.CreateLocallyAsync(Offer("Offline developer", "https://justjoin.it/job-offer/acme-sync-offline"), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.ChangeStageLocallyAsync(created.Summary.Id, StageId.HrContact, Ct);
        Assert.Equal(new SyncResult(SyncOutcome.Offline, 2, []), (await _laptop.Sync.SyncAsync(Ct)) with { Problems = [] });

        // The app is closed and opened again before the network comes back.
        var folder = _laptop.Folder;
        await _laptop.DisposeAsync();
        _laptop = await StartAsync(folder);
        Assert.Equal(2, (await _laptop.Queue.GetAsync(Ct)).Count);
        Assert.Equal(StageId.HrContact, (await _laptop.Store.GetOfferAsync(created.Summary.Id, Ct))?.Summary.Stage);

        var sent = await _laptop.Sync.SyncAsync(Ct);
        var received = await _desktop.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncResult(SyncOutcome.Synced, 0, []), sent with { Problems = [] });
        Assert.Empty(sent.Problems);
        Assert.Equal(SyncOutcome.Synced, received.Outcome);
        var server = await _desktop.Client.GetOfferAsync(created.Summary.Id, Ct);
        Assert.Equal(StageId.HrContact, server.Summary.Stage);
        Assert.Equal(OfferSource.JustJoinIt, server.Summary.Source);
        var onDesktop = await _desktop.Store.GetOfferAsync(created.Summary.Id, Ct);
        Assert.Equal(StageId.HrContact, onDesktop?.Summary.Stage);
        Assert.Equal("We need C#.", onDesktop?.DescriptionText);

        // The version from the change feed is the API's ETag, so the next change is based on it.
        Assert.Equal(server.ETag, onDesktop?.ETag);
        Assert.Equal(server.ETag, (await _laptop.Store.GetOfferAsync(created.Summary.Id, Ct))?.ETag);
    }

    [Fact]
    public async Task The_later_stage_change_wins_and_both_computers_agree()
    {
        var offer = await _laptop.Client.CreateAsync(Offer("Developer"), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.SyncAsync(Ct);
        await _desktop.Sync.SyncAsync(Ct);

        _laptop.Network.IsOnline = false;
        await _desktop.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.TechnicalInterview, Ct);
        await _desktop.Sync.SyncAsync(Ct);
        await _laptop.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        _laptop.Network.IsOnline = true;

        var laptop = await _laptop.Sync.SyncAsync(Ct);
        await _desktop.Sync.SyncAsync(Ct);

        Assert.Empty(laptop.Problems);
        var server = await _laptop.Client.GetOfferAsync(offer.Summary.Id, Ct);
        Assert.Equal(StageId.Rejected, server.Summary.Stage);
        Assert.Equal(StageId.Rejected, (await _desktop.Store.GetOfferAsync(offer.Summary.Id, Ct))?.Summary.Stage);
        Assert.Equal(server.ETag, (await _desktop.Store.GetOfferAsync(offer.Summary.Id, Ct))?.ETag);
    }

    [Fact]
    public async Task An_offer_saved_before_its_answer_was_lost_is_not_saved_twice()
    {
        // The first attempt reached the server; its answer did not. The queued copy has the same ID and key ...
        var id = Guid.CreateVersion7();
        var key = Guid.CreateVersion7();
        await _laptop.Client.CreateAsync(Offer("Developer", id: id), key, Ct);
        await _laptop.Sync.CreateLocallyAsync(Offer("Developer", id: id), key, Ct);

        // ... and one queued with another key (its idempotency record expired) is recognised by its ID.
        var other = Guid.CreateVersion7();
        await _laptop.Client.CreateAsync(Offer("Tester", id: other), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.CreateLocallyAsync(Offer("Tester", id: other), Guid.CreateVersion7(), Ct);

        var result = await _laptop.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal(0, result.Waiting);
        Assert.Equal([id, other], (await _laptop.Client.GetOffersAsync(Ct)).Select(o => o.Id).Order());
        Assert.All(await _laptop.Store.GetOffersAsync(Ct), o => Assert.Contains(o.Id, new[] { id, other }));
        Assert.Equal(2, (await _laptop.Store.GetOffersAsync(Ct)).Count);
    }

    [Fact]
    public async Task An_offer_with_a_link_saved_before_its_key_expired_keeps_its_later_changes()
    {
        // Saved by an attempt whose answer was lost; the queued copy has another key (the first one expired).
        var id = Guid.CreateVersion7();
        const string url = "https://justjoin.it/job-offer/acme-sync-expired";
        await _laptop.Client.CreateAsync(Offer("Developer", url, id), Guid.CreateVersion7(), Ct);
        _laptop.Network.IsOnline = false;
        await _laptop.Sync.CreateLocallyAsync(Offer("Developer", url, id), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.ChangeStageLocallyAsync(id, StageId.Rejected, Ct);
        _laptop.Network.IsOnline = true;

        var result = await _laptop.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal(StageId.Rejected, (await _laptop.Client.GetOfferAsync(id, Ct)).Summary.Stage);
        Assert.Equal(id, Assert.Single(await _laptop.Store.GetOffersAsync(Ct)).Id);
        Assert.Empty(await _laptop.Queue.GetAsync(Ct));
    }

    [Fact]
    public async Task Drops_an_offer_added_offline_that_another_computer_saved_first()
    {
        var saved = await _desktop.Client.CreateAsync(Offer("Saved first", "https://justjoin.it/job-offer/acme-sync-dup"), Guid.CreateVersion7(), Ct);
        _laptop.Network.IsOnline = false;
        var copy = await _laptop.Sync.CreateLocallyAsync(Offer("Added offline", "https://justjoin.it/job-offer/acme-sync-dup?utm_source=x"), Guid.CreateVersion7(), Ct);
        _laptop.Network.IsOnline = true;

        var result = await _laptop.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Duplicate, copy.Summary.Id, "Added offline", saved.Summary.Id), Assert.Single(result.Problems));
        Assert.Equal(saved.Summary.Id, Assert.Single(await _laptop.Store.GetOffersAsync(Ct)).Id);
        Assert.Empty(await _laptop.Queue.GetAsync(Ct));
    }

    [Fact]
    public async Task Pulls_only_what_changed_and_removes_offers_deleted_elsewhere()
    {
        var kept = await _desktop.Client.CreateAsync(Offer("Kept"), Guid.CreateVersion7(), Ct);
        var deleted = await _desktop.Client.CreateAsync(Offer("Deleted"), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.SyncAsync(Ct);
        Assert.Equal(2, (await _laptop.Store.GetOffersAsync(Ct)).Count);
        Assert.Equal(9, (await _laptop.Store.GetStagesAsync(Ct)).Count);

        using var web = Web();
        (await web.DeleteAsync(new Uri($"/api/v1/offers/{deleted.Summary.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        await _desktop.Client.ChangeStageAsync(kept.Summary.Id, StageId.FinalStage, kept.ETag!, Ct);
        _laptop.Network.IsOnline = false;
        await _laptop.Sync.ChangeStageLocallyAsync(deleted.Summary.Id, StageId.Rejected, Ct);
        _laptop.Network.IsOnline = true;

        var result = await _laptop.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Deleted, deleted.Summary.Id, "Deleted"), Assert.Single(result.Problems));
        var offer = Assert.Single(await _laptop.Store.GetOffersAsync(Ct));
        Assert.Equal(StageId.FinalStage, offer.Stage);
        Assert.Empty(await _laptop.Queue.GetAsync(Ct));
    }

    [Fact]
    public async Task Clears_the_waiting_changes_and_the_sync_position_for_another_account()
    {
        var data = _laptop.Services.GetRequiredService<LocalAccountData>();
        await data.UseAsync(new Account("ada@example.com", null, SignInMethod.Microsoft), Ct);
        await _laptop.Client.CreateAsync(Offer("Developer"), Guid.CreateVersion7(), Ct);
        await _laptop.Sync.SyncAsync(Ct);
        _laptop.Network.IsOnline = false;
        await _laptop.Sync.CreateLocallyAsync(Offer("Waiting"), Guid.CreateVersion7(), Ct);
        await data.UseAsync(new Account("ADA@example.com", null, SignInMethod.Microsoft), Ct);
        Assert.Equal(1, await data.WaitingChangesAsync(Ct));

        await data.UseAsync(new Account("bob@example.com", null, SignInMethod.Microsoft), Ct);

        Assert.Equal(0, await data.WaitingChangesAsync(Ct));
        Assert.Empty(await _laptop.Store.GetOffersAsync(Ct));
        Assert.Null(await _laptop.Services.GetRequiredService<Jmac.Desktop.Core.Settings.ISettingsStore>().GetAsync(OfferSync.TokenKey, Ct));
    }
}
