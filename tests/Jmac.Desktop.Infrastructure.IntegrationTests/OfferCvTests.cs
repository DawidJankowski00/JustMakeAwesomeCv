using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The saved CV an offer goes with, chosen in the desktop app, against the real API and real files.</summary>
public sealed class OfferCvTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"desktop-cv-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly string _marker = $"cv-{Guid.NewGuid():N}";
    private DesktopApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync() => _app = await DesktopApp.StartAsync(factory, _token, null, Ct);

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    private HttpClient Web()
    {
        var web = factory.CreateClient();
        web.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        return web;
    }

    private async Task<OfferCv> SaveCvAsync(HttpClient web)
    {
        var content = JsonDocument.Parse($$"""{"settings":{"template":"ats","lang":"en"},"personal":{"fullName":"Ada"},"summary":"{{_marker}}","experience":[]}""").RootElement;
        (await web.PostAsJsonAsync(new Uri("/api/v1/cvs", UriKind.Relative), new { name = "Backend CV", content, isMaster = false }, Ct)).EnsureSuccessStatusCode();
        var listed = await _app.Services.GetRequiredService<ICvClient>().GetCvsAsync(Ct);
        return Assert.Single(OfferCvs.Choices(listed, null, null)).Cv!;
    }

    private Task<OfferDetail> NewOfferAsync() =>
        _app.Client.CreateAsync(new NewOffer(null, "Developer", "Acme CV", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);

    [Fact]
    public async Task The_cv_chosen_here_reaches_the_account_and_its_pdf_the_offers_folder_on_this_computer()
    {
        factory.PdfRenderer.Register(_marker, (_, _) => Task.FromResult(Result<byte[]>.Success(Encoding.ASCII.GetBytes($"%PDF-1.7 {_marker}"))));
        using var web = Web();
        var cv = await SaveCvAsync(web);
        var offer = await NewOfferAsync();
        await _app.Sync.SyncAsync(Ct);

        await _app.Sync.SetCvLocallyAsync(offer.Summary.Id, cv, Ct);
        var result = await _app.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncResult(SyncOutcome.Synced, 0, []), result with { Problems = [] });
        Assert.Empty(result.Problems);

        // The label made here is the one the API gives.
        Assert.Equal(cv.Label, (await _app.Client.GetOfferAsync(offer.Summary.Id, Ct)).CvLabel);
        Assert.Equal("Backend CV v1", (await _app.Store.GetOfferAsync(offer.Summary.Id, Ct))!.CvLabel);
        var pdf = Assert.Single(Directory.GetFiles(Path.Combine(_app.Folder, "work"), "*.pdf", SearchOption.AllDirectories));
        Assert.Equal("Backend CV v1.pdf", Path.GetFileName(pdf));
        Assert.Equal("CV", Path.GetFileName(Path.GetDirectoryName(pdf)));
        Assert.Equal($"%PDF-1.7 {_marker}", await File.ReadAllTextAsync(pdf, Ct));

        // Cleared: no CV any more, the file stays.
        await _app.Sync.SetCvLocallyAsync(offer.Summary.Id, null, Ct);
        await _app.Sync.SyncAsync(Ct);
        Assert.Null((await _app.Client.GetOfferAsync(offer.Summary.Id, Ct)).CvLabel);
        Assert.True(File.Exists(pdf));
    }

    [Fact]
    public async Task A_cv_chosen_in_the_web_app_comes_with_the_next_sync()
    {
        using var web = Web();
        var cv = await SaveCvAsync(web);
        var offer = await NewOfferAsync();
        await _app.Sync.SyncAsync(Ct);

        (await web.PutAsJsonAsync(new Uri($"/api/v1/offers/{offer.Summary.Id}/cv", UriKind.Relative), new { cvId = cv.CvId, versionNo = cv.VersionNo }, Ct)).EnsureSuccessStatusCode();
        await _app.Sync.SyncAsync(Ct);

        Assert.Equal("Backend CV v1", (await _app.Store.GetOfferAsync(offer.Summary.Id, Ct))!.CvLabel);
    }

    [Fact]
    public async Task A_pdf_the_server_cannot_make_now_is_asked_for_once_and_does_not_stop_the_sync()
    {
        // No PDF of this marker is registered, so the API answers 503 with Retry-After.
        using var web = Web();
        var cv = await SaveCvAsync(web);
        var offer = await NewOfferAsync();
        await _app.Sync.SyncAsync(Ct);

        await _app.Sync.SetCvLocallyAsync(offer.Summary.Id, cv, Ct);
        var result = await _app.Sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Synced, result.Outcome);
        Assert.Equal(new SyncProblem(SyncProblemKind.CvPdf, offer.Summary.Id, "Developer"), Assert.Single(result.Problems));
        Assert.Equal(1, factory.PdfRenderer.Calls.Count(content => content.Contains(_marker, StringComparison.Ordinal)));
        Assert.Equal("Backend CV v1", (await _app.Client.GetOfferAsync(offer.Summary.Id, Ct)).CvLabel);
    }

    [Fact]
    public async Task Choosing_a_cv_needs_the_latest_version_of_the_offer()
    {
        using var web = Web();
        var cv = await SaveCvAsync(web);
        var offer = await NewOfferAsync();
        await _app.Client.ChangeStageAsync(offer.Summary.Id, StageId.HrContact, offer.ETag!, Ct);

        await Assert.ThrowsAsync<OfferChangedException>(() => _app.Client.SetCvAsync(offer.Summary.Id, cv, offer.ETag!, Ct));
        await Assert.ThrowsAsync<OfferNotFoundException>(() => _app.Client.SetCvAsync(Guid.CreateVersion7(), cv, offer.ETag!, Ct));
        var gone = cv with { CvId = Guid.CreateVersion7() };
        var latest = (await _app.Client.GetOfferAsync(offer.Summary.Id, Ct)).ETag!;
        Assert.Equal("cv_version_invalid", (await Assert.ThrowsAsync<ApiRejectedException>(() => _app.Client.SetCvAsync(offer.Summary.Id, gone, latest, Ct))).Code);
        Assert.Equal("offer_without_cv", (await Assert.ThrowsAsync<ApiRejectedException>(() => _app.Client.AddCvPdfAsync(offer.Summary.Id, Ct))).Code);
        await Assert.ThrowsAsync<OfferNotFoundException>(() => _app.Client.AddCvPdfAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task A_waiting_choice_survives_a_restart()
    {
        var offer = await NewOfferAsync();
        await _app.Sync.SyncAsync(Ct);
        _app.Network.IsOnline = false;
        var cv = new OfferCv(Guid.CreateVersion7(), 3, "Zażółć CV v3");
        await _app.Sync.SetCvLocallyAsync(offer.Summary.Id, cv, Ct);
        await _app.Sync.SetCvLocallyAsync(offer.Summary.Id, null, Ct);

        var folder = _app.Folder;
        await _app.DisposeAsync();
        _app = await DesktopApp.StartAsync(factory, _token, folder, Ct);

        Assert.Equal([cv, null], (await _app.Queue.GetAsync(Ct)).Select(c => c.Cv));
        Assert.All(await _app.Queue.GetAsync(Ct), c => Assert.Equal(PendingKind.SetCv, c.Kind));
    }
}
