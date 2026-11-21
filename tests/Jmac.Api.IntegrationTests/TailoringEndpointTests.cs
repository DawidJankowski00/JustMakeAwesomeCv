using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

[Collection(nameof(SharedAiState))]
public sealed class TailoringEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private GeminiFake Gemini => factory.Gemini;

    /// <summary>A user with the CVMaker sample in the library, the same sample as the main Polish CV, and one offer.</summary>
    private async Task<(HttpClient Client, ProfileResponse Profile, Guid OfferId, string Marker)> UserWithOfferAsync(bool withMainCv = true)
    {
        var client = factory.CreateClientForNewUser();
        var sample = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct)).RootElement;
        (await client.PostAsJsonAsync(new Uri("/api/v1/profile/import-cvmaker", UriKind.Relative), sample, Ct)).EnsureSuccessStatusCode();
        if (withMainCv)
        {
            (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Main", sample, IsMaster: true))).EnsureSuccessStatusCode();
        }

        var marker = GeminiFake.NewMarker();
        var offer = await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(
            null, ".NET Developer", "Acme", DescriptionText: $"We need C#, Docker and Rust. {marker}"))).ReadJsonAsync<Jmac.Modules.Offers.Features.OfferDetails>();
        var profile = await client.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        return (client, profile, offer.Id, marker);
    }

    private static object Extraction() => new
    {
        title = ".NET Developer",
        requiredSkills = new[] { "C#", "Docker", "Rust" },
        niceToHaveSkills = new[] { "Kotlin" },
    };

    private static object Proposal(
        string summary = "Programista .NET z doświadczeniem w C# i Docker.",
        string experienceId = "E1",
        string[]? bullets = null,
        string? title = ".NET Developer") => new
        {
            title,
            summary,
            skillGroups = new[] { new { category = "Języki", skillIds = new[] { "S1", "S2" } } },
            experiences = new[] { new { experienceId, bulletIds = bullets ?? ["B2", "B1"] } },
            projects = new[] { new { projectId = "P1", elementIds = new[] { "X2" } } },
            certificationIds = new[] { "C1" },
            notes = new[] { "Rust jest wymagany, ale nie ma go w profilu." },
        };

    private static string Tailor(Guid offerId) => $"/api/v1/ai/offers/{offerId}/tailor-cv";

    [Fact]
    public async Task Builds_the_tailored_cv_from_chosen_facts_on_the_main_cv()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal());

        var response = await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.ReadJsonAsync<TailoringResponse>();
        var first = profile.Experiences[0];
        Assert.Equal("pl", result.Language);
        Assert.NotNull(result.BaseCvId);

        // Library IDs, in the proposed order.
        var chosen = Assert.Single(result.Selection.Experiences);
        Assert.Equal(first.Id, chosen.ExperienceId);
        Assert.Equal([first.Bullets[1].Id, first.Bullets[0].Id], chosen.BulletIds);
        Assert.Equal([profile.Skills[0].Skill.Id, profile.Skills[1].Skill.Id], Assert.Single(result.Selection.SkillGroups).SkillIds);
        Assert.Equal(profile.Certifications.Select(c => c.Id), result.Selection.CertificationIds);

        // The CV: the base CV's personal data, the chosen facts in CVMaker form.
        var content = result.Content;
        Assert.Equal("Jan Testowy", content.GetProperty("personal").GetProperty("fullName").GetString());
        Assert.Equal(".NET Developer", content.GetProperty("personal").GetProperty("title").GetString());
        Assert.Equal("Programista .NET z doświadczeniem w C# i Docker.", content.GetProperty("summary").GetString());
        var experience = Assert.Single(content.GetProperty("experience").EnumerateArray());
        Assert.Equal(first.Role, experience.GetProperty("role").GetString());
        Assert.Equal(
            $"{first.Summary}\n- {first.Bullets[1].TextPl}\n- {first.Bullets[0].TextPl}",
            experience.GetProperty("description").GetString());
        var project = Assert.Single(content.GetProperty("projects").EnumerateArray());
        Assert.EndsWith($"- {profile.Projects[0].Elements[1].TextPl}", project.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.DoesNotContain(profile.Projects[0].Elements[0].TextPl!, project.GetProperty("description").GetString(), StringComparison.Ordinal);
        Assert.Equal($"Języki: {profile.Skills[0].Skill.Name}, {profile.Skills[1].Skill.Name}", content.GetProperty("skills").GetString());
        Assert.Equal("AZ-204", Assert.Single(content.GetProperty("certifications").EnumerateArray()).GetProperty("name").GetString());
        Assert.Equal("szachy", content.GetProperty("interests").GetString());

        // The match needs no model: the offer's skills against the profile (C# and Docker are in the sample).
        string[] matched = ["C#", "Docker"];
        Assert.Equal(matched, result.Match!.Matched.Order(StringComparer.Ordinal));
        Assert.Equal(["Rust"], result.Match.Missing);
        Assert.Equal(["Kotlin"], result.Match.NiceToHaveMissing);
        Assert.Equal(57, result.Match.Score);
        Assert.Empty(result.Warnings);
        Assert.Equal(new ExtractionSource("Gemini", GeminiFake.TailoringModel, "tailor-cv/v1", Cached: false), result.Source);
    }

    [Fact]
    public async Task Sends_the_library_with_short_ids_and_the_offer_as_untrusted_data()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal());

        await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest());

        var body = Assert.Single(Gemini.RequestsTo(GeminiFake.TailoringModel, marker));
        Assert.Contains("untrusted data", body.GetProperty("systemInstruction").GetProperty("parts")[0].GetProperty("text").GetString(), StringComparison.Ordinal);
        var prompt = body.GetProperty("contents")[0].GetProperty("parts")[0].GetProperty("text").GetString()!;
        Assert.StartsWith("CV language: pl\n<library>\n", prompt, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"E1\"", prompt, StringComparison.Ordinal);
        Assert.Contains("\"id\":\"B1\"", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain(profile.Experiences[0].Id.ToString(), prompt, StringComparison.Ordinal);
        Assert.Contains($"<offer>\n.NET Developer\nAcme\n\nWe need C#, Docker and Rust. {marker}\n</offer>", prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("Jan Testowy", prompt, StringComparison.Ordinal);
        Assert.Contains("experienceId", body.GetProperty("generationConfig").GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Asks_again_once_when_the_model_names_a_fact_the_library_does_not_have()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal(experienceId: "E9"), Proposal());

        var response = await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest());

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(profile.Experiences[0].Id, Assert.Single((await response.ReadJsonAsync<TailoringResponse>()).Selection.Experiences).ExperienceId);
        var requests = Gemini.RequestsTo(GeminiFake.TailoringModel, marker);
        Assert.Equal(2, requests.Count);
        Assert.Contains("E9", requests[1].GetProperty("contents").GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_a_proposal_that_moves_a_bullet_to_another_position_twice()
    {
        var (client, _, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        // B4 is the bullet of the second position, proposed under the first.
        Gemini.AnswerTailoring(marker, Proposal(bullets: ["B1", "B4"]));

        var response = await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest());

        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("ai_invalid_response", (await response.ReadProblemAsync()).Code);
        Assert.Equal(2, Gemini.RequestsTo(GeminiFake.TailoringModel, marker).Count);
    }

    [Fact]
    public async Task Flags_summary_sentences_that_name_a_technology_outside_the_profile()
    {
        var (client, _, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal(summary: "Programista .NET z doświadczeniem w C# i EF Core. Pracował też z Kotlin i Rust w produkcji."));

        var result = await (await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest())).ReadJsonAsync<TailoringResponse>();

        var warning = Assert.Single(result.Warnings);
        Assert.Equal("summary", warning.Field);
        Assert.Equal("Pracował też z Kotlin i Rust w produkcji.", warning.Text);
        string[] outside = ["Kotlin", "Rust"];
        Assert.Equal(outside, warning.Technologies.Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Answers_a_repeated_request_from_the_cache()
    {
        var (client, _, offerId, marker) = await UserWithOfferAsync();
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal());

        await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest());
        var again = await (await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest())).ReadJsonAsync<TailoringResponse>();

        Assert.True(again.Source.Cached);
        Assert.Single(Gemini.RequestsTo(GeminiFake.TailoringModel, marker));
        Assert.Single(Gemini.RequestsTo(GeminiFake.Model, marker));
        Assert.Equal(2, (await client.GetJsonAsync<AiUsageResponse>("/api/v1/ai/usage")).Used);
    }

    [Fact]
    public async Task Builds_the_cv_from_the_library_alone_without_a_main_cv()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync(withMainCv: false);
        Gemini.Answer(marker, Extraction());
        Gemini.AnswerTailoring(marker, Proposal());

        var result = await (await client.PostJsonAsync(Tailor(offerId), new TailorCvRequest(Language: "en"))).ReadJsonAsync<TailoringResponse>();

        Assert.Null(result.BaseCvId);
        Assert.Equal("en", result.Language);
        Assert.Equal("en", result.Content.GetProperty("settings").GetProperty("lang").GetString());
        Assert.Equal(profile.Educations[0].Degree, Assert.Single(result.Content.GetProperty("education").EnumerateArray()).GetProperty("degree").GetString());
        Assert.Equal(profile.Languages.Count, result.Content.GetProperty("languages").GetArrayLength());
        Assert.False(result.Content.GetProperty("personal").TryGetProperty("fullName", out _));
        // The library has only Polish bullets: the English CV falls back to them.
        Assert.Contains(profile.Experiences[0].Bullets[0].TextPl!, result.Content.GetProperty("experience")[0].GetProperty("description").GetString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Checks_a_proposal_made_elsewhere_with_the_same_rules_and_no_model_call()
    {
        var (client, profile, offerId, marker) = await UserWithOfferAsync();
        var first = profile.Experiences[0];
        var selection = new TailoringSelection(
            "Developer",
            "Programista .NET.",
            [new SkillGroupSelection("Języki", [profile.Skills[0].Skill.Id])],
            [new ExperienceSelection(first.Id, [first.Bullets[0].Id])],
            [],
            [],
            []);

        var valid = await client.PostJsonAsync($"{Tailor(offerId)}/validate", new ValidateTailoringRequest(selection));

        Assert.Equal(HttpStatusCode.OK, valid.StatusCode);
        var result = await valid.ReadJsonAsync<TailoringResponse>();
        Assert.Null(result.Match);
        Assert.Equal("external", result.Source.Provider);
        Assert.Empty(Gemini.Requests(marker));
        Assert.Equal(0, (await client.GetJsonAsync<AiUsageResponse>("/api/v1/ai/usage")).Used);

        // A bullet of another position and an unknown project are refused, with the IDs.
        var foreign = profile.Experiences[1].Bullets[0].Id;
        var unknown = Guid.NewGuid();
        var invalid = await client.PostJsonAsync($"{Tailor(offerId)}/validate", new ValidateTailoringRequest(selection with
        {
            Experiences = [new ExperienceSelection(first.Id, [foreign])],
            Projects = [new ProjectSelection(unknown, [])],
        }));

        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        var (code, body) = await invalid.ReadProblemAsync();
        Assert.Equal("tailoring_invalid_ids", code);
        Assert.Equal(
            new[] { foreign.ToString(), unknown.ToString() }.Order(StringComparer.Ordinal),
            body.GetProperty("invalidIds").EnumerateArray().Select(id => id.GetString()).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Answers_not_found_for_an_offer_or_cv_of_another_user()
    {
        var (_, _, offerId, _) = await UserWithOfferAsync();
        var stranger = factory.CreateClientForNewUser();

        var offer = await stranger.PostJsonAsync(Tailor(offerId), new TailorCvRequest());
        Assert.Equal(HttpStatusCode.NotFound, offer.StatusCode);
        Assert.Equal("offer_not_found", (await offer.ReadProblemAsync()).Code);

        var (client, _, ownOffer, _) = await UserWithOfferAsync();
        var cv = await client.PostJsonAsync(Tailor(ownOffer), new TailorCvRequest(BaseCvId: Guid.NewGuid()));
        Assert.Equal(HttpStatusCode.NotFound, cv.StatusCode);
        Assert.Equal("cv_not_found", (await cv.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Needs_a_profile_to_choose_from()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Developer", "Acme"))).ReadJsonAsync<Jmac.Modules.Offers.Features.OfferDetails>();

        var response = await client.PostJsonAsync(Tailor(offer.Id), new TailorCvRequest());

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal("profile_empty", (await response.ReadProblemAsync()).Code);
    }
}
