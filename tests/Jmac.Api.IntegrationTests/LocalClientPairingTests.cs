using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Api.WebApp;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Features;
using Microsoft.Data.Sqlite;
using Microsoft.IdentityModel.JsonWebTokens;

namespace Jmac.Api.IntegrationTests;

/// <summary>Browser tickets, extension pairing, client revocation and owner-only guards in the local edition.</summary>
public sealed class LocalClientPairingTests(ApiFactory factory) : IDisposable
{
    private const string TokenUri = "/api/v1/local/token";
    private const string TicketsUri = "/api/v1/local/tickets";
    private const string TicketExchangeUri = "/api/v1/local/tickets/exchange";
    private const string PairingCodesUri = "/api/v1/local/pairing-codes";
    private const string PairUri = "/api/v1/local/pair";
    private const string ClientsUri = "/api/v1/local/clients";
    private const string SignOutEverywhereUri = "/api/v1/local/sign-out-everywhere";
    private const string ShutdownUri = "/api/v1/local/shutdown";
    private const string PairedExtensionOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop";
    private const string UnpairedExtensionOrigin = "chrome-extension://ponmlkjihgfedcbaponmlkjihgfedcba";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-pairing-").FullName;
    private readonly List<LocalApiFactory> _hosts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        foreach (var host in _hosts)
        {
            host.Dispose();
        }

        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the key ring may still be open by a host being disposed.
        }
    }

    private LocalApiFactory Host(TimeProvider? timeProvider = null, string? webAppRoot = null)
    {
        var serverDir = Directory.CreateDirectory(Path.Combine(_dataDirectory, "server")).FullName;
        var host = new LocalApiFactory(
            factory,
            _dataDirectory,
            new Dictionary<string, string>
            {
                ["Database:MigrateOnStartup"] = "true",
                ["ConnectionStrings:jmacdb"] = $"Data Source={Path.Combine(serverDir, "jmac.db")}",
                [WebAppHosting.RootPathKey] = webAppRoot ?? Path.Combine(_dataDirectory, "no-web-app"),
            },
            timeProvider);
        _hosts.Add(host);
        return host;
    }

    [Theory]
    [InlineData(TicketsUri, true)]
    [InlineData(TicketsUri, false)]
    [InlineData(PairingCodesUri, true)]
    [InlineData(PairingCodesUri, false)]
    [InlineData("/api/v1/local/settings/ai/test", true)]
    [InlineData("/api/v1/local/settings/ai/test", false)]
    public async Task A_request_without_its_optional_body_reaches_the_api_with_and_without_the_web_app(string uri, bool withWebApp)
    {
        var root = Directory.CreateDirectory(Path.Combine(_dataDirectory, "wwwroot")).FullName;
        if (withWebApp)
        {
            await File.WriteAllTextAsync(Path.Combine(root, "index.html"), "<!doctype html>", Ct);
        }

        using var client = Host(webAppRoot: root).CreateClient();

        var anonymous = await client.PostAsync(new Uri(uri, UriKind.Relative), content: null, Ct);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var owner = await OwnerTokenAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, uri, owner), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Post, uri, owner, body: new { }), Ct)).StatusCode);
    }

    [Fact]
    public async Task The_installed_extension_version_is_told_only_to_those_with_a_token()
    {
        const string uri = "/api/v1/local/extension";
        using var client = Host().CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri(uri, UriKind.Relative), Ct)).StatusCode);

        // As the extension asks: with its own token and origin.
        var owner = await OwnerTokenAsync(client);
        var code = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, owner, body: new { }), Ct)).ReadJsonAsync<LocalPairingCodeResponse>();
        var paired = await client.SendAsync(Anonymous(HttpMethod.Post, PairUri, PairedExtensionOrigin, new { code = code.Code, origin = PairedExtensionOrigin }), Ct);
        paired.EnsureSuccessStatusCode();
        var token = (await paired.ReadJsonAsync<LocalClientTokenResponse>()).AccessToken;

        async Task<string?> VersionAsync()
        {
            var response = await client.SendAsync(Authorized(HttpMethod.Get, uri, token, PairedExtensionOrigin), Ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.ReadJsonAsync<LocalExtensionResponse>()).Version;
        }

        // Not installed, then installed, damaged, with something that is no version, and replaced by an update.
        Assert.Null(await VersionAsync());
        var manifest = Path.Combine(Directory.CreateDirectory(Path.Combine(_dataDirectory, "extension")).FullName, "manifest.json");
        foreach (var (content, expected) in new (string, string?)[]
        {
            ("""{"manifest_version":3,"version":"0.4.5"}""", "0.4.5"),
            ("""{"version":"0.4""", null),
            ("[]", null),
            ("""{"version":"<b>1</b>"}""", null),
            ("""{"manifest_version":3,"version":"0.4.6"}""", "0.4.6"),
        })
        {
            await File.WriteAllTextAsync(manifest, content, Ct);
            Assert.Equal(expected, await VersionAsync());
        }
    }

    private string Secret() => Convert.ToBase64String(
        LocalClientSecretStore.UnprotectBytes(File.ReadAllBytes(Path.Combine(_dataDirectory, "server", "local-client.key"))));

    private async Task<string> OwnerTokenAsync(HttpClient client)
    {
        var response = await client.PostJsonAsync(TokenUri, new LocalTokenRequest(Secret()));
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string uri, string token, string? origin = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, new Uri(uri, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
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

    private static HttpRequestMessage Anonymous(HttpMethod method, string uri, string? origin = null, object? body = null)
    {
        var request = new HttpRequestMessage(method, new Uri(uri, UriKind.Relative));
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

    [Fact]
    public async Task Browser_ticket_works_once_expires_after_60_seconds_and_issues_a_30_day_token()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.UtcNow);
        using var client = Host(clock).CreateClient();
        var ownerToken = await OwnerTokenAsync(client);

        // Ticket creation works with no request body as well as with a name.
        var emptyBodyResponse = await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken), Ct);
        emptyBodyResponse.EnsureSuccessStatusCode();
        var firstTicket = await emptyBodyResponse.ReadJsonAsync<LocalTicketResponse>();
        Assert.False(string.IsNullOrWhiteSpace(firstTicket.Ticket));
        Assert.Equal(clock.GetUtcNow().Add(LocalOneTimeStore.TicketLifetime), firstTicket.ExpiresAt);

        // First exchange succeeds and issues a 30-day token with a client_id claim.
        var exchange = await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(firstTicket.Ticket, "Edge"));
        exchange.EnsureSuccessStatusCode();
        var browserToken = await exchange.ReadJsonAsync<LocalClientTokenResponse>();
        Assert.NotEqual(Guid.Empty, browserToken.ClientId);
        Assert.Equal(clock.GetUtcNow().Add(LocalTokenIssuer.BrowserTokenLifetime), browserToken.ExpiresAt);

        var parsed = new JsonWebTokenHandler().ReadJsonWebToken(browserToken.AccessToken);
        Assert.Equal(browserToken.ClientId.ToString("D"), parsed.GetClaim(LocalTokenIssuer.ClientIdClaim).Value);
        Assert.Equal("browser", parsed.GetClaim(LocalTokenIssuer.ClientKindClaim).Value);

        var meResponse = await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", browserToken.AccessToken), Ct);
        meResponse.EnsureSuccessStatusCode();
        var me = await meResponse.ReadJsonAsync<MeResponse>();
        Assert.Equal(LocalIdentityInitializer.DefaultOwnerName(), me.DisplayName);

        // Reusing the same ticket is rejected.
        var reuse = await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(firstTicket.Ticket));
        Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
        Assert.Equal("invalid_local_ticket", (await reuse.ReadProblemAsync()).Code);

        // A ticket expires after 60 seconds.
        var expiringResponse = await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken, body: new CreateLocalTicketRequest("Firefox")), Ct);
        expiringResponse.EnsureSuccessStatusCode();
        var expiringTicket = await expiringResponse.ReadJsonAsync<LocalTicketResponse>();

        clock.Advance(TimeSpan.FromSeconds(61));
        var expired = await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(expiringTicket.Ticket));
        Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
        Assert.Equal("invalid_local_ticket", (await expired.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Extension_pairing_code_works_once_expires_after_5_minutes_and_registers_origin_across_restarts()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.UtcNow);
        LocalClientTokenResponse extensionToken;

        using (var firstHost = Host(clock))
        {
            using var client = firstHost.CreateClient();
            var ownerToken = await OwnerTokenAsync(client);

            // Before pairing, the extension origin is refused on normal API endpoints.
            var beforePairing = await client.SendAsync(Anonymous(HttpMethod.Get, "/api/v1/me", origin: PairedExtensionOrigin), Ct);
            Assert.Equal(HttpStatusCode.Forbidden, beforePairing.StatusCode);
            Assert.Equal("origin_not_allowed", (await beforePairing.ReadProblemAsync()).Code);

            // A non-extension origin is refused even on /local/pair.
            var evilOnPair = await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: "http://evil.example", body: new PairExtensionRequest("ABCD2345")),
                Ct);
            Assert.Equal(HttpStatusCode.Forbidden, evilOnPair.StatusCode);
            Assert.Equal("origin_not_allowed", (await evilOnPair.ReadProblemAsync()).Code);

            var codeResponse = await client.SendAsync(
                Authorized(HttpMethod.Post, PairingCodesUri, ownerToken, body: new CreatePairingCodeRequest("Chrome Extension")),
                Ct);
            codeResponse.EnsureSuccessStatusCode();
            var pairing = await codeResponse.ReadJsonAsync<LocalPairingCodeResponse>();
            Assert.Equal(LocalOneTimeStore.PairingCodeLength, pairing.Code.Length);
            Assert.Equal(clock.GetUtcNow().Add(LocalOneTimeStore.PairingCodeLifetime), pairing.ExpiresAt);

            // Preflight from an unpaired chrome-extension origin succeeds on /local/pair.
            var preflight = Anonymous(HttpMethod.Options, PairUri, origin: PairedExtensionOrigin);
            preflight.Headers.Add("Access-Control-Request-Method", "POST");
            preflight.Headers.Add("Access-Control-Request-Headers", "Content-Type");
            var preflightResponse = await client.SendAsync(preflight, Ct);
            Assert.Equal(PairedExtensionOrigin, Assert.Single(preflightResponse.Headers.GetValues("Access-Control-Allow-Origin")));

            // Invalid origin in body without Origin header returns 400 and does not consume the code.
            var badOrigin = await client.PostJsonAsync(PairUri, new PairExtensionRequest(pairing.Code, Origin: "https://not-an-extension.example"));
            Assert.Equal(HttpStatusCode.BadRequest, badOrigin.StatusCode);
            Assert.Equal("invalid_extension_origin", (await badOrigin.ReadProblemAsync()).Code);

            // Pairing with a valid chrome-extension origin succeeds and issues a 1-year token.
            var pairResponse = await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(pairing.Code)),
                Ct);
            pairResponse.EnsureSuccessStatusCode();
            Assert.Equal(PairedExtensionOrigin, Assert.Single(pairResponse.Headers.GetValues("Access-Control-Allow-Origin")));
            extensionToken = await pairResponse.ReadJsonAsync<LocalClientTokenResponse>();
            Assert.Equal(clock.GetUtcNow().Add(LocalTokenIssuer.ExtensionTokenLifetime), extensionToken.ExpiresAt);

            // Paired origin passes the Origin filter; another unpaired extension origin still fails.
            var allowedMe = await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: PairedExtensionOrigin), Ct);
            Assert.Equal(HttpStatusCode.OK, allowedMe.StatusCode);

            var unpairedMe = await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: UnpairedExtensionOrigin), Ct);
            Assert.Equal(HttpStatusCode.Forbidden, unpairedMe.StatusCode);
            Assert.Equal("origin_not_allowed", (await unpairedMe.ReadProblemAsync()).Code);

            // Pairing code cannot be reused.
            var reuse = await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(pairing.Code)),
                Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, reuse.StatusCode);
            Assert.Equal("invalid_pairing_code", (await reuse.ReadProblemAsync()).Code);

            // Pairing code expires after 5 minutes.
            var expiringCode = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, ownerToken), Ct))
                .ReadJsonAsync<LocalPairingCodeResponse>();
            clock.Advance(TimeSpan.FromMinutes(5) + TimeSpan.FromSeconds(1));
            var expired = await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(expiringCode.Code)),
                Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, expired.StatusCode);
            Assert.Equal("invalid_pairing_code", (await expired.ReadProblemAsync()).Code);
        }

        // After an API restart, both the extension token and its registered origin remain accepted.
        using (var restartedHost = Host(clock))
        {
            using var client = restartedHost.CreateClient();
            var afterRestart = await client.SendAsync(
                Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: PairedExtensionOrigin),
                Ct);
            Assert.Equal(HttpStatusCode.OK, afterRestart.StatusCode);

            var stillUnpaired = await client.SendAsync(
                Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: UnpairedExtensionOrigin),
                Ct);
            Assert.Equal(HttpStatusCode.Forbidden, stillUnpaired.StatusCode);
        }
    }

    [Fact]
    public async Task Revoking_a_client_rejects_its_token_and_extension_origin_immediately()
    {
        using var client = Host().CreateClient();
        var ownerToken = await OwnerTokenAsync(client);

        var ticket = await (await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken, body: new CreateLocalTicketRequest("My Browser")), Ct))
            .ReadJsonAsync<LocalTicketResponse>();
        var browserToken = await (await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(ticket.Ticket)))
            .ReadJsonAsync<LocalClientTokenResponse>();

        var code = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, ownerToken, body: new CreatePairingCodeRequest("My Extension")), Ct))
            .ReadJsonAsync<LocalPairingCodeResponse>();
        var extensionToken = await (await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(code.Code)),
                Ct))
            .ReadJsonAsync<LocalClientTokenResponse>();

        // Both clients are listed as active.
        var listResponse = await client.SendAsync(Authorized(HttpMethod.Get, ClientsUri, ownerToken), Ct);
        listResponse.EnsureSuccessStatusCode();
        var listed = await listResponse.ReadJsonAsync<List<LocalClientSummary>>();
        var browserEntry = Assert.Single(listed, c => c.Id == browserToken.ClientId);
        var extensionEntry = Assert.Single(listed, c => c.Id == extensionToken.ClientId);
        Assert.Equal(LocalClientKind.Browser, browserEntry.Kind);
        Assert.Equal("My Browser", browserEntry.Name);
        Assert.Null(browserEntry.RevokedAt);
        Assert.Equal(LocalClientKind.Extension, extensionEntry.Kind);
        Assert.Equal(PairedExtensionOrigin, extensionEntry.Origin);
        Assert.Null(extensionEntry.RevokedAt);

        // Revoking the browser client immediately returns 401 on its next request while leaving the extension active.
        var revokeBrowser = await client.SendAsync(Authorized(HttpMethod.Delete, $"{ClientsUri}/{browserToken.ClientId}", ownerToken), Ct);
        Assert.Equal(HttpStatusCode.NoContent, revokeBrowser.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", browserToken.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: PairedExtensionOrigin), Ct)).StatusCode);

        // Revoking the extension client immediately rejects both its token (401) and its Origin (403).
        var revokeExtension = await client.SendAsync(Authorized(HttpMethod.Delete, $"{ClientsUri}/{extensionToken.ClientId}", ownerToken), Ct);
        Assert.Equal(HttpStatusCode.NoContent, revokeExtension.StatusCode);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken), Ct)).StatusCode);
        var revokedOrigin = await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: PairedExtensionOrigin), Ct);
        Assert.Equal(HttpStatusCode.Forbidden, revokedOrigin.StatusCode);
        Assert.Equal("origin_not_allowed", (await revokedOrigin.ReadProblemAsync()).Code);

        // Unknown client returns 404.
        var missing = await client.SendAsync(Authorized(HttpMethod.Delete, $"{ClientsUri}/{Guid.NewGuid()}", ownerToken), Ct);
        Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
    }

    [Fact]
    public async Task Sign_out_everywhere_revokes_every_browser_and_extension_while_owner_token_keeps_working()
    {
        using var client = Host().CreateClient();
        var ownerToken = await OwnerTokenAsync(client);

        var ticket = await (await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken), Ct))
            .ReadJsonAsync<LocalTicketResponse>();
        var browserToken = await (await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(ticket.Ticket)))
            .ReadJsonAsync<LocalClientTokenResponse>();

        var code = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, ownerToken), Ct))
            .ReadJsonAsync<LocalPairingCodeResponse>();
        var extensionToken = await (await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(code.Code)),
                Ct))
            .ReadJsonAsync<LocalClientTokenResponse>();

        var signOut = await client.SendAsync(Authorized(HttpMethod.Post, SignOutEverywhereUri, ownerToken), Ct);
        signOut.EnsureSuccessStatusCode();
        var result = await signOut.ReadJsonAsync<SignOutEverywhereResponse>();
        Assert.True(result.RevokedCount >= 2);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", browserToken.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", extensionToken.AccessToken, origin: PairedExtensionOrigin), Ct)).StatusCode);

        // Owner token remains valid.
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", ownerToken), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.SendAsync(Authorized(HttpMethod.Get, ClientsUri, ownerToken), Ct)).StatusCode);
    }

    [Fact]
    public async Task Browser_and_extension_tokens_cannot_call_owner_only_endpoints()
    {
        using var client = Host().CreateClient();
        var ownerToken = await OwnerTokenAsync(client);

        var ticket = await (await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken), Ct))
            .ReadJsonAsync<LocalTicketResponse>();
        var browserToken = await (await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(ticket.Ticket)))
            .ReadJsonAsync<LocalClientTokenResponse>();

        var code = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, ownerToken), Ct))
            .ReadJsonAsync<LocalPairingCodeResponse>();
        var extensionToken = await (await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(code.Code)),
                Ct))
            .ReadJsonAsync<LocalClientTokenResponse>();

        foreach (var token in new[] { browserToken.AccessToken, extensionToken.AccessToken })
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, token), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, token), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Get, ClientsUri, token), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Delete, $"{ClientsUri}/{browserToken.ClientId}", token), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, SignOutEverywhereUri, token), Ct)).StatusCode);
            Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(Authorized(HttpMethod.Post, ShutdownUri, token), Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task Brute_force_on_ticket_exchange_and_extension_pairing_is_rate_limited()
    {
        using var client = Host().CreateClient();
        var ownerToken = await OwnerTokenAsync(client);

        var realTicket = await (await client.SendAsync(Authorized(HttpMethod.Post, TicketsUri, ownerToken), Ct))
            .ReadJsonAsync<LocalTicketResponse>();
        for (var attempt = 0; attempt < LocalNetwork.AttemptsPerWindow; attempt++)
        {
            var response = await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest("wrong-ticket"));
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var blockedTicket = await client.PostJsonAsync(TicketExchangeUri, new ExchangeLocalTicketRequest(realTicket.Ticket));
        Assert.Equal(HttpStatusCode.TooManyRequests, blockedTicket.StatusCode);
        Assert.Equal("too_many_attempts", (await blockedTicket.ReadProblemAsync()).Code);
        Assert.NotNull(blockedTicket.Headers.RetryAfter);

        var realCode = await (await client.SendAsync(Authorized(HttpMethod.Post, PairingCodesUri, ownerToken), Ct))
            .ReadJsonAsync<LocalPairingCodeResponse>();
        for (var attempt = 0; attempt < LocalNetwork.AttemptsPerWindow; attempt++)
        {
            var response = await client.SendAsync(
                Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest("AAAAAAAA")),
                Ct);
            Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        }

        var blockedPair = await client.SendAsync(
            Anonymous(HttpMethod.Post, PairUri, origin: PairedExtensionOrigin, body: new PairExtensionRequest(realCode.Code)),
            Ct);
        Assert.Equal(HttpStatusCode.TooManyRequests, blockedPair.StatusCode);
        Assert.Equal("too_many_attempts", (await blockedPair.ReadProblemAsync()).Code);
        Assert.NotNull(blockedPair.Headers.RetryAfter);
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
