using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Offers;
using Jmac.Mcp.Tools;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Profile.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// Claude prepares a CV for an offer with tailor_cv_for_offer, against the real API: the server checks the proposal and
/// keeps it as a draft for the user; every refusal says why, and nothing is saved then.
/// </summary>
public sealed class CvDraftToolTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"mcp-drafts-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private SharedSignIn _signIn = null!;
    private McpTestData _data = null!;
    private ProfileResponse _profile = null!;
    private Guid _offerId;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CvDraftTools Tools => _data.Services.GetRequiredService<CvDraftTools>();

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
        await _signIn.RestoreAsync(Ct);
        await _data.Services.GetRequiredService<LocalAccountData>().UseAsync(_signIn.SignedIn!, Ct);
        await _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);

        // Ada's profile and main CV in her account, and an offer this computer has synced.
        using var web = Web();
        var sample = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct)).RootElement;
        (await web.PostJsonAsync("/api/v1/profile/import-cvmaker", sample)).EnsureSuccessStatusCode();
        (await web.PostJsonAsync("/api/v1/cvs", new { name = "Main", content = sample, isMaster = true })).EnsureSuccessStatusCode();
        _profile = await web.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        var offer = await _data.Services.GetRequiredService<IOfferClient>().CreateAsync(
            new NewOffer(null, ".NET Developer", "Acme", null, WorkMode.Remote, "We need C#, Docker and Rust.", StageId.Saved), Guid.CreateVersion7(), Ct);
        _offerId = offer.Summary.Id;
        Assert.Equal(AccountSyncState.Synced, await _data.Services.GetRequiredService<AccountSync>().RunOnceAsync(Ct));
    }

    public async ValueTask DisposeAsync() => await _data.DisposeAsync();

    private DraftPosition[] Positions(int bullets = 2)
    {
        var first = _profile.Experiences[0];
        return [new DraftPosition(first.Id, [.. first.Bullets.Take(bullets).Select(b => b.Id)])];
    }

    private DraftSkillGroup[] Skills() => [new DraftSkillGroup("Języki", [_profile.Skills[0].Skill.Id, _profile.Skills[1].Skill.Id])];

    private async Task<List<TailoringDraftSummary>> DraftsAsync()
    {
        using var web = Web();
        return await web.GetJsonAsync<List<TailoringDraftSummary>>($"/api/v1/ai/offers/{_offerId}/tailor-cv/drafts");
    }

    [Fact]
    public async Task A_valid_choice_is_saved_as_a_draft_for_the_user_to_approve()
    {
        var result = await Tools.TailorCvForOfferAsync(_offerId, "Programista .NET z doświadczeniem w C# i Docker.", Positions(), Skills(), title: ".NET Developer", cancellationToken: Ct);

        Assert.Equal((_offerId, "pl"), (result.OfferId, result.Language));
        Assert.Equal("1 positions, 2 bullets, 0 projects, 2 skills, 0 certificates", result.Size);
        Assert.Null(result.MatchScore);
        Assert.Contains("approves it there", result.Note, StringComparison.Ordinal);

        var draft = Assert.Single(await DraftsAsync());
        Assert.Equal((result.DraftId, "claude-code"), (draft.Id, draft.Source));
        using var web = Web();
        var shown = await web.GetJsonAsync<TailoringDraftResponse>($"/api/v1/ai/tailor-cv/drafts/{draft.Id}");
        Assert.Equal("Programista .NET z doświadczeniem w C# i Docker.", shown.Tailoring.Content.GetProperty("summary").GetString());

        // Another draft is a new one: nothing is overwritten.
        var second = await Tools.TailorCvForOfferAsync(_offerId, "Programista .NET.", Positions(1), Skills(), language: "en", cancellationToken: Ct);
        Assert.Equal("en", second.Language);
        Assert.Equal(2, (await DraftsAsync()).Count);
    }

    [Fact]
    public async Task An_unknown_fact_a_technology_outside_the_profile_and_a_too_long_cv_are_refused_with_reasons()
    {
        var unknown = Guid.NewGuid();
        var foreign = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(
            _offerId, "Programista .NET.", [new DraftPosition(_profile.Experiences[0].Id, [unknown])], Skills(), cancellationToken: Ct));
        Assert.Contains("tailoring_invalid_ids", foreign.Message, StringComparison.Ordinal);
        Assert.Contains(unknown.ToString(), foreign.Message, StringComparison.Ordinal);
        Assert.Contains("nothing was saved", foreign.Message, StringComparison.Ordinal);

        var outside = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(
            _offerId, "Programista .NET z doświadczeniem w C#. Pracował też z Kotlin i Rust w produkcji.", Positions(), Skills(), cancellationToken: Ct));
        Assert.Contains("tailoring_unknown_technologies", outside.Message, StringComparison.Ordinal);
        Assert.Contains("\"Pracował też z Kotlin i Rust w produkcji.\"", outside.Message, StringComparison.Ordinal);
        Assert.Contains("Rust", outside.Message, StringComparison.Ordinal);

        var first = _profile.Experiences[0];
        var tooLong = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(
            _offerId, "Programista .NET.", [new DraftPosition(first.Id, [.. Enumerable.Range(0, 7).Select(_ => Guid.NewGuid())])], Skills(), cancellationToken: Ct));
        Assert.Contains("tailoring_too_long", tooLong.Message, StringComparison.Ordinal);
        Assert.Contains($"bullets of position {first.Id}: 7 (at most 6)", tooLong.Message, StringComparison.Ordinal);

        Assert.Empty(await DraftsAsync());
    }

    [Fact]
    public async Task Nothing_is_saved_without_the_users_permission_or_for_an_offer_the_account_does_not_have_yet()
    {
        await _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(false, Ct);
        var off = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(_offerId, "Programista .NET.", Positions(), Skills(), cancellationToken: Ct));
        Assert.Contains("Changes by Claude are turned off", off.Message, StringComparison.Ordinal);

        await _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(true, Ct);
        var missing = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(Guid.CreateVersion7(), "Programista .NET.", Positions(), Skills(), cancellationToken: Ct));
        Assert.Contains("No offer has this id", missing.Message, StringComparison.Ordinal);

        // Saved by Claude on this computer a moment ago: the account gets it at the next sync.
        var local = await _data.Services.GetRequiredService<WriteTools>().CreateOfferAsync("Tester", "Fabrikam", cancellationToken: Ct);
        var notYet = await Assert.ThrowsAsync<McpException>(() => Tools.TailorCvForOfferAsync(local.Offer.Id, "Programista .NET.", Positions(), Skills(), cancellationToken: Ct));
        Assert.Contains("not in the user's account yet", notYet.Message, StringComparison.Ordinal);

        Assert.Empty(await DraftsAsync());
    }
}
