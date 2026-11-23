using System.Net;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Endpoints;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Identity.Features;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Microsoft.Data.SqlClient;

namespace Jmac.Api.IntegrationTests;

public sealed class SyncEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Changes_feed_returns_new_changed_and_deleted_rows_once()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "First");

        var initial = await WaitForChangesAsync(client, null, page => page.Changes.Count(c => c.Entity == "offerFolder") == 5);
        Assert.Contains(initial.Changes, c => c.Entity == "offer" && c.Id == offer.Id && !c.Deleted);
        Assert.Contains(initial.Changes, c => c.Entity == "offerStageHistory");
        Assert.Equal(5, initial.Changes.Count(c => c.Entity == "offerFolder"));
        Assert.False(initial.HasMore);

        var nothing = await GetChangesAsync(client, initial.Token);
        Assert.Empty(nothing.Changes);

        await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.HrContact));
        var afterStage = await WaitForChangesAsync(client, nothing.Token, page => page.Changes.Count == 2);
        Assert.Equal(["offer", "offerStageHistory"], afterStage.Changes.Select(c => c.Entity).Order(StringComparer.Ordinal));
        Assert.Equal("HrContact", afterStage.Changes.Single(c => c.Entity == "offer").Data!.Value.GetProperty("stage").GetString());

        await client.DeleteAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);
        var afterDelete = await WaitForChangesAsync(client, afterStage.Token, page => page.Changes.Any(c => c.Entity == "offer"));
        var tombstone = afterDelete.Changes.Single(c => c.Entity == "offer");
        Assert.True(tombstone.Deleted);
        Assert.Null(tombstone.Data);
        Assert.Equal(5, afterDelete.Changes.Count(c => c.Entity == "offerFolder" && c.Deleted));
    }

    [Fact]
    public async Task Paging_with_tokens_returns_every_change_exactly_once()
    {
        var client = factory.CreateClientForNewUser();
        for (var i = 0; i < 3; i++)
        {
            await CreateOfferAsync(client, $"Offer {i}");
        }

        const int expected = 3 * (1 + 1 + 5);
        var seen = new List<Guid>();
        string? token = null;
        var pages = 0;
        var deadline = DateTimeOffset.UtcNow + ReleaseTimeout;
        ChangesPage page;
        do
        {
            page = await GetChangesAsync(client, token, limit: 4);
            seen.AddRange(page.Changes.Select(c => c.Id));
            token = page.Token;
            pages++;

            // The last pages may still be held back by other tests' open transactions: read on from the token.
            if (!page.HasMore && seen.Count < expected)
            {
                await Task.Delay(100, Ct);
            }
        }
        while ((page.HasMore || (seen.Count < expected && DateTimeOffset.UtcNow < deadline)) && pages < 200);

        Assert.Equal(expected, seen.Count);
        Assert.Equal(seen.Count, seen.Distinct().Count());
        Assert.True(pages > 1);
    }

    [Fact]
    public async Task Changes_of_other_users_are_never_returned()
    {
        var owner = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(owner, "Private");

        var stranger = await GetChangesAsync(factory.CreateClientForNewUser(), null);

        Assert.DoesNotContain(stranger.Changes, c => c.Id == offer.Id);
        Assert.Empty(stranger.Changes);
    }

    [Fact]
    public async Task Invalid_token_is_rejected()
    {
        var response = await factory.CreateClientForNewUser().GetAsync(new Uri("/api/v1/sync/changes?since=not-hex", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("sync_token_invalid", (await response.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Retried_create_with_the_same_idempotency_key_returns_the_first_response()
    {
        var client = factory.CreateClientForNewUser();
        var key = Guid.NewGuid().ToString();
        var request = new CreateOfferRequest("https://justjoin.it/job-offer/retry-test", "Developer", "Acme");

        var first = await PostWithKeyAsync(client, "/api/v1/offers", request, key);
        var retry = await PostWithKeyAsync(client, "/api/v1/offers", request, key);
        var otherPayload = await PostWithKeyAsync(client, "/api/v1/offers", request with { Title = "Changed" }, key);

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.True(retry.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal(first.Headers.Location, retry.Headers.Location);
        Assert.Equal((await first.ReadJsonAsync<OfferDetails>()).Id, (await retry.ReadJsonAsync<OfferDetails>()).Id);
        Assert.Equal(HttpStatusCode.UnprocessableEntity, otherPayload.StatusCode);
        Assert.Equal("idempotency_key_reused", (await otherPayload.ReadProblemAsync()).Code);
        Assert.Single((await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers")).Items);
    }

    [Fact]
    public async Task Retried_stage_change_is_applied_once()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "Stage");
        var key = Guid.NewGuid().ToString();

        await PostWithKeyAsync(client, $"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Rejected), key);
        await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Applied));
        var replay = await PostWithKeyAsync(client, $"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Rejected), key);

        var timeline = await client.GetJsonAsync<List<TimelineEntry>>($"/api/v1/offers/{offer.Id}/timeline");
        Assert.True(replay.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal([StageId.Applied, StageId.Rejected, StageId.Applied], timeline.Select(t => t.ToStage));
    }

    [Fact]
    public async Task The_same_key_used_by_two_users_is_independent()
    {
        var key = Guid.NewGuid().ToString();
        var request = new CreateOfferRequest(null, "Developer", "Acme");

        var first = await PostWithKeyAsync(factory.CreateClientForNewUser(), "/api/v1/offers", request, key);
        var second = await PostWithKeyAsync(factory.CreateClientForNewUser(), "/api/v1/offers", request, key);

        Assert.False(second.Headers.Contains("Idempotent-Replayed"));
        Assert.NotEqual((await first.ReadJsonAsync<OfferDetails>()).Id, (await second.ReadJsonAsync<OfferDetails>()).Id);
    }

    [Fact]
    public async Task Concurrent_requests_with_the_same_key_run_the_operation_once()
    {
        var client = factory.CreateClientForNewUser();
        var key = Guid.NewGuid().ToString();
        var request = new CreateCvRequest("CV", JsonDocument.Parse("""{"summary":"x"}""").RootElement);

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => PostWithKeyAsync(client, "/api/v1/cvs", request, key)));

        Assert.All(responses, r => Assert.Contains(r.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.Conflict }));
        Assert.Single(await client.GetJsonAsync<List<CvSummary>>("/api/v1/cvs"));
    }

    [Fact]
    public async Task Token_does_not_pass_rows_of_uncommitted_transactions()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "Concurrent");
        var me = await client.GetJsonAsync<MeResponse>("/api/v1/me");
        var start = await GetChangesAsync(client, null);
        var folderId = Guid.CreateVersion7();

        await using var connection = new SqlConnection(factory.AppConnectionString);
        await connection.OpenAsync(Ct);
        await using (var context = connection.CreateCommand())
        {
            context.CommandText = "EXEC sp_set_session_context @key = N'UserId', @value = @user, @read_only = 1;";
            context.Parameters.AddWithValue("@user", me.Id);
            await context.ExecuteNonQueryAsync(Ct);
        }

        await using var transaction = (SqlTransaction)await connection.BeginTransactionAsync(Ct);
        await using (var insert = connection.CreateCommand())
        {
            insert.Transaction = transaction;
            insert.CommandText = """
                INSERT INTO offers.Folders (Id, UserId, OfferId, ParentId, Name, Kind, SortOrder, CreatedAt, UpdatedAt)
                VALUES (@id, @user, @offer, NULL, N'Late', 0, 99, SYSDATETIMEOFFSET(), SYSDATETIMEOFFSET());
                """;
            insert.Parameters.AddWithValue("@id", folderId);
            insert.Parameters.AddWithValue("@user", me.Id);
            insert.Parameters.AddWithValue("@offer", offer.Id);
            await insert.ExecuteNonQueryAsync(Ct);
        }

        // A change committed after the open transaction started must not move the token past it.
        await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.HrContact));
        var during = await GetChangesAsync(client, start.Token);
        await transaction.CommitAsync(Ct);
        var after = await GetChangesAsync(client, during.Token);

        Assert.DoesNotContain(during.Changes, c => c.Id == folderId);
        Assert.Contains(after.Changes, c => c.Id == folderId);
    }

    [Fact]
    public async Task Reminders_reach_offline_clients_through_the_feed_with_their_changes_and_deletions()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "With a reminder");
        var start = await WaitForChangesAsync(client, null, page => page.Changes.Count(c => c.Entity == "offerFolder") == 5);

        var reminder = await (await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/reminders", new CreateReminderRequest(DateTimeOffset.UtcNow.AddDays(3), "Call back")))
            .ReadJsonAsync<ReminderResponse>();
        var added = await WaitForChangesAsync(client, start.Token, page => page.Changes.Any(c => c.Entity == "offerReminder"));
        var change = added.Changes.Single(c => c.Entity == "offerReminder");
        Assert.Equal((reminder.Id, false), (change.Id, change.Deleted));
        Assert.Equal("Call back", change.Data!.Value.GetProperty("text").GetString());
        Assert.Equal(offer.Id, change.Data.Value.GetProperty("offerId").GetGuid());

        await client.PostAsync(new Uri($"/api/v1/reminders/{reminder.Id}/done", UriKind.Relative), null, Ct);
        var done = await WaitForChangesAsync(client, added.Token, page => page.Changes.Any(c => c.Entity == "offerReminder"));
        Assert.NotEqual(JsonValueKind.Null, done.Changes.Single(c => c.Entity == "offerReminder").Data!.Value.GetProperty("doneAt").ValueKind);

        await client.DeleteAsync(new Uri($"/api/v1/reminders/{reminder.Id}", UriKind.Relative), Ct);
        var gone = await WaitForChangesAsync(client, done.Token, page => page.Changes.Any(c => c.Entity == "offerReminder"));
        Assert.True(gone.Changes.Single(c => c.Entity == "offerReminder").Deleted);
    }

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client, string title) =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, title, "Acme"))).ReadJsonAsync<OfferDetails>();

    /// <summary>Longest wait for a committed change to be released by the feed.</summary>
    private static readonly TimeSpan ReleaseTimeout = TimeSpan.FromSeconds(15);

    /// <summary>
    /// Reads the feed from <paramref name="since"/> until <paramref name="complete"/> holds. The feed holds
    /// back every change newer than the oldest transaction still open in the database (so a client never
    /// skips one), and other tests write in parallel: a committed change can show up one read later.
    /// </summary>
    private static async Task<ChangesPage> WaitForChangesAsync(HttpClient client, string? since, Func<ChangesPage, bool> complete)
    {
        var deadline = DateTimeOffset.UtcNow + ReleaseTimeout;
        while (true)
        {
            var page = await GetChangesAsync(client, since);
            if (complete(page) || DateTimeOffset.UtcNow >= deadline)
            {
                return page;
            }

            await Task.Delay(100, Ct);
        }
    }

    private static Task<ChangesPage> GetChangesAsync(HttpClient client, string? since, int? limit = null)
    {
        var query = new List<string>();
        if (since is not null)
        {
            query.Add($"since={since}");
        }

        if (limit is not null)
        {
            query.Add($"limit={limit}");
        }

        return client.GetJsonAsync<ChangesPage>("/api/v1/sync/changes" + (query.Count > 0 ? "?" + string.Join('&', query) : string.Empty));
    }

    private static async Task<HttpResponseMessage> PostWithKeyAsync<T>(HttpClient client, string uri, T body, string key)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(uri, UriKind.Relative))
        {
            Content = System.Net.Http.Json.JsonContent.Create(body, options: HttpJson.Options),
        };
        request.Headers.Add("Idempotency-Key", key);
        return await client.SendAsync(request, Ct);
    }

    private sealed record Change(string Entity, Guid Id, ulong RowVersion, bool Deleted, JsonElement? Data);

    private sealed record ChangesPage(List<Change> Changes, string Token, bool HasMore);
}
