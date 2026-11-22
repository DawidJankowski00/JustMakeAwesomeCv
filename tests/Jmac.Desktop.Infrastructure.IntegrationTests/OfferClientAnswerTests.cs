using System.Net;
using System.Text;
using Jmac.Desktop.Core.Offers;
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
        var api = RestService.ForGenerated<IOffersApi>(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, JmacApiSettings.Refit);
        return (new OfferClient(api), handler);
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
    public async Task Reports_a_server_error_as_an_unavailable_server(HttpStatusCode status)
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

    private static NewOffer NewOffer() => new(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied);

    /// <summary>Answers every request with <c>answer(request, call number)</c>.</summary>
    private sealed class StubHandler(Func<HttpRequestMessage, int, HttpResponseMessage> answer) : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = answer(request, ++Calls);
            response.RequestMessage = request;
            return Task.FromResult(response);
        }
    }
}
