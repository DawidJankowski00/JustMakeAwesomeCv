using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.Extensions.DependencyInjection;
using WireMock.Server;

namespace Jmac.PdfRenderer.IntegrationTests;

/// <summary>The renderer end to end: CVMaker JSON in, an A4 PDF out, from headless Chromium.</summary>
public sealed partial class RenderEndpointTests(RendererFactory factory) : IClassFixture<RendererFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static JsonObject Sample() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json")))!.AsObject();

    private Task<HttpResponseMessage> RenderAsync(string document) =>
        factory.CreateClient().PostAsync(
            new Uri("/render", UriKind.Relative),
            new StringContent(document, Encoding.UTF8, new MediaTypeHeaderValue("application/json")),
            Ct);

    [Fact]
    public async Task Prints_a_cv_document_to_an_A4_pdf_with_its_pages()
    {
        var response = await RenderAsync(Sample().ToJsonString());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/pdf", response.Content.Headers.ContentType?.MediaType);
        var pdf = await response.Content.ReadAsByteArrayAsync(Ct);
        var text = Encoding.Latin1.GetString(pdf);
        Assert.StartsWith("%PDF-", text, StringComparison.Ordinal);

        var pages = int.Parse(Assert.Single(response.Headers.GetValues("X-Page-Count")), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(pages, 1, 3);
        Assert.Equal(pages, PageObject().Count(text));
        // A4 in points (595 x 842), every page.
        Assert.All(MediaBox().Matches(text), box =>
        {
            Assert.Equal(595, Math.Round(double.Parse(box.Groups["w"].Value, System.Globalization.CultureInfo.InvariantCulture)));
            Assert.Equal(842, Math.Round(double.Parse(box.Groups["h"].Value, System.Globalization.CultureInfo.InvariantCulture)));
        });
    }

    [Fact]
    public async Task Keeps_the_fit_to_one_page_setting_of_the_cv()
    {
        var long_ = Sample();
        var experience = long_["experience"]!.AsArray();
        for (var i = 0; i < 2; i++)
        {
            experience.Add(experience[0]!.DeepClone());
        }

        var unfitted = await RenderAsync(long_.ToJsonString());
        long_["settings"]!["fit"] = 1;
        var fitted = await RenderAsync(long_.ToJsonString());

        Assert.True(int.Parse(unfitted.Headers.GetValues("X-Page-Count").Single(), System.Globalization.CultureInfo.InvariantCulture) > 1);
        Assert.Equal("1", fitted.Headers.GetValues("X-Page-Count").Single());
    }

    [Fact]
    public async Task Never_lets_a_document_reach_the_network()
    {
        using var tracker = WireMockServer.Start();
        var document = Sample();
        document["personal"]!["photo"] = $"{tracker.Url}/photo.png";
        document["personal"]!["website"] = $"{tracker.Url}/site";
        document["summary"] = $"<img src=\"{tracker.Url}/pixel.gif\"><script>fetch('{tracker.Url}/script')</script>";
        document["settings"]!["accent"] = $"url({tracker.Url}/accent)";

        var response = await RenderAsync(document.ToJsonString());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Empty(tracker.LogEntries);
    }

    [Theory]
    [InlineData("{\"experience\": \"not a list\"}")]
    [InlineData("[1, 2]")]
    [InlineData("{ not json")]
    public async Task Refuses_what_is_not_a_cv_document(string document)
    {
        var response = await RenderAsync(document);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
    }

    [Fact]
    public async Task Refuses_a_document_over_the_size_limit()
    {
        var document = Sample();
        document["summary"] = new string('x', 2_100_000);

        var response = await RenderAsync(document.ToJsonString());

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }

    [Fact]
    public async Task Stops_reading_a_body_without_a_length_at_the_size_limit()
    {
        // A chunked body has no Content-Length to check first. This one never ends, and reading far past
        // the limit fails. (The in-memory test server buffers request bodies itself, so the reader is
        // tested directly.)
        await using var body = new EndlessBody(failAfterBytes: 3_000_000);

        Assert.Null(await RequestDocument.ReadAsync(body, 2_000_000, Ct));
        Assert.InRange(body.Position, 2_000_000, 2_100_000);
    }

    [Fact]
    public async Task Reads_a_body_within_the_limit_as_text()
    {
        await using var body = new MemoryStream(Encoding.UTF8.GetBytes("{\"summary\":\"Zażółć gęślą jaźń\"}"));

        Assert.Equal("{\"summary\":\"Zażółć gęślą jaźń\"}", await RequestDocument.ReadAsync(body, 1000, Ct));
    }

    [Theory]
    [InlineData("https://render.invalid/render.html", true)]
    [InlineData("https://render.invalid/render.html?mode=document", true)]
    [InlineData("https://render.invalid/../render.html", true)]
    [InlineData("https://render.invalid/%2e%2e/%2e%2e/secret.txt", false)]
    [InlineData("https://render.invalid/..%5c..%5csecret.txt", false)]
    [InlineData("https://render.invalid/missing.js", false)]
    [InlineData("https://example.com/render.html", false)]
    [InlineData("https://render.invalid.example.com/render.html", false)]
    [InlineData("file:///etc/passwd", false)]
    public void Serves_only_files_of_the_built_web_app(string url, bool served)
    {
        var browser = factory.Services.GetRequiredService<PdfBrowser>();

        var file = browser.PageFile(url);

        Assert.Equal(served, file is not null);
        if (file is not null)
        {
            Assert.StartsWith(Path.GetFullPath(RendererFactory.PagesPath), file, StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Is_ready_when_the_render_page_is_built()
    {
        var response = await factory.CreateClient().GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [GeneratedRegex(@"/Type\s*/Page(?!s)")]
    private static partial Regex PageObject();

    [GeneratedRegex(@"/MediaBox\s*\[\s*0\s+0\s+(?<w>[\d.]+)\s+(?<h>[\d.]+)\s*\]")]
    private static partial Regex MediaBox();
}
