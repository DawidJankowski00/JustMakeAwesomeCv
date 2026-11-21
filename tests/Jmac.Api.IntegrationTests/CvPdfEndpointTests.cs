using System.Net;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Features;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Jmac.Api.IntegrationTests;

/// <summary>Server-side PDFs of CV versions: the API sends the version to the renderer (faked here), keeps the PDF and hands out a short-lived link.</summary>
public sealed class CvPdfEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private WireMockServer Renderer => factory.PdfRenderer;

    private static JsonElement Content(string marker) =>
        JsonDocument.Parse($$"""{"settings":{"template":"ats","lang":"pl"},"personal":{"fullName":"{{marker}}"},"summary":"Podsumowanie.","experience":[]}""").RootElement;

    private static byte[] Pdf(string marker) => Encoding.ASCII.GetBytes($"%PDF-1.7 {marker}");

    /// <summary>The renderer answers documents containing <paramref name="marker"/>.</summary>
    private void Answer(string marker, int status = 200, string? body = null) =>
        Renderer.Given(Request.Create().UsingPost().WithPath("/render").WithBody(new WildcardMatcher($"*{marker}*")))
            .RespondWith(status == 200
                ? Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/pdf").WithBody(Pdf(body ?? marker))
                : Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/problem+json").WithBody("{}"));

    private int RenderCalls(string marker) =>
        Renderer.LogEntries.Count(entry => entry.RequestMessage?.Body?.Contains(marker, StringComparison.Ordinal) == true);

    private static async Task<CvResponse> CreateCvAsync(HttpClient client, string marker) =>
        await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Moje CV", Content(marker)))).ReadJsonAsync<CvResponse>();

    [Fact]
    public async Task Prints_a_version_once_and_hands_out_links_to_the_kept_pdf()
    {
        var client = factory.CreateClientForNewUser();
        var marker = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(client, marker);
        Answer(marker);

        var first = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);
        var second = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.OK, second.StatusCode);
        Assert.Equal(1, RenderCalls(marker));

        // The renderer got the version's content (the CVMaker document).
        var sent = JsonDocument.Parse(Renderer.LogEntries.Single(e => e.RequestMessage?.Body?.Contains(marker, StringComparison.Ordinal) == true).RequestMessage!.Body!).RootElement;
        Assert.Equal(marker, sent.GetProperty("personal").GetProperty("fullName").GetString());
        Assert.Equal("ats", sent.GetProperty("settings").GetProperty("template").GetString());

        var link = await second.ReadJsonAsync<CvPdfResponse>();
        Assert.True(link.ExpiresAt > DateTimeOffset.UtcNow);
        using var storage = new HttpClient();
        var download = await storage.GetAsync(link.Url, Ct);
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal("application/pdf", download.Content.Headers.ContentType?.MediaType);
        Assert.Equal(Pdf(marker), await download.Content.ReadAsByteArrayAsync(Ct));
        Assert.Contains("Moje%20CV%20v1.pdf", download.Content.Headers.ContentDisposition?.ToString() ?? string.Empty, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Two_requests_at_the_same_time_both_get_the_pdf()
    {
        var client = factory.CreateClientForNewUser();
        var marker = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(client, marker);
        // A slow renderer, so both requests find no PDF yet and both print it.
        Renderer.Given(Request.Create().UsingPost().WithPath("/render").WithBody(new WildcardMatcher($"*{marker}*")))
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/pdf").WithBody(Pdf(marker)).WithDelay(TimeSpan.FromMilliseconds(500)));

        var responses = await Task.WhenAll(
            client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null),
            client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.OK, response.StatusCode));
        Assert.Equal(2, RenderCalls(marker));
        using var storage = new HttpClient();
        foreach (var response in responses)
        {
            Assert.Equal(Pdf(marker), await storage.GetByteArrayAsync((await response.ReadJsonAsync<CvPdfResponse>()).Url, Ct));
        }

        // Recorded once: the next request uses the stored PDF.
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null)).StatusCode);
        Assert.Equal(2, RenderCalls(marker));
    }

    [Fact]
    public async Task Each_version_gets_its_own_pdf()
    {
        var client = factory.CreateClientForNewUser();
        var first = GeminiFake.NewMarker();
        var second = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(client, first);
        (await client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest(null, Content(second)))).EnsureSuccessStatusCode();
        Answer(first);
        Answer(second);

        var v1 = await (await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null)).ReadJsonAsync<CvPdfResponse>();
        var v2 = await (await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/2/pdf", null)).ReadJsonAsync<CvPdfResponse>();

        using var storage = new HttpClient();
        Assert.Equal(Pdf(first), await storage.GetByteArrayAsync(v1.Url, Ct));
        Assert.Equal(Pdf(second), await storage.GetByteArrayAsync(v2.Url, Ct));
    }

    [Fact]
    public async Task Another_user_cannot_print_my_cv()
    {
        var marker = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(factory.CreateClientForNewUser(), marker);
        Answer(marker);

        var response = await factory.CreateClientForNewUser().PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal(0, RenderCalls(marker));
    }

    [Fact]
    public async Task Answers_not_found_for_a_version_that_does_not_exist()
    {
        var client = factory.CreateClientForNewUser();
        var cv = await CreateCvAsync(client, GeminiFake.NewMarker());

        var response = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/7/pdf", null);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("cv_not_found", (await response.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Says_when_the_renderer_is_unavailable_and_tries_again_next_time()
    {
        var client = factory.CreateClientForNewUser();
        var marker = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(client, marker);
        Answer(marker, status: 500);

        var response = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var (code, body) = await response.ReadProblemAsync();
        Assert.Equal("pdf_unavailable", code);
        Assert.Equal(30, body.GetProperty("retryAfter").GetInt32());

        var calls = RenderCalls(marker);
        Answer(marker);
        Assert.Equal(HttpStatusCode.OK, (await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null)).StatusCode);
        Assert.Equal(calls + 1, RenderCalls(marker));
    }

    [Fact]
    public async Task Says_when_the_content_cannot_be_printed()
    {
        var client = factory.CreateClientForNewUser();
        var marker = GeminiFake.NewMarker();
        var cv = await CreateCvAsync(client, marker);
        Answer(marker, status: 422);

        var response = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("cv_content_unprintable", (await response.ReadProblemAsync()).Code);
    }
}
