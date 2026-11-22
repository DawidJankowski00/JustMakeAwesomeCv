using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Offers in the desktop app against the real API (in-process, SQL Server and Azurite in containers) and
/// the local SQLite copy on a real file.
/// </summary>
public sealed class OffersTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-desktop-").FullName;
    private ServiceProvider _desktop = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IOfferClient Client => _desktop.GetRequiredService<IOfferClient>();

    private IOfferStore Store => _desktop.GetRequiredService<IOfferStore>();

    public async ValueTask InitializeAsync()
    {
        // A new user per test: the desktop app signed in with a test token.
        var token = TestTokens.For($"desktop-{Guid.NewGuid():N}", "Ada", "ada@example.com");
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = _folder,
            ApiBaseUrl = factory.Server.BaseAddress,
        });
        services.ConfigureAll<HttpClientFactoryOptions>(client =>
            client.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = factory.Server.CreateHandler()));
        services.AddSingleton<IAuthService>(new TokenAuth(token));
        _desktop = services.BuildServiceProvider();
        await _desktop.MigrateLocalDatabaseAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _desktop.DisposeAsync();
        SqliteConnection.ClearAllPools();
        Directory.Delete(_folder, recursive: true);
    }

    private static NewOffer Offer(string title, string? url = null) =>
        new(url, title, "Acme Desktop", "Gdańsk", WorkMode.Hybrid, "We need C# and Docker.", StageId.Applied);

    [Fact]
    public async Task Saves_an_offer_and_reads_it_back_with_its_version()
    {
        var created = await Client.CreateAsync(Offer(".NET Developer", "https://justjoin.it/job-offer/acme-desktop-net"), Guid.CreateVersion7(), Ct);

        var read = await Client.GetOfferAsync(created.Summary.Id, Ct);
        var listed = Assert.Single(await Client.GetOffersAsync(Ct));

        Assert.NotNull(created.ETag);
        Assert.Equal(created.ETag, read.ETag);
        Assert.Equal(".NET Developer", read.Summary.Title);
        Assert.Equal(WorkMode.Hybrid, read.Summary.WorkMode);
        Assert.Equal(OfferSource.JustJoinIt, read.Summary.Source);
        Assert.Equal("We need C# and Docker.", read.DescriptionText);
        Assert.Equal(created.Summary.Id, listed.Id);
    }

    [Fact]
    public async Task Lists_the_stages_with_their_labels_and_colours()
    {
        var stages = await Client.GetStagesAsync(Ct);

        Assert.Equal(Enum.GetValues<StageId>(), stages.Select(s => s.Id).Order());
        var hr = stages.Single(s => s.Id == StageId.HrContact);
        Assert.True(hr.IsActivePipeline);
        Assert.False(stages.Single(s => s.Id == StageId.Applied).IsActivePipeline);
        Assert.True(stages.Single(s => s.Id == StageId.Rejected).IsTerminal);
        Assert.StartsWith("#", hr.Color, StringComparison.Ordinal);
        Assert.False(string.IsNullOrEmpty(hr.LabelPl));
    }

    [Fact]
    public async Task Changes_the_stage_only_from_the_latest_version()
    {
        var created = await Client.CreateAsync(Offer("Developer"), Guid.CreateVersion7(), Ct);

        var changed = await Client.ChangeStageAsync(created.Summary.Id, StageId.HrContact, created.ETag!, Ct);
        Assert.Equal(StageId.HrContact, changed.Summary.Stage);
        Assert.NotEqual(created.ETag, changed.ETag);

        // A second device still holding the first version.
        await Assert.ThrowsAsync<OfferChangedException>(() => Client.ChangeStageAsync(created.Summary.Id, StageId.Rejected, created.ETag!, Ct));
        Assert.Equal(StageId.HrContact, (await Client.GetOfferAsync(created.Summary.Id, Ct)).Summary.Stage);
    }

    [Fact]
    public async Task Refuses_the_same_posting_twice_and_names_the_saved_offer()
    {
        const string url = "https://justjoin.it/job-offer/acme-desktop-duplicate";
        var first = await Client.CreateAsync(Offer("Developer", url), Guid.CreateVersion7(), Ct);

        var duplicate = await Assert.ThrowsAsync<DuplicateOfferException>(() =>
            Client.CreateAsync(Offer("Developer (copy)", url + "?utm_source=x"), Guid.CreateVersion7(), Ct));
        var check = await Client.FindDuplicatesAsync(url, null, null, Ct);
        var similar = await Client.FindDuplicatesAsync(null, "Acme Desktop", "Developer", Ct);

        Assert.Equal(first.Summary.Id, duplicate.ExistingOfferId);
        Assert.Equal(first.Summary.Id, check.Exact?.Id);
        Assert.True(similar.Any);
    }

    [Fact]
    public async Task Saves_an_offer_once_when_the_same_attempt_is_sent_again()
    {
        var key = Guid.CreateVersion7();

        var first = await Client.CreateAsync(Offer("Developer"), key, Ct);
        var retry = await Client.CreateAsync(Offer("Developer"), key, Ct);

        Assert.Equal(first.Summary.Id, retry.Summary.Id);
        Assert.Single(await Client.GetOffersAsync(Ct));
    }

    [Fact]
    public async Task Reports_an_offer_that_does_not_exist()
    {
        await Assert.ThrowsAsync<OfferNotFoundException>(() => Client.GetOfferAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task Refreshes_the_local_copy_and_keeps_details_already_read()
    {
        var kept = await Client.CreateAsync(Offer("Kept"), Guid.CreateVersion7(), Ct);
        var deleted = await Client.CreateAsync(Offer("Deleted"), Guid.CreateVersion7(), Ct);
        await Store.SaveAsync(kept, Ct);
        var refresher = _desktop.GetRequiredService<OfferRefresher>();
        await refresher.RefreshAsync(Ct);
        Assert.Equal(2, (await Store.GetOffersAsync(Ct)).Count);

        // Deleted and changed on another device.
        using var web = factory.CreateClient();
        web.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", await _desktop.GetRequiredService<IAuthService>().GetAccessTokenAsync(Ct));
        (await web.DeleteAsync(new Uri($"/api/v1/offers/{deleted.Summary.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        await Client.ChangeStageAsync(kept.Summary.Id, StageId.FinalStage, kept.ETag!, Ct);

        await refresher.RefreshAsync(Ct);

        var offer = Assert.Single(await Store.GetOffersAsync(Ct));
        Assert.Equal(StageId.FinalStage, offer.Stage);
        Assert.Equal("We need C# and Docker.", (await Store.GetOfferAsync(kept.Summary.Id, Ct))?.DescriptionText);
        Assert.Equal(9, (await Store.GetStagesAsync(Ct)).Count);
    }

    [Fact]
    public async Task Clears_the_local_copy()
    {
        await _desktop.GetRequiredService<OfferRefresher>().RefreshAsync(Ct);
        await Store.SaveAsync(await Client.CreateAsync(Offer("Developer"), Guid.CreateVersion7(), Ct), Ct);

        await Store.ClearAsync(Ct);

        Assert.Empty(await Store.GetOffersAsync(Ct));
        Assert.Empty(await Store.GetStagesAsync(Ct));
    }

    [Fact]
    public async Task Reports_an_offer_the_api_refuses_with_its_code()
    {
        var refused = await Assert.ThrowsAsync<Jmac.Desktop.Core.Users.ApiRejectedException>(() =>
            Client.CreateAsync(Offer(new string('x', 301)), Guid.CreateVersion7(), Ct));

        Assert.False(string.IsNullOrEmpty(refused.Code));
    }

    [Fact]
    public async Task Keeps_every_field_of_an_offer_on_this_computer()
    {
        var summary = new OfferSummary(
            Guid.CreateVersion7(), "Programista", "Łódzka Firma", "Łódź", WorkMode.OnSite, OfferSource.PracaPl, "https://www.praca.pl/x.html",
            StageId.TechnicalInterview, DateTimeOffset.Parse("2026-11-05T09:30:00+01:00", System.Globalization.CultureInfo.InvariantCulture),
            12000.5m, 18000m, "PLN", SalaryPeriod.Month, 4, "pl",
            DateTimeOffset.Parse("2026-11-01T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture),
            DateTimeOffset.Parse("2026-11-06T10:00:00Z", System.Globalization.CultureInfo.InvariantCulture));
        var detail = new OfferDetail(summary, "B2B", "Mid", "Opis z polskimi znakami: zażółć", "https://apply.example.com", null, "Notatka", "\"etag\"");

        await Store.SaveAsync(detail, Ct);
        var read = await Store.GetOfferAsync(summary.Id, Ct);

        Assert.Equal(detail with { ETag = null }, read);
        await Store.RemoveAsync(summary.Id, Ct);
        Assert.Null(await Store.GetOfferAsync(summary.Id, Ct));
    }
}
