using System.Net;
using System.Text;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The match of an offer read from the API's tailoring answer (the generated Refit client over a stub handler).</summary>
public sealed class MatchClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static (MatchClient Client, List<HttpRequestMessage> Requests) Client(HttpStatusCode status, string json)
    {
        var requests = new List<HttpRequestMessage>();
        var handler = new Stub((request) =>
        {
            requests.Add(request);
            return new HttpResponseMessage(status) { Content = new StringContent(json, Encoding.UTF8, "application/json"), RequestMessage = request };
        });
        var api = RestService.ForGenerated<IAiApi>(new HttpClient(handler) { BaseAddress = new Uri("https://api.test/") }, JmacApiSettings.Refit);
        return (new MatchClient(api), requests);
    }

    [Fact]
    public async Task Reads_the_score_and_what_matches_from_the_tailoring_answer()
    {
        var offerId = Guid.NewGuid();
        const string answer = """
            {"offerId":"00000000-0000-0000-0000-000000000001","baseCvId":null,"language":"pl",
             "match":{"score":74,"matched":["C#","SQL"],"missing":["Kafka"],"niceToHaveMissing":["GCP"]},
             "selection":{"summary":null,"skillGroups":[],"experiences":[],"projects":[],"certificateIds":[]},
             "content":{"personal":{}},"warnings":[],"source":"Gemini"}
            """;
        var (client, requests) = Client(HttpStatusCode.OK, answer);

        var match = await client.MatchAsync(offerId, Ct);

        Assert.Equal(74, match.Score);
        Assert.Equal(["C#", "SQL"], match.Matched);
        Assert.Equal(["Kafka", "GCP"], match.Missing);
        Assert.Equal($"/api/v1/ai/offers/{offerId}/tailor-cv", requests.Single().RequestUri!.AbsolutePath);
    }

    [Theory]
    [InlineData(HttpStatusCode.TooManyRequests, typeof(ApiUnavailableException))]
    [InlineData(HttpStatusCode.ServiceUnavailable, typeof(ApiUnavailableException))]
    [InlineData(HttpStatusCode.UnprocessableEntity, typeof(ApiRejectedException))]
    public async Task Says_try_later_for_the_ais_limit_and_refused_for_a_profile_that_cannot_match(HttpStatusCode status, Type failure)
    {
        var (client, _) = Client(status, """{"code":"x"}""");

        var thrown = await Assert.ThrowsAnyAsync<Exception>(() => client.MatchAsync(Guid.NewGuid(), Ct));

        Assert.IsType(failure, thrown);
    }

    private sealed class Stub(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(answer(request));
    }
}
