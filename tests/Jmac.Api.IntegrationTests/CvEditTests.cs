using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>The connected assistant changes chosen places of a CV: one new version with every change, or nothing.</summary>
public sealed partial class CvEditTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Every_operation_in_one_call_is_one_version_and_the_rest_of_the_cv_stays()
    {
        var (client, cv, etag) = await SampleCvAsync(content => content["ownField"] = new JsonObject { ["kept"] = 1 });

        var response = await EditAsync(client, cv.Id, etag,
        [
            Set("personal.title", "Senior .NET Developer", ".NET Developer"),
            Replace("summary", "aplikacji webowych", "systemów rozproszonych"),
            Replace("experience[0].description", "(8 modułów)", "(9 modułów)"),
            new CvEdit(CvEditOperation.Add, "certifications", Json(new { name = "AZ-400", issuer = "Microsoft" }), To: 0),
            new CvEdit(CvEditOperation.Remove, "languages[1]", Expected: Json(new { name = "Angielski" })),
            new CvEdit(CvEditOperation.Move, "experience[1]", Expected: Json(new { role = "Stażysta", company = "Software House" }), To: 0),
        ], "Seniority");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var result = await response.ReadJsonAsync<EditCvResponse>();
        var expected = JsonNode.Parse(cv.Content.GetRawText())!.AsObject();
        expected["personal"]!["title"] = "Senior .NET Developer";
        expected["summary"] = "Programista .NET z doświadczeniem w budowie systemów rozproszonych.";
        var first = expected["experience"]![0]!;
        first["description"] = first["description"]!.GetValue<string>().Replace("(8 modułów)", "(9 modułów)", StringComparison.Ordinal);
        expected["certifications"]!.AsArray().Insert(0, new JsonObject { ["name"] = "AZ-400", ["issuer"] = "Microsoft" });
        expected["languages"]!.AsArray().RemoveAt(1);
        expected["experience"]!.AsArray().RemoveAt(0);
        expected["experience"]!.AsArray().Add(first);
        Assert.True(JsonNode.DeepEquals(expected, JsonNode.Parse(result.Cv.Content.GetRawText())), result.Cv.Content.GetRawText());

        Assert.Equal(
            ["personal.title", "summary", "experience[0].description", "certifications[0]", "languages[1]", "experience[1]"],
            result.Changes.Select(c => c.Place));
        Assert.Equal((".NET Developer", "Senior .NET Developer"), (result.Changes[0].Before?.GetString(), result.Changes[0].After?.GetString()));
        Assert.Null(result.Changes[3].Before);
        Assert.Equal("Angielski", result.Changes[4].Before?.GetProperty("name").GetString());
        Assert.Null(result.Changes[4].After);
        Assert.Equal("experience[0]", result.Changes[5].MovedTo);

        // What is saved is what was answered, with the ETag of the next edit.
        var saved = await client.GetAsync(Uri(cv.Id), Ct);
        Assert.Equal(response.Headers.ETag, saved.Headers.ETag);
        Assert.Equal(result.Cv.Content.GetRawText(), (await saved.ReadJsonAsync<CvResponse>()).Content.GetRawText());
        var versions = await VersionsAsync(client, cv.Id);
        Assert.Equal([(2, CvVersionAuthor.Ai, "Seniority"), (1, CvVersionAuthor.User, null)], versions.Select(v => (v.VersionNo, v.CreatedBy, v.ChangeNote)));
        Assert.False(result.Cv.GeneratedByAi);
    }

    [Fact]
    public async Task Nothing_is_saved_when_one_edit_does_not_fit()
    {
        var (client, cv, etag) = await SampleCvAsync();

        var response = await EditAsync(client, cv.Id, etag, [Set("skills", "C#", cv.Content.GetProperty("skills").GetString()), Set("summary", "New", "Something else")]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var (code, body) = await response.ReadProblemAsync();
        Assert.Equal(("cv_edit_expected_differs", 1, "summary"), (code, body.GetProperty("edit").GetInt32(), body.GetProperty("place").GetString()));

        // The answer may reach an assistant: it does not carry the CV's text.
        Assert.DoesNotContain("Programista", body.GetRawText(), StringComparison.Ordinal);
        await AssertUnchangedAsync(client, cv);
    }

    public static TheoryData<string, CvEdit> Refused() => new()
    {
        { "cv_edit_expected_missing", Set("summary", "New") },
        { "cv_edit_expected_missing", Set("experience[0].role", "New") },
        { "cv_edit_expected_missing", new CvEdit(CvEditOperation.Remove, "experience[0]") },
        { "cv_edit_expected_missing", new CvEdit(CvEditOperation.Remove, "experience[0]", Expected: Json(new { })) },
        { "cv_edit_expected_differs", new CvEdit(CvEditOperation.Remove, "experience[0]", Expected: Json(new { role = "Stażysta" })) },
        { "cv_edit_expected_differs", new CvEdit(CvEditOperation.Move, "experience[0]", Expected: Json(new { company = "Firma" }), To: 1) },
        { "cv_edit_expected_differs", Set("personal.phone", "1", "2") },
        { "cv_edit_text_not_found", Replace("summary", "programista", "Developer") },
        { "cv_edit_text_not_found", Replace("personal.website", "x", "y") },
        { "cv_edit_text_ambiguous", Replace("skills", "S", "Z") },
        { "cv_edit_entry_not_found", Set("experience[2].role", "x") },
        { "cv_edit_entry_not_found", new CvEdit(CvEditOperation.Remove, "projects[7]", Expected: Json(new { name = "x" })) },
        { "cv_edit_photo", Set("personal.photo", "data:image/png;base64,AAAA") },
        { "cv_edit_place_invalid", Set("schemaVersion", "2") },
        { "cv_edit_place_invalid", Set("personal", "x") },
        { "cv_edit_place_invalid", Set("experience[0]", "x") },
        { "cv_edit_place_invalid", Set("experience[0].salary", "x") },
        { "cv_edit_place_invalid", Set("experience[-1].role", "x") },
        { "cv_edit_place_invalid", Set("personal.__proto__", "x") },
        { "cv_edit_place_invalid", new CvEdit(CvEditOperation.Add, "summary", Json(new { name = "x" })) },
        { "cv_edit_place_invalid", new CvEdit(CvEditOperation.Add, "languages", Json(new { name = "x" }), To: 3) },
        { "cv_edit_place_invalid", new CvEdit(CvEditOperation.Move, "experience[0]", Expected: Json(new { company = "Firma Przykładowa" }), To: 2) },
        { "cv_edit_value_invalid", new CvEdit(CvEditOperation.Set, "interests", Json(5), Json("szachy")) },
        { "cv_edit_value_invalid", new CvEdit(CvEditOperation.Set, "interests", Expected: Json("szachy")) },
        { "cv_edit_value_invalid", Set("interests", new string('x', CvEdits.MaxTextLength + 1), "szachy") },
        { "cv_edit_value_invalid", Set("languages[0].level", "Perfect", "Native") },
        { "cv_edit_value_invalid", Set("settings.accent", "red;}", "#2f6fed") },
        { "cv_edit_value_invalid", Set("settings.template", "none", "awesome") },
        { "cv_edit_value_invalid", Replace("summary", "", "x") },
        { "cv_edit_value_invalid", new CvEdit(CvEditOperation.Add, "projects", Json(new { name = "x", salary = "y" })) },
        { "cv_edit_value_invalid", new CvEdit(CvEditOperation.Add, "projects", Json(new { name = " " })) },
        { "cv_edit_nothing_changes", Set("interests", "szachy", "szachy") },
        { "cv_edit_nothing_changes", Set("personal.website", "") },
    };

    [Theory]
    [MemberData(nameof(Refused), DisableDiscoveryEnumeration = true)]
    public async Task An_edit_that_does_not_fit_is_refused_with_its_reason(string code, CvEdit edit)
    {
        var (client, cv, etag) = await SampleCvAsync();

        var response = await EditAsync(client, cv.Id, etag, [edit]);

        Assert.Equal(code, (await response.ReadProblemAsync()).Code);
        await AssertUnchangedAsync(client, cv);
    }

    [Fact]
    public async Task Missing_groups_lists_and_empty_fields_need_no_expected_value()
    {
        var client = factory.CreateClientForNewUser();
        var created = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Json(new { summary = "" })));
        var cv = await created.ReadJsonAsync<CvResponse>();

        var response = await EditAsync(client, cv.Id, created.Headers.ETag!.ToString(),
        [
            Set("summary", "Text"),
            Set("personal.fullName", "Jan"),
            new CvEdit(CvEditOperation.Set, "settings.breaks.projects", Json(true)),
            new CvEdit(CvEditOperation.Set, "extra.disability", Json(true)),
            new CvEdit(CvEditOperation.Add, "projects", Json(new { name = "One" })),
            Set("projects[0].tech", "C#", ""),
        ]);

        var content = (await response.ReadJsonAsync<EditCvResponse>()).Cv.Content;
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse("""
                {"summary":"Text","schemaVersion":1,"personal":{"fullName":"Jan"},"settings":{"breaks":{"projects":true}},
                 "extra":{"disability":true},"projects":[{"name":"One","tech":"C#"}]}
                """),
            JsonNode.Parse(content.GetRawText())), content.GetRawText());
    }

    [Fact]
    public async Task Contact_data_the_assistant_cannot_see_is_changed_without_saying_what_was_there()
    {
        var (client, cv, etag) = await SampleCvAsync();

        var response = await EditAsync(client, cv.Id, etag, [Set("personal.phone", "+48 111 222 333")]);

        var result = await response.ReadJsonAsync<EditCvResponse>();
        Assert.Equal("+48 111 222 333", result.Cv.Content.GetProperty("personal").GetProperty("phone").GetString());
        Assert.Equal("+48 000 000 000", Assert.Single(result.Changes).Before?.GetString());

        // Without a note the history names the places, never the texts.
        Assert.Equal("personal.phone", (await VersionsAsync(client, cv.Id))[0].ChangeNote);
    }

    [Fact]
    public async Task A_stale_or_missing_etag_is_refused()
    {
        var (client, cv, etag) = await SampleCvAsync();
        (await EditAsync(client, cv.Id, etag, [Set("interests", "góry", "szachy")])).EnsureSuccessStatusCode();

        var stale = await EditAsync(client, cv.Id, etag, [Set("interests", "rower", "góry")]);
        var missing = await EditAsync(client, cv.Id, null, [Set("interests", "rower", "góry")]);
        var any = await EditAsync(client, cv.Id, "*", [Set("interests", "rower", "góry")]);

        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("cv_if_match_required", (await missing.ReadProblemAsync()).Code);
        Assert.Equal("cv_if_match_required", (await any.ReadProblemAsync()).Code);
        Assert.Equal(2, (await VersionsAsync(client, cv.Id)).Count);
    }

    [Fact]
    public async Task Another_user_cannot_edit_a_cv()
    {
        var (client, cv, etag) = await SampleCvAsync();

        var response = await EditAsync(factory.CreateClientForNewUser(), cv.Id, etag, [Set("interests", "x", "szachy")]);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        await AssertUnchangedAsync(client, cv);
    }

    [Fact]
    public async Task The_language_of_a_main_cv_stays_and_of_another_cv_can_change()
    {
        var (client, cv, etag) = await SampleCvAsync();
        var edit = Set("settings.lang", "en", "pl");
        (await client.PutJsonAsync("/api/v1/cvs/masters/pl", new SetMasterRequest(cv.Id))).EnsureSuccessStatusCode();
        etag = (await client.GetAsync(Uri(cv.Id), Ct)).Headers.ETag!.ToString();

        Assert.Equal("cv_master_language", (await (await EditAsync(client, cv.Id, etag, [edit])).ReadProblemAsync()).Code);
        await AssertUnchangedAsync(client, cv);

        var (_, other, otherEtag) = await SampleCvAsync(client: client);
        Assert.Equal("en", (await (await EditAsync(client, other.Id, otherEtag, [edit])).ReadJsonAsync<EditCvResponse>()).Cv.Language);
    }

    [Fact]
    public async Task A_generated_cv_stays_generated_and_a_repeated_call_saves_once()
    {
        var (client, cv, etag) = await SampleCvAsync(author: CvVersionAuthor.Ai);

        async Task<HttpResponseMessage> Send() => await EditAsync(client, cv.Id, etag, [Set("interests", "góry", "szachy")], key: "edit-1");
        var first = await Send();
        var again = await Send();

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, again.StatusCode));
        Assert.True((await again.ReadJsonAsync<EditCvResponse>()).Cv.GeneratedByAi);
        Assert.Equal(2, (await VersionsAsync(client, cv.Id)).Count);
    }

    [Theory]
    [InlineData("""{"edits":[]}""")]
    [InlineData("""{}""")]
    [InlineData("""{"edits":[null]}""")]
    [InlineData("""{"edits":[{"place":"summary","value":"x"}]}""")]
    [InlineData("""{"edits":[{"op":"Set","value":"x"}]}""")]
    [InlineData("""{"edits":[{"op":"Delete","place":"summary"}]}""")]
    public async Task A_request_that_is_not_a_list_of_edits_is_refused(string body)
    {
        var (client, cv, etag) = await SampleCvAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri(cv.Id, "/edits"))
        {
            Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
        };
        request.Headers.TryAddWithoutValidation("If-Match", etag);

        Assert.Equal(HttpStatusCode.BadRequest, (await client.SendAsync(request, Ct)).StatusCode);
        await AssertUnchangedAsync(client, cv);
    }

    [Fact]
    public async Task Every_template_of_the_app_can_be_chosen()
    {
        var folder = new DirectoryInfo(AppContext.BaseDirectory);
        while (folder is not null && !Directory.Exists(Path.Combine(folder.FullName, "packages", "cv-engine")))
        {
            folder = folder.Parent;
        }

        var source = await File.ReadAllTextAsync(Path.Combine(folder!.FullName, "packages", "cv-engine", "src", "legacy", "templates.js"), Ct);
        var templates = TemplateKey().Matches(source).Select(m => m.Groups[1].Value).ToList();
        Assert.Contains("awesome", templates);
        var (client, cv, etag) = await SampleCvAsync();

        // Each one in turn, back to the first: one call checks them all.
        var current = "awesome";
        var edits = new List<CvEdit>();
        foreach (var template in templates.Where(t => t != "awesome"))
        {
            edits.Add(Set("settings.template", template, current));
            current = template;
        }

        var response = await EditAsync(client, cv.Id, etag, edits);

        Assert.True(response.IsSuccessStatusCode, await response.Content.ReadAsStringAsync(Ct));
        Assert.Equal(current, (await response.ReadJsonAsync<EditCvResponse>()).Cv.TemplateId);
    }

    [Fact]
    public async Task An_open_page_is_told_when_nothing_is_new()
    {
        var (client, cv, etag) = await SampleCvAsync();

        async Task<HttpResponseMessage> Ask(string tags)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, Uri(cv.Id));
            request.Headers.TryAddWithoutValidation("If-None-Match", tags);
            return await client.SendAsync(request, Ct);
        }

        var same = await Ask(etag);
        Assert.Equal(HttpStatusCode.NotModified, same.StatusCode);
        Assert.Equal(etag, same.Headers.ETag?.ToString());
        Assert.Empty(await same.Content.ReadAsByteArrayAsync(Ct));
        Assert.Equal(HttpStatusCode.NotModified, (await Ask($"\"other\", W/{etag}")).StatusCode);

        (await EditAsync(client, cv.Id, etag, [Set("interests", "góry", "szachy")])).EnsureSuccessStatusCode();

        var changed = await Ask(etag);
        Assert.Equal(HttpStatusCode.OK, changed.StatusCode);
        Assert.Equal(2, (await changed.ReadJsonAsync<CvResponse>()).VersionNo);
    }

    private static CvEdit Set(string place, string value, string? expected = null) =>
        new(CvEditOperation.Set, place, Json(value), expected is null ? null : Json(expected));

    private static CvEdit Replace(string place, string find, string value) => new(CvEditOperation.ReplaceText, place, Json(value), Find: find);

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);

    private static Uri Uri(Guid id, string rest = "") => new($"/api/v1/cvs/{id}{rest}", UriKind.Relative);

    private static async Task<HttpResponseMessage> EditAsync(
        HttpClient client, Guid id, string? etag, IReadOnlyList<CvEdit> edits, string? note = null, string? key = null)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, Uri(id, "/edits"))
        {
            Content = JsonContent.Create(new EditCvRequest(edits, note), options: HttpJson.Options),
        };
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        if (key is not null)
        {
            request.Headers.Add("Idempotency-Key", key);
        }

        return await client.SendAsync(request, Ct);
    }

    private async Task<(HttpClient Client, CvResponse Cv, string ETag)> SampleCvAsync(
        Action<JsonObject>? change = null, CvVersionAuthor author = CvVersionAuthor.User, HttpClient? client = null)
    {
        client ??= factory.CreateClientForNewUser();
        var content = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct))!.AsObject();
        change?.Invoke(content);
        var created = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Json(content), Author: author));
        return (client, await created.ReadJsonAsync<CvResponse>(), created.Headers.ETag!.ToString());
    }

    private static Task<List<CvVersionSummary>> VersionsAsync(HttpClient client, Guid id) => client.GetJsonAsync<List<CvVersionSummary>>($"/api/v1/cvs/{id}/versions");

    private static async Task AssertUnchangedAsync(HttpClient client, CvResponse cv)
    {
        var now = await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{cv.Id}");
        Assert.Equal((1, cv.Content.GetRawText()), (now.VersionNo, now.Content.GetRawText()));
        Assert.Single(await VersionsAsync(client, cv.Id));
    }

    [GeneratedRegex(@"^    ([a-z0-9]+): \{\r?$", RegexOptions.Multiline)]
    private static partial Regex TemplateKey();
}
