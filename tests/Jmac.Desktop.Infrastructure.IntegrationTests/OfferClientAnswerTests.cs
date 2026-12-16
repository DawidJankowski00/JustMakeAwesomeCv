using System.Net;
using System.Text;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The offers client against answers the real API does not give on purpose (a broken cursor, server errors,
/// refusals): the generated Refit client over a stub HTTP handler.
/// </summary>
public sealed class OfferClientAnswerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (OfferClient Client, StubHandler Handler) Client(Func<HttpRequestMessage, int, HttpResponseMessage> answer)
    {
        var handler = new StubHandler(answer);
        var http = new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") };
        var client = new OfferClient(
            RestService.ForGenerated<IOffersApi>(http, JmacApiSettings.Refit), RestService.ForGenerated<IOfferCvPdfApi>(http, JmacApiSettings.Refit));
        return (client, handler);
    }

    private static HttpResponseMessage Json(HttpStatusCode status, string json) =>
        new(status) { Content = new StringContent(json, Encoding.UTF8, status == HttpStatusCode.OK ? "application/json" : "application/problem+json") };

    private static string Page(string? next) =>
        $$"""{"items":[{"id":"{{Guid.CreateVersion7()}}","title":"T","company":"C","location":null,"workMode":"Remote","source":"Manual","sourceUrl":null,"stage":"Applied","appliedAt":null,"salaryMin":null,"salaryMax":null,"salaryCurrency":null,"salaryPeriod":null,"rating":null,"cvLanguage":null,"createdAt":"2026-11-01T10:00:00Z","updatedAt":"2026-11-01T10:00:00Z"}],"nextCursor":{{(next is null ? "null" : $"\"{next}\"")}}}""";

    [Fact]
    public async Task Stops_paging_at_a_repeated_cursor()
    {
        var (client, handler) = Client((_, _) => Json(HttpStatusCode.OK, Page("same")));

        var offers = await client.GetOffersAsync(Ct);

        Assert.Equal(2, handler.Calls);
        Assert.Equal(2, offers.Count);
    }

    [Fact]
    public async Task Stops_paging_at_an_empty_cursor()
    {
        var (client, handler) = Client((_, _) => Json(HttpStatusCode.OK, Page(string.Empty)));

        Assert.Single(await client.GetOffersAsync(Ct));
        Assert.Equal(1, handler.Calls);
    }

    [Fact]
    public async Task Stops_paging_after_the_page_limit()
    {
        var (client, handler) = Client((_, call) => Json(HttpStatusCode.OK, Page($"c{call}")));

        var offers = await client.GetOffersAsync(Ct);

        Assert.Equal(OfferClient.MaxPages, handler.Calls);
        Assert.Equal(OfferClient.MaxPages, offers.Count);
    }

    [Theory]
    [InlineData(HttpStatusCode.InternalServerError)]
    [InlineData(HttpStatusCode.NotImplemented)]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.RequestTimeout)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Reports_a_server_error_or_a_request_to_try_later_as_an_unavailable_server(HttpStatusCode status)
    {
        var (client, _) = Client((_, _) => Json(status, """{"code":"unexpected"}"""));

        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.GetStagesAsync(Ct));
        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.CreateAsync(NewOffer(), Guid.CreateVersion7(), Ct));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "validation_failed")]
    [InlineData(HttpStatusCode.UnprocessableEntity, "idempotency_key_reused")]
    [InlineData(HttpStatusCode.Conflict, "offer_id_taken")]
    public async Task Reports_other_refusals_with_the_apis_code(HttpStatusCode status, string code)
    {
        var (client, _) = Client((_, _) => Json(status, $$"""{"status":{{(int)status}},"code":"{{code}}"}"""));

        var create = await Assert.ThrowsAsync<ApiRejectedException>(() => client.CreateAsync(NewOffer(), Guid.CreateVersion7(), Ct));
        var list = await Assert.ThrowsAsync<ApiRejectedException>(() => client.GetOffersAsync(Ct));

        Assert.Equal(code, create.Code);
        Assert.Equal(code, list.Code);
    }

    [Fact]
    public async Task Reports_a_retry_of_a_request_still_being_processed_as_an_unavailable_server()
    {
        var (client, _) = Client((_, _) => Json(HttpStatusCode.Conflict, """{"code":"idempotency_request_in_progress"}"""));

        await Assert.ThrowsAsync<ApiUnavailableException>(() => client.CreateAsync(NewOffer(), Guid.CreateVersion7(), Ct));
    }

    [Theory]
    [InlineData("null")]
    [InlineData("\"not an offer\"")]
    public async Task Never_takes_a_changed_offer_without_its_data_as_deleted(string data)
    {
        var page = $$$"""{"changes":[{"entity":"offer","id":"{{{Guid.CreateVersion7()}}}","rowVersion":5,"deleted":false,"data":{{{data}}}}],"token":"t","hasMore":false}""";
        var handler = new StubHandler((_, _) => Json(HttpStatusCode.OK, page));
        var feed = new SyncFeed(RestService.ForGenerated<ISyncApi>(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, JmacApiSettings.Refit));

        await Assert.ThrowsAsync<ApiUnavailableException>(() => feed.GetChangesAsync(null, Ct));
    }

    [Fact]
    public async Task Reads_offers_from_the_change_feed_with_the_apis_etag()
    {
        var id = Guid.CreateVersion7();
        var deleted = Guid.CreateVersion7();
        var offer = $$$"""{"id":"{{{id}}}","title":"T","company":"C","location":null,"workMode":"Remote","source":"Manual","sourceUrl":null,"stage":"HrContact","appliedAt":null,"salaryMin":null,"salaryMax":null,"salaryCurrency":null,"salaryPeriod":null,"rating":null,"cvLanguage":null,"createdAt":"2026-11-01T10:00:00Z","updatedAt":"2026-11-01T10:00:00Z","contractTypes":null,"seniority":null,"descriptionText":"Opis","applyUrl":null,"expiresAt":null,"notes":null}""";
        var page = $$$"""{"changes":[{"entity":"offer","id":"{{{id}}}","rowVersion":2010,"deleted":false,"data":{{{offer}}}},{"entity":"folder","id":"{{{Guid.CreateVersion7()}}}","rowVersion":2011,"deleted":false,"data":{}},{"entity":"offer","id":"{{{deleted}}}","rowVersion":2012,"deleted":true,"data":null}],"token":"AAAH3A","hasMore":true}""";
        var handler = new StubHandler((_, _) => Json(HttpStatusCode.OK, page));
        var feed = new SyncFeed(RestService.ForGenerated<ISyncApi>(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, JmacApiSettings.Refit));

        var changes = await feed.GetChangesAsync("AAAH2A", Ct);

        Assert.Equal("/api/v1/sync/changes?since=AAAH2A&limit=500", handler.Requests.Single().PathAndQuery);
        Assert.Equal("AAAH3A", changes.Token);
        Assert.True(changes.HasMore);
        Assert.Equal([id, deleted], changes.Offers.Select(o => o.Id));
        Assert.Equal(StageId.HrContact, changes.Offers[0].Offer?.Summary.Stage);
        Assert.Equal("Opis", changes.Offers[0].Offer?.DescriptionText);
        Assert.Equal("\"00000000000007da\"", changes.Offers[0].Offer?.ETag);
        Assert.True(changes.Offers[1].Deleted);
    }

    [Fact]
    public async Task Reports_a_refused_sync_token()
    {
        var handler = new StubHandler((_, _) => Json(HttpStatusCode.BadRequest, """{"code":"sync_token_invalid"}"""));
        var feed = new SyncFeed(RestService.ForGenerated<ISyncApi>(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, JmacApiSettings.Refit));

        var refused = await Assert.ThrowsAsync<ApiRejectedException>(() => feed.GetChangesAsync("broken", Ct));

        Assert.Equal("sync_token_invalid", refused.Code);
    }

    [Fact]
    public async Task Never_changes_a_stage_without_the_version_it_is_based_on()
    {
        var (client, handler) = Client((_, _) => Json(HttpStatusCode.OK, "{}"));

        await Assert.ThrowsAsync<ArgumentException>(() => client.ChangeStageAsync(Guid.CreateVersion7(), StageId.Rejected, " ", Ct));

        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Names_the_saved_offer_of_a_refused_duplicate()
    {
        var existing = Guid.CreateVersion7();
        var (client, _) = Client((_, _) => Json(HttpStatusCode.Conflict, $$"""{"code":"offer_duplicate","existingOfferId":"{{existing}}","stage":"Applied"}"""));

        var duplicate = await Assert.ThrowsAsync<DuplicateOfferException>(() => client.CreateAsync(NewOffer(), Guid.CreateVersion7(), Ct));

        Assert.Equal(existing, duplicate.ExistingOfferId);
    }

    [Fact]
    public async Task Reads_the_stages_an_offer_went_through()
    {
        var id = Guid.CreateVersion7();
        var (client, handler) = Client((_, _) => Json(HttpStatusCode.OK,
            $$"""[{"id":"{{Guid.CreateVersion7()}}","fromStage":null,"toStage":"Saved","changedAt":"2026-11-01T10:00:00Z","note":null,"source":"Web"},{"id":"{{Guid.CreateVersion7()}}","fromStage":"Saved","toStage":"Applied","changedAt":"2026-11-02T10:00:00Z","note":"By e-mail","source":"Desktop"}]"""));

        var history = await client.GetHistoryAsync(id, Ct);

        Assert.Equal($"/api/v1/offers/{id}/timeline", handler.Requests.Single().AbsolutePath);
        Assert.Equal([(null, StageId.Saved, null), (StageId.Saved, StageId.Applied, "By e-mail")], history.Select(h => (h.From, h.To, h.Note)));
    }

    private static NewOffer NewOffer() => new(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied);

    /// <summary>Answers every request with <c>answer(request, call number)</c>.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        public List<Uri> Requests { get; } = [];

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            Requests.Add(request.RequestUri!);
            var response = answer(request, ++Calls);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
