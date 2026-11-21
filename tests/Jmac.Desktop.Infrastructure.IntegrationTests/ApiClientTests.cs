using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The desktop sign-in and API client against the real API (in-process, SQL Server and Azurite in
/// containers): the same requests, JSON and errors as in production, without a network.
/// </summary>
public sealed class ApiClientTests(ApiFactory factory) : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-desktop-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    /// <summary>The desktop services talking to <paramref name="api"/> (null: a real HTTP client to <paramref name="address"/>).</summary>
    private ServiceProvider Desktop(WebApplicationFactory<Program>? api, Uri? address = null, Action<IServiceCollection>? replace = null)
    {
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = _folder,
            ApiBaseUrl = address ?? api!.Server.BaseAddress,
            DevelopmentSignIn = true,
        });
        if (api is not null)
        {
            // Every HTTP client of the app talks to the in-process API (applied after the clients' own setup).
            services.ConfigureAll<HttpClientFactoryOptions>(client =>
                client.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = api.Server.CreateHandler()));
        }

        replace?.Invoke(services);
        return services.BuildServiceProvider();
    }

    /// <summary>The API in the Development environment, where the development sign-in exists.</summary>
    private WebApplicationFactory<Program> DevelopmentApi() =>
        factory.WithWebHostBuilder(builder => builder
            .UseEnvironment("Development")
            .ConfigureAppConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Database:MigrateOnStartup"] = "false",
            })));

    [Fact]
    public async Task Signs_in_for_development_and_reads_the_user()
    {
        using var api = DevelopmentApi();
        await using var desktop = Desktop(api);
        var auth = desktop.GetRequiredService<IAuthService>();
        var email = $"desktop-{Guid.NewGuid():N}@example.com";

        var account = await auth.SignInForDevelopmentAsync(email, Ct);
        var user = await desktop.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct);

        Assert.Equal(new Account(email, null, SignInMethod.Development), account);
        Assert.Equal(email, user.Email);
        Assert.True(user.AiDailyRequestQuota > 0);
        Assert.NotNull(await auth.GetAccessTokenAsync(Ct));
    }

    [Fact]
    public async Task Forgets_the_development_token_when_it_expires_or_on_sign_out()
    {
        using var api = DevelopmentApi();
        var clock = new FakeTimeProvider(DateTimeOffset.UtcNow);
        await using var desktop = Desktop(api, replace: services => services.AddSingleton<TimeProvider>(clock));
        var auth = desktop.GetRequiredService<IAuthService>();
        var email = $"desktop-{Guid.NewGuid():N}@example.com";

        await auth.SignInForDevelopmentAsync(email, Ct);
        await auth.SignOutAsync(Ct);
        Assert.Null(auth.Current);
        Assert.Null(await auth.GetAccessTokenAsync(Ct));

        await auth.SignInForDevelopmentAsync(email, Ct);
        Assert.NotNull(await auth.GetAccessTokenAsync(Ct));
        // The token lives eight hours; one that expires within a minute is no longer used.
        clock.Advance(TimeSpan.FromHours(8) - TimeSpan.FromSeconds(30));
        Assert.Null(await auth.GetAccessTokenAsync(Ct));
    }

    [Fact]
    public async Task The_development_sign_in_is_refused_outside_the_development_environment()
    {
        await using var desktop = Desktop(factory);

        var failure = await Assert.ThrowsAsync<SignInException>(() =>
            desktop.GetRequiredService<IAuthService>().SignInForDevelopmentAsync("ada@example.com", Ct));

        Assert.Equal(SignInFailure.Rejected, failure.Failure);
    }

    [Fact]
    public async Task Sends_the_access_token_and_reads_the_api_json()
    {
        var subject = $"desktop-{Guid.NewGuid():N}";
        var token = TestTokens.For(subject, "Ada Lovelace", "ada@example.com");
        await using var desktop = Desktop(factory, replace: services => services.AddSingleton<IAuthService>(new TokenAuth(token)));

        var user = await desktop.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct);

        Assert.Equal("ada@example.com", user.Email);
        Assert.Equal("Ada Lovelace", user.DisplayName);
        Assert.NotEqual(Guid.Empty, user.Id);
    }

    [Fact]
    public async Task Reports_an_ended_session_when_the_api_refuses_the_token()
    {
        await using var desktop = Desktop(factory, replace: services => services.AddSingleton<IAuthService>(new TokenAuth("not-a-token")));

        await Assert.ThrowsAsync<SessionExpiredException>(() =>
            desktop.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct));
    }

    [Fact]
    public async Task Reports_an_unavailable_server_when_nothing_answers()
    {
        // Nothing listens on the discard port.
        await using var desktop = Desktop(api: null, address: new Uri("http://127.0.0.1:9/"));

        await Assert.ThrowsAsync<ApiUnavailableException>(() =>
            desktop.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct));
        var failure = await Assert.ThrowsAsync<SignInException>(() =>
            desktop.GetRequiredService<IAuthService>().SignInForDevelopmentAsync("ada@example.com", Ct));
        Assert.Equal(SignInFailure.Unavailable, failure.Failure);
    }

    [Theory]
    [InlineData("https://contoso.ciamlogin.com/tenant-id/v2.0", "https://contoso.ciamlogin.com/tenant-id")]
    [InlineData("https://contoso.ciamlogin.com/tenant-id/v2.0/", "https://contoso.ciamlogin.com/tenant-id")]
    [InlineData("https://contoso.ciamlogin.com/tenant-id", "https://contoso.ciamlogin.com/tenant-id")]
    public void Gives_msal_the_authority_without_the_issuer_version(string configured, string expected)
    {
        Assert.Equal(expected, Auth.AuthService.Authority(configured));
    }

    /// <summary>A signed-in session with a fixed access token.</summary>
    private sealed class TokenAuth(string token) : IAuthService
    {
        public SignInMethods Methods => new(false, false);

        public Account? Current => new("ada@example.com", null, SignInMethod.Microsoft);

        public Task<bool> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(true);

        public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task SignOutAsync(CancellationToken cancellationToken) => Task.CompletedTask;

        public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(token);
    }
}
