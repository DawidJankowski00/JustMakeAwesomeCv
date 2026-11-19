using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>Offers that reached a recruitment stage (directly or by skipping it).</summary>
public sealed record FunnelStep(StageId Stage, int Reached);

public sealed record StageCount(StageId Stage, int Count);

/// <summary>Average time spent in a stage, from stage changes that were followed by another one.</summary>
public sealed record StageDuration(StageId Stage, double AverageDays, int Samples);

/// <summary>Recruitment statistics of the signed-in user.</summary>
/// <param name="TotalOffers">All offers that are not deleted.</param>
/// <param name="Applied">Offers that were applied to (reached "Applied" or any later stage).</param>
/// <param name="InProgress">Offers currently in an active recruitment stage.</param>
/// <param name="ResponseRate">Share of applied offers with any answer (a later stage or a rejection); null without applications.</param>
/// <param name="Funnel">Applied → job offer, each with the number of offers that got at least that far.</param>
/// <param name="Current">Offers per current stage.</param>
/// <param name="TimeInStage">Average days per stage.</param>
public sealed record FunnelResponse(
    int TotalOffers,
    int Applied,
    int InProgress,
    double? ResponseRate,
    IReadOnlyList<FunnelStep> Funnel,
    IReadOnlyList<StageCount> Current,
    IReadOnlyList<StageDuration> TimeInStage);

internal static class StatsEndpoints
{
    /// <summary>The recruitment pipeline in order; rejection and withdrawal end it at any point.</summary>
    internal static readonly StageId[] Pipeline =
    [
        StageId.Applied, StageId.HrContact, StageId.RecruitmentTask,
        StageId.TechnicalInterview, StageId.FinalStage, StageId.JobOffer,
    ];

    public static RouteGroupBuilder MapStatsEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/stats/funnel", GetFunnelAsync)
            .WithTags("Statistics")
            .WithName("GetFunnel")
            .WithSummary("Recruitment funnel, current stages, response rate and average time per stage.")
            .RequireAuthorization();
        return api;
    }

    private static async Task<Ok<FunnelResponse>> GetFunnelAsync(OffersDbContext db, CancellationToken cancellationToken)
    {
        // Personal data volumes (hundreds of offers): computed in memory from two narrow queries.
        var offers = await db.Offers.AsNoTracking()
            .Select(o => new { o.Id, o.StageId })
            .ToListAsync(cancellationToken);
        var offerIds = offers.Select(o => o.Id).ToHashSet();
        var history = (await db.StageHistory.AsNoTracking()
                .Select(h => new { h.OfferId, h.FromStageId, h.ToStageId, h.ChangedAt })
                .ToListAsync(cancellationToken))
            .Where(h => offerIds.Contains(h.OfferId))
            .ToList();

        var reachedIndex = offers.ToDictionary(o => o.Id, o => PipelineIndex(o.StageId));
        var rejected = new HashSet<Guid>();
        foreach (var change in history)
        {
            // A rejection after applying is an answer; the stage it came from was reached.
            var index = Math.Max(PipelineIndex(change.ToStageId), PipelineIndex(change.FromStageId));
            reachedIndex[change.OfferId] = Math.Max(reachedIndex[change.OfferId], index);
            if (change.ToStageId == StageId.Rejected)
            {
                rejected.Add(change.OfferId);
            }
        }

        var applied = reachedIndex.Where(r => r.Value >= 0).Select(r => r.Key).ToList();
        var answered = applied.Count(id => reachedIndex[id] >= 1 || rejected.Contains(id));
        var funnel = Pipeline
            .Select((stage, index) => new FunnelStep(stage, reachedIndex.Values.Count(reached => reached >= index)))
            .ToList();

        var current = ApplicationStage.All
            .Select(stage => new StageCount(stage.Id, offers.Count(o => o.StageId == stage.Id)))
            .ToList();

        var timeInStage = history
            .GroupBy(h => h.OfferId)
            .SelectMany(changes =>
            {
                var ordered = changes.OrderBy(c => c.ChangedAt).ToList();
                return ordered.Zip(ordered.Skip(1), (entered, left) => (entered.ToStageId, Days: (left.ChangedAt - entered.ChangedAt).TotalDays));
            })
            .GroupBy(d => d.ToStageId)
            .Where(g => g.Key != StageId.Rejected && g.Key != StageId.Withdrawn)
            .OrderBy(g => g.Key)
            .Select(g => new StageDuration(g.Key, Math.Round(g.Average(d => d.Days), 1), g.Count()))
            .ToList();

        var active = ApplicationStage.All.Where(s => s.IsActivePipeline).Select(s => s.Id).ToHashSet();
        return TypedResults.Ok(new FunnelResponse(
            offers.Count,
            applied.Count,
            offers.Count(o => active.Contains(o.StageId)),
            applied.Count == 0 ? null : Math.Round((double)answered / applied.Count, 3),
            funnel,
            current,
            timeInStage));
    }

    private static int PipelineIndex(StageId? stage) => stage is { } value ? Array.IndexOf(Pipeline, value) : -1;
}
