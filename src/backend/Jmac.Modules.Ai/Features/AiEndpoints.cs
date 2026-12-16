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

        ai.MapPost("/extract-offer/prompt", ExtractionPromptAsync)
            .WithName("GetExtractionPrompt")
            .WithSummary("The extraction prompt and answer schema for an offer, for a model run elsewhere (a local AI provider); no model call.")
            .Validate<ExtractOfferRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<ExtractionPrompt>();

        ai.MapPost("/extract-offer/validate", ValidateExtractionAsync)
            .WithName("ValidateExtraction")
            .WithSummary("Checks and cleans an extraction made elsewhere (a local AI provider), with the same rules and no model call.")
            .Validate<ValidateExtractionRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<OfferExtractionResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapPost("/offers/{offerId:guid}/tailor-cv", TailorAsync)
            .WithName("TailorCv")
            .WithSummary("Proposes a CV tailored to the offer: facts chosen from the profile library, assembled on the base CV, with a match score.")
            .Validate<TailorCvRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<TailoringResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ai.MapPost("/offers/{offerId:guid}/tailor-cv/validate", ValidateTailoringAsync)
            .WithName("ValidateTailoring")
            .WithSummary("Checks and assembles a tailoring proposal made elsewhere (e.g. a local AI provider), with the same rules and no model call.")
            .Validate<ValidateTailoringRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<TailoringResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapPost("/offers/{offerId:guid}/tailor-cv/drafts", CreateDraftAsync)
            .WithName("CreateTailoringDraft")
            .WithSummary("Checks a tailoring proposal made outside the app (Claude through the MCP server) and saves it as a CV draft for the user to review; a proposal longer than one page or naming technologies outside the profile is refused.")
            .Validate<ValidateTailoringRequest>()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<TailoringDraftResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapGet("/offers/{offerId:guid}/tailor-cv/drafts", ListDraftsAsync)
            .WithName("ListTailoringDrafts")
            .WithSummary("The CV drafts waiting for the user's review for the offer, newest first.");

        ai.MapGet("/tailor-cv/drafts/{draftId:guid}", GetDraftAsync)
            .WithName("GetTailoringDraft")
            .WithSummary("A CV draft assembled on the profile and the base CV as they are now, to review.")
            .Produces<TailoringDraftResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        ai.MapDelete("/tailor-cv/drafts/{draftId:guid}", DeleteDraftAsync)
            .WithName("DeleteTailoringDraft")
            .WithSummary("Removes a CV draft the user approved or discarded.")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        ai.MapPost("/generated-cvs", GenerateAsync)
            .WithName("GenerateCv")
            .WithSummary("Saves a choice of profile facts made outside the app as a new CV on the base CV, not tied to an offer; facts outside the profile are refused.")
            .Validate<GenerateCvRequest>()
            .Idempotent()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<GeneratedCvResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapPost("/offers/{offerId:guid}/generated-cvs", GenerateForOfferAsync)
            .WithName("GenerateCvForOffer")
            .WithSummary("Saves a choice of profile facts made outside the app as a new CV of the offer, chosen for it when no CV was, with the match when the offer's skills were read before.")
            .Validate<GenerateCvRequest>()
            .Idempotent()
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<GeneratedCvResponse>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapGet("/usage", UsageAsync)
            .WithName("GetAiUsage")
            .WithSummary("Today's AI requests of the user, the daily quota and whether each feature is available.");

        return api;
    }

    private static async Task<IResult> ExtractAsync(
        ExtractOfferRequest request, OfferExtractor extractor, CancellationToken cancellationToken) =>
        (await extractor.ExtractAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static Ok<ExtractionPrompt> ExtractionPromptAsync(ExtractOfferRequest request) =>
        TypedResults.Ok(OfferExtractor.Prompt(request));

    private static async Task<IResult> ValidateExtractionAsync(
        ValidateExtractionRequest request, OfferExtractor extractor, CancellationToken cancellationToken) =>
        (await extractor.ValidateAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> TailorAsync(
        Guid offerId, TailorCvRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.TailorAsync(offerId, request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> ValidateTailoringAsync(
        Guid offerId, ValidateTailoringRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.ValidateAsync(offerId, request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> CreateDraftAsync(
        Guid offerId, ValidateTailoringRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.CreateDraftAsync(offerId, request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<Ok<IReadOnlyList<TailoringDraftSummary>>> ListDraftsAsync(
        Guid offerId, CvTailor tailor, CancellationToken cancellationToken) =>
        TypedResults.Ok(await tailor.ListDraftsAsync(offerId, cancellationToken));

    private static async Task<IResult> GetDraftAsync(
        Guid draftId, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.GetDraftAsync(draftId, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> DeleteDraftAsync(
        Guid draftId, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.DeleteDraftAsync(draftId, cancellationToken)).Match(_ => TypedResults.NoContent());

    private static Task<IResult> GenerateAsync(GenerateCvRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        SaveGeneratedAsync(null, request, tailor, cancellationToken);

    private static Task<IResult> GenerateForOfferAsync(
        Guid offerId, GenerateCvRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        SaveGeneratedAsync(offerId, request, tailor, cancellationToken);

    private static async Task<IResult> SaveGeneratedAsync(
        Guid? offerId, GenerateCvRequest request, CvTailor tailor, CancellationToken cancellationToken) =>
        (await tailor.GenerateAsync(offerId, request, cancellationToken)).Match(cv => TypedResults.Created($"/api/v1/cvs/{cv.Id}", cv));

    private static async Task<Ok<AiUsageResponse>> UsageAsync(
        AiRunner runner, AiQuotaClock clock, IOptionsMonitor<AiOptions> options, CancellationToken cancellationToken)
    {
        var (day, resetsAt) = clock.Today();
        var (used, limit) = await runner.UserUsageAsync(cancellationToken);
        var features = new List<AiFeatureStatus>();
        foreach (var (feature, settings) in new[] { (AiFeatures.Extraction, options.CurrentValue.Extraction), (AiFeatures.Tailoring, options.CurrentValue.Tailoring), (AiFeatures.Projects, options.CurrentValue.Projects), (AiFeatures.Translation, options.CurrentValue.Translation), (AiFeatures.Documents, options.CurrentValue.Documents) })
        {
            var error = await runner.CheckAvailabilityAsync(feature, settings, cancellationToken);
            var availableAt = error?.Details?.TryGetValue("availableAt", out var at) == true ? at as DateTimeOffset? : null;
            features.Add(new AiFeatureStatus(feature, error is null, error?.Code, availableAt));
        }

        return TypedResults.Ok(new AiUsageResponse(options.CurrentValue.Enabled, day, resetsAt, used, limit, features));
    }
}
