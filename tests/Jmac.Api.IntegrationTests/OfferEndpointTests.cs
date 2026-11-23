using System.Net;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Endpoints;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;
using Jmac.SharedKernel.Urls;

namespace Jmac.Api.IntegrationTests;

public sealed class OfferEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stages_are_available_without_signing_in()
    {
        var stages = await factory.CreateClient().GetJsonAsync<List<StageResponse>>("/api/v1/stages");

        Assert.Equal(9, stages.Count);
        Assert.Equal(StageId.Saved, stages[0].Id);
        Assert.Equal("Złożona", stages.Single(s => s.Id == StageId.Applied).LabelPl);
        Assert.True(stages.Single(s => s.Id == StageId.TechnicalInterview).IsActivePipeline);
    }

    [Fact]
    public async Task Created_offer_has_etag_default_folders_and_initial_history()
    {
        var client = factory.CreateClientForNewUser();

        var response = await client.PostJsonAsync("/api/v1/offers", NewOffer("https://justjoin.it/job-offer/acme-dotnet-dev"));

        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        Assert.NotNull(response.Headers.ETag);
        var offer = await response.ReadJsonAsync<OfferDetails>();
        Assert.Equal(OfferSource.JustJoinIt, offer.Source);
        Assert.Equal("acme-dotnet-dev", offer.SourceExternalId);
        Assert.Equal(StageId.Applied, offer.Stage);
        Assert.NotNull(offer.AppliedAt);
        Assert.Equal(["CV", "Recruitment tasks", "Correspondence", "Notes", "Other"], offer.Folders.Select(f => f.Name));
        Assert.Equal(FolderKind.RecruitmentTask, offer.Folders[1].Kind);

        var timeline = await client.GetJsonAsync<List<TimelineEntry>>($"/api/v1/offers/{offer.Id}/timeline");
        var entry = Assert.Single(timeline);
        Assert.Null(entry.FromStage);
        Assert.Equal(StageId.Applied, entry.ToStage);
    }

    [Fact]
    public async Task Same_posting_under_a_different_url_is_rejected_as_duplicate()
    {
        var client = factory.CreateClientForNewUser();
        var first = await client.PostJsonAsync("/api/v1/offers", NewOffer("https://www.linkedin.com/jobs/view/4012345678/"));
        var created = await first.ReadJsonAsync<OfferDetails>();

        var second = await client.PostJsonAsync(
            "/api/v1/offers",
            NewOffer("https://www.linkedin.com/jobs/search/?currentJobId=4012345678&trk=x"));

        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        var (code, body) = await second.ReadProblemAsync();
        Assert.Equal("offer_duplicate", code);
        Assert.Equal(created.Id, body.GetProperty("existingOfferId").GetGuid());
    }

    [Fact]
    public async Task Different_users_can_save_the_same_offer()
    {
        const string url = "https://www.praca.pl/programista-net-gdansk_1000001.html";

        var first = await factory.CreateClientForNewUser().PostJsonAsync("/api/v1/offers", NewOffer(url));
        var second = await factory.CreateClientForNewUser().PostJsonAsync("/api/v1/offers", NewOffer(url));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, second.StatusCode);
    }

    [Fact]
    public async Task Concurrent_saves_of_the_same_offer_create_one_record()
    {
        var client = factory.CreateClientForNewUser();
        var offer = NewOffer("https://theprotocol.it/szczegoly/praca/dev,oferta,11111111-2222-4333-8444-555555555555");

        var responses = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => client.PostJsonAsync("/api/v1/offers", offer)));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.All(responses.Where(r => r.StatusCode != HttpStatusCode.Created), r => Assert.Equal(HttpStatusCode.Conflict, r.StatusCode));
    }

    [Fact]
    public async Task Another_user_cannot_read_or_change_the_offer()
    {
        var owner = factory.CreateClientForNewUser();
        var offer = await (await owner.PostJsonAsync("/api/v1/offers", NewOffer(null))).ReadJsonAsync<OfferDetails>();
        var stranger = factory.CreateClientForNewUser();

        var read = await stranger.GetAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);
        var change = await stranger.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Rejected));

        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, change.StatusCode);
        Assert.Equal("offer_not_found", (await read.ReadProblemAsync()).Code);
    }

    [Fact]
    public async Task Update_with_a_stale_etag_returns_412_and_with_the_current_one_succeeds()
    {
        var client = factory.CreateClientForNewUser();
        var created = await client.PostJsonAsync("/api/v1/offers", NewOffer(null));
        var etag = created.Headers.ETag!.ToString();
        var offer = await created.ReadJsonAsync<OfferDetails>();
        var update = new UpdateOfferRequest(null, "Senior .NET Developer", "Acme", Notes: "Second round on Monday");

        var first = await client.PutJsonAsync($"/api/v1/offers/{offer.Id}", update, etag);
        var stale = await client.PutJsonAsync($"/api/v1/offers/{offer.Id}", update with { Notes = "lost update" }, etag);

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(etag, first.Headers.ETag!.ToString());
        Assert.Equal(HttpStatusCode.PreconditionFailed, stale.StatusCode);
        Assert.Equal("precondition_failed", (await stale.ReadProblemAsync()).Code);
        var current = await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}");
        Assert.Equal("Second round on Monday", current.Notes);
        Assert.Equal("Senior .NET Developer", current.Title);
    }

    [Fact]
    public async Task A_note_is_added_after_the_notes_and_never_replaces_them()
    {
        var client = factory.CreateClientForNewUser();
        var created = await client.PostJsonAsync("/api/v1/offers", NewOffer(null, notes: "Recruiter: Ola"));
        var etag = created.Headers.ETag!.ToString();
        var offer = await created.ReadJsonAsync<OfferDetails>();

        var first = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest("  Asked about the salary range.  "));
        var second = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest("Second round on Monday"));

        Assert.Equal(HttpStatusCode.OK, first.StatusCode);
        Assert.NotEqual(etag, first.Headers.ETag!.ToString());
        Assert.Equal("Recruiter: Ola\n\nAsked about the salary range.\n\nSecond round on Monday", (await second.ReadJsonAsync<OfferDetails>()).Notes);

        // An offer without notes gets the note alone; an empty note, a note too long or notes growing too long are refused.
        var empty = await (await client.PostJsonAsync("/api/v1/offers", NewOffer(null, title: "Tester"))).ReadJsonAsync<OfferDetails>();
        var alone = await client.PostJsonAsync($"/api/v1/offers/{empty.Id}/notes", new AppendNoteRequest("First note"));
        Assert.Equal("First note", (await alone.ReadJsonAsync<OfferDetails>()).Notes);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest("   "))).StatusCode);
        Assert.Equal(
            HttpStatusCode.BadRequest,
            (await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest(new string('n', AppendNoteRequestValidator.MaxNoteLength + 1)))).StatusCode);
        for (var i = 0; i < 3; i++)
        {
            await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest(new string('n', AppendNoteRequestValidator.MaxNoteLength)));
        }

        var before = (await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).Notes;
        var full = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest(new string('n', AppendNoteRequestValidator.MaxNoteLength)));
        Assert.Equal(HttpStatusCode.Conflict, full.StatusCode);
        Assert.Equal("notes_full", (await full.ReadProblemAsync()).Code);
        var kept = await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}");
        Assert.Equal(before, kept.Notes);
        Assert.StartsWith("Recruiter: Ola\n\nAsked about the salary range.", kept.Notes, StringComparison.Ordinal);

        var stranger = factory.CreateClientForNewUser();
        Assert.Equal(HttpStatusCode.NotFound, (await stranger.PostJsonAsync($"/api/v1/offers/{offer.Id}/notes", new AppendNoteRequest("Mine now"))).StatusCode);
    }

    [Fact]
    public async Task A_note_sent_again_with_its_key_is_added_once_and_a_refused_precondition_is_not_kept_for_the_key()
    {
        var client = factory.CreateClientForNewUser();
        var created = await client.PostJsonAsync("/api/v1/offers", NewOffer(null));
        var staleETag = created.Headers.ETag!.ToString();
        var offer = await created.ReadJsonAsync<OfferDetails>();

        // The answer was lost: the same request with the same key adds the note once.
        var key = Guid.NewGuid().ToString();
        var first = await PostNoteAsync(client, offer.Id, "Asked about the salary.", key);
        var again = await PostNoteAsync(client, offer.Id, "Asked about the salary.", key);
        Assert.Equal(HttpStatusCode.OK, again.StatusCode);
        Assert.True(again.Headers.Contains("Idempotent-Replayed"));
        Assert.Equal("Asked about the salary.", (await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}")).Notes);
        Assert.NotEqual(staleETag, first.Headers.ETag!.ToString());

        // Refused because the offer changed (nothing was done): a retry with the key is answered again, not from the store.
        var otherKey = Guid.NewGuid().ToString();
        var refused = await PostNoteAsync(client, offer.Id, "Second round on Monday", otherKey, staleETag);
        var retried = await PostNoteAsync(client, offer.Id, "Second round on Monday", otherKey, staleETag);
        Assert.Equal(HttpStatusCode.PreconditionFailed, refused.StatusCode);
        Assert.Equal(HttpStatusCode.PreconditionFailed, retried.StatusCode);
        Assert.False(retried.Headers.Contains("Idempotent-Replayed"));
        var current = await PostNoteAsync(client, offer.Id, "Second round on Monday", Guid.NewGuid().ToString(), first.Headers.ETag.ToString());
        Assert.Equal(HttpStatusCode.OK, current.StatusCode);
        Assert.Equal("Asked about the salary.\n\nSecond round on Monday", (await current.ReadJsonAsync<OfferDetails>()).Notes);
    }

    private static Task<HttpResponseMessage> PostNoteAsync(HttpClient client, Guid offerId, string text, string key, string? ifMatch = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, new Uri($"/api/v1/offers/{offerId}/notes", UriKind.Relative))
        {
            Content = System.Net.Http.Json.JsonContent.Create(new AppendNoteRequest(text), options: HttpJson.Options),
        };
        request.Headers.Add("Idempotency-Key", key);
        if (ifMatch is not null)
        {
            request.Headers.TryAddWithoutValidation("If-Match", ifMatch);
        }

        return client.SendAsync(request, Ct);
    }

    [Fact]
    public async Task Stage_changes_are_recorded_and_set_the_application_date()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await (await client.PostJsonAsync("/api/v1/offers", NewOffer(null) with { Stage = StageId.Saved }))
            .ReadJsonAsync<OfferDetails>();
        Assert.Null(offer.AppliedAt);

        await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.Applied));
        var response = await client.PostJsonAsync(
            $"/api/v1/offers/{offer.Id}/stage", new ChangeStageRequest(StageId.TechnicalInterview, "Call with the team lead", ChangeSource.Web));

        var updated = await response.ReadJsonAsync<OfferDetails>();
        Assert.Equal(StageId.TechnicalInterview, updated.Stage);
        Assert.NotNull(updated.AppliedAt);
        var timeline = await client.GetJsonAsync<List<TimelineEntry>>($"/api/v1/offers/{offer.Id}/timeline");
        Assert.Equal([StageId.Saved, StageId.Applied, StageId.TechnicalInterview], timeline.Select(t => t.ToStage));
        Assert.Equal(ChangeSource.Web, timeline[^1].Source);
        Assert.Equal("Call with the team lead", timeline[^1].Note);
    }

    [Fact]
    public async Task Deleted_offer_disappears_and_its_url_can_be_saved_again()
    {
        var client = factory.CreateClientForNewUser();
        const string url = "https://www.olx.pl/d/oferta/programista-CID4-IDdel123.html";
        var offer = await (await client.PostJsonAsync("/api/v1/offers", NewOffer(url))).ReadJsonAsync<OfferDetails>();

        var delete = await client.DeleteAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);
        var read = await client.GetAsync(new Uri($"/api/v1/offers/{offer.Id}", UriKind.Relative), Ct);
        var again = await client.PostJsonAsync("/api/v1/offers", NewOffer(url));

        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, read.StatusCode);
        Assert.Equal(HttpStatusCode.Created, again.StatusCode);
    }

    [Fact]
    public async Task List_supports_filters_search_sorting_and_paging()
    {
        var client = factory.CreateClientForNewUser();
        await client.PostJsonAsync("/api/v1/offers", NewOffer(null, "Python Developer", "Alpha") with { Stage = StageId.Saved });
        var interview = await (await client.PostJsonAsync("/api/v1/offers", NewOffer(null, "Rust Engineer", "Beta")))
            .ReadJsonAsync<OfferDetails>();
        await client.PostJsonAsync($"/api/v1/offers/{interview.Id}/stage", new ChangeStageRequest(StageId.TechnicalInterview));
        await client.PostJsonAsync("/api/v1/offers", NewOffer(null, "Go Developer", "Gamma", notes: "100% remote"));

        var inProgress = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?inProgress=true");
        var saved = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?stage=Saved");
        var search = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?q=100%25");
        var byTitle = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?sort=title&dir=asc");
        var byStage = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?sort=stage");
        var firstPage = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?limit=2&sort=title&dir=asc");
        var secondPage = await client.GetJsonAsync<Page<OfferSummary>>($"/api/v1/offers?limit=2&sort=title&dir=asc&cursor={firstPage.NextCursor}");

        Assert.Equal("Rust Engineer", Assert.Single(inProgress.Items).Title);
        Assert.Equal("Python Developer", Assert.Single(saved.Items).Title);
        Assert.Equal("Go Developer", Assert.Single(search.Items).Title);
        Assert.Equal(["Go Developer", "Python Developer", "Rust Engineer"], byTitle.Items.Select(o => o.Title));
        Assert.Equal("Rust Engineer", byStage.Items[0].Title);
        Assert.Equal(["Go Developer", "Python Developer"], firstPage.Items.Select(o => o.Title));
        Assert.Equal("Rust Engineer", Assert.Single(secondPage.Items).Title);
        Assert.Null(secondPage.NextCursor);
    }

    [Fact]
    public async Task Duplicate_check_finds_exact_and_similar_offers()
    {
        var client = factory.CreateClientForNewUser();
        var exact = await (await client.PostJsonAsync(
            "/api/v1/offers",
            NewOffer("https://justjoin.it/job-offer/acme-senior-net", "Senior .NET Developer", "ACME Sp. z o.o.")))
            .ReadJsonAsync<OfferDetails>();
        await client.PostJsonAsync("/api/v1/offers", NewOffer(null, "Office Manager", "Acme"));

        var result = await client.GetJsonAsync<DuplicateCheckResponse>(
            "/api/v1/offers/duplicates?url=https%3A%2F%2Fjustjoin.it%2Fjob-offer%2Facme-senior-net%3Futm_source%3Dx&company=Acme%20S.A.&title=Senior%20.NET%20Developer%20(m%2Ff)");
        var similarOnly = await client.GetJsonAsync<DuplicateCheckResponse>(
            "/api/v1/offers/duplicates?company=acme&title=Senior%20.NET%20Developer");

        Assert.Equal(exact.Id, result.Exact!.Id);
        Assert.Empty(result.Similar);
        var match = Assert.Single(similarOnly.Similar);
        Assert.Equal(exact.Id, match.Offer.Id);
        Assert.True(match.TitleSimilarity >= 0.8);
    }

    [Fact]
    public async Task Invalid_offer_returns_field_errors()
    {
        var client = factory.CreateClientForNewUser();
        var invalid = NewOffer("not a url", "", "Acme") with { SalaryMin = 20_000, SalaryMax = 10_000, SalaryCurrency = "złoty", Rating = 9 };

        var response = await client.PostJsonAsync("/api/v1/offers", invalid);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var (code, body) = await response.ReadProblemAsync();
        Assert.Equal("validation_failed", code);
        var errors = body.GetProperty("errors");
        foreach (var field in new[] { "Url", "Title", "SalaryMax", "SalaryCurrency", "Rating" })
        {
            Assert.True(errors.TryGetProperty(field, out _), $"Missing error for {field}");
        }
    }

    [Fact]
    public async Task Folders_can_be_added_renamed_and_deleted_with_children()
    {
        var client = factory.CreateClientForNewUser();
        var offer = await (await client.PostJsonAsync("/api/v1/offers", NewOffer(null))).ReadJsonAsync<OfferDetails>();

        var parent = await (await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/folders", new CreateFolderRequest("Take-home")))
            .ReadJsonAsync<FolderResponse>();
        await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/folders", new CreateFolderRequest("Solution", parent.Id));
        var rename = await client.PutJsonAsync($"/api/v1/folders/{parent.Id}", new RenameFolderRequest("Take-home task"));
        var invalid = await client.PostJsonAsync($"/api/v1/offers/{offer.Id}/folders", new CreateFolderRequest("../escape"));
        var delete = await client.DeleteAsync(new Uri($"/api/v1/folders/{parent.Id}", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.OK, rename.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, delete.StatusCode);
        var current = await client.GetJsonAsync<OfferDetails>($"/api/v1/offers/{offer.Id}");
        Assert.Equal(5, current.Folders.Count);
        Assert.DoesNotContain(current.Folders, f => f.Name is "Take-home task" or "Solution");
    }

    [Fact]
    public async Task List_filters_by_work_mode()
    {
        var client = factory.CreateClientForNewUser();
        await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Remote role", "Acme", WorkMode: WorkMode.Remote));
        await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Office role", "Acme", WorkMode: WorkMode.OnSite));

        var remote = await client.GetJsonAsync<Page<OfferSummary>>("/api/v1/offers?workMode=Remote");

        Assert.Equal(["Remote role"], remote.Items.Select(o => o.Title));
    }

    private static CreateOfferRequest NewOffer(string? url, string title = ".NET Developer", string company = "Acme", string? notes = null) =>
        new(url, title, company, Location: "Gdańsk", WorkMode: WorkMode.Hybrid, SalaryMin: 12_000, SalaryMax: 18_000,
            SalaryCurrency: "PLN", SalaryPeriod: SalaryPeriod.Month, DescriptionText: "We build things.", Notes: notes);
}
