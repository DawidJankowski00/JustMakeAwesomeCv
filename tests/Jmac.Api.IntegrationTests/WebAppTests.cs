using System.Net;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.WebApp;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;

namespace Jmac.Api.IntegrationTests;

/// <summary>The local edition's web app served by the API from its own origin (a built web app in a folder).</summary>
public sealed class WebAppTests(ApiFactory factory) : IDisposable
{
    private const string IndexMarker = "<!-- local edition index -->";

    private readonly string _root = Directory.CreateTempSubdirectory("jmac-webapp-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private HttpClient WebApp()
    {
        File.WriteAllText(Path.Combine(_root, "index.html"), $"<!doctype html><html><body><div id=\"root\"></div>{IndexMarker}</body></html>");
        File.WriteAllText(Path.Combine(_root, "sw.js"), "self.addEventListener('install', () => {});");
        File.WriteAllText(Path.Combine(_root, "manifest.webmanifest"), "{}");
        Directory.CreateDirectory(Path.Combine(_root, "assets"));
        File.WriteAllText(Path.Combine(_root, "assets", "index-AbC123.js"), "console.log('app');");
        return factory.WithWebHostBuilder(builder => builder.UseSetting(WebAppHosting.RootPathKey, _root)).CreateClient();
    }

    private static Task<HttpResponseMessage> GetAsync(HttpClient client, string path) =>
        client.GetAsync(new Uri(path, UriKind.Relative), Ct);

    [Theory]
    [InlineData("/")]
    [InlineData("/editor")]
    [InlineData("/offers/00000000-0000-7000-8000-000000000000/tailor")]
    public async Task Pages_and_deep_links_answer_with_the_web_app_under_its_own_policy(string path)
    {
        using var client = WebApp();

        var response = await GetAsync(client, path);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains(IndexMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal(WebAppHosting.ContentSecurityPolicy, Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.True(response.Headers.CacheControl?.NoCache);
        Assert.Equal("nosniff", Assert.Single(response.Headers.GetValues("X-Content-Type-Options")));
    }

    [Theory]
    [InlineData("/api/v1/unknown")]
    [InlineData("/api")]
    [InlineData("/health/unknown")]
    [InlineData("/storage/anything")]
    [InlineData("/local/anything")]
    public async Task Addresses_of_the_api_that_match_nothing_stay_api_errors(string path)
    {
        using var client = WebApp();

        var response = await GetAsync(client, path);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.DoesNotContain(IndexMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
    }

    [Theory]
    [InlineData("POST", "/api/v1/unknown", HttpStatusCode.NotFound)]
    [InlineData("DELETE", "/api/v1/unknown", HttpStatusCode.NotFound)]
    [InlineData("HEAD", "/api/v1/unknown", HttpStatusCode.NotFound)]
    // Known addresses keep the answer they have without a web app.
    [InlineData("DELETE", "/api/v1/me", HttpStatusCode.MethodNotAllowed)]
    [InlineData("POST", "/api/v1/cvs", HttpStatusCode.Unauthorized)]
    public async Task Other_methods_get_the_apis_own_answer(string method, string path, HttpStatusCode expected)
    {
        using var client = WebApp();

        using var request = new HttpRequestMessage(new HttpMethod(method), new Uri(path, UriKind.Relative));
        var response = await client.SendAsync(request, Ct);

        Assert.Equal(expected, response.StatusCode);
        Assert.DoesNotContain(IndexMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_head_request_for_a_page_has_its_headers_only()
    {
        using var client = WebApp();

        using var request = new HttpRequestMessage(HttpMethod.Head, new Uri("/editor", UriKind.Relative));
        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Empty(await response.Content.ReadAsByteArrayAsync(Ct));
    }

    [Fact]
    public async Task The_api_keeps_answering_with_data_under_the_data_policy()
    {
        using var client = WebApp();
        client.DefaultRequestHeaders.Authorization = new("Bearer", TestTokens.For($"webapp-{Guid.NewGuid():N}"));

        var response = await GetAsync(client, "/api/v1/me");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("default-src 'none'; frame-ancestors 'none'", Assert.Single(response.Headers.GetValues("Content-Security-Policy")));
        Assert.True(response.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task Hashed_assets_are_immutable_and_everything_else_is_checked_again()
    {
        using var client = WebApp();

        var asset = await GetAsync(client, "/assets/index-AbC123.js");
        var worker = await GetAsync(client, "/sw.js");
        var manifest = await GetAsync(client, "/manifest.webmanifest");

        Assert.Equal(HttpStatusCode.OK, asset.StatusCode);
        Assert.Equal("text/javascript", asset.Content.Headers.ContentType?.MediaType);
        Assert.Equal(WebAppHosting.ImmutableCacheControl, asset.Headers.CacheControl?.ToString());
        Assert.Equal(HttpStatusCode.OK, worker.StatusCode);
        Assert.True(worker.Headers.CacheControl?.NoCache);
        Assert.Equal("application/manifest+json", manifest.Content.Headers.ContentType?.MediaType);
        Assert.True(manifest.Headers.CacheControl?.NoCache);
    }

    [Fact]
    public async Task A_missing_asset_is_not_answered_with_the_page()
    {
        using var client = WebApp();

        var response = await GetAsync(client, "/assets/index-Gone99.js");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(IndexMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Other_methods_never_get_the_page()
    {
        using var client = WebApp();

        var response = await client.PostAsync(new Uri("/editor", UriKind.Relative), new StringContent("x"), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.DoesNotContain(IndexMarker, await response.Content.ReadAsStringAsync(Ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Without_a_built_web_app_the_api_serves_no_pages()
    {
        // The cloud API (and every other test host) has no web app next to it.
        var response = await factory.CreateClient().GetAsync(new Uri("/editor", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
    }
}
