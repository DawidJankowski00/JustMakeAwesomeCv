using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>Parallel saves of the same CV: one succeeds and the others are told to reload (412), never 500.</summary>
public sealed class CvConcurrencyTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parallel_puts_return_412_instead_of_500()
    {
        var (client, id, etag) = await CreateCvAsync("v1");

        for (var round = 0; round < 5; round++)
        {
            var before = (await VersionsAsync(client, id)).Count;
            var currentEtag = etag;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
                SendAsync(client, HttpMethod.Put, $"/api/v1/cvs/{id}", currentEtag, new UpdateCvRequest(null, Content($"put-{round}-{i}")))));

            etag = AssertOneWonAndRestGot412(answers, before, (await VersionsAsync(client, id)).Count).Headers.ETag!.ToString();
        }
    }

    [Fact]
    public async Task Parallel_edits_return_412_instead_of_500()
    {
        var summary = "v1";
        var (client, id, etag) = await CreateCvAsync(summary);

        for (var round = 0; round < 5; round++)
        {
            var before = (await VersionsAsync(client, id)).Count;
            var currentEtag = etag;
            var currentSummary = summary;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(i =>
                SendAsync(
                    client,
                    HttpMethod.Post,
                    $"/api/v1/cvs/{id}/edits",
                    currentEtag,
                    new EditCvRequest([new CvEdit(CvEditOperation.Set, "summary", Json($"edit-{round}-{i}"), Expected: Json(currentSummary))]))));

            var winner = AssertOneWonAndRestGot412(answers, before, (await VersionsAsync(client, id)).Count);
            etag = winner.Headers.ETag!.ToString();
            summary = (await winner.ReadJsonAsync<EditCvResponse>()).Cv.Content.GetProperty("summary").GetString()!;
        }
    }

    [Fact]
    public async Task Parallel_restores_return_412_instead_of_500()
    {
        var (client, id, _) = await CreateCvAsync("v1");
        (await client.PutJsonAsync($"/api/v1/cvs/{id}", new UpdateCvRequest(null, Content("v2")))).EnsureSuccessStatusCode();

        for (var round = 0; round < 5; round++)
        {
            var before = (await VersionsAsync(client, id)).Count;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                SendAsync(client, HttpMethod.Post, $"/api/v1/cvs/{id}/versions/1/restore", etag: null, body: null)));

            var statuses = string.Join(", ", answers.Select(a => (int)a.StatusCode));
            var ok = answers.Where(a => a.StatusCode == HttpStatusCode.OK).ToList();
            Assert.True(ok.Count >= 1, $"Expected at least one 200 OK, got [{statuses}].");
            Assert.All(answers.Except(ok), a => Assert.Equal(HttpStatusCode.PreconditionFailed, a.StatusCode));
            Assert.Equal(before + ok.Count, (await VersionsAsync(client, id)).Count);
        }
    }

    [Fact]
    public async Task Parallel_undos_and_redos_return_412_instead_of_500()
    {
        var (client, id, etag) = await CreateCvAsync("v1");
        for (var i = 2; i <= 7; i++)
        {
            var saved = await client.PutJsonAsync($"/api/v1/cvs/{id}", new UpdateCvRequest(null, Content($"v{i}")));
            saved.EnsureSuccessStatusCode();
            etag = saved.Headers.ETag!.ToString();
        }

        for (var round = 0; round < 3; round++)
        {
            var before = (await VersionsAsync(client, id)).Count;
            var currentEtag = etag;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                SendAsync(client, HttpMethod.Post, $"/api/v1/cvs/{id}/undo", currentEtag, body: null)));

            etag = AssertOneWonAndRestGot412(answers, before, (await VersionsAsync(client, id)).Count).Headers.ETag!.ToString();
        }

        for (var round = 0; round < 3; round++)
        {
            var before = (await VersionsAsync(client, id)).Count;
            var currentEtag = etag;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ =>
                SendAsync(client, HttpMethod.Post, $"/api/v1/cvs/{id}/redo", currentEtag, body: null)));

            etag = AssertOneWonAndRestGot412(answers, before, (await VersionsAsync(client, id)).Count).Headers.ETag!.ToString();
        }
    }

    private static HttpResponseMessage AssertOneWonAndRestGot412(HttpResponseMessage[] answers, int versionsBefore, int versionsAfter)
    {
        var statuses = string.Join(", ", answers.Select(a => (int)a.StatusCode));
        var ok = answers.Where(a => a.StatusCode == HttpStatusCode.OK).ToList();
        Assert.True(ok.Count == 1, $"Expected exactly one 200 OK, got [{statuses}].");
        Assert.All(answers.Except(ok), a => Assert.Equal(HttpStatusCode.PreconditionFailed, a.StatusCode));
        Assert.Equal(versionsBefore + 1, versionsAfter);
        return ok[0];
    }

    private async Task<(HttpClient Client, Guid Id, string ETag)> CreateCvAsync(string summary)
    {
        var client = factory.CreateClientForNewUser();
        var response = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content(summary)));
        response.EnsureSuccessStatusCode();
        var cv = await response.ReadJsonAsync<CvResponse>();
        return (client, cv.Id, response.Headers.ETag!.ToString());
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, string path, string? etag, object? body)
    {
        using var request = new HttpRequestMessage(method, new Uri(path, UriKind.Relative));
        if (etag is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", etag);
        }

        if (body is not null)
        {
            request.Content = JsonContent.Create(body, options: HttpJson.Options);
        }

        return await client.SendAsync(request, Ct);
    }

    private static Task<List<CvVersionSummary>> VersionsAsync(HttpClient client, Guid id) =>
        client.GetJsonAsync<List<CvVersionSummary>>($"/api/v1/cvs/{id}/versions");

    private static JsonElement Content(string summary) =>
        JsonSerializer.SerializeToElement(new { settings = new { lang = "pl" }, summary });

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value);
}
