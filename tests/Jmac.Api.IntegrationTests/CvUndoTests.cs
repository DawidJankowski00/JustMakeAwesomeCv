using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Cv.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Api.IntegrationTests;

/// <summary>Several steps back and forward through the changes of a CV, each one a new version.</summary>
public sealed class CvUndoTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Several_changes_are_undone_and_made_again_and_a_new_one_ends_the_steps_forward()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("three");
        await cv.SaveAsync("four");
        Assert.Equal((true, false), cv.Steps);

        await cv.StepAsync("undo", "three", canUndo: true, canRedo: true);
        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
        await cv.StepAsync("undo", "one", canUndo: false, canRedo: true);
        await cv.RefusedAsync("undo", "cv_nothing_to_undo");

        await cv.StepAsync("redo", "two", canUndo: true, canRedo: true);
        await cv.StepAsync("redo", "three", canUndo: true, canRedo: true);

        await cv.SaveAsync("five");
        Assert.Equal((true, false), cv.Steps);
        await cv.RefusedAsync("redo", "cv_nothing_to_redo");

        // Nothing left the history, and each step says which version it brought back.
        var versions = await cv.VersionsAsync();
        Assert.Equal(
            [(10, null), (9, 3), (8, 2), (7, 1), (6, 2), (5, 3), (4, null), (3, null), (2, null), (1, (int?)null)],
            versions.Select(v => (v.VersionNo, v.StandsForVersionNo)));
        Assert.Equal((CvVersionAuthor.Restore, "Undo: version 3"), (versions[5].CreatedBy, versions[5].ChangeNote));
        Assert.Equal((CvVersionAuthor.Restore, "Redo: version 3"), (versions[1].CreatedBy, versions[1].ChangeNote));
    }

    [Fact]
    public async Task The_way_back_and_forward_leaves_out_changes_that_were_given_up()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("given up");
        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
        await cv.SaveAsync("instead");

        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
        await cv.StepAsync("undo", "one", canUndo: false, canRedo: true);
        await cv.StepAsync("redo", "two", canUndo: true, canRedo: true);
        await cv.StepAsync("redo", "instead", canUndo: true, canRedo: false);
        await cv.RefusedAsync("redo", "cv_nothing_to_redo");
    }

    [Fact]
    public async Task A_restored_version_is_a_change_like_any_other()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("three");
        await cv.SendAsync("/versions/1/restore", etag: null);
        Assert.Equal(("one", true, false), (cv.Summary, cv.Steps.Undo, cv.Steps.Redo));

        await cv.StepAsync("undo", "three", canUndo: true, canRedo: true);
        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
        await cv.StepAsync("redo", "three", canUndo: true, canRedo: true);
        await cv.StepAsync("redo", "one", canUndo: true, canRedo: false);
        await cv.StepAsync("undo", "three", canUndo: true, canRedo: true);
    }

    [Fact]
    public async Task A_cv_with_one_version_has_no_steps()
    {
        var cv = await NewAsync();

        Assert.Equal((false, false), cv.Steps);
        await cv.RefusedAsync("undo", "cv_nothing_to_undo");
        await cv.RefusedAsync("redo", "cv_nothing_to_redo");
        Assert.Single(await cv.VersionsAsync());
    }

    [Theory]
    [InlineData("undo")]
    [InlineData("redo")]
    public async Task A_step_needs_the_etag_of_the_cv_the_user_sees(string step)
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("three");
        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
        var seen = cv.ETag;
        await cv.StepAsync("undo", "one", canUndo: false, canRedo: true);
        await cv.StepAsync("redo", "two", canUndo: true, canRedo: true);
        var before = (await cv.VersionsAsync()).Count;

        Assert.Equal(HttpStatusCode.PreconditionFailed, (await cv.PostAsync($"/{step}", seen)).StatusCode);
        Assert.Equal("cv_if_match_required", (await (await cv.PostAsync($"/{step}", null)).ReadProblemAsync()).Code);
        Assert.Equal("cv_if_match_required", (await (await cv.PostAsync($"/{step}", "*")).ReadProblemAsync()).Code);
        Assert.Equal(before, (await cv.VersionsAsync()).Count);
    }

    [Fact]
    public async Task Two_clicks_at_once_are_one_step()
    {
        var cv = await NewAsync();
        for (var i = 2; i <= 12; i++)
        {
            await cv.SaveAsync($"text {i}");
        }

        for (var round = 0; round < 5; round++)
        {
            var before = (await cv.VersionsAsync()).Count;
            var answers = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => cv.PostAsync("/undo", cv.ETag)));

            var done = Assert.Single(answers, a => a.StatusCode == HttpStatusCode.OK);
            Assert.All(answers.Except([done]), a => Assert.Equal(HttpStatusCode.PreconditionFailed, a.StatusCode));
            Assert.Equal(before + 1, (await cv.VersionsAsync()).Count);
            await cv.ReadAsync(done);
        }
    }

    [Fact]
    public async Task A_repeated_request_is_one_step()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("three");

        var first = await cv.PostAsync("/undo", cv.ETag, key: "undo-1");
        var again = await cv.PostAsync("/undo", cv.ETag, key: "undo-1");

        Assert.Equal((HttpStatusCode.OK, HttpStatusCode.OK), (first.StatusCode, again.StatusCode));
        Assert.Equal(4, (await cv.VersionsAsync()).Count);
    }

    [Fact]
    public async Task An_old_version_is_shown_with_the_steps_of_the_cv()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two");
        await cv.SaveAsync("three");
        await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);

        var old = await cv.Client.GetJsonAsync<CvResponse>($"/api/v1/cvs/{cv.Id}/versions/1");

        Assert.Equal((1, true, true), (old.VersionNo, old.CanUndo, old.CanRedo));
    }

    [Fact]
    public async Task The_language_of_a_main_cv_is_not_changed_by_a_step()
    {
        var cv = await NewAsync();
        await cv.SaveAsync("two", "en");
        (await cv.Client.PutJsonAsync("/api/v1/cvs/masters/en", new SetMasterRequest(cv.Id))).EnsureSuccessStatusCode();
        await cv.ReadAsync(await cv.Client.GetAsync(new Uri($"/api/v1/cvs/{cv.Id}", UriKind.Relative), Ct));

        await cv.RefusedAsync("undo", "cv_master_language", HttpStatusCode.BadRequest);
        Assert.Equal(2, (await cv.VersionsAsync()).Count);
    }

    [Fact]
    public async Task A_history_from_before_there_was_an_undo_can_be_undone()
    {
        var folder = Directory.CreateTempSubdirectory("jmac-undo-").FullName;
        try
        {
            Guid id;
            using (var host = LocalHost(folder))
            {
                var cv = await SavedCv.CreateAsync(await OwnerAsync(host, folder), "one");
                await cv.SaveAsync("two");
                await cv.SaveAsync("three");
                id = cv.Id;

                // The database as the previous release leaves it: without the column.
                await using var scope = host.Services.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<CvDbContext>();
                await db.GetService<IMigrator>().MigrateAsync("LocalBaseline", Ct);
                Assert.Contains((await db.Database.GetPendingMigrationsAsync(Ct)), name => name.EndsWith("_VersionStandsFor", StringComparison.Ordinal));
            }

            SqliteConnection.ClearAllPools();
            using (var host = LocalHost(folder))
            {
                var client = await OwnerAsync(host, folder);
                var cv = new SavedCv(client, id);
                await cv.ReadAsync(await client.GetAsync(new Uri($"/api/v1/cvs/{id}", UriKind.Relative), Ct));
                Assert.Equal(("three", true, false), (cv.Summary, cv.Steps.Undo, cv.Steps.Redo));

                await cv.StepAsync("undo", "two", canUndo: true, canRedo: true);
                await cv.StepAsync("undo", "one", canUndo: false, canRedo: true);
                await cv.StepAsync("redo", "two", canUndo: true, canRedo: true);
            }
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // Best effort: the database file may still be releasing its handle.
            }
        }
    }

    private LocalApiFactory LocalHost(string folder) => new(factory, folder, new Dictionary<string, string>
    {
        ["Database:MigrateOnStartup"] = "true",
        ["ConnectionStrings:jmacdb"] = $"Data Source={Path.Combine(Directory.CreateDirectory(Path.Combine(folder, "server")).FullName, "jmac.db")}",
    });

    private static async Task<HttpClient> OwnerAsync(LocalApiFactory host, string folder)
    {
        var client = host.CreateClient();
        var secret = Convert.ToBase64String(LocalClientSecretStore.UnprotectBytes(await File.ReadAllBytesAsync(Path.Combine(folder, "server", "local-client.key"), Ct)));
        var token = await (await client.PostJsonAsync("/api/v1/local/token", new LocalTokenRequest(secret))).ReadJsonAsync<LocalTokenResponse>();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
        return client;
    }

    private Task<SavedCv> NewAsync() => SavedCv.CreateAsync(factory.CreateClientForNewUser(), "one");

    /// <summary>A CV as its open page knows it: the last answer and its ETag.</summary>
    private sealed class SavedCv(HttpClient client, Guid id)
    {
        public HttpClient Client => client;

        public Guid Id => id;

        public string ETag { get; private set; } = string.Empty;

        public string Summary { get; private set; } = string.Empty;

        public (bool Undo, bool Redo) Steps { get; private set; }

        public static async Task<SavedCv> CreateAsync(HttpClient client, string summary)
        {
            var response = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content(summary, "pl")));
            var cv = new SavedCv(client, Guid.Parse(response.Headers.Location!.OriginalString.Split('/')[^1]));
            await cv.ReadAsync(response);
            return cv;
        }

        public async Task ReadAsync(HttpResponseMessage response)
        {
            response.EnsureSuccessStatusCode();
            var cv = await response.ReadJsonAsync<CvResponse>();
            ETag = response.Headers.ETag!.ToString();
            Summary = cv.Content.GetProperty("summary").GetString()!;
            Steps = (cv.CanUndo, cv.CanRedo);
        }

        public async Task SaveAsync(string summary, string language = "pl") =>
            await ReadAsync(await client.PutJsonAsync($"/api/v1/cvs/{id}", new UpdateCvRequest(null, Content(summary, language))));

        public async Task SendAsync(string path, string? etag) => await ReadAsync(await PostAsync(path, etag));

        /// <summary>One step, its answer and what a fresh read says.</summary>
        public async Task StepAsync(string step, string expected, bool canUndo, bool canRedo)
        {
            await SendAsync($"/{step}", ETag);
            Assert.Equal((expected, canUndo, canRedo), (Summary, Steps.Undo, Steps.Redo));
            var answered = ETag;
            await ReadAsync(await client.GetAsync(new Uri($"/api/v1/cvs/{id}", UriKind.Relative), Ct));
            Assert.Equal((answered, expected, canUndo, canRedo), (ETag, Summary, Steps.Undo, Steps.Redo));
        }

        public async Task RefusedAsync(string step, string code, HttpStatusCode status = HttpStatusCode.Conflict)
        {
            var response = await PostAsync($"/{step}", ETag);
            Assert.Equal((status, code), (response.StatusCode, (await response.ReadProblemAsync()).Code));
        }

        public async Task<HttpResponseMessage> PostAsync(string path, string? etag, string? key = null)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/cvs/{id}{path}", UriKind.Relative));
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

        public Task<List<CvVersionSummary>> VersionsAsync() => client.GetJsonAsync<List<CvVersionSummary>>($"/api/v1/cvs/{id}/versions");

        private static JsonElement Content(string summary, string language) =>
            JsonSerializer.SerializeToElement(new { settings = new { lang = language }, summary });
    }
}
