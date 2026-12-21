using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>An edit that names a technology missing from the profile is saved, and the answer says where it is.</summary>
public sealed class CvWarningTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_technology_the_profile_does_not_have_is_saved_and_named()
    {
        var (client, id, etag) = await CvAsync(["C#", "Docker"], new { summary = "Programista C#.", skills = "C#" });

        var result = await EditAsync(client, id, etag, Set("summary", "Programista C# i Docker. Zna też k8s oraz Rust.", "Programista C#."));

        Assert.Equal("Programista C# i Docker. Zna też k8s oraz Rust.", result.Cv.Content.GetProperty("summary").GetString());
        var warning = Assert.Single(result.Warnings);
        Assert.Equal("summary", warning.Place);
        Assert.Equal(["Kubernetes", "Rust"], warning.Technologies.Order(StringComparer.Ordinal));
        AssertSame(result.Warnings, await WarningsAsync(client, id, 2));
        Assert.Equal(2, (await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{id}")).VersionNo);
    }

    [Fact]
    public async Task Known_technologies_and_other_words_give_no_warning()
    {
        var (client, id, etag) = await CvAsync(["C#", "Docker"], new { summary = "" });

        var result = await EditAsync(client, id, etag, Set("summary", "C#, docker i praca w zespole."), Set("personal.title", ".NET Developer"));

        Assert.DoesNotContain(result.Warnings, w => w.Place == "summary");
    }

    [Fact]
    public async Task What_the_cv_named_before_is_not_reported_again()
    {
        var (client, id, etag) = await CvAsync(["C#"], new
        {
            summary = "Programista C#.",
            projects = new[] { new { name = "Demo", description = "Silnik w Rust.", tech = "Rust" }, new { name = "Inny", description = "Test", tech = "" } },
        });

        var result = await EditAsync(client, id, etag,
            Set("summary", "Programista C# i Rust, trochę Kotlin.", "Programista C#."),
            new CvEdit(CvEditOperation.ReplaceText, "projects[0].description", Json("Szybki silnik"), Find: "Silnik"),
            new CvEdit(CvEditOperation.Move, "projects[0]", Expected: Json(new { name = "Demo" }), To: 1));

        var warning = Assert.Single(result.Warnings);
        Assert.Equal("summary", warning.Place);
        Assert.Equal(["Kotlin"], warning.Technologies);
    }

    [Fact]
    public async Task Without_a_profile_every_technology_is_named_at_its_place()
    {
        var (client, id, etag) = await CvAsync([], new { summary = "Dzień dobry." });

        var result = await EditAsync(client, id, etag,
            Set("skills", "Języki: C#, Go\nNarzędzia: Docker"),
            new CvEdit(CvEditOperation.Add, "projects", Json(new { name = "Sklep", description = "Backend w Rust." })),
            new CvEdit(CvEditOperation.Add, "projects", Json(new { name = "Blog w React", tech = "- C" }), To: 0));

        Assert.Equal(
            ["projects[0].name: React", "projects[0].tech: C", "projects[1].description: Rust", "skills: C#, Docker, Go"],
            result.Warnings.Select(w => $"{w.Place}: {string.Join(", ", w.Technologies.Order(StringComparer.Ordinal))}").Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task Companies_schools_and_links_are_no_technologies()
    {
        var (client, id, etag) = await CvAsync([], new { summary = "Dzień dobry." });

        var result = await EditAsync(client, id, etag,
            Set("personal.website", "https://example.com/docker"),
            new CvEdit(CvEditOperation.Add, "experience", Json(new { role = "Tester", company = "Docker", location = "Rust" })),
            new CvEdit(CvEditOperation.Add, "certifications", Json(new { name = "Prawo jazdy", issuer = "Kubernetes" })),
            new CvEdit(CvEditOperation.Add, "projects", Json(new { name = "Sklep", link = "https://example.com/react" })));

        Assert.Empty(result.Warnings);
    }

    [Fact]
    public async Task A_technology_added_to_the_profile_later_is_no_longer_reported()
    {
        var (client, id, etag) = await CvAsync(["C#"], new { summary = "Programista C#." });
        await EditAsync(client, id, etag, Set("summary", "Programista Rust.", "Programista C#."));
        Assert.Equal(["Rust"], Assert.Single(await WarningsAsync(client, id, 2)).Technologies);

        await SkillsAsync(client, "C#", "Rust");

        Assert.Empty(await WarningsAsync(client, id, 2));
    }

    [Fact]
    public async Task The_warnings_of_a_version_are_those_of_its_own_change()
    {
        var (client, id, etag) = await CvAsync([], new { summary = "Zna Docker." });
        await EditAsync(client, id, etag, Set("summary", "Zna Rust.", "Zna Docker."));

        // Of the first version nothing is a change, and the next one is compared with the one before it.
        Assert.Empty(await WarningsAsync(client, id, 1));
        Assert.Equal(["Rust"], Assert.Single(await WarningsAsync(client, id, 2)).Technologies);

        foreach (var (who, version) in new[] { (client, 3), (factory.CreateClientForNewUser(), 2) })
        {
            Assert.Equal(HttpStatusCode.NotFound, (await who.GetAsync(new Uri($"/api/v1/cvs/{id}/versions/{version}/warnings", UriKind.Relative), Ct)).StatusCode);
        }
    }

    [Fact]
    public async Task The_profile_of_another_user_does_not_count()
    {
        var other = factory.CreateClientForNewUser();
        await SkillsAsync(other, "Rust");
        var (client, id, etag) = await CvAsync(["C#"], new { summary = "" });

        var result = await EditAsync(client, id, etag, Set("summary", "Rust"));

        Assert.Equal(["Rust"], Assert.Single(result.Warnings).Technologies);
    }

    private static void AssertSame(IReadOnlyList<CvTechnologyWarning> expected, List<CvTechnologyWarning> actual) =>
        Assert.Equal(JsonSerializer.Serialize(expected), JsonSerializer.Serialize(actual));

    private static CvEdit Set(string place, string value, string? expected = null) =>
        new(CvEditOperation.Set, place, Json(value), expected is null ? null : Json(expected));

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    private static async Task SkillsAsync(HttpClient client, params string[] names) =>
        (await client.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([.. names.Select(name => new UserSkillRequest(null, name))]))).EnsureSuccessStatusCode();

    private static Task<List<CvTechnologyWarning>> WarningsAsync(HttpClient client, Guid id, int versionNo) =>
        client.GetJsonAsync<List<CvTechnologyWarning>>($"/api/v1/cvs/{id}/versions/{versionNo}/warnings");

    private async Task<(HttpClient Client, Guid Id, string ETag)> CvAsync(string[] skills, object content)
    {
        var client = factory.CreateClientForNewUser();
        if (skills.Length > 0)
        {
            await SkillsAsync(client, skills);
        }

        var created = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Json(content)));
        return (client, (await created.ReadJsonAsync<CvResponse>()).Id, created.Headers.ETag!.ToString());
    }

    private static async Task<EditCvResponse> EditAsync(HttpClient client, Guid id, string etag, params CvEdit[] edits)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/cvs/{id}/edits", UriKind.Relative))
        {
            Content = JsonContent.Create(new EditCvRequest(edits), options: HttpJson.Options),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);
        var response = await client.SendAsync(request, Ct);
        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        return await response.ReadJsonAsync<EditCvResponse>();
    }
}
