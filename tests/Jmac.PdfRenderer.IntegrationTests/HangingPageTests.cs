using System.Diagnostics;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Jmac.PdfRenderer.IntegrationTests;

/// <summary>The renderer with a render page whose script never finishes, one slot and the shortest time limit.</summary>
public sealed class HangingPageFactory : WebApplicationFactory<Program>
{
    public const int TimeoutSeconds = 5;

    private readonly string _pages = Directory.CreateTempSubdirectory("jmac-hanging-page-").FullName;

    public HangingPageFactory() =>
        File.WriteAllText(
            Path.Combine(_pages, "render.html"),
            "<!doctype html><body><script>window.jmacRenderDocument = () => { for (;;) {} };</script></body>");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.UseSetting("Renderer:PagesPath", _pages);
        builder.UseSetting("Renderer:TimeoutSeconds", TimeoutSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
        builder.UseSetting("Renderer:MaxConcurrency", "1");
    }

    public override async ValueTask DisposeAsync()
    {
        await base.DisposeAsync();
        Directory.Delete(_pages, recursive: true);
    }
}

public sealed class HangingPageTests(HangingPageFactory factory) : IClassFixture<HangingPageFactory>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stops_a_render_at_the_time_limit_and_frees_its_slot()
    {
        var client = factory.CreateClient();
        client.Timeout = TimeSpan.FromSeconds(60);
        var watch = Stopwatch.StartNew();

        // One slot: the second request can start only when the first one gives it back.
        var responses = await Task.WhenAll(
            client.PostAsync(new Uri("/render", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct),
            client.PostAsync(new Uri("/render", UriKind.Relative), new StringContent("{}", Encoding.UTF8, "application/json"), Ct));

        Assert.All(responses, response => Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(HangingPageFactory.TimeoutSeconds * 2 + 10), $"Took {watch.Elapsed}.");
    }
}
