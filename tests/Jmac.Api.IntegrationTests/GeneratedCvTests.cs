using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>A choice of profile facts made outside the app becomes a complete new CV, with or without an offer.</summary>
[Collection(nameof(SharedAiState))]
public sealed class GeneratedCvTests(ApiFactory factory)
{
    private const string General = "/api/v1/ai/generated-cvs";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static string ForOffer(Guid offerId) => $"/api/v1/ai/offers/{offerId}/generated-cvs";

    private static async Task<JsonObject> SampleAsync(string language = "pl")
    {
        var sample = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct))!.AsObject();
        sample["settings"]!["lang"] = language;
        return sample;
    }

    private static async Task<Guid> AddCvAsync(HttpClient client, string name, JsonObject content, bool main = true) =>
        (await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest(name, JsonSerializer.SerializeToElement(content), IsMaster: main)))
            .ReadJsonAsync<CvResponse>()).Id;

    /// <summary>A user with the CVMaker sample in the library, without any CV.</summary>
    private async Task<(HttpClient Client, ProfileResponse Profile)> UserAsync()
    {
        var client = factory.CreateClientForNewUser();
        (await client.PostJsonAsync("/api/v1/profile/import-cvmaker", await SampleAsync())).EnsureSuccessStatusCode();
        return (client, await client.GetJsonAsync<ProfileResponse>("/api/v1/profile"));
    }

    private static async Task<Guid> AddOfferAsync(HttpClient client) =>
        (await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Backend Developer", "Acme", DescriptionText: "We need C#.")))
            .ReadJsonAsync<OfferDetails>()).Id;

    private static TailoringSelection Selection(ProfileResponse profile, string? title = ".NET Developer", string? summary = "Programista .NET z doświadczeniem w C# i Docker.")
    {
        var first = profile.Experiences[0];
        return new TailoringSelection(
            title,
            summary,
            [new SkillGroupSelection("Języki", [profile.Skills[0].Skill.Id, profile.Skills[1].Skill.Id])],
            [new ExperienceSelection(first.Id, [first.Bullets[1].Id, first.Bullets[0].Id])],
            [new ProjectSelection(profile.Projects[0].Id, [profile.Projects[0].Elements[1].Id])],
            [.. profile.Certifications.Select(c => c.Id)],
            []);
    }

    private static Task<List<CvSummary>> GeneratedAsync(HttpClient client) => client.GetJsonAsync<List<CvSummary>>("/api/v1/cvs?generatedByAi=true");

    [Theory]
    [InlineData("pl")]
    [InlineData("en")]
    public async Task A_general_choice_becomes_a_complete_cv_on_the_main_cv_of_its_language(string language)
    {
        var (client, profile) = await UserAsync();
        var baseId = await AddCvAsync(client, "Main", await SampleAsync(language));

        var response = await client.PostJsonAsync(General, new GenerateCvRequest(Selection(profile), Language: language));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var created = await response.ReadJsonAsync<GeneratedCvResponse>();
        Assert.Equal($"/api/v1/cvs/{created.Id}", response.Headers.Location?.ToString());
        Assert.Equal((language, baseId, null, null), (created.Language, created.BaseCvId, created.SourceOfferId, created.Match));
        Assert.Matches(@"^\.NET Developer \d{4}-\d{2}-\d{2}$", created.Name);

        var cv = await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{created.Id}");
        Assert.Equal((true, false, 1), (cv.GeneratedByAi, cv.IsMaster, cv.VersionNo));
        var content = cv.Content;
        Assert.Equal(language, content.GetProperty("settings").GetProperty("lang").GetString());
        Assert.Equal(".NET Developer", content.GetProperty("personal").GetProperty("title").GetString());
        Assert.Equal(profile.Experiences[0].Role, Assert.Single(content.GetProperty("experience").EnumerateArray()).GetProperty("role").GetString());

        // What the profile does not decide is the main CV's, unchanged; the main CV itself too.
        var main = (await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{baseId}"));
        Assert.Equal((true, 1), (main.IsMaster, main.VersionNo));
        foreach (var section in new[] { "education", "languages", "interests" })
        {
            Assert.Equal(main.Content.GetProperty(section).GetRawText(), content.GetProperty(section).GetRawText());
        }

        Assert.Equal(
            main.Content.GetProperty("personal").GetProperty("fullName").GetString(),
            content.GetProperty("personal").GetProperty("fullName").GetString());
        Assert.Equal(main.TemplateId, cv.TemplateId);
    }

    [Fact]
    public async Task A_cv_for_an_offer_is_what_the_web_page_would_save_and_points_to_the_offer()
    {
        var (client, profile) = await UserAsync();
        await AddCvAsync(client, "Main", await SampleAsync());
        var other = await SampleAsync();
        other["personal"]!["fullName"] = "Jan Inny";
        var chosenBase = await AddCvAsync(client, "Other", other, main: false);
        var offerId = await AddOfferAsync(client);
        var selection = Selection(profile);

        var created = await (await client.PostJsonAsync(ForOffer(offerId), new GenerateCvRequest(selection, chosenBase, Name: "  CV dla Acme ")))
            .ReadJsonAsync<GeneratedCvResponse>();

        Assert.Equal(("CV dla Acme", offerId, chosenBase), (created.Name, created.SourceOfferId, created.BaseCvId));
        Assert.Equal(created.Id, Assert.Single(await client.GetJsonAsync<List<CvSummary>>($"/api/v1/cvs?sourceOfferId={offerId}")).Id);

        // The page saves the checked proposal as it is when the user keeps every section.
        var page = await (await client.PostJsonAsync($"/api/v1/ai/offers/{offerId}/tailor-cv/validate", new ValidateTailoringRequest(selection, chosenBase)))
            .ReadJsonAsync<TailoringResponse>();
        var fromPage = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Page", page.Content, SourceOfferId: offerId, Author: CvVersionAuthor.Ai)))
            .ReadJsonAsync<CvResponse>();
        var saved = await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{created.Id}");
        Assert.Equal("Jan Inny", saved.Content.GetProperty("personal").GetProperty("fullName").GetString());
        Assert.Equal(fromPage.Content.GetRawText(), saved.Content.GetRawText());
    }

    [Fact]
    public async Task The_first_cv_for_an_offer_is_chosen_for_it_and_a_cv_chosen_before_stays()
    {
        var (client, profile) = await UserAsync();
        await AddCvAsync(client, "Main", await SampleAsync());
        var offerId = await AddOfferAsync(client);

        async Task<GeneratedCvResponse> Generate(string uri, string name) =>
            await (await client.PostJsonAsync(uri, new GenerateCvRequest(Selection(profile), Name: name))).ReadJsonAsync<GeneratedCvResponse>();

        var first = await Generate(ForOffer(offerId), "First");
        var chosen = await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offerId}");
        Assert.Equal((true, "First v1"), (first.ChosenForOffer, chosen.SentCvLabel));

        var second = await Generate(ForOffer(offerId), "Second");
        var after = await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offerId}");
        Assert.Equal((false, chosen.SentCvVersionId), (second.ChosenForOffer, after.SentCvVersionId));
        Assert.Equal(
            new HashSet<Guid> { first.Id, second.Id },
            (await client.GetJsonAsync<List<CvSummary>>($"/api/v1/cvs?sourceOfferId={offerId}")).Select(cv => cv.Id).ToHashSet());

        // The choice stays the user's also when the chosen CV was deleted.
        (await client.DeleteAsync(new Uri($"/api/v1/cvs/{first.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        Assert.False((await Generate(ForOffer(offerId), "Third")).ChosenForOffer);

        // A CV for no offer changes no offer.
        Assert.Null((await Generate(General, "General")).ChosenForOffer);
        Assert.Equal(chosen.SentCvVersionId, (await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offerId}")).SentCvVersionId);
    }

    [Fact]
    public async Task Without_a_headline_or_a_language_the_base_cv_decides()
    {
        var (client, profile) = await UserAsync();
        var content = await SampleAsync("en");
        content["personal"]!["title"] = "Software Engineer";
        await AddCvAsync(client, "Main EN", content);

        var created = await (await client.PostJsonAsync(General, new GenerateCvRequest(Selection(profile, title: null)))).ReadJsonAsync<GeneratedCvResponse>();

        Assert.Equal("en", created.Language);
        Assert.StartsWith("Software Engineer 20", created.Name, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Refuses_facts_outside_the_profile_and_saves_nothing()
    {
        var (client, profile) = await UserAsync();
        await AddCvAsync(client, "Main", await SampleAsync());
        var (_, strangers) = await UserAsync();
        var selection = Selection(profile);

        async Task<(HttpStatusCode, string?)> Send(TailoringSelection proposal)
        {
            var response = await client.PostJsonAsync(General, new GenerateCvRequest(proposal));
            return (response.StatusCode, (await response.ReadProblemAsync()).Code);
        }

        Assert.Equal((HttpStatusCode.BadRequest, "tailoring_invalid_ids"), await Send(selection with { CertificationIds = [Guid.NewGuid()] }));
        Assert.Equal(
            (HttpStatusCode.BadRequest, "tailoring_invalid_ids"),
            await Send(selection with { Experiences = [new ExperienceSelection(strangers.Experiences[0].Id, [])] }));
        Assert.Equal(
            (HttpStatusCode.BadRequest, "tailoring_unknown_technologies"),
            await Send(selection with { Summary = "Pracował z Kotlin i Rust w produkcji." }));
        Assert.Equal((HttpStatusCode.BadRequest, "tailoring_too_long"), await Send(selection with { Summary = new string('a', 1501) }));
        Assert.Equal(
            (HttpStatusCode.BadRequest, "cv_selection_empty"),
            await Send(selection with { Experiences = [], Projects = [], SkillGroups = [] }));

        Assert.Empty(await GeneratedAsync(client));
    }

    [Fact]
    public async Task Says_what_is_missing_a_base_cv_the_named_cv_or_the_offer()
    {
        var (client, profile) = await UserAsync();
        var request = new GenerateCvRequest(Selection(profile));

        async Task<(HttpStatusCode, string?)> Send(string uri, GenerateCvRequest body)
        {
            var response = await client.PostJsonAsync(uri, body);
            return (response.StatusCode, (await response.ReadProblemAsync()).Code);
        }

        Assert.Equal((HttpStatusCode.UnprocessableEntity, "cv_base_missing"), await Send(General, request));
        await AddCvAsync(client, "Main", await SampleAsync());
        Assert.Equal((HttpStatusCode.UnprocessableEntity, "cv_base_missing"), await Send(General, request with { Language = "en" }));
        Assert.Equal((HttpStatusCode.NotFound, "cv_not_found"), await Send(General, request with { BaseCvId = Guid.NewGuid() }));

        // Another user's offer and CV are not there either.
        var (stranger, _) = await UserAsync();
        Assert.Equal((HttpStatusCode.NotFound, "offer_not_found"), await Send(ForOffer(await AddOfferAsync(stranger)), request));
        Assert.Equal(
            (HttpStatusCode.NotFound, "cv_not_found"),
            await Send(General, request with { BaseCvId = await AddCvAsync(stranger, "Main", await SampleAsync()) }));
        Assert.Empty(await GeneratedAsync(client));
    }

    [Fact]
    public async Task A_repeated_request_saves_once()
    {
        var (client, profile) = await UserAsync();
        await AddCvAsync(client, "Main", await SampleAsync());
        var key = Guid.NewGuid().ToString();

        var first = await (await SendAsync(client, profile, key)).ReadJsonAsync<GeneratedCvResponse>();
        var again = await SendAsync(client, profile, key);

        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
        Assert.Equal(first.Id, (await again.ReadJsonAsync<GeneratedCvResponse>()).Id);
        Assert.Single(await GeneratedAsync(client));
    }

    [Fact]
    public async Task At_most_twenty_are_generated_within_an_hour_also_when_they_are_deleted()
    {
        var (client, profile) = await UserAsync();
        await AddCvAsync(client, "Main", await SampleAsync());
        var content = JsonSerializer.SerializeToElement(await SampleAsync());
        for (var i = 0; i < CvTailor.MaxGenerated; i++)
        {
            var cv = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest($"CV {i}", content, Author: CvVersionAuthor.Ai))).ReadJsonAsync<CvResponse>();
            (await client.DeleteAsync(new Uri($"/api/v1/cvs/{cv.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        }

        var key = Guid.NewGuid().ToString();
        for (var attempt = 0; attempt < 2; attempt++)
        {
            // The refusal passes with time, so it is not kept for a repeated request.
            var refused = await SendAsync(client, profile, key);
            Assert.Equal((HttpStatusCode.TooManyRequests, "generated_cvs_limit"), (refused.StatusCode, (await refused.ReadProblemAsync()).Code));
            Assert.False(refused.Headers.Contains("Idempotent-Replayed"));
        }

        Assert.Empty(await GeneratedAsync(client));
    }

    private static Task<HttpResponseMessage> SendAsync(HttpClient client, ProfileResponse profile, string key)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri(General, UriKind.Relative))
        {
            Content = JsonContent.Create(new GenerateCvRequest(Selection(profile)), options: HttpJson.Options),
        };
        request.Headers.Add("Idempotency-Key", key);
        return client.SendAsync(request, Ct);
    }
}
