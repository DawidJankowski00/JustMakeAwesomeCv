using System.Net;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;

namespace Jmac.Api.IntegrationTests;

public sealed class CvEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Old_cvmaker_file_imports_unchanged_with_a_schema_version()
    {
        var client = factory.CreateClientForNewUser();
        var original = await LoadSampleAsync();

        var response = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("Główne CV", original, Author: CvVersionAuthor.Import));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var cv = await response.ReadJsonAsync<CvResponse>();
        Assert.Equal("pl", cv.Language);
        Assert.Equal("awesome", cv.TemplateId);
        Assert.Equal(1, cv.VersionNo);
        Assert.Equal(1, cv.Content.GetProperty("schemaVersion").GetInt32());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(original.GetProperty("experience").GetRawText()), JsonNode.Parse(cv.Content.GetProperty("experience").GetRawText())));
        Assert.Equal(original.GetProperty("skills").GetString(), cv.Content.GetProperty("skills").GetString());
    }

    [Fact]
    public async Task Saving_creates_versions_that_can_be_restored()
    {
        var client = factory.CreateClientForNewUser();
        var first = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content("Wersja 1")))).ReadJsonAsync<CvResponse>();
        await client.PutJsonAsync($"/api/v1/cvs/{first.Id}", new UpdateCvRequest(null, Content("Wersja 2"), "Shorter summary"));

        var restore = await client.PostJsonAsync<object?>($"/api/v1/cvs/{first.Id}/versions/1/restore", null);
        var versions = await client.GetJsonAsync<List<CvVersionSummary>>($"/api/v1/cvs/{first.Id}/versions");
        var current = await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{first.Id}");
        var second = await client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{first.Id}/versions/2");

        Assert.Equal(HttpStatusCode.OK, restore.StatusCode);
        Assert.Equal([3, 2, 1], versions.Select(v => v.VersionNo));
        Assert.Equal(CvVersionAuthor.Restore, versions[0].CreatedBy);
        Assert.Equal("Shorter summary", versions[1].ChangeNote);
        Assert.Equal("Wersja 1", current.Content.GetProperty("summary").GetString());
        Assert.Equal("Wersja 2", second.Content.GetProperty("summary").GetString());
    }

    [Fact]
    public async Task Update_with_a_stale_etag_is_rejected()
    {
        var client = factory.CreateClientForNewUser();
        var created = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content("A")));
        var etag = created.Headers.ETag!.ToString();
        var cv = await created.ReadJsonAsync<CvResponse>();

        var first = await client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest(null, Content("B")), etag);
        var stale = await client.PutJsonAsync($"/api/v1/cvs/{cv.Id}", new UpdateCvRequest(null, Content("C")), etag);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task Only_one_main_cv_per_language()
    {
        var client = factory.CreateClientForNewUser();
        var first = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("PL 1", Content("x"), IsMaster: true))).ReadJsonAsync<CvResponse>();
        var second = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("PL 2", Content("y")))).ReadJsonAsync<CvResponse>();
        var english = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("EN", Content("z", "en"), IsMaster: true))).ReadJsonAsync<CvResponse>();

        var set = await client.PutJsonAsync("/api/v1/cvs/masters/pl", new SetMasterRequest(second.Id));
        var wrongLanguage = await client.PutJsonAsync("/api/v1/cvs/masters/pl", new SetMasterRequest(english.Id));
        var list = await client.GetJsonAsync<List<CvSummary>>("/api/v1/cvs");

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, wrongLanguage.StatusCode);
        Assert.Equal(
            [second.Id, english.Id],
            list.Where(c => c.IsMaster).Select(c => c.Id).Order());
        Assert.Contains(list, c => c.Id == first.Id && !c.IsMaster);
    }

    [Fact]
    public async Task Content_that_is_not_a_cvmaker_document_is_rejected()
    {
        var client = factory.CreateClientForNewUser();

        var array = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", JsonDocument.Parse("[1,2]").RootElement));
        var unrelated = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", JsonDocument.Parse("{\"foo\":1}").RootElement));
        var future = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", JsonDocument.Parse("{\"schemaVersion\":99,\"summary\":\"x\"}").RootElement));

        Assert.Equal("cv_content_invalid", (await array.ReadProblemAsync()).Code);
        Assert.Equal("cv_content_invalid", (await unrelated.ReadProblemAsync()).Code);
        Assert.Equal("cv_schema_unsupported", (await future.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Another_user_cannot_read_a_cv()
    {
        var owner = factory.CreateClientForNewUser();
        var cv = await (await owner.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content("secret")))).ReadJsonAsync<CvResponse>();

        var response = await factory.CreateClientForNewUser().GetAsync(new Uri($"/api/v1/cvs/{cv.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Setting_the_current_main_cv_again_keeps_it_as_main()
    {
        var client = factory.CreateClientForNewUser();
        var cv = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("PL", Content("x"), IsMaster: true))).ReadJsonAsync<CvResponse>();

        var response = await client.PutJsonAsync("/api/v1/cvs/masters/pl", new SetMasterRequest(cv.Id));

        Assert.Equal(HttpStatusCode.NoContent, response.StatusCode);
        Assert.True(Assert.Single(await client.GetJsonAsync<List<CvSummary>>("/api/v1/cvs")).IsMaster);
    }

    [Fact]
    public async Task Non_string_language_falls_back_to_polish()
    {
        var client = factory.CreateClientForNewUser();
        var content = JsonDocument.Parse("""{"settings":{"lang":123,"template":[1]},"summary":"x"}""").RootElement;

        var response = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", content));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var cv = await response.ReadJsonAsync<CvResponse>();
        Assert.Equal("pl", cv.Language);
        Assert.Equal("awesome", cv.TemplateId);
    }

    private static JsonElement Content(string summary, string language = "pl") =>
        JsonDocument.Parse($$"""{"settings":{"template":"ats","lang":"{{language}}"},"summary":"{{summary}}","experience":[]}""").RootElement;

    private static async Task<JsonElement> LoadSampleAsync() =>
        JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "fixtures", "cvmaker", "sample-pl.json"), Ct)).RootElement;
}
