using Jmac.Endpoints;
using Jmac.Modules.Ai.Quotas;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Features;

internal static class AiEndpoints
{
    /// <summary>Rate limiter policy of the AI endpoints (requests per minute per user).</summary>
    public const string RateLimitPolicy = "ai";

    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder api)
    {
        var ai = api.MapGroup("/ai").WithTags("AI").RequireAuthorization();

        ai.MapPost("/extract-offer", ExtractAsync)
            .WithName("ExtractOffer")
            .WithSummary("Reads the fields of a job offer from its text (the result is cached per input).")
            .Validate<ExtractOfferRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<OfferExtractionResponse>()
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ai.MapGet("/usage", UsageAsync)
            .WithName("GetAiUsage")
            .WithSummary("Today's AI requests of the user, the daily quota and whether each feature is available.");

        return api;
    }

    private static async Task<IResult> ExtractAsync(
        ExtractOfferRequest request, OfferExtractor extractor, CancellationToken cancellationToken) =>
        (await extractor.ExtractAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<Ok<AiUsageResponse>> UsageAsync(
        AiRunner runner, AiQuotaClock clock, IOptionsMonitor<AiOptions> options, CancellationToken cancellationToken)
    {
        var (day, resetsAt) = clock.Today();
        var (used, limit) = await runner.UserUsageAsync(cancellationToken);
        var error = await runner.CheckAvailabilityAsync(AiFeatures.Extraction, options.CurrentValue.Extraction, cancellationToken);
        var availableAt = error?.Details?.TryGetValue("availableAt", out var at) == true ? at as DateTimeOffset? : null;

        return TypedResults.Ok(new AiUsageResponse(
            options.CurrentValue.Enabled,
            day,
            resetsAt,
            used,
            limit,
            [new AiFeatureStatus(AiFeatures.Extraction, error is null, error?.Code, availableAt)]));
    }
}
