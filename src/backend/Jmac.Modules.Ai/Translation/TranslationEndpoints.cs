using Jmac.Endpoints;
using Jmac.Modules.Ai.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Jmac.Modules.Ai.Translation;

internal static class TranslationEndpoints
{
    public static RouteGroupBuilder MapTranslationEndpoints(this RouteGroupBuilder api)
    {
        var ai = api.MapGroup("/ai/translate").WithTags("AI").RequireAuthorization();

        ai.MapPost("/", TranslateAsync)
            .WithName("TranslateProfileTexts")
            .WithSummary("Proposes the other language (Polish or English) of profile texts; a proposal that changes a number, technology or name is not used, and nothing is saved.")
            .Validate<TranslateRequest>()
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<TranslationResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ai.MapPost("/prompt", Prompt)
            .WithName("GetTranslationPrompt")
            .WithSummary("The prompt and answer schema for profile texts, for a model run elsewhere (a local AI provider); no model call.")
            .Validate<TranslateRequest>()
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<ExtractionPrompt>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        ai.MapPost("/validate", ValidateAsync)
            .WithName("ValidateTranslation")
            .WithSummary("Checks translations made elsewhere (a local AI provider) with the same rules and no model call.")
            .Validate<ValidateTranslationRequest>()
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<TranslationResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        return api;
    }

    private static async Task<IResult> TranslateAsync(TranslateRequest request, EntryTranslator translator, CancellationToken cancellationToken) =>
        (await translator.TranslateAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static Ok<ExtractionPrompt> Prompt(TranslateRequest request) => TypedResults.Ok(EntryTranslator.Prompt(request));

    private static async Task<IResult> ValidateAsync(ValidateTranslationRequest request, EntryTranslator translator, CancellationToken cancellationToken) =>
        (await translator.ValidateAsync(request, cancellationToken)).Match(TypedResults.Ok);
}
