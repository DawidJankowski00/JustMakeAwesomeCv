using System.Net;
using System.Net.Http.Headers;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Identity.Features;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;

namespace Jmac.Api.IntegrationTests;

public sealed class DevelopmentSignInTests(ApiFactory factory)
{
    private const string TokenUri = "/api/v1/dev/token";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Is_not_available_outside_development()
    {
        var response = await factory.CreateClient().PostJsonAsync(TokenUri, new DevTokenRequest("dev@example.com", "Dev"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Issues_tokens_accepted_by_the_api_in_development()
    {
        using var development = CreateDevelopmentHost();
        var client = development.CreateClient();

        var response = await client.PostJsonAsync(TokenUri, new DevTokenRequest(" Dev.User@Example.com ", "Dev User"));
        response.EnsureSuccessStatusCode();
        var token = await response.ReadJsonAsync<DevTokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        var me = await client.GetJsonAsync<MeResponse>("/api/v1/me");

        Assert.Equal("dev.user@example.com", me.Email);
        Assert.Equal("Dev User", me.DisplayName);
        Assert.True(token.ExpiresAt > DateTimeOffset.UtcNow.AddHours(7));
    }

    [Theory]
    [InlineData("not-an-email")]
    [InlineData("   ")]
    [InlineData(null)]
    public async Task Rejects_a_missing_or_invalid_email_in_development(string? email)
    {
        using var development = CreateDevelopmentHost();

        var response = await development.CreateClient().PostJsonAsync(TokenUri, new { email, name = (string?)null });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("validation_failed", (await response.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Tokens_from_another_api_process_are_rejected()
    {
        using var development = CreateDevelopmentHost();
        var response = await development.CreateClient().PostJsonAsync(TokenUri, new DevTokenRequest("dev@example.com", null));
        var token = await response.ReadJsonAsync<DevTokenResponse>();

        // The default test host has no development issuer: the token must not be accepted there.
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);

        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri("/api/v1/me", UriKind.Relative), Ct)).StatusCode);
    }

    /// <summary>
    /// The API in the Development environment. The database is already migrated by the shared factory;
    /// migrating again on start would rebuild the row-level security policy while other tests run.
    /// </summary>
    private WebApplicationFactory<Program> CreateDevelopmentHost() =>
        factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Development")
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:MigrateOnStartup"] = "false",
            })));
}
