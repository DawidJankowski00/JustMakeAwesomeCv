using System.Net;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.SharedKernel.Results;

namespace Jmac.Api.IntegrationTests;

/// <summary>The CV an offer goes with: the chosen version, its label and its PDF in the offer's CV folder.</summary>
public sealed class OfferCvEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private readonly HttpClient _client = factory.CreateClientForNewUser();

    [Fact]
    public async Task Choosing_a_cv_keeps_its_version_and_label_and_changes_the_offers_etag()
    {
        var cv = await CreateCvAsync(_client, "Backend CV", "first");
        var offer = await CreateOfferAsync(_client);
        var before = (await _client.GetAsync(Uri($"/api/v1/offers/{offer.Id}"), Ct)).Headers.ETag;

        var chosen = await _client.PutJsonAsync($"/api/v1/offers/{offer.Id}/cv", new SetOfferCvRequest(cv.Id), before!.ToString());

        Assert.Equal(HttpStatusCode.OK, chosen.StatusCode);
        Assert.NotEqual(before, chosen.Headers.ETag);
        var details = await chosen.ReadJsonAsync<OfferDetails>();
        Assert.Equal((cv.VersionId, "Backend CV v1"), (details.SentCvVersionId, details.SentCvLabel));

        // The chosen version stays when the CV gets a new one; another version can be named.
        await _client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest("Renamed", Content("second")));
        var same = await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}");
        Assert.Equal((cv.VersionId, "Backend CV v1"), (same.SentCvVersionId, same.SentCvLabel));
        Assert.Equal("Renamed v2", (await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id))).SentCvLabel);
        Assert.Equal("Renamed v1", (await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id, 1))).SentCvLabel);

        // Editing the offer keeps it; clearing removes it.
        await _client.PutJsonAsync($"/api/v1/offers/{offer.Id}", new UpdateOfferRequest(null, "New title", "Acme"));
        Assert.Equal("Renamed v1", (await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).SentCvLabel);
        var cleared = await SetAsync(_client, offer.Id, new SetOfferCvRequest(null));
        Assert.Null(cleared.SentCvVersionId);
        Assert.Null(cleared.SentCvLabel);
    }

    [Fact]
    public async Task Lists_which_offers_go_with_which_cv_version()
    {
        var cv = await CreateCvAsync(_client, "Backend CV", "first");
        var deleted = await CreateCvAsync(_client, "Old CV", "x");
        var offer = await CreateOfferAsync(_client);
        var other = await CreateOfferAsync(_client);
        await CreateOfferAsync(_client);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));
        await SetAsync(_client, other.Id, new SetOfferCvRequest(deleted.Id));
        await _client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest("Renamed", Content("second")));
        (await _client.DeleteAsync(Uri($"/api/v1/cvs/{deleted.Id}"), Ct)).EnsureSuccessStatusCode();

        var use = Assert.Single(await _client.GetJsonAsync<List<OfferCvUse>>("/api/v1/offers/cv-uses"));

        Assert.Equal(new OfferCvUse(offer.Id, offer.Title, "Acme", cv.Id, 1), use);
        Assert.Empty(await factory.CreateClientForNewUser().GetJsonAsync<List<OfferCvUse>>("/api/v1/offers/cv-uses"));
    }

    [Fact]
    public async Task A_new_offer_can_come_with_a_cv()
    {
        var cv = await CreateCvAsync(_client, "Backend CV", "x");

        var created = await _client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Developer", "Acme", CvId: cv.Id));

        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var details = await created.ReadJsonAsync<OfferDetails>();
        Assert.Equal((cv.VersionId, "Backend CV v1"), (details.SentCvVersionId, details.SentCvLabel));
    }

    [Fact]
    public async Task Another_users_or_an_unknown_version_is_refused_and_saves_nothing()
    {
        var stranger = factory.CreateClientForNewUser();
        var foreign = await CreateCvAsync(stranger, "Secret CV", "x");
        var own = await CreateCvAsync(_client, "Mine", "x");
        var offer = await CreateOfferAsync(_client);

        foreach (var request in new[] { new SetOfferCvRequest(foreign.Id), new SetOfferCvRequest(Guid.NewGuid()), new SetOfferCvRequest(own.Id, 7) })
        {
            var refused = await _client.PutJsonAsync($"/api/v1/offers/{offer.Id}/cv", request);
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("cv_version_invalid", await refused.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        }

        var create = await _client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Never saved", "Acme", CvId: foreign.Id));
        Assert.Equal(HttpStatusCode.BadRequest, create.StatusCode);
        Assert.Null((await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).SentCvVersionId);
        Assert.DoesNotContain("Never saved", await _client.GetStringAsync(Uri("/api/v1/offers"), Ct), StringComparison.Ordinal);

        // Another user's offer is not there at all.
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PutJsonAsync($"/api/v1/offers/{offer.Id}/cv", new SetOfferCvRequest(foreign.Id))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync<object?>($"/api/v1/offers/{offer.Id}/cv/pdf", null)).StatusCode);
    }

    [Fact]
    public async Task A_stale_etag_and_a_version_without_its_cv_are_refused()
    {
        var cv = await CreateCvAsync(_client, "CV", "x");
        var offer = await CreateOfferAsync(_client);
        var stale = (await _client.GetAsync(Uri($"/api/v1/offers/{offer.Id}"), Ct)).Headers.ETag!.ToString();
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));

        var refused = await _client.PutJsonAsync($"/api/v1/offers/{offer.Id}/cv", new SetOfferCvRequest(null), stale);
        var invalid = await _client.PutJsonAsync($"/api/v1/offers/{offer.Id}/cv", new SetOfferCvRequest(null, 1));

        Assert.Equal(HttpStatusCode.PreconditionFailed, refused.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.NotNull((await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).SentCvVersionId);
    }

    [Fact]
    public async Task The_sync_feed_carries_the_chosen_cv()
    {
        var cv = await CreateCvAsync(_client, "Backend CV", "x");
        var offer = await CreateOfferAsync(_client);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));

        var feed = JsonDocument.Parse(await _client.GetStringAsync(Uri("/api/v1/sync/changes"), Ct)).RootElement;

        var data = feed.GetProperty("changes").EnumerateArray().Last(c => c.GetProperty("entity").GetString() == "offer").GetProperty("data");
        Assert.Equal("Backend CV v1", data.GetProperty("sentCvLabel").GetString());
        Assert.Equal(cv.VersionId, data.GetProperty("sentCvVersionId").GetGuid());
    }

    [Fact]
    public async Task The_pdf_goes_into_the_cv_folder_once_and_another_version_next_to_it()
    {
        var marker = Register("body one");
        var cv = await CreateCvAsync(_client, "Backend / CV: <1>", marker);
        var offer = await CreateOfferAsync(_client);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));

        var first = await AddPdfAsync(offer.Id);
        var again = await AddPdfAsync(offer.Id);

        Assert.Equal(first.Id, again.Id);
        Assert.Equal("Backend - CV- -1- v1.pdf", first.FileName);
        Assert.Equal(offer.Folders.Single(f => f.Kind == FolderKind.Cv).Id, first.FolderId);
        Assert.Equal(FileStatus.Available, first.Status);
        var link = await _client.GetJsonAsync<DownloadUrlResponse>($"/api/v1/files/{first.Id}/download-url");
        Assert.Equal("%PDF-1.7 body one", await factory.CreateClient().GetStringAsync(link.Url, Ct));

        // Another version: its own file, and the earlier one stays.
        var other = Register("body two");
        await _client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest(null, Content(other)));
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));
        await AddPdfAsync(offer.Id);

        Assert.Equal(["Backend - CV- -1- v1.pdf", "Backend - CV- -1- v2.pdf"], (await FilesAsync(offer.Id)).Select(f => f.FileName));
    }

    [Fact]
    public async Task Two_requests_at_once_add_one_file()
    {
        var cv = await CreateCvAsync(_client, "CV", Register("same"));
        var offer = await CreateOfferAsync(_client);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));

        var files = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => AddPdfAsync(offer.Id)));

        Assert.Single(files.Select(f => f.Id).Distinct());
        Assert.Single(await FilesAsync(offer.Id));
    }

    [Fact]
    public async Task A_taken_name_gets_a_number_and_a_missing_folder_is_made()
    {
        var offer = await CreateOfferAsync(_client);
        var folder = offer.Folders.Single(f => f.Kind == FolderKind.Cv);
        Assert.Equal(HttpStatusCode.NoContent, (await _client.DeleteAsync(Uri($"/api/v1/folders/{folder.Id}"), Ct)).StatusCode);
        var first = await CreateCvAsync(_client, "CV", Register("one"));
        var second = await CreateCvAsync(_client, "CV", Register("two"));
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(first.Id));
        await AddPdfAsync(offer.Id);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(second.Id));
        await AddPdfAsync(offer.Id);

        var files = await FilesAsync(offer.Id);

        Assert.Equal(["CV v1 (2).pdf", "CV v1.pdf"], files.Select(f => f.FileName).Order(StringComparer.Ordinal));
        var made = (await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).Folders.Single(f => f.Kind == FolderKind.Cv);
        Assert.Equal("CV", made.Name);
        Assert.All(files, f => Assert.Equal(made.Id, f.FolderId));
    }

    [Fact]
    public async Task Without_a_browser_the_choice_stays_and_the_pdf_is_made_later()
    {
        var marker = GeminiFake.NewMarker();
        var working = false;
        factory.PdfRenderer.Register(marker, (_, _) => Task.FromResult(working
            ? Result<byte[]>.Success(Encoding.ASCII.GetBytes("%PDF-1.7 later"))
            : Error.Unavailable("pdf_unavailable", "Not now.", TimeSpan.FromSeconds(30))));
        var cv = await CreateCvAsync(_client, "CV", marker);
        var offer = await CreateOfferAsync(_client);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));

        var failed = await _client.PostJsonAsync<object?>($"/api/v1/offers/{offer.Id}/cv/pdf", null);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, failed.StatusCode);
        Assert.Equal("CV v1", (await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).SentCvLabel);
        Assert.Empty(await FilesAsync(offer.Id));

        working = true;
        Assert.Equal("CV v1.pdf", (await AddPdfAsync(offer.Id)).FileName);
    }

    [Fact]
    public async Task An_offer_without_a_cv_or_with_a_deleted_one_has_no_pdf_to_make()
    {
        var cv = await CreateCvAsync(_client, "CV", "x");
        var offer = await CreateOfferAsync(_client);
        var none = await _client.PostJsonAsync<object?>($"/api/v1/offers/{offer.Id}/cv/pdf", null);
        await SetAsync(_client, offer.Id, new SetOfferCvRequest(cv.Id));
        await _client.DeleteAsync(Uri($"/api/v1/cvs/{cv.Id}"), Ct);
        var gone = await _client.PostJsonAsync<object?>($"/api/v1/offers/{offer.Id}/cv/pdf", null);

        Assert.Equal(HttpStatusCode.Conflict, none.StatusCode);
        Assert.Contains("offer_without_cv", await none.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.Conflict, gone.StatusCode);
        Assert.Contains("cv_version_gone", await gone.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        // What was sent is still known.
        Assert.Equal("CV v1", (await _client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).SentCvLabel);
    }

    private static Uri Uri(string path) => new(path, UriKind.Relative);

    private string Register(string body)
    {
        var marker = GeminiFake.NewMarker();
        factory.PdfRenderer.Register(marker, (_, _) => Task.FromResult(Result<byte[]>.Success(Encoding.ASCII.GetBytes($"%PDF-1.7 {body}"))));
        return marker;
    }

    private static JsonElement Content(string marker) =>
        JsonDocument.Parse($$"""{"settings":{"template":"ats","lang":"pl"},"personal":{"fullName":"{{marker}}"},"summary":"x","experience":[]}""").RootElement;

    private static async Task<CvResponse> CreateCvAsync(HttpClient client, string name, string marker) =>
        await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest(name, Content(marker)))).ReadJsonAsync<CvResponse>();

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client) =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, $"Developer {Guid.NewGuid():N}", "Acme"))).ReadJsonAsync<OfferDetails>();

    private static async Task<OfferDetails> SetAsync(HttpClient client, Guid offerId, SetOfferCvRequest request)
    {
        var response = await client.PutJsonAsync($"/api/v1/offers/{offerId}/cv", request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return await response.ReadJsonAsync<OfferDetails>();
    }

    private async Task<FileResponse> AddPdfAsync(Guid offerId)
    {
        var response = await _client.PostJsonAsync<object?>($"/api/v1/offers/{offerId}/cv/pdf", null);
        Assert.True(response.StatusCode == HttpStatusCode.OK, await response.Content.ReadAsStringAsync(Ct));
        return await response.ReadJsonAsync<FileResponse>();
    }

    private Task<List<FileResponse>> FilesAsync(Guid offerId) => _client.GetJsonAsync<List<FileResponse>>($"/api/v1/offers/{offerId}/files");
}
