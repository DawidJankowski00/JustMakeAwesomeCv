using System.Net.Http.Headers;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Mcp;
using Jmac.Mcp.Tools;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Profile.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;
using ModelContextProtocol;

namespace Jmac.Mcp.IntegrationTests;

/// <summary>
/// The user talks about one of their CVs and Claude changes it with edit_cv, undo_cv_change and redo_cv_change, against the
/// real API: only the named places change, in the CV the user means, and contact and health data never come back.
/// </summary>
public sealed class CvEditToolTests(ApiFactory factory) : IClassFixture<ApiFactory>, IAsyncLifetime
{
    private readonly string _token = TestTokens.For($"mcp-edits-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private McpTestData _data = null!;
    private HttpClient _web = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private CvEditTools Tools => _data.Services.GetRequiredService<CvEditTools>();

    public async ValueTask InitializeAsync()
    {
        var signIn = new SharedSignIn(_token);
        _data = await McpTestData.CreateAsync(
            options => options.ApiBaseUrl = factory.Server.BaseAddress,
            services =>
            {
                services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new ApiServerHandlers(factory.Server));
                services.AddSingleton<IAuthService>(signIn);
            },
            Ct);
        await signIn.RestoreAsync(Ct);
        await _data.Services.GetRequiredService<LocalAccountData>().UseAsync(signIn.SignedIn!, Ct);
        await AllowAsync(true);
        _web = factory.CreateClient();
        _web.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _token);
    }

    public async ValueTask DisposeAsync()
    {
        _web.Dispose();
        await _data.DisposeAsync();
    }

    [Fact]
    public async Task Main_pl_is_the_main_cv_in_polish_and_only_the_named_place_changes()
    {
        var polish = await CvAsync("Backend", Content("pl"), main: true);
        var english = await CvAsync("Backend EN", Content("en"), main: true);

        var result = await Tools.EditCvAsync("main PL", [new CvEditItem("replaceText", "summary", Json("ośmioletnim"), Find: "pięcioletnim")], Ct);

        Assert.Equal((polish.Id, 2, true, false), (result.Cv.Id, result.Cv.VersionNo, result.CanUndo, result.CanRedo));
        var change = Assert.Single(result.Changes);
        Assert.Equal(("replaceText", "summary", false), (change.Op, change.Place, change.Hidden));
        Assert.Equal("Programista z pięcioletnim stażem.", change.Before!.Value.GetString());
        Assert.Equal("Programista z ośmioletnim stażem.", change.After!.Value.GetString());
        Assert.EndsWith($"/editor/{polish.Id}", result.Address, StringComparison.Ordinal);

        var expected = System.Text.Json.Nodes.JsonNode.Parse(polish.Content.GetRawText())!;
        expected["summary"] = "Programista z ośmioletnim stażem.";
        Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(expected, System.Text.Json.Nodes.JsonNode.Parse((await SavedAsync(polish.Id)).Content.GetRawText())));
        Assert.Equal(1, (await SavedAsync(english.Id)).VersionNo);
    }

    [Theory]
    [InlineData("main pl", "pl")]
    [InlineData("Main CV in Polish", "pl")]
    [InlineData("główne CV po polsku", "pl")]
    [InlineData("MAIN EN", "en")]
    [InlineData("moje główne cv po angielsku", "en")]
    [InlineData("zazolc gesla", "name")]
    [InlineData("  ZAŻÓŁĆ   gęślą ", "name")]
    public async Task The_cv_is_found_by_the_words_the_user_says(string said, string which)
    {
        var ids = new Dictionary<string, Guid>
        {
            ["pl"] = (await CvAsync("A", Content("pl"), main: true)).Id,
            ["en"] = (await CvAsync("B", Content("en"), main: true)).Id,
            ["name"] = (await CvAsync("Zażółć gęślą", Content("pl"))).Id,
        };
        var result = await Tools.EditCvAsync(said, [new CvEditItem("set", "interests", Json("Szachy"))], Ct);

        Assert.Equal(ids[which], result.Cv.Id);
    }

    [Fact]
    public async Task An_unclear_cv_is_answered_with_the_list_and_nothing_changes()
    {
        var first = await CvAsync("Acme", Content("pl"));
        var second = await CvAsync("ACME", Content("en"));
        CvEditItem[] edits = [new("set", "interests", Json("Szachy"))];

        var two = await RefusedAsync(() => Tools.EditCvAsync("acme", edits, Ct));
        Assert.Contains("More than one CV", two, StringComparison.Ordinal);
        Assert.Contains(first.Id.ToString(), two, StringComparison.Ordinal);
        Assert.Contains(second.Id.ToString(), two, StringComparison.Ordinal);

        // A part of a name is no name, and there is no main CV.
        Assert.Contains("\"Acme\"", await RefusedAsync(() => Tools.EditCvAsync("Acm", edits, Ct)), StringComparison.Ordinal);
        Assert.Contains("no main CV in this language", await RefusedAsync(() => Tools.UndoCvChangeAsync("main pl", Ct)), StringComparison.Ordinal);
        Assert.Contains("No CV has this id", await RefusedAsync(() => Tools.EditCvAsync(Guid.NewGuid().ToString(), edits, Ct)), StringComparison.Ordinal);

        // A CV that only is called "main pl", next to the main one: which one is meant is the user's to say.
        await CvAsync("Main PL", Content("pl"));
        var main = await CvAsync("Backend", Content("pl"), main: true);
        Assert.Contains("More than one CV", await RefusedAsync(() => Tools.EditCvAsync("main pl", edits, Ct)), StringComparison.Ordinal);
        Assert.Equal(1, (await SavedAsync(main.Id)).VersionNo);

        Assert.Equal(second.Id, (await Tools.EditCvAsync(second.Id.ToString(), edits, Ct)).Cv.Id);
        Assert.Equal(1, (await SavedAsync(first.Id)).VersionNo);
    }

    [Fact]
    public async Task One_refused_edit_saves_none_and_the_answer_says_which_one_and_why()
    {
        var cv = await CvAsync("Backend", Content("pl"));

        var differs = await RefusedAsync(() => Tools.EditCvAsync(
            "Backend", [new CvEditItem("set", "interests", Json("Szachy")), new CvEditItem("set", "summary", Json("Nowe"), Expected: Json("Coś innego"))], Ct));
        Assert.Contains("Edit 2 was refused (cv_edit_expected_differs)", differs, StringComparison.Ordinal);
        Assert.Contains("None of the edits was saved", differs, StringComparison.Ordinal);

        Assert.Contains("Edit 1 was refused", await RefusedAsync(() => Tools.EditCvAsync("Backend", [new CvEditItem("set", "summary", Json("Nowe"))], Ct)), StringComparison.Ordinal);
        Assert.Contains("photo", await RefusedAsync(() => Tools.EditCvAsync("Backend", [new CvEditItem("set", "personal.photo", Json("x"))], Ct)), StringComparison.Ordinal);
        Assert.Contains("op must be one of", await RefusedAsync(() => Tools.EditCvAsync("Backend", [new CvEditItem("delete", "summary")], Ct)), StringComparison.Ordinal);
        Assert.Contains("1 to 50", await RefusedAsync(() => Tools.EditCvAsync("Backend", [], Ct)), StringComparison.Ordinal);
        Assert.Equal((1, cv.Content.GetRawText()), ((await SavedAsync(cv.Id)).VersionNo, (await SavedAsync(cv.Id)).Content.GetRawText()));
    }

    [Fact]
    public async Task Changes_are_taken_back_and_made_again_one_by_one()
    {
        var cv = await CvAsync("Backend", Content("pl"));
        await Tools.EditCvAsync("Backend", [new CvEditItem("set", "interests", Json("Szachy"))], Ct);
        await Tools.EditCvAsync(
            "Backend",
            [
                new CvEditItem("add", "experience", Json(new { role = "Stażysta", company = "Gamma" })),
                new CvEditItem("move", "experience[0]", Expected: Json(new { company = "Acme" }), To: 1),
            ],
            Ct);

        var first = await Tools.UndoCvChangeAsync("backend", Ct);
        Assert.Equal(["move experience[0]", "remove experience[2]"], first.Changes.Select(c => $"{c.Op} {c.Place}").Order());
        Assert.Equal((true, true), (first.CanUndo, first.CanRedo));

        var second = await Tools.UndoCvChangeAsync("backend", Ct);
        var change = Assert.Single(second.Changes);
        Assert.Equal(("interests", "Szachy"), (change.Place, change.Before!.Value.GetString()));
        Assert.False(second.CanUndo);
        Assert.Equal(cv.Content.GetRawText(), (await SavedAsync(cv.Id)).Content.GetRawText());
        Assert.Contains("no change to take back", await RefusedAsync(() => Tools.UndoCvChangeAsync("backend", Ct)), StringComparison.Ordinal);

        Assert.Equal("Szachy", Assert.Single((await Tools.RedoCvChangeAsync("backend", Ct)).Changes).After!.Value.GetString());
        Assert.False((await Tools.RedoCvChangeAsync("backend", Ct)).CanRedo);
        Assert.Contains("no change to make again", await RefusedAsync(() => Tools.RedoCvChangeAsync("backend", Ct)), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Contact_and_health_data_change_and_never_come_back_in_an_answer()
    {
        var cv = await CvAsync("Backend", Content("pl"));
        CvEditItem[] edits =
        [
            new("set", "personal.phone", Json("HIDDEN-NEW")),
            new("set", "personal.email", Json("HIDDEN-NEW@example.com"), Expected: Json("a guess")),
            new("set", "extra.disabilityDegree", Json("HIDDEN-NEW")),
            new("set", "personal.title", Json("Architekt"), Expected: Json("Programista")),
        ];

        var edited = await Tools.EditCvAsync("Backend", edits, Ct);
        var undone = await Tools.UndoCvChangeAsync("Backend", Ct);
        var redone = await Tools.RedoCvChangeAsync("Backend", Ct);

        foreach (var answer in new[] { edited, undone, redone })
        {
            Assert.DoesNotContain("HIDDEN", JsonSerializer.Serialize(answer), StringComparison.Ordinal);
            Assert.Equal(
                ["extra.disabilityDegree", "personal.email", "personal.phone"],
                answer.Changes.Where(c => c is { Hidden: true, Before: null, After: null }).Select(c => c.Place).Order());
            Assert.Equal("personal.title", Assert.Single(answer.Changes, c => !c.Hidden).Place);
        }

        Assert.Equal("HIDDEN-NEW", (await SavedAsync(cv.Id)).Content.GetProperty("personal").GetProperty("phone").GetString());

        // Trying out a piece of a hidden text would tell what it holds.
        var probe = await RefusedAsync(() => Tools.EditCvAsync("Backend", [new CvEditItem("replaceText", "personal.phone", Json("1"), Find: "HIDDEN")], Ct));
        Assert.Contains("hidden", probe, StringComparison.Ordinal);
        Assert.Equal(4, (await SavedAsync(cv.Id)).VersionNo);
    }

    [Fact]
    public async Task A_technology_outside_the_profile_is_saved_and_the_user_is_to_be_told()
    {
        (await _web.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(null, "C#")]))).EnsureSuccessStatusCode();
        await CvAsync("Backend", Content("pl"));

        var outside = await Tools.EditCvAsync("Backend", [new CvEditItem("set", "skills", Json("C#, Rust"))], Ct);
        Assert.Equal(("skills", "Rust"), (Assert.Single(outside.OutsideProfile).Place, Assert.Single(outside.OutsideProfile[0].Technologies)));
        Assert.Contains("Tell the user", outside.Note, StringComparison.Ordinal);

        var known = await Tools.EditCvAsync("Backend", [new CvEditItem("set", "interests", Json("C#"))], Ct);
        Assert.Empty(known.OutsideProfile);
    }

    [Fact]
    public async Task Without_the_permission_nothing_is_edited_undone_or_redone()
    {
        var cv = await CvAsync("Backend", Content("pl"));
        await Tools.EditCvAsync("Backend", [new CvEditItem("set", "interests", Json("Szachy"))], Ct);
        await AllowAsync(false);

        Assert.Contains("turned off", await RefusedAsync(() => Tools.EditCvAsync("Backend", [new CvEditItem("set", "interests", Json("Góry"), Expected: Json("Szachy"))], Ct)), StringComparison.Ordinal);
        Assert.Contains("turned off", await RefusedAsync(() => Tools.UndoCvChangeAsync("Backend", Ct)), StringComparison.Ordinal);
        Assert.Contains("turned off", await RefusedAsync(() => Tools.RedoCvChangeAsync("Backend", Ct)), StringComparison.Ordinal);
        Assert.Equal(2, (await SavedAsync(cv.Id)).VersionNo);
    }

    [Fact]
    public async Task More_changes_of_cvs_than_of_other_things_are_allowed_in_a_minute()
    {
        var cv = await CvAsync("Backend", Content("pl"));
        for (var i = 0; i < WriteGuard.MaxCvEditsPerMinute; i++)
        {
            await Tools.EditCvAsync("Backend", [new CvEditItem("replaceText", "summary", Json("stażem."), Find: "stażem"), new CvEditItem("set", "settings.fit", Json(i % 2 + 1), Expected: Json(i == 0 ? 0 : (i - 1) % 2 + 1))], Ct);
        }

        Assert.Contains("changes of CVs a minute", await RefusedAsync(() => Tools.UndoCvChangeAsync("Backend", Ct)), StringComparison.Ordinal);
        Assert.Equal(1 + WriteGuard.MaxCvEditsPerMinute, (await SavedAsync(cv.Id)).VersionNo);
    }

    [Theory]
    [InlineData("""{"projects":[{"name":"A"},{"name":"B"},{"name":"C"}]}""", """{"projects":[{"name":"A"},{"name":"C"}]}""", "remove projects[1]")]
    [InlineData("""{"projects":[{"name":"A"},{"name":"C"}]}""", """{"projects":[{"name":"A"},{"name":"B"},{"name":"C"}]}""", "add projects[1]")]
    [InlineData("""{"projects":[{"name":"A"},{"name":"B"},{"name":"C"}]}""", """{"projects":[{"name":"B"},{"name":"C"},{"name":"A"}]}""", "move projects[0]>projects[2]")]
    [InlineData("""{"projects":[{"name":"A"},{"name":"B","tech":"x"}]}""", """{"projects":[{"name":"N"},{"name":"A"},{"name":"B","tech":"y"}]}""", "add projects[0], set projects[2].tech")]
    [InlineData("""{}""", """{"projects":[{"name":"A"}],"settings":{"breaks":{"skills":true}}}""", "add projects[0], set settings.breaks.skills")]
    [InlineData("""{"summary":"x"}""", """{"summary":"x"}""", "")]
    public void A_step_is_told_as_the_places_it_changed(string before, string after, string changes) =>
        Assert.Equal(
            changes,
            string.Join(", ", CvDiff.Between(JsonDocument.Parse(before).RootElement, JsonDocument.Parse(after).RootElement)
                .Select(c => $"{c.Op} {c.Place}{(c.MovedTo is null ? string.Empty : ">" + c.MovedTo)}").Order()));

    [Theory]
    [InlineData("personal.photo", true)]
    [InlineData("personal", true)]
    [InlineData("Personal.fullName", true)]
    [InlineData("personal.anything", true)]
    [InlineData("extra.disability", true)]
    [InlineData("Extra.DisabilityDegree", true)]
    [InlineData("personal.fullName", false)]
    [InlineData("personal.title", false)]
    [InlineData("extra.other", false)]
    [InlineData("summary", false)]
    public void Hidden_places_are_those_a_read_cv_leaves_out(string place, bool hidden) => Assert.Equal(hidden, AccountTools.IsHidden(place));

    private Task AllowAsync(bool allowed) => _data.Services.GetRequiredService<McpSettings>().SetWritesAllowedAsync(allowed, Ct);

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    private static object Content(string language) => new
    {
        settings = new { lang = language, fit = 0 },
        personal = new { fullName = "Ada", title = "Programista", phone = "HIDDEN-OLD", email = "HIDDEN-OLD@example.com" },
        extra = new { disabilityDegree = "HIDDEN-OLD" },
        summary = "Programista z pięcioletnim stażem.",
        experience = new[] { new { role = "Dev", company = "Acme" }, new { role = "Tester", company = "Beta" } },
    };

    private async Task<CvResponse> CvAsync(string name, object content, bool main = false) =>
        await (await _web.PostJsonAsync("/api/v1/cvs", new CreateCvRequest(name, Json(content), main))).ReadJsonAsync<CvResponse>();

    private Task<CvResponse> SavedAsync(Guid id) => _web.GetJsonAsync<CvResponse>($"/api/v1/cvs/{id}");

    private static async Task<string> RefusedAsync(Func<Task> call) => (await Assert.ThrowsAsync<McpException>(call)).Message;
}
