using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Modules.Identity.Features;
using Microsoft.Data.Sqlite;

namespace Jmac.Api.IntegrationTests;

/// <summary>The desktop app's first-run page sets the local owner's name, e-mail and language.</summary>
public sealed class LocalOwnerTests(ApiFactory factory) : IDisposable
{
    private const string OwnerUri = "/api/v1/local/owner";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-owner-").FullName;
    private LocalApiFactory? _host;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_owner_sets_name_email_and_language_shown_by_me()
    {
        var client = Host().CreateClient();
        var token = await OwnerTokenAsync(client);

        var updated = await client.SendAsync(Authorized(HttpMethod.Put, OwnerUri, token, new UpdateLocalOwnerRequest("  Ada Lovelace ", "ada@example.com", "en")), Ct);
        var me = await (await client.SendAsync(Authorized(HttpMethod.Get, "/api/v1/me", token), Ct)).Content.ReadFromJsonAsync<MeResponse>(HttpJson.Options, Ct);

        Assert.Equal(HttpStatusCode.NoContent, updated.StatusCode);
        Assert.Equal(("Ada Lovelace", "ada@example.com", "en"), (me!.DisplayName, me.Email, me.PreferredLanguage));

        // The next owner token carries the new name.
        var next = await OwnerTokenAsync(client);
        Assert.Contains("Ada Lovelace", System.Text.Encoding.UTF8.GetString(Base64UrlDecode(next.Split('.')[1])), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("", "ada@example.com", "pl")]
    [InlineData("Ada", "not an e-mail", "pl")]
    [InlineData("Ada", null, "de")]
    public async Task Invalid_values_are_refused(string name, string? email, string language)
    {
        var client = Host().CreateClient();
        var token = await OwnerTokenAsync(client);

        var response = await client.SendAsync(Authorized(HttpMethod.Put, OwnerUri, token, new UpdateLocalOwnerRequest(name, email, language)), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_browser_token_cannot_change_the_owner()
    {
        var client = Host().CreateClient();
        var owner = await OwnerTokenAsync(client);
        var ticket = await (await client.SendAsync(Authorized(HttpMethod.Post, "/api/v1/local/tickets", owner, new CreateLocalTicketRequest("Test")), Ct))
            .Content.ReadFromJsonAsync<LocalTicketResponse>(HttpJson.Options, Ct);
        var browser = await (await client.PostAsJsonAsync("/api/v1/local/tickets/exchange", new ExchangeLocalTicketRequest(ticket!.Ticket), HttpJson.Options, Ct))
            .Content.ReadFromJsonAsync<LocalClientTokenResponse>(HttpJson.Options, Ct);

        var response = await client.SendAsync(Authorized(HttpMethod.Put, OwnerUri, browser!.AccessToken, new UpdateLocalOwnerRequest("Mallory", null, "pl")), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    public void Dispose()
    {
        _host?.Dispose();
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the key ring may still be open by the host being disposed.
        }
    }

    private LocalApiFactory Host()
    {
        var serverDir = Directory.CreateDirectory(Path.Combine(_dataDirectory, "server")).FullName;
        _host = new LocalApiFactory(
            factory,
            _dataDirectory,
            new Dictionary<string, string>
            {
                ["Database:MigrateOnStartup"] = "true",
                ["ConnectionStrings:jmacdb"] = $"Data Source={Path.Combine(serverDir, "jmac.db")}",
            });
        return _host;
    }

    private async Task<string> OwnerTokenAsync(HttpClient client)
    {
        var secret = Convert.ToBase64String(LocalClientSecretStore.UnprotectBytes(await File.ReadAllBytesAsync(Path.Combine(_dataDirectory, "server", "local-client.key"), Ct)));
        var response = await client.PostJsonAsync("/api/v1/local/token", new LocalTokenRequest(secret));
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
    }

    private static HttpRequestMessage Authorized(HttpMethod method, string uri, string token, object? body = null)
    {
        var request = new HttpRequestMessage(method, new Uri(uri, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: HttpJson.Options);
        }

        return request;
    }

    private static byte[] Base64UrlDecode(string value) =>
        Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/').PadRight(value.Length + ((4 - (value.Length % 4)) % 4), '='));
}
