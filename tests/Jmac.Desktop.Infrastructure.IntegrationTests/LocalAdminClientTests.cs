using System.Net;
using System.Text;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.LocalApi;
using Refit;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The requests the owner's client sends (the generated Refit client over a stub HTTP handler).</summary>
public sealed class LocalAdminClientTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Tickets_and_pairing_codes_are_always_asked_for_with_a_json_body()
    {
        // The API of 0.3.0 answers 404 to them without one.
        using var handler = new RecordingHandler("""{"ticket":"t","code":"ABCD2345","expiresAt":"2026-11-25T12:00:00Z"}""");
        using var http = new HttpClient(handler) { BaseAddress = new Uri("http://127.0.0.1:47820/") };
        var client = new LocalAdminClient(RestService.ForGenerated<ILocalAdminApi>(http, JmacApiSettings.Refit));

        Assert.Equal("t", (await client.CreateBrowserTicketAsync(Ct)).Ticket);
        Assert.Equal("ABCD2345", (await client.CreatePairingCodeAsync(Ct)).Code);

        Assert.Equal(["/api/v1/local/tickets", "/api/v1/local/pairing-codes"], handler.Requests.Select(request => request.Path));
        Assert.All(handler.Requests, request =>
        {
            Assert.Equal("application/json", request.ContentType);
            Assert.StartsWith("{", request.Body, StringComparison.Ordinal);
        });
    }

    private sealed class RecordingHandler(string answer) : HttpMessageHandler
    {
        public List<(string Path, string? ContentType, string Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? string.Empty : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!.AbsolutePath, request.Content?.Headers.ContentType?.MediaType, body));
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(answer, Encoding.UTF8, "application/json") };
        }
    }
}
