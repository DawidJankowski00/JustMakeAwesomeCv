using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Jmac.Api.IntegrationTests;

/// <summary>The local API's network rules (loopback, host names, origins, attempts, shutdown) on the in-process host.</summary>
public sealed class LocalNetworkTests(ApiFactory factory) : IDisposable
{
    private const string TokenUri = "/api/v1/local/token";
    private const string ShutdownUri = "/api/v1/local/shutdown";

    /// <summary>
    /// The only endpoints anyone may call without a token in the local edition: the health probes, the token, ticket
    /// and pairing exchanges (all rate-limited), the stage list (reference data: stage names, colours and icons, no
    /// user data) and the file transfers (authorised by their short-lived HMAC signature instead of a token). Adding one
    /// here needs a reason. The web app's files and pages are no endpoints; they too are behind the host and origin rules.
    /// </summary>
    private static readonly string[] AnonymousAllowlist =
    [
        "* /health/live",
        "* /health/ready",
        "* /health/db",
        "GET /api/v1/stages",
        "GET /api/v1/storage/{**key}",
        "PUT /api/v1/storage/{**key}",
        "POST /api/v1/local/pair",
        "POST /api/v1/local/tickets/exchange",
        "POST /api/v1/local/token",
    ];

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-network-").FullName;
    private readonly List<LocalApiFactory> _hosts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var host in _hosts)
        {
            host.Dispose();
        }

        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the key ring may still be open by a host being disposed.
        }
    }

    /// <summary>The API as the local edition runs it: files on disk in the data folder and a built web app next to it.</summary>
    private LocalApiFactory Host()
    {
        var webApp = Directory.CreateDirectory(Path.Combine(_dataDirectory, "webapp")).FullName;
        File.WriteAllText(Path.Combine(webApp, "index.html"), "<!doctype html><title>web app</title>");
        var host = new LocalApiFactory(factory, _dataDirectory, new Dictionary<string, string>
        {
            ["Storage:RootPath"] = Path.Combine(_dataDirectory, "server", "files"),
            ["WebApp:RootPath"] = webApp,
        });
        _hosts.Add(host);
        return host;
    }

    private string Secret() => Convert.ToBase64String(
        LocalClientSecretStore.UnprotectBytes(File.ReadAllBytes(Path.Combine(_dataDirectory, "server", "local-client.key"))));

    private static HttpRequestMessage Request(HttpMethod method, string uri, string? host = null, string? origin = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, new Uri(uri, UriKind.Relative));
        if (host is not null)
        {
            request.Headers.Host = host;
        }

        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: HttpJson.Options);
        }

        return request;
    }

    private async Task<string> OwnerTokenAsync(HttpClient client)
    {
        var response = await client.PostJsonAsync(TokenUri, new LocalTokenRequest(Secret()));
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
    }

    [Theory]
    [InlineData("/editor")]
    [InlineData("/index.html")]
    public async Task The_web_apps_pages_and_files_are_behind_the_host_and_origin_rules(string path)
    {
        using var client = Host().CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Request(HttpMethod.Get, path, host: "127.0.0.1"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(Request(HttpMethod.Get, path, host: "evil.example"), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Request(HttpMethod.Get, path, host: "127.0.0.1", origin: "https://evil.example"), Ct)).StatusCode);
    }

    [Theory]
    [InlineData("evil.example")]
    [InlineData("evil.example:47820")]
    [InlineData("192.168.1.10")]
    [InlineData("[::1]")]
    public async Task A_request_for_another_host_name_is_refused(string hostHeader)
    {
        using var client = Host().CreateClient();

        var response = await client.SendAsync(Request(HttpMethod.Get, "/health/live", host: hostHeader), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Theory]
    [InlineData("127.0.0.1:47820")]
    [InlineData("localhost:47820")]
    [InlineData("localhost")]
    public async Task Requests_for_the_loopback_names_are_answered(string hostHeader)
    {
        using var client = Host().CreateClient();

        var response = await client.SendAsync(Request(HttpMethod.Get, "/health/live", host: hostHeader), Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Theory]
    [InlineData("http://evil.example")]
    [InlineData("http://localhost:3000")]
    [InlineData("null")]
    [InlineData("chrome-extension://abcdefghijklmnopabcdefghijklmnop")]
    public async Task A_foreign_origin_is_refused_before_routing_even_with_the_right_secret(string origin)
    {
        var host = Host();
        using var client = host.CreateClient();

        var response = await client.SendAsync(Request(HttpMethod.Post, TokenUri, origin: origin, body: new LocalTokenRequest(Secret())), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Equal("origin_not_allowed", (await response.ReadProblemAsync()).Code);
        Assert.False(response.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task The_apis_own_origin_and_registered_origins_are_accepted()
    {
        var host = Host();
        using var client = host.CreateClient();
        const string Extension = "chrome-extension://abcdefghijklmnopabcdefghijklmnop";
        host.Services.GetRequiredService<LocalOriginRegistry>().Allow(Extension);

        var same = await client.SendAsync(Request(HttpMethod.Post, TokenUri, origin: "http://localhost", body: new LocalTokenRequest(Secret())), Ct);
        var extension = await client.SendAsync(Request(HttpMethod.Post, TokenUri, origin: Extension, body: new LocalTokenRequest(Secret())), Ct);
        var preflight = Request(HttpMethod.Options, TokenUri, origin: Extension);
        preflight.Headers.Add("Access-Control-Request-Method", "POST");
        var preflightResponse = await client.SendAsync(preflight, Ct);

        Assert.Equal(HttpStatusCode.OK, same.StatusCode);
        Assert.Equal(HttpStatusCode.OK, extension.StatusCode);
        Assert.Equal(Extension, Assert.Single(extension.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Equal(Extension, Assert.Single(preflightResponse.Headers.GetValues("Access-Control-Allow-Origin")));
    }

    [Fact]
    public async Task Guessing_the_secret_is_stopped_after_five_tries_even_for_the_right_one()
    {
        using var client = Host().CreateClient();
        var wrong = Convert.ToBase64String(new byte[LocalClientSecretStore.SecretByteLength]);

        for (var attempt = 0; attempt < LocalNetwork.AttemptsPerWindow; attempt++)
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostJsonAsync(TokenUri, new LocalTokenRequest(wrong))).StatusCode);
        }

        var blocked = await client.PostJsonAsync(TokenUri, new LocalTokenRequest(Secret()));

        Assert.Equal(HttpStatusCode.TooManyRequests, blocked.StatusCode);
        Assert.Equal("too_many_attempts", (await blocked.ReadProblemAsync()).Code);
        Assert.NotNull(blocked.Headers.RetryAfter);
    }

    [Fact]
    public async Task Only_the_health_probes_and_the_token_exchange_are_open_without_a_token()
    {
        var host = Host();
        using var client = host.CreateClient();

        var anonymous = host.Services.GetRequiredService<EndpointDataSource>().Endpoints
            .OfType<RouteEndpoint>()
            .Where(endpoint => endpoint.Metadata.GetMetadata<IAllowAnonymous>() is not null
                || endpoint.Metadata.GetMetadata<IAuthorizeData>() is null)
            .SelectMany(endpoint => (endpoint.Metadata.GetMetadata<HttpMethodMetadata>()?.HttpMethods ?? ["*"])
                .Select(method => $"{method} /{endpoint.RoutePattern.RawText?.TrimStart('/')}"))
            .Order(StringComparer.Ordinal)
            .ToList();

        // Compared as one text, so a failure lists every endpoint that is open.
        Assert.Equal(string.Join(" | ", AnonymousAllowlist.Order(StringComparer.Ordinal)), string.Join(" | ", anonymous));
    }

    [Fact]
    public async Task The_owner_shuts_the_api_down_and_nobody_else_can()
    {
        var host = Host();
        using var client = host.CreateClient();
        var lifetime = host.Services.GetRequiredService<IHostApplicationLifetime>();
        var issuer = host.Services.GetRequiredService<LocalTokenIssuer>();
        var stranger = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = LocalTokenIssuer.Issuer,
            Audience = issuer.Audience,
            Subject = new ClaimsIdentity([new Claim("sub", "someone-else"), new Claim("oid", "someone-else")]),
            Expires = DateTime.UtcNow.AddHours(1),
            SigningCredentials = new SigningCredentials(issuer.SigningKey, SecurityAlgorithms.HmacSha256),
        });

        var anonymousResponse = await client.SendAsync(Request(HttpMethod.Post, ShutdownUri), Ct);
        var strangerRequest = Request(HttpMethod.Post, ShutdownUri);
        strangerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", stranger);
        var strangerResponse = await client.SendAsync(strangerRequest, Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, anonymousResponse.StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, strangerResponse.StatusCode);
        Assert.False(lifetime.ApplicationStopping.IsCancellationRequested);

        var ownerRequest = Request(HttpMethod.Post, ShutdownUri);
        ownerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", await OwnerTokenAsync(client));
        var ownerResponse = await client.SendAsync(ownerRequest, Ct);

        Assert.Equal(HttpStatusCode.Accepted, ownerResponse.StatusCode);
        var stopped = new TaskCompletionSource();
        using var registration = lifetime.ApplicationStopping.Register(() => stopped.TrySetResult());
        await stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), Ct);
    }

    [Fact]
    public async Task A_file_goes_through_signed_links_on_the_api_itself_in_the_local_edition()
    {
        using var client = Host().CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await OwnerTokenAsync(client));
        var content = Encoding.ASCII.GetBytes("%PDF-1.7\n% local edition\n%%EOF\n");
        var offer = await (await client.PostJsonAsync("/api/v1/offers", new Jmac.Modules.Offers.Features.CreateOfferRequest(null, "Developer", "Acme"))).ReadJsonAsync<Jmac.Modules.Offers.Features.OfferDetails>();
        var upload = await (await client.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/files/upload-url",
            new Jmac.Modules.Offers.Features.RequestUploadRequest(offer.Folders[0].Id, "cv.pdf", content.Length, Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(content)))))
            .ReadJsonAsync<Jmac.Modules.Offers.Features.UploadUrlResponse>();

        // The link points at the API on 127.0.0.1 (the default port) and is signed: no token needed, none sent.
        Assert.Equal($"http://127.0.0.1:{LocalNetwork.DefaultPort}/", upload.UploadUrl.GetLeftPart(UriPartial.Authority) + "/");
        using var anonymous = new HttpRequestMessage(HttpMethod.Put, new Uri(upload.UploadUrl.PathAndQuery, UriKind.Relative)) { Content = new ByteArrayContent(content) };
        anonymous.Content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        anonymous.Headers.Host = "127.0.0.1";
        using var transfer = Host().CreateClient();
        Assert.Equal(HttpStatusCode.Created, (await transfer.SendAsync(anonymous, Ct)).StatusCode);
        (await client.PostJsonAsync<object?>($"/api/v1/files/{upload.FileId}/confirm", null)).EnsureSuccessStatusCode();

        var download = await client.GetJsonAsync<Jmac.Modules.Offers.Features.DownloadUrlResponse>($"/api/v1/files/{upload.FileId}/download-url");
        var bytes = await transfer.GetByteArrayAsync(new Uri(download.Url.PathAndQuery, UriKind.Relative), Ct);

        Assert.Equal(content, bytes);
        Assert.Single(Directory.GetFiles(Path.Combine(_dataDirectory, "server", "files"), "*", SearchOption.AllDirectories));
    }

    [Fact]
    public async Task The_liveness_answer_names_the_version_and_there_is_no_open_api_description()
    {
        using var client = Host().CreateClient();

        var live = await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct);
        var openApi = await client.GetAsync(new Uri("/openapi/v1.json", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.False(string.IsNullOrWhiteSpace(Assert.Single(live.Headers.GetValues(LocalNetwork.VersionHeader))));
        Assert.Equal(HttpStatusCode.NotFound, openApi.StatusCode);
    }
}
