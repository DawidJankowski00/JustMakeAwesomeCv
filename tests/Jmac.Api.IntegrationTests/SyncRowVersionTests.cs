using System.Net;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Identity.Features;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Offers.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;

namespace Jmac.Api.IntegrationTests;

/// <summary>The shared row version counter on SQLite: unique growing versions, ETags and a feed that never skips.</summary>
public sealed class SyncRowVersionTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Parallel_writers_through_two_contexts_never_get_the_same_version()
    {
        const int Rounds = 40;
        using var firstScope = factory.Services.CreateScope();
        using var secondScope = factory.Services.CreateScope();
        var contexts = new[]
        {
            firstScope.ServiceProvider.GetRequiredService<OffersDbContext>(),
            secondScope.ServiceProvider.GetRequiredService<OffersDbContext>(),
        };

        var versions = await Task.WhenAll(contexts.Select(context => Task.Run(async () =>
        {
            var mine = new List<ulong>();
            for (var i = 0; i < Rounds; i++)
            {
                await using var transaction = await context.Database.BeginTransactionAsync(Ct);
                var first = await RowVersions.ReserveAsync(context.Database, 2, Ct);
                mine.AddRange([first, first + 1]);
                await transaction.CommitAsync(Ct);
            }

            return mine;
        }, Ct)));

        var all = versions.SelectMany(list => list).ToList();
        Assert.Equal(all.Count, all.Distinct().Count());
        Assert.All(versions, list => Assert.Equal(list.Order(), list));
        Assert.True(await CommittedCounterAsync() >= all.Max());
    }

    [Fact]
    public async Task A_transaction_takes_the_write_lock_when_it_begins()
    {
        // Versions are unique only if the counter is read under the write lock: EF transactions on SQLite must
        // begin with BEGIN IMMEDIATE, before their first write.
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
        await using var transaction = await db.Database.BeginTransactionAsync(Ct);

        await using var other = new SqliteConnection(factory.DatabaseConnectionString);
        await other.OpenAsync(Ct);
        await using var write = other.CreateCommand();
        write.CommandText = "BEGIN IMMEDIATE;";
        write.CommandTimeout = 1;
        var busy = await Assert.ThrowsAsync<SqliteException>(() => write.ExecuteNonQueryAsync(Ct));

        Assert.Equal(5, busy.SqliteErrorCode); // SQLITE_BUSY
    }

    [Fact]
    public async Task A_row_written_while_the_feed_is_paged_appears_on_a_later_page()
    {
        var client = factory.CreateClientForNewUser();
        for (var i = 0; i < 3; i++)
        {
            await CreateOfferAsync(client, $"Before {i}");
        }

        var seen = new List<Change>();
        var page = await GetChangesAsync(client, null, limit: 4);
        seen.AddRange(page.Changes);
        Assert.True(page.HasMore);

        var late = await CreateOfferAsync(client, "Written while paging");
        while (true)
        {
            page = await GetChangesAsync(client, page.Token, limit: 4);
            seen.AddRange(page.Changes);
            if (!page.HasMore)
            {
                break;
            }
        }

        Assert.Single(seen, change => change.Entity == "offer" && change.Id == late.Id);
        Assert.Equal(seen.Count, seen.Select(change => (change.Entity, change.Id, change.RowVersion)).Distinct().Count());
        Assert.Equal(seen.Select(change => change.RowVersion).Order(), seen.Select(change => change.RowVersion));
    }

    [Fact]
    public async Task Token_does_not_pass_rows_of_uncommitted_transactions()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "Concurrent");
        var me = await client.GetJsonAsync<MeResponse>("/api/v1/me");
        var start = await GetChangesAsync(client, null);
        var folderId = Guid.CreateVersion7();

        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
        ChangesPage during;
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            db.Folders.Add(new OfferFolder(folderId, me.Id, offer.Id, null, "Late", FolderKind.Custom, 99));
            await db.SaveChangesAsync(Ct);

            // The row and its version exist only inside the open transaction: the feed must stay behind it.
            during = await GetChangesAsync(client, start.Token);
            await transaction.CommitAsync(Ct);
        }

        var after = await GetChangesAsync(client, during.Token);

        Assert.DoesNotContain(during.Changes, c => c.Id == folderId);
        Assert.Contains(after.Changes, c => c.Id == folderId);
    }

    [Fact]
    public async Task Switching_the_main_cv_gives_the_previous_one_a_new_etag()
    {
        var client = factory.CreateClientForNewUser();
        var first = await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("PL 1", Content("x"), IsMaster: true));
        var firstEtag = first.Headers.ETag!.ToString();
        var firstCv = await first.ReadJsonAsync<CvResponse>();
        var second = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("PL 2", Content("y")))).ReadJsonAsync<CvResponse>();

        var set = await client.PutJsonAsync("/api/v1/cvs/masters/pl", new SetMasterRequest(second.Id));
        var stale = await client.PutJsonAsync($"/api/v1/cvs/{firstCv.Id}", new UpdateCvRequest(null, Content("z")), firstEtag);

        Assert.Equal(HttpStatusCode.NoContent, set.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
    }

    [Fact]
    public async Task Recording_the_pdf_of_a_version_gives_the_version_a_new_row_version()
    {
        var client = factory.CreateClientForNewUser();
        var marker = $"pdf-{Guid.NewGuid():N}";
        factory.PdfRenderer.Given(Request.Create().UsingPost().WithPath("/render").WithBody(new WildcardMatcher($"*{marker}*")))
            .RespondWith(Response.Create().WithStatusCode(200).WithHeader("Content-Type", "application/pdf").WithBody(Encoding.ASCII.GetBytes($"%PDF-1.7 {marker}")));
        var cv = await (await client.PostJsonAsync("/api/v1/cvs", new CreateCvRequest("CV", Content(marker)))).ReadJsonAsync<CvResponse>();
        var before = await VersionRowVersionAsync(cv.VersionId!.Value);

        var pdf = await client.PostJsonAsync<object?>($"/api/v1/cvs/{cv.Id}/versions/1/pdf", null);

        Assert.Equal(HttpStatusCode.OK, pdf.StatusCode);
        Assert.True(await VersionRowVersionAsync(cv.VersionId.Value) > before);
    }

    [Fact]
    public async Task Bulk_update_with_a_new_version_changes_one_row_only()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await CreateOfferAsync(client, "Folders");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OffersDbContext>();
        var folders = db.Folders.IgnoreQueryFilters().Where(f => f.OfferId == offer.Id);
        var one = await folders.OrderBy(f => f.SortOrder).FirstAsync(Ct);

        // Inside one transaction (it holds the write lock), so writers of other tests cannot move the counter.
        await using (var transaction = await db.Database.BeginTransactionAsync(Ct))
        {
            var counter = await CounterInTransactionAsync(db);
            var none = await folders.Where(f => f.Id == Guid.Empty)
                .ExecuteUpdateWithNewVersionAsync(db, set => set.SetProperty(f => f.Name, "None"), Ct);
            Assert.Equal(0, none);
            Assert.Equal(counter, await CounterInTransactionAsync(db));
            await transaction.CommitAsync(Ct);
        }

        var changed = await folders.Where(f => f.Id == one.Id)
            .ExecuteUpdateWithNewVersionAsync(db, set => set.SetProperty(f => f.Name, "Renamed"), Ct);
        var reloaded = await folders.AsNoTracking().SingleAsync(f => f.Id == one.Id, Ct);
        Assert.Equal(1, changed);
        Assert.Equal("Renamed", reloaded.Name);
        Assert.True(reloaded.RowVersion > one.RowVersion);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            folders.ExecuteUpdateWithNewVersionAsync(db, set => set.SetProperty(f => f.Name, "All"), Ct));
        Assert.DoesNotContain(await folders.AsNoTracking().ToListAsync(Ct), f => f.Name == "All");
    }

    private static async Task<long> CounterInTransactionAsync(OffersDbContext db) =>
        await db.Database.SqlQueryRaw<long>("SELECT \"Value\" FROM \"sync_Version\" WHERE \"Id\" = 1").SingleAsync(Ct);

    private async Task<ulong> CommittedCounterAsync() =>
        (ulong)await ScalarAsync("SELECT \"Value\" FROM \"sync_Version\" WHERE \"Id\" = 1", null);

    private async Task<ulong> VersionRowVersionAsync(Guid versionId) =>
        (ulong)await ScalarAsync("SELECT \"RowVersion\" FROM \"cv_CvDocumentVersions\" WHERE \"Id\" = @id", versionId.ToString().ToUpperInvariant());

    private async Task<long> ScalarAsync(string sql, string? id)
    {
        await using var connection = new SqliteConnection(factory.DatabaseConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // Test-only statements built from constants.
        command.CommandText = sql;
#pragma warning restore CA2100
        if (id is not null)
        {
            command.Parameters.AddWithValue("@id", id);
        }

        return Convert.ToInt64(await command.ExecuteScalarAsync(Ct), System.Globalization.CultureInfo.InvariantCulture);
    }

    private static JsonElement Content(string summary, string language = "pl") =>
        JsonDocument.Parse($$"""{"settings":{"template":"ats","lang":"{{language}}"},"summary":"{{summary}}","experience":[]}""").RootElement;

    private static async Task<OfferDetails> CreateOfferAsync(HttpClient client, string title) =>
        await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, title, "Acme"))).ReadJsonAsync<OfferDetails>();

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

    private sealed record Change(string Entity, Guid Id, ulong RowVersion, bool Deleted, JsonElement? Data);

    private sealed record ChangesPage(List<Change> Changes, string Token, bool HasMore);
}
