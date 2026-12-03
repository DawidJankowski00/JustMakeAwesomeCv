using System.Net;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// CV drafts proposed outside the app (Claude through the MCP server): the server's checks, stricter than for its own model
/// (too long or naming technologies outside the profile is refused, not trimmed or flagged), and the user's review.
/// </summary>
[Collection(nameof(SharedAiState))]
public sealed class TailoringDraftTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GeminiFake Gemini => factory.Gemini;

    private static string Drafts(Guid offerId) => $"/api/v1/ai/offers/{offerId}/tailor-cv/drafts";

    private static string Draft(Guid draftId) => $"/api/v1/ai/tailor-cv/drafts/{draftId}";

    /// <summary>A user with the CVMaker sample in the library, the same sample as the main Polish CV, and one offer.</summary>
    private async Task<(HttpClient Client, ProfileResponse Profile, Guid OfferId, string Marker)> UserWithOfferAsync()
    {
        var client = factory.CreateClientForNewUser();
        var sample = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct)).RootElement;
        (await client.PostJsonAsync("/api/v1/profile/import-cvmaker", sample)).EnsureSuccessStatusCode();
        (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Main", sample, IsMaster: true))).EnsureSuccessStatusCode();
        var marker = GeminiFake.NewMarker();
        var offer = await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(
            null, ".NET Developer", "Acme", DescriptionText: $"We need C#, Docker and Rust. {marker}"))).ReadJsonAsync<OfferDetails>();
        var profile = await client.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        return (client, profile, offer.Id, marker);
    }

    private static TailoringSelection Selection(ProfileResponse profile, string summary = "Programista .NET z doświadczeniem w C# i Docker.")
    {
        var first = profile.Experiences[0];
        return new TailoringSelection(
            ".NET Developer",
            summary,
            [new SkillGroupSelection("Języki", [profile.Skills[0].Skill.Id, profile.Skills[1].Skill.Id])],
            [new ExperienceSelection(first.Id, [first.Bullets[1].Id, first.Bullets[0].Id])],
            [],
            [],
            ["Rust jest wymagany, ale nie ma go w profilu."]);
    }

    [Fact]
    public async Task A_checked_proposal_is_saved_as_a_draft_the_user_reviews_and_removes()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();

        var response = await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile)));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var created = await response.ReadJsonAsync<TailoringDraftResponse>();
        Assert.Equal((offerId, "pl", "claude-code"), (created.Draft.OfferId, created.Draft.Language, created.Draft.Source));
        Assert.NotNull(created.Draft.BaseCvId);
        Assert.True(created.Draft.CreatedAt > DateTimeOffset.UtcNow.AddMinutes(-5));
        Assert.Equal("Programista .NET z doświadczeniem w C# i Docker.", created.Tailoring.Content.GetProperty("summary").GetString());
        // No stored extraction of the offer: no match, and no model call or quota for one.
        Assert.Null(created.Tailoring.Match);
        Assert.Empty(Gemini.Requests(marker));
        Assert.Equal(0, (await client.GetJsonAsync<AiUsageResponse>("/api/v1/ai/usage")).Used);

        var listed = Assert.Single(await client.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId)));
        Assert.Equal(created.Draft, listed);

        var shown = await client.GetJsonAsync<TailoringDraftResponse>(Draft(created.Draft.Id));
        Assert.Equal(created.Draft, shown.Draft);
        Assert.Equal(created.Tailoring.Selection.Experiences.Single().BulletIds, shown.Tailoring.Selection.Experiences.Single().BulletIds);
        Assert.Equal(created.Tailoring.Content.GetRawText(), shown.Tailoring.Content.GetRawText());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(new Uri(Draft(created.Draft.Id), UriKind.Relative), Ct)).StatusCode);
        Assert.Empty(await client.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId)));
        var gone = await client.GetAsync(new Uri(Draft(created.Draft.Id), UriKind.Relative), Ct);
        Assert.Equal((HttpStatusCode.NotFound, "tailoring_draft_not_found"), (gone.StatusCode, (await gone.ReadProblemAsync()).Code));
    }

    [Fact]
    public async Task A_draft_shows_the_match_of_a_stored_extraction_and_its_language()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();
        string[] required = ["C#", "Docker", "Rust"];
        Gemini.Answer(marker, new { title = ".NET Developer", requiredSkills = required });
        (await client.PostJsonAsync("/api/v1/ai/extract-offer", new ExtractOfferRequest($".NET Developer\nAcme\n\nWe need C#, Docker and Rust. {marker}"))).EnsureSuccessStatusCode();
        var calls = Gemini.Requests(marker).Count;

        var created = await (await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile, "Programista .NET."), Language: "en")))
            .ReadJsonAsync<TailoringDraftResponse>();

        Assert.Equal("en", created.Draft.Language);
        Assert.Equal("en", created.Tailoring.Content.GetProperty("settings").GetProperty("lang").GetString());
        Assert.Equal(["Rust"], created.Tailoring.Match!.Missing);
        Assert.Equal(calls, Gemini.Requests(marker).Count);
    }

    [Fact]
    public async Task Refuses_unknown_facts_a_cv_longer_than_a_page_and_technologies_outside_the_profile_and_saves_nothing()
    {
        var (client, profile, offerId, _) = await UserWithOfferAsync();
        var selection = Selection(profile);

        async Task<(HttpStatusCode Status, string? Code, JsonElement Body)> Send(TailoringSelection proposal)
        {
            var response = await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(proposal));
            var (code, body) = await response.ReadProblemAsync();
            return (response.StatusCode, code, body);
        }

        var unknown = Guid.NewGuid();
        var foreign = profile.Experiences[1].Bullets[0].Id;
        var invalid = await Send(selection with
        {
            Experiences = [new ExperienceSelection(profile.Experiences[0].Id, [foreign])],
            Projects = [new ProjectSelection(unknown, [])],
        });
        Assert.Equal((HttpStatusCode.BadRequest, "tailoring_invalid_ids"), (invalid.Status, invalid.Code));
        Assert.Equal(
            new[] { foreign.ToString(), unknown.ToString() }.Order(StringComparer.Ordinal),
            invalid.Body.GetProperty("invalidIds").EnumerateArray().Select(id => id.GetString()).Order(StringComparer.Ordinal));

        var first = profile.Experiences[0];
        var tooMany = await Send(selection with
        {
            Experiences = [new ExperienceSelection(first.Id, [.. Enumerable.Range(0, 7).Select(_ => Guid.NewGuid())])],
            Summary = new string('a', 1501),
        });
        Assert.Equal((HttpStatusCode.BadRequest, "tailoring_too_long"), (tooMany.Status, tooMany.Code));
        Assert.Equal(
            ["summary characters: 1501 (at most 1500)", $"bullets of position {first.Id}: 7 (at most 6)"],
            tooMany.Body.GetProperty("limits").EnumerateArray().Select(limit => limit.GetString()));

        var outside = await Send(selection with { Summary = "Programista .NET z doświadczeniem w C#. Pracował też z Kotlin i Rust w produkcji." });
        Assert.Equal((HttpStatusCode.BadRequest, "tailoring_unknown_technologies"), (outside.Status, outside.Code));
        var sentence = Assert.Single(outside.Body.GetProperty("sentences").EnumerateArray());
        Assert.Equal("Pracował też z Kotlin i Rust w produkcji.", sentence.GetProperty("text").GetString());
        string[] technologies = ["Kotlin", "Rust"];
        Assert.Equal(technologies, sentence.GetProperty("technologies").EnumerateArray().Select(t => t.GetString()).Order(StringComparer.Ordinal));

        Assert.Empty(await client.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId)));
    }

    [Fact]
    public async Task Never_overwrites_a_draft_and_keeps_at_most_five_for_an_offer()
    {
        var (client, profile, offerId, _) = await UserWithOfferAsync();
        var ids = new List<Guid>();
        for (var i = 0; i < 5; i++)
        {
            var response = await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile)));
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            ids.Add((await response.ReadJsonAsync<TailoringDraftResponse>()).Draft.Id);
        }

        var full = await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile)));

        Assert.Equal((HttpStatusCode.Conflict, "tailoring_drafts_full"), (full.StatusCode, (await full.ReadProblemAsync()).Code));
        Assert.Equal(ids.Order(), (await client.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId))).Select(d => d.Id).Order());
    }

    [Fact]
    public async Task Another_user_can_neither_see_nor_remove_a_draft_nor_draft_for_the_offer()
    {
        var (client, profile, offerId, _) = await UserWithOfferAsync();
        var created = await (await client.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile)))).ReadJsonAsync<TailoringDraftResponse>();
        var stranger = factory.CreateClientForNewUser();

        Assert.Equal(HttpStatusCode.NotFound, (await stranger.GetAsync(new Uri(Draft(created.Draft.Id), UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.DeleteAsync(new Uri(Draft(created.Draft.Id), UriKind.Relative), Ct)).StatusCode);
        Assert.Empty(await stranger.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId)));
        var offer = await stranger.PostJsonAsync(Drafts(offerId), new ValidateTailoringRequest(Selection(profile)));
        Assert.Equal((HttpStatusCode.NotFound, "offer_not_found"), (offer.StatusCode, (await offer.ReadProblemAsync()).Code));

        Assert.Single(await client.GetJsonAsync<List<TailoringDraftSummary>>(Drafts(offerId)));
    }
}
