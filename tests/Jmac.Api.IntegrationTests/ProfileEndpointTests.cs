using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Profile.Domain;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

public sealed class ProfileEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("js", "JavaScript")]
    [InlineData("c#", "C#")]
    [InlineData("k8s", "Kubernetes")]
    [InlineData("postgres", "PostgreSQL")]
    [InlineData("asp.net", "ASP.NET Core")]
    public async Task Skill_search_resolves_aliases(string query, string expected)
    {
        var client = factory.CreateClientForNewUser();

        var results = await client.GetJsonAsync<List<SkillResponse>>($"/api/v1/skills/search?q={Uri.EscapeDataString(query)}");

        Assert.Equal(expected, results[0].Name);
    }

    [Fact]
    public async Task Skills_are_replaced_by_id_or_name_and_unknown_names_stay_private()
    {
        var owner = factory.CreateClientForNewUser();
        var csharp = (await owner.GetJsonAsync<List<SkillResponse>>("/api/v1/skills/search?q=csharp"))[0];
        var unique = $"InternalFramework{Guid.NewGuid():N}"[..30];

        var response = await owner.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest(
        [
            new UserSkillRequest(csharp.Id, null, Level: 5, YearsOfExperience: 4, IsHighlighted: true),
            new UserSkillRequest(null, "k8s", Level: 2),
            new UserSkillRequest(null, unique),
        ]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var skills = await response.ReadJsonAsync<List<UserSkillResponse>>();
        Assert.Equal(
            new[] { "C#", "Kubernetes", unique }.Order(StringComparer.Ordinal),
            skills.Select(s => s.Skill.Name).Order(StringComparer.Ordinal));
        Assert.False(skills.Single(s => s.Skill.Name == unique).Skill.IsApproved);
        Assert.True(skills.Single(s => s.Skill.Name == "C#").IsHighlighted);

        var strangerSearch = await factory.CreateClientForNewUser().GetJsonAsync<List<SkillResponse>>($"/api/v1/skills/search?q={unique}");
        var ownerSearch = await owner.GetJsonAsync<List<SkillResponse>>($"/api/v1/skills/search?q={unique}");
        Assert.Empty(strangerSearch);
        Assert.Single(ownerSearch);

        var replaced = await owner.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(csharp.Id, null)]));
        Assert.Single(await replaced.ReadJsonAsync<List<UserSkillResponse>>());
    }

    [Fact]
    public async Task Updating_an_experience_keeps_the_ids_of_listed_bullets()
    {
        var client = factory.CreateClientForNewUser();
        var created = await (await client.PostJsonAsync("/api/v1/profile/experiences", new ExperienceRequest(
            "Developer", "Acme", null, "2023", "present", null, null, null, ".NET",
            0, [new TextItemRequest(null, "Pierwszy", "First"), new TextItemRequest(null, "Drugi", "Second")])))
            .ReadJsonAsync<ExperienceResponse>();
        var first = created.Bullets[0];

        var update = await client.PutJsonAsync($"/api/v1/profile/experiences/{created.Id}", new ExperienceRequest(
            "Senior Developer", "Acme", null, "2023", "present", null, null, null, ".NET", 0,
            [new TextItemRequest(null, "Nowy", "New"), new TextItemRequest(first.Id, "Pierwszy (zmieniony)", "First (edited)")]));

        var updated = await update.ReadJsonAsync<ExperienceResponse>();
        Assert.Equal("Senior Developer", updated.Role);
        Assert.Equal(2, updated.Bullets.Count);
        Assert.Equal(first.Id, updated.Bullets[1].Id);
        Assert.Equal("First (edited)", updated.Bullets[1].TextEn);
        Assert.DoesNotContain(updated.Bullets, b => b.Id == created.Bullets[1].Id);
    }

    [Fact]
    public async Task Another_user_cannot_change_or_delete_profile_items()
    {
        var owner = factory.CreateClientForNewUser();
        var certification = await (await owner.PostJsonAsync("/api/v1/profile/certifications",
            new CertificationRequest("AZ-204", "Microsoft", "2024", null, null, 0))).ReadJsonAsync<CertificationResponse>();
        var stranger = factory.CreateClientForNewUser();

        var update = await stranger.PutJsonAsync($"/api/v1/profile/certifications/{certification.Id}",
            new CertificationRequest("Hacked", null, null, null, null, 0));
        var delete = await stranger.DeleteAsync(new Uri($"/api/v1/profile/certifications/{certification.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, update.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, delete.StatusCode);
        var profile = await owner.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        Assert.Equal("AZ-204", Assert.Single(profile.Certifications).Name);
    }

    [Fact]
    public async Task CvMaker_import_splits_the_document_into_the_library()
    {
        var client = factory.CreateClientForNewUser();
        var document = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct));

        var response = await client.PostAsJsonAsync(new Uri("/api/v1/profile/import-cvmaker", UriKind.Relative), document.RootElement, Ct);
        var again = await client.PostAsJsonAsync(new Uri("/api/v1/profile/import-cvmaker?replace=true", UriKind.Relative), document.RootElement, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.ReadJsonAsync<ImportResult>();
        Assert.Equal(new ImportResult(Experiences: 2, Bullets: 4, Projects: 1, ProjectElements: 2, Certifications: 1, Educations: 1,
            Languages: 2, Skills: result.Skills, NewCatalogSkills: result.NewCatalogSkills), result);
        Assert.True(result.Skills >= 12);

        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        var profile = await client.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        Assert.Equal(2, profile.Experiences.Count);
        var freelance = profile.Experiences[0];
        Assert.Equal("System zamówień dla lokalnej firmy.", freelance.Summary);
        Assert.Equal(
            ["Zaprojektowałem modularny monolit (8 modułów)", "Testy integracyjne z Testcontainers", "CI w GitHub Actions"],
            freelance.Bullets.Select(b => b.TextPl));
        Assert.All(freelance.Bullets, b => Assert.Null(b.TextEn));
        Assert.Equal(["~1200 testów, pokrycie 96%", "Wdrożenie na Render"], profile.Projects[0].Elements.Select(e => e.TextPl));
        Assert.Contains(profile.Skills, s => s.Skill.Slug == "javascript");
        Assert.Contains(profile.Skills, s => s.Skill.Slug == "kubernetes");
        Assert.Contains(profile.Skills, s => s.Skill.Name == "MyInternalTool" && !s.Skill.IsApproved);
    }

    [Fact]
    public async Task Invalid_experience_returns_field_errors()
    {
        var client = factory.CreateClientForNewUser();

        var response = await client.PostJsonAsync("/api/v1/profile/experiences", new ExperienceRequest(
            "", "Acme", null, null, null, new DateOnly(2024, 1, 1), new DateOnly(2023, 1, 1), null, null, 0,
            [new TextItemRequest(null, " ", null)]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var (_, body) = await response.ReadProblemAsync();
        var errors = body.GetProperty("errors");
        Assert.True(errors.TryGetProperty("Role", out _));
        Assert.True(errors.TryGetProperty("EndDate", out _));
        Assert.True(errors.TryGetProperty("Bullets[0]", out _));
    }

    [Fact]
    public async Task Private_skills_of_one_user_are_never_matched_for_another()
    {
        var name = $"SecretTool{Guid.NewGuid():N}"[..24];
        var owner = factory.CreateClientForNewUser();
        var ownerSkills = await (await owner.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(null, name)])))
            .ReadJsonAsync<List<UserSkillResponse>>();
        var other = factory.CreateClientForNewUser();

        var otherSkills = await (await other.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(null, name.ToLowerInvariant())])))
            .ReadJsonAsync<List<UserSkillResponse>>();
        var foreignById = await other.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(ownerSkills[0].Skill.Id, null)]));

        Assert.NotEqual(ownerSkills[0].Skill.Id, otherSkills[0].Skill.Id);
        Assert.False(otherSkills[0].Skill.IsApproved);
        Assert.Equal(HttpStatusCode.BadRequest, foreignById.StatusCode);
        Assert.Equal(ownerSkills[0].Skill.Id, Assert.Single(await owner.GetJsonAsync<List<SkillResponse>>($"/api/v1/skills/search?q={name}")).Id);
    }

    [Fact]
    public async Task Import_trims_values_longer_than_the_columns()
    {
        var client = factory.CreateClientForNewUser();
        var longText = new string('x', 5000);
        var document = JsonDocument.Parse(JsonSerializer.Serialize(new
        {
            settings = new { lang = "en" },
            experience = new[] { new { role = longText, company = "Acme", start = longText, description = "- " + longText, tech = longText } },
            skills = "Narzędzia i infrastruktura chmurowa: MyLongCategoryTool",
        })).RootElement;

        var response = await client.PostAsJsonAsync(new Uri("/api/v1/profile/import-cvmaker?replace=true", UriKind.Relative), document, Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var profile = await client.GetJsonAsync<ProfileResponse>("/api/v1/profile");
        var experience = Assert.Single(profile.Experiences);
        Assert.Equal(200, experience.Role.Length);
        Assert.Equal(1000, experience.Bullets[0].TextEn!.Length);
        Assert.Contains(profile.Skills, s => s.Skill.Name == "MyLongCategoryTool" && s.Skill.Category.Length <= 20);
    }

    [Fact]
    public void Seeded_catalogue_has_unique_slugs_and_aliases_point_to_existing_skills()
    {
        var ids = SkillCatalogSeed.Skills.Select(s => s.Id).ToHashSet();

        Assert.True(SkillCatalogSeed.Skills.Count >= 200);
        Assert.Equal(SkillCatalogSeed.Skills.Count, SkillCatalogSeed.Skills.Select(s => s.Slug).Distinct().Count());
        Assert.All(SkillCatalogSeed.Aliases, alias => Assert.Contains(alias.SkillId, ids));
        Assert.Equal(Skill.SeedId("csharp"), SkillCatalogSeed.Skills.Single(s => s.Name == "C#").Id);
    }
}
