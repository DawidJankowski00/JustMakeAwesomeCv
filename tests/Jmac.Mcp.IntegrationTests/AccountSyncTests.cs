using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Mcp.Tools;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// The desktop app's sign-in as the server reads it from the shared token cache: whoever is signed in there, with a fixed
/// token. The server never signs in or out by itself (signing out would sign the desktop app out too).
/// </summary>
internal sealed class SharedSignIn(string token) : IAuthService
{
    /// <summary>Whether the desktop app's build has the Microsoft sign-in.</summary>
    public bool Configured { get; set; } = true;

    /// <summary>Who is signed in to the desktop app (null: nobody).</summary>
    public Account? SignedIn { get; set; } = new("ada@example.com", "Ada", SignInMethod.Microsoft);

    public SignInMethods Methods => new(Configured, false);

    public Account? Current { get; private set; }

    public Task<bool> RestoreAsync(CancellationToken cancellationToken)
    {
        Current = SignedIn;
        return Task.FromResult(SignedIn is not null);
    }

    public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) => throw new NotSupportedException("The server never signs in by itself.");

    public Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken) => throw new NotSupportedException("The server never signs in by itself.");

    public Task SignOutAsync(CancellationToken cancellationToken) => throw new NotSupportedException("The server never signs out.");

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult(Current is null ? null : token);
}

/// <summary>The app's API clients talk to the in-process API.</summary>
internal sealed class ApiServerHandlers(TestServer server) : IConfigureNamedOptions<HttpClientFactoryOptions>
{
    public void Configure(string? name, HttpClientFactoryOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        if (name != FilesClient.StorageClient)
        {
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = server.CreateHandler());
        }
    }

    public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
}

/// <summary>The server's own sync with the user's account, against the real API (SQL Server and Azurite in containers).</summary>
public sealed class AccountSyncTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly SharedSignIn _signIn = new(TestTokens.For($"mcp-sync-{Guid.NewGuid():N}", "Ada", "ada@example.com"));
    private McpTestData _data = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AccountSync Sync => _data.Services.GetRequiredService<AccountSync>();

    private IOfferClient Server => _data.Services.GetRequiredService<IOfferClient>();

    private IPendingChanges Waiting => _data.Services.GetRequiredService<IPendingChanges>();

    public async ValueTask InitializeAsync()
    {
        _data = await McpTestData.CreateAsync(
            options => options.ApiBaseUrl = factory.Server.BaseAddress,
            services =>
            {
                services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new ApiServerHandlers(factory.Server));
                services.AddSingleton<IAuthService>(_signIn);
            },
            Ct);

        // Ada signed in to the desktop app: the local copy is hers, and she let Claude make changes.
        await _data.Services.GetRequiredService<LocalAccountData>().UseAsync(_signIn.SignedIn!, Ct);
        await _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);
    }

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    [Fact]
    public async Task Sends_claudes_changes_to_the_account_and_brings_back_changes_made_elsewhere()
    {
        var created = await _data.Services.GetRequiredService<WriteTools>().CreateOfferAsync(
            "Tester", "Fabrikam", "https://justjoin.it/job-offer/fabrikam-tester", cancellationToken: Ct);

        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));

        Assert.Empty(await Waiting.GetAsync(Ct));
        Assert.Equal("Tester", (await Server.GetOfferAsync(created.Offer.Id, Ct)).Summary.Title);

        // Saved in the web app meanwhile: the server's next sync brings it to the local data Claude reads.
        var elsewhere = await Server.CreateAsync(new NewOffer(null, "Analyst", "Contoso", null, WorkMode.Remote, null, StageId.Saved), Guid.CreateVersion7(), Ct);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));
        Assert.NotNull(await _data.Services.GetRequiredService<IOfferStore>().GetOfferAsync(elsewhere.Summary.Id, Ct));
    }

    [Fact]
    public async Task Syncs_nothing_without_the_desktop_apps_sign_in_or_for_another_accounts_local_copy()
    {
        await _data.Services.GetRequiredService<WriteTools>().CreateOfferAsync("Tester", "Fabrikam", cancellationToken: Ct);

        _signIn.Configured = false;
        Assert.Equal(AccountSyncState.NotConfigured, await Sync.RunOnceAsync(Ct));

        _signIn.Configured = true;
        _signIn.SignedIn = null;
        Assert.Equal(AccountSyncState.SignedOut, await Sync.RunOnceAsync(Ct));

        // Bob signed in to the desktop app, which has not switched the local copy yet: Ada's change is not sent as his.
        _signIn.SignedIn = new Account("bob@example.com", "Bob", SignInMethod.Microsoft);
        Assert.Equal(AccountSyncState.NotOwner, await Sync.RunOnceAsync(Ct));

        Assert.Single(await Waiting.GetAsync(Ct));
        Assert.Empty(await Server.GetOffersAsync(Ct));

        _signIn.SignedIn = new Account("ada@example.com", "Ada", SignInMethod.Microsoft);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));
        Assert.Empty(await Waiting.GetAsync(Ct));
        Assert.Single(await Server.GetOffersAsync(Ct));
    }
}
