using System.Net;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Features;

namespace Jmac.Api.IntegrationTests;

public sealed class StatsEndpointTests(ApiFactory factory)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Funnel_counts_how_far_each_application_got()
    {
        var client = factory.CreateClientForNewUser();
        // Another user's offers never count.
        await CreateAsync(factory.CreateClientForNewUser(), "Other user's offer", StageId.Applied, StageId.JobOffer);

        await CreateAsync(client, "Rejected after the interview", StageId.HrContact, StageId.TechnicalInterview, StageId.Rejected);
        await CreateAsync(client, "Straight to an offer", StageId.JobOffer);
        await CreateAsync(client, "No answer yet");
        await CreateAsync(client, "Rejected right away", StageId.Rejected);
        await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Only saved", "Acme", Stage: StageId.Saved));
        var deleted = await CreateAsync(client, "Deleted", StageId.HrContact);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(new Uri($"/api/v1/offers/{deleted}", UriKind.Relative), Ct)).StatusCode);

        var stats = await client.GetJsonAsync<FunnelResponse>("/api/v1/stats/funnel");

        Assert.Equal(5, stats.TotalOffers);
        Assert.Equal(4, stats.Applied);
        Assert.Equal(1, stats.InProgress);
        Assert.Equal(0.75, stats.ResponseRate);
        Assert.Equal(
            [(StageId.Applied, 4), (StageId.HrContact, 2), (StageId.RecruitmentTask, 2), (StageId.TechnicalInterview, 2), (StageId.FinalStage, 1), (StageId.JobOffer, 1)],
            stats.Funnel.Select(step => (step.Stage, step.Reached)));
        Assert.Equal(1, stats.Current.Single(c => c.Stage == StageId.Saved).Count);
        Assert.Equal(1, stats.Current.Single(c => c.Stage == StageId.Applied).Count);
        Assert.Equal(2, stats.Current.Single(c => c.Stage == StageId.Rejected).Count);
        Assert.Equal(3, stats.TimeInStage.Single(d => d.Stage == StageId.Applied).Samples);
        Assert.DoesNotContain(stats.TimeInStage, d => d.Stage == StageId.Rejected);
    }

    [Fact]
    public async Task Moves_back_rejections_before_applying_and_later_starts_are_counted_by_history()
    {
        var client = factory.CreateClientForNewUser();
        // Reached the interview, then moved back: the interview still counts as reached.
        await CreateAsync(client, "Moved back", StageId.TechnicalInterview, StageId.Applied);
        // Rejected while only saved, applied later: the rejection is not an answer to the application.
        var saved = await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Saved first", "Acme", Stage: StageId.Saved)))
            .ReadJsonAsync<OfferDetails>();
        foreach (var stage in new[] { StageId.Rejected, StageId.Applied })
        {
            (await client.PostJsonAsync($"/api/v1/offers/{saved.Id}/stage", new ChangeStageRequest(stage))).EnsureSuccessStatusCode();
        }

        // Added when the interview was already scheduled.
        await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, "Started later", "Acme", Stage: StageId.TechnicalInterview));

        var stats = await client.GetJsonAsync<FunnelResponse>("/api/v1/stats/funnel");

        Assert.Equal(3, stats.Applied);
        Assert.Equal(0.667, stats.ResponseRate);
        Assert.Equal(
            [(StageId.Applied, 3), (StageId.HrContact, 2), (StageId.RecruitmentTask, 2), (StageId.TechnicalInterview, 2), (StageId.FinalStage, 0), (StageId.JobOffer, 0)],
            stats.Funnel.Select(step => (step.Stage, step.Reached)));
    }

    [Fact]
    public async Task A_new_user_has_empty_statistics()
    {
        var stats = await factory.CreateClientForNewUser().GetJsonAsync<FunnelResponse>("/api/v1/stats/funnel");

        Assert.Equal(0, stats.TotalOffers);
        Assert.Null(stats.ResponseRate);
        Assert.All(stats.Funnel, step => Assert.Equal(0, step.Reached));
        Assert.Empty(stats.TimeInStage);
    }

    [Fact]
    public async Task Requires_signing_in()
    {
        var response = await factory.CreateClient().GetAsync(new Uri("/api/v1/stats/funnel", UriKind.Relative), Ct);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    /// <summary>Creates an offer (stage "Applied") and moves it through the given stages.</summary>
    private static async Task<Guid> CreateAsync(HttpClient client, string title, params StageId[] stages)
    {
        var created = await (await client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, title, "Acme")))
            .ReadJsonAsync<OfferDetails>();
        foreach (var stage in stages)
        {
            var response = await client.PostJsonAsync($"/api/v1/offers/{created.Id}/stage", new ChangeStageRequest(stage));
            response.EnsureSuccessStatusCode();
        }

        return created.Id;
    }
}
