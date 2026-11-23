using System.Net.Http.Json;
using System.Text.Json;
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
using ModelContextProtocol;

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

    /// <summary>A server process that has not read the sign-in yet.</summary>
    public void Forget() => Current = null;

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

/// <summary>
/// The server's work with the user's account (its own sync, the reads of the profile and the CVs), against the real API
/// (SQL Server and Azurite in containers).
/// </summary>
public sealed class AccountTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"mcp-account-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private SharedSignIn _signIn = null!;
    private McpTestData _data = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AccountSync Sync => _data.Services.GetRequiredService<AccountSync>();

    private IOfferClient Server => _data.Services.GetRequiredService<IOfferClient>();

    private IPendingChanges Waiting => _data.Services.GetRequiredService<IPendingChanges>();

    private AccountTools Tools => _data.Services.GetRequiredService<AccountTools>();

    /// <summary>The web app, as Ada.</summary>
    private HttpClient Web()
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        return client;
    }

    public async ValueTask InitializeAsync()
    {
        _signIn = new SharedSignIn(_token);
        _data = await McpTestData.CreateAsync(
            options => options.ApiBaseUrl = factory.Server.BaseAddress,
            services =>
            {
                services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new ApiServerHandlers(factory.Server));
                services.AddSingleton<IAuthService>(_signIn);
            },
            Ct);

        // Ada signed in to the desktop app: the local copy is hers, and she let Claude make changes.
        await _signIn.RestoreAsync(Ct);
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

    [Fact]
    public async Task A_note_claude_adds_reaches_the_account_after_the_notes_written_elsewhere()
    {
        var offer = await Server.CreateAsync(new NewOffer(null, "Analyst", "Contoso", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));

        // Written in the web app after this computer's last sync.
        using var web = Web();
        (await web.PostAsJsonAsync(new Uri($"/api/v1/offers/{offer.Summary.Id}/notes", UriKind.Relative), new { text = "Recruiter: Ola" }, Ct)).EnsureSuccessStatusCode();

        var added = await _data.Services.GetRequiredService<WriteTools>().AddOfferNoteAsync(offer.Summary.Id, "Ask about the team size.", Ct);
        Assert.Equal("Ask about the team size.".Length, added.NotesLength);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));

        Assert.Equal("Recruiter: Ola\n\nAsk about the team size.", (await Server.GetOfferAsync(offer.Summary.Id, Ct)).Notes);
        Assert.Equal("Recruiter: Ola\n\nAsk about the team size.", (await _data.Services.GetRequiredService<IOfferStore>().GetOfferAsync(offer.Summary.Id, Ct))!.Notes);
        Assert.Empty(await Waiting.GetAsync(Ct));
    }

    [Fact]
    public async Task A_reminder_claude_adds_reaches_the_account()
    {
        var offer = await Server.CreateAsync(new NewOffer(null, "Analyst", "Contoso", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));

        var added = await _data.Services.GetRequiredService<WriteTools>().CreateReminderAsync(
            offer.Summary.Id, DateTimeOffset.UtcNow.AddDays(2).ToString("O", System.Globalization.CultureInfo.InvariantCulture), "Ask about the decision", Ct);
        Assert.Equal(AccountSyncState.Synced, await Sync.RunOnceAsync(Ct));

        using var web = Web();
        var reminders = await web.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/offers/{offer.Summary.Id}/reminders", UriKind.Relative), Ct);
        var saved = Assert.Single(reminders.EnumerateArray());
        Assert.Equal(added.Reminder.Id, saved.GetProperty("id").GetGuid());
        Assert.Equal("Ask about the decision", saved.GetProperty("text").GetString());
        Assert.Empty(await Waiting.GetAsync(Ct));
    }

    [Fact]
    public async Task Reads_the_profile_and_the_cvs_from_the_account_without_contact_data()
    {
        using var web = Web();
        (await web.PutAsJsonAsync(new Uri("/api/v1/profile/skills", UriKind.Relative), new { skills = new[] { new { name = "C#", level = 4 } } }, Ct)).EnsureSuccessStatusCode();
        (await web.PostAsJsonAsync(
            new Uri("/api/v1/profile/experiences", UriKind.Relative),
            new { role = ".NET Developer", company = "Contoso", sortOrder = 0, bullets = new[] { new { textEn = "Built the billing API" } } },
            Ct)).EnsureSuccessStatusCode();
        foreach (var (name, isPublic) in new[] { ("Open tool", true), ("Client portal", false) })
        {
            (await web.PostAsJsonAsync(
                new Uri("/api/v1/profile/projects", UriKind.Relative),
                new { name, link = $"https://example.com/{name.Replace(' ', '-')}", isPublic, sortOrder = 0, elements = Array.Empty<object>() },
                Ct)).EnsureSuccessStatusCode();
        }

        var content = JsonDocument.Parse(
            """
            {"settings":{"template":"ats","lang":"en"},
             "personal":{"fullName":"Ada Lovelace","title":".NET Developer","email":"ada@example.com","phone":"+48 600 000 000","photo":"data:image/png;base64,AAAA","location":"Gdańsk"},
             "summary":"Backend developer.","experience":[]}
            """).RootElement;
        var created = await web.PostAsJsonAsync(new Uri("/api/v1/cvs", UriKind.Relative), new { name = "Main CV", content, isMaster = true }, Ct);
        created.EnsureSuccessStatusCode();
        var cvId = (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();

        // A server that has not read the desktop app's sign-in yet: the tools read it first.
        _signIn.Forget();
        var profile = await Tools.GetProfileAsync(cancellationToken: Ct);
        Assert.Equal("C#", Assert.Single(profile.Skills!).Name);
        var experience = Assert.Single(profile.Experiences!);
        Assert.Equal("Built the billing API", Assert.Single(experience.Bullets).TextEn);

        // A project that is not public keeps its address to itself, as in the CVs made from the profile.
        Assert.Equal("https://example.com/Open-tool", profile.Projects!.Single(p => p.Name == "Open tool").Link);
        Assert.Null(profile.Projects!.Single(p => p.Name == "Client portal").Link);
        var skillsOnly = await Tools.GetProfileAsync(["skills"], Ct);
        Assert.NotNull(skillsOnly.Skills);
        Assert.Null(skillsOnly.Experiences);
        await Assert.ThrowsAsync<McpException>(() => Tools.GetProfileAsync(["salary"], Ct));

        var cv = Assert.Single((await Tools.ListCvsAsync(Ct)).Cvs);
        Assert.Equal((cvId, "Main CV", "en", true), (cv.Id, cv.Name, cv.Language, cv.IsMain));

        var document = await Tools.GetCvAsync(cvId, Ct);
        var personal = document.Content.GetProperty("personal");
        Assert.Equal(["fullName", "title"], personal.EnumerateObject().Select(p => p.Name));
        Assert.Equal("Backend developer.", document.Content.GetProperty("summary").GetString());
        var raw = document.Content.GetRawText();
        Assert.DoesNotContain("ada@example.com", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("+48", raw, StringComparison.Ordinal);
        Assert.DoesNotContain("base64", raw, StringComparison.Ordinal);
        await Assert.ThrowsAsync<McpException>(() => Tools.GetCvAsync(Guid.CreateVersion7(), Ct));
    }

    [Fact]
    public async Task The_account_tools_say_what_to_do_without_the_desktop_apps_sign_in()
    {
        _signIn.Configured = false;
        var noSignIn = await Assert.ThrowsAsync<McpException>(() => Tools.ListCvsAsync(Ct));
        Assert.Contains("Microsoft sign-in", noSignIn.Message, StringComparison.Ordinal);

        _signIn.Configured = true;
        _signIn.SignedIn = null;
        var signedOut = await Assert.ThrowsAsync<McpException>(() => Tools.GetProfileAsync(cancellationToken: Ct));
        Assert.Contains("sign in", signedOut.Message, StringComparison.Ordinal);
    }
}
