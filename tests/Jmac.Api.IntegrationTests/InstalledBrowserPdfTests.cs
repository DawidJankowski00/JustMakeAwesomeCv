using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Pdf;
using Jmac.Modules.Cv.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WireMock.Server;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// PDFs printed with the browser installed on this computer (Edge, else Chrome) through the DevTools protocol,
/// with the web app's real render page. Skipped where no such browser or no built web app exists.
/// </summary>
public sealed class InstalledBrowserPdfTests(ApiFactory factory) : IAsyncDisposable
{
    private static readonly string? Pages = FindPages();
    private readonly List<InstalledBrowserPdfRenderer> _renderers = [];
    private readonly List<string> _folders = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask DisposeAsync()
    {
        foreach (var renderer in _renderers)
        {
            await renderer.DisposeAsync();
        }

        foreach (var folder in _folders)
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>The built web app (<c>apps/web/dist</c>, made by <c>pnpm turbo run build</c>) above the test output.</summary>
    private static string? FindPages()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            var dist = Path.Combine(directory.FullName, "apps", "web", "dist");
            if (File.Exists(Path.Combine(dist, "render.html")))
            {
                return dist;
            }
        }

        return null;
    }

    private InstalledBrowserPdfRenderer Renderer(InstalledBrowserPdfOptions options)
    {
        // The first start of a browser on a busy machine (a CI runner) can take longer than the app allows.
        options.StartTimeoutSeconds = 60;
        var renderer = new InstalledBrowserPdfRenderer(
            Options.Create(options),
            new ConfigurationBuilder().Build(),
            new HostingEnvironment { ContentRootPath = AppContext.BaseDirectory },
            NullLogger<InstalledBrowserPdfRenderer>.Instance);
        _renderers.Add(renderer);
        return renderer;
    }

    private InstalledBrowserPdfRenderer Renderer(string? pages = null) =>
        Renderer(new InstalledBrowserPdfOptions { PagesPath = pages ?? Pages, RenderTimeoutSeconds = 60 });

    private void SkipWithoutBrowser()
    {
        Assert.SkipWhen(Pages is null, "Build the web app first (pnpm turbo run build): apps/web/dist/render.html is missing.");
        Assert.SkipWhen(Renderer().FindBrowser() is null, "Neither Microsoft Edge nor Google Chrome is installed here.");
    }

    private static JsonObject Sample() =>
        JsonNode.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json")))!.AsObject();

    private static int PageCount(byte[] pdf) =>
        System.Text.RegularExpressions.Regex.Count(Encoding.Latin1.GetString(pdf), @"/Type\s*/Page[^s]");

    [Fact]
    public async Task Prints_a_cv_as_an_a4_pdf()
    {
        SkipWithoutBrowser();

        var result = await Renderer().RenderAsync(Sample().ToJsonString(), Ct);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        var text = Encoding.Latin1.GetString(result.Value);
        Assert.StartsWith("%PDF", text, StringComparison.Ordinal);
        // A4 is 595.28 x 841.89 points; browsers round it a little.
        Assert.Matches(@"/MediaBox\s*\[\s*0\s+0\s+59[45](\.\d+)?\s+84[12](\.\d+)?\s*\]", text);
        Assert.True(PageCount(result.Value) >= 1);
    }

    [Fact]
    public async Task Never_lets_a_document_reach_the_network()
    {
        SkipWithoutBrowser();
        using var tracker = WireMockServer.Start();
        var document = Sample();
        document["personal"]!["photo"] = $"{tracker.Url}/photo.png";
        document["personal"]!["website"] = $"{tracker.Url}/site";
        document["summary"] = $"<img src=\"{tracker.Url}/pixel.gif\"><script>fetch('{tracker.Url}/script')</script>";
        document["settings"]!["accent"] = $"url({tracker.Url}/accent)";

        var result = await Renderer().RenderAsync(document.ToJsonString(), Ct);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        Assert.Empty(tracker.LogEntries);
    }

    [Fact]
    public async Task Refuses_every_request_of_the_page_itself_that_leaves_the_web_app()
    {
        SkipWithoutBrowser();
        using var tracker = WireMockServer.Start();
        // A render page that tries to reach the network itself (an IP address, so only the interception can stop it).
        var pages = Directory.CreateTempSubdirectory("jmac-leaky-page-").FullName;
        _folders.Add(pages);
        await File.WriteAllTextAsync(
            Path.Combine(pages, "render.html"),
            $$"""
            <!doctype html><body><p>CV</p><script>
            window.jmacRenderDocument = async () => {
              try { await fetch('{{tracker.Url}}/fetch'); } catch { }
              await new Promise(done => { const image = new Image(); image.onload = image.onerror = done; image.src = '{{tracker.Url}}/image.png'; });
              return 1;
            };
            </script></body>
            """,
            Ct);

        var result = await Renderer(pages).RenderAsync("{}", Ct);

        Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
        Assert.Empty(tracker.LogEntries);
    }

    [Theory]
    [InlineData("{\"experience\": \"not a list\"}")]
    [InlineData("[1, 2]")]
    [InlineData("{ not json")]
    public async Task Refuses_what_is_not_a_cv_document(string document)
    {
        SkipWithoutBrowser();

        var result = await Renderer().RenderAsync(document, Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("cv_content_unprintable", result.Error.Code);
    }

    [Fact]
    public async Task Stops_a_hanging_page_at_the_time_limit_and_prints_the_next_document()
    {
        SkipWithoutBrowser();
        var hanging = Directory.CreateTempSubdirectory("jmac-hanging-page-").FullName;
        _folders.Add(hanging);
        await File.WriteAllTextAsync(
            Path.Combine(hanging, "render.html"),
            "<!doctype html><body><script>window.jmacRenderDocument = () => { for (;;) {} };</script></body>",
            Ct);
        var options = new InstalledBrowserPdfOptions { PagesPath = Pages, RenderTimeoutSeconds = 60, MaxConcurrency = 1 };
        var renderer = Renderer(options);

        // The browser runs already, so the time limit below ends a hanging page, not a slow start.
        var warm = await renderer.RenderAsync(Sample().ToJsonString(), Ct);
        Assert.True(warm.IsSuccess, warm.IsSuccess ? null : warm.Error.Code);

        options.PagesPath = hanging;
        options.RenderTimeoutSeconds = 5;
        var clock = Stopwatch.StartNew();
        var stuck = await renderer.RenderAsync(Sample().ToJsonString(), Ct);

        Assert.False(stuck.IsSuccess);
        Assert.Equal("pdf_unavailable", stuck.Error.Code);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(20), $"Took {clock.Elapsed}.");
        Assert.False(renderer.BrowserRunning, "The browser with the hanging page was still running.");

        // The same renderer (its only slot, a fresh browser) prints the real page afterwards.
        options.PagesPath = Pages;
        options.RenderTimeoutSeconds = 60;
        var next = await renderer.RenderAsync(Sample().ToJsonString(), Ct);
        Assert.True(next.IsSuccess, next.IsSuccess ? null : next.Error.Code);
    }

    [Fact]
    public async Task An_idle_browser_is_closed_and_the_next_document_starts_a_new_one()
    {
        SkipWithoutBrowser();
        var renderer = Renderer(new InstalledBrowserPdfOptions { PagesPath = Pages, RenderTimeoutSeconds = 60, IdleSeconds = 1 });

        Assert.True((await renderer.RenderAsync(Sample().ToJsonString(), Ct)).IsSuccess);
        var clock = Stopwatch.StartNew();
        while (renderer.BrowserRunning && clock.Elapsed < TimeSpan.FromSeconds(15))
        {
            await Task.Delay(100, Ct);
        }

        Assert.False(renderer.BrowserRunning, "The browser was still running after the idle time.");
        Assert.True((await renderer.RenderAsync(Sample().ToJsonString(), Ct)).IsSuccess);
    }

    [Fact]
    public async Task Disposing_while_the_idle_timer_waits_leaves_nothing_running_and_throws_nothing()
    {
        SkipWithoutBrowser();
        var renderer = Renderer(new InstalledBrowserPdfOptions { PagesPath = Pages, RenderTimeoutSeconds = 60, IdleSeconds = 1 });
        Assert.True((await renderer.RenderAsync(Sample().ToJsonString(), Ct)).IsSuccess);

        await renderer.DisposeAsync();
        // Past the idle time: a timer callback after the dispose would end the test process if it threw.
        await Task.Delay(TimeSpan.FromSeconds(2.5), Ct);

        Assert.False(renderer.BrowserRunning);
    }

    [Fact]
    public async Task Prints_also_when_windows_gives_the_app_a_compatibility_layer()
    {
        SkipWithoutBrowser();
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Compatibility layers exist only on Windows.");
        const string Layer = "__COMPAT_LAYER";
        var before = Environment.GetEnvironmentVariable(Layer);
        Environment.SetEnvironmentVariable(Layer, "DetectorsAppHealth");
        try
        {
            var renderer = Renderer();

            var result = await renderer.RenderAsync(Sample().ToJsonString(), Ct);

            Assert.True(result.IsSuccess, result.IsSuccess ? null : result.Error.Code);
            var profile = renderer.BrowserProfile;
            Assert.True(Directory.Exists(profile));
            await renderer.DisposeAsync();
            Assert.False(Directory.Exists(profile), "The browser's profile folder was left (is the browser still running?).");
        }
        finally
        {
            Environment.SetEnvironmentVariable(Layer, before);
        }
    }

    [Fact]
    public async Task A_browser_that_hands_over_to_another_process_is_not_left_running()
    {
        SkipWithoutBrowser();
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Uses the Windows command line.");
        var folder = Directory.CreateTempSubdirectory("jmac-handing-over-").FullName;
        _folders.Add(folder);
        var launcher = Path.Combine(folder, "browser.cmd");
        var arguments = Path.Combine(folder, "arguments.txt");

        // Starts the real browser as another process and ends with code 0, as Edge does when it starts itself again.
        await File.WriteAllTextAsync(
            launcher,
            $"@echo off\r\n>\"{arguments}\" echo %*\r\nstart \"\" \"{Renderer().FindBrowser()}\" %*\r\nexit 0\r\n",
            Ct);

        var result = await Renderer(new InstalledBrowserPdfOptions { PagesPath = Pages, BrowserPath = launcher, RenderTimeoutSeconds = 60 })
            .RenderAsync(Sample().ToJsonString(), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("pdf_unavailable", result.Error.Code);
        var profile = System.Text.RegularExpressions.Regex.Match(await File.ReadAllTextAsync(arguments, Ct), @"--user-data-dir=(?<path>[^""]+?jmac-pdf-browser-\S+)").Groups["path"].Value;
        Assert.NotEmpty(profile);

        // A browser left running holds its profile folder, or makes it again while it starts.
        await Task.Delay(TimeSpan.FromSeconds(3), Ct);
        Assert.False(Directory.Exists(profile), $"The browser still uses {profile}.");
    }

    [Fact]
    public async Task Without_a_browser_the_pdf_is_unavailable()
    {
        Assert.SkipWhen(Pages is null, "Build the web app first.");
        var renderer = Renderer(new InstalledBrowserPdfOptions { PagesPath = Pages, BrowserPath = Path.Combine(Path.GetTempPath(), "no-such-browser.exe") });

        var result = await renderer.RenderAsync(Sample().ToJsonString(), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("pdf_unavailable", result.Error?.Code);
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
        Assert.SkipWhen(Pages is null, "Build the web app first.");
        Assert.Equal(served, InstalledBrowserPdfRenderer.PageFile(Pages, url) is not null);
    }

    [Fact]
    public async Task The_api_prints_a_cv_version_with_the_installed_browser()
    {
        SkipWithoutBrowser();
        using var api = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("PdfRenderer:PagesPath", Pages);
            builder.UseSetting("PdfRenderer:StartTimeoutSeconds", "60");
            builder.UseSetting("PdfRenderer:RenderTimeoutSeconds", "90");
            builder.ConfigureServices(services =>
                services.AddSingleton<IPdfRenderer>(sp => sp.GetRequiredService<InstalledBrowserPdfRenderer>()));
        });
        var client = api.CreateClient();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.For($"pdf-{Guid.NewGuid():N}"));
        var cv = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Moje CV", System.Text.Json.JsonDocument.Parse(Sample().ToJsonString()).RootElement))).ReadJsonAsync<CvResponse>();

        var response = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var link = await response.ReadJsonAsync<CvPdfResponse>();
        using var storage = api.CreateClient();
        var pdf = await storage.GetByteArrayAsync(link.Url, Ct);
        Assert.StartsWith("%PDF", Encoding.Latin1.GetString(pdf), StringComparison.Ordinal);
    }
}
