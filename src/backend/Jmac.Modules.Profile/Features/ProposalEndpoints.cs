using Jmac.Endpoints;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace Jmac.Modules.Profile.Features;

internal static class ProposalEndpoints
{
    public const string RateLimitPolicy = "profile-proposals";

    public static RouteGroupBuilder MapProposalEndpoints(this RouteGroupBuilder api)
    {
        var proposals = api.MapGroup("/profile/proposals").WithTags("Profile").RequireAuthorization();

        proposals.MapGet("/", GetInboxAsync)
            .WithName("GetProfileProposals")
            .WithSummary("Returns pending profile proposals, auto-saved items, recent decisions and settings.")
            .Produces<ProposalsInboxResponse>();

        proposals.MapGet("/settings", GetSettingsAsync)
            .WithName("GetProposalSettings")
            .WithSummary("Returns the user's profile proposal preferences.")
            .Produces<ProposalSettingsResponse>();

        proposals.MapPut("/settings", UpdateSettingsAsync)
            .WithName("UpdateProposalSettings")
            .WithSummary("Updates the user's profile proposal preferences (e.g. automatic saving of new proposals and own GitHub login).")
            .Produces<ProposalSettingsResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Validate<UpdateProposalSettingsRequest>();

        proposals.MapPost("/from-github", ProposeFromGitHubAsync)
            .WithName("ProposeProfileFromGitHub")
            .WithSummary("Scans public GitHub repositories and creates profile proposals (or auto-saves new ones when enabled).")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<ProposeFromGitHubResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .Validate<ProposeFromGitHubRequest>();

        proposals.MapPost("/document-text", ReadDocumentTextAsync)
            .WithName("ReadProfileDocumentText")
            .WithSummary("Reads the text layer of a CV or LinkedIn PDF (the request body, application/pdf); no OCR, nothing is stored.")
            .Accepts<Stream>("application/pdf")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<DocumentTextResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        proposals.MapPost("/from-document", ProposeFromDocumentAsync)
            .WithName("ProposeProfileFromDocument")
            .WithSummary("The configured AI reads profile entries from a document's text; only entries whose quote and facts are in the text become proposals.")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<ProposeFromDocumentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .Validate<ProposeFromDocumentRequest>();

        proposals.MapPost("/from-document/prompt", DocumentPrompt)
            .WithName("GetProfileDocumentPrompt")
            .WithSummary("The prompt and answer schema for a document, for a model run elsewhere (Claude Code on this computer); no model call.")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<DocumentPrompt>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .Validate<DocumentPromptRequest>();

        proposals.MapPost("/from-entries", ProposeFromEntriesAsync)
            .WithName("ProposeProfileFromEntries")
            .WithSummary("Entries read elsewhere (Claude Code, or Claude through MCP) with their quotes; checked against the text by the same rules.")
            .RequireRateLimiting(RateLimitPolicy)
            .Produces<ProposeFromDocumentResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .Validate<ProposeFromEntriesRequest>();

        proposals.MapPost("/{id:guid}/approve", ApproveAsync)
            .WithName("ApproveProfileProposal")
            .WithSummary("Approves a pending proposal (optionally with edited fields) and adds it to the profile library.")
            .Produces<ProfileProposalResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .Validate<ApproveProposalRequest>();

        proposals.MapPost("/{id:guid}/merge", MergeAsync)
            .WithName("MergeProfileProposal")
            .WithSummary("Merges a duplicate or similar pending proposal into the matched profile entry without overwriting user fields.")
            .Produces<ProfileProposalResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        proposals.MapPost("/{id:guid}/drop", DropAsync)
            .WithName("DropProfileProposal")
            .WithSummary("Drops a pending proposal without modifying the profile library.")
            .Produces<ProfileProposalResponse>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        proposals.MapPost("/approve-new", ApproveAllNewAsync)
            .WithName("ApproveAllNewProfileProposals")
            .WithSummary("Approves all pending proposals marked as New.")
            .Produces<ApproveAllNewResponse>();

        return api;
    }

    private static async Task<Ok<ProposalsInboxResponse>> GetInboxAsync(
        ProposalService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetInboxAsync(cancellationToken));

    private static async Task<Ok<ProposalSettingsResponse>> GetSettingsAsync(
        ProposalService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.GetSettingsAsync(cancellationToken));

    private static async Task<Ok<ProposalSettingsResponse>> UpdateSettingsAsync(
        UpdateProposalSettingsRequest request, ProposalService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.UpdateSettingsAsync(request, cancellationToken));

    private static async Task<IResult> ProposeFromGitHubAsync(
        ProposeFromGitHubRequest request, ProposalService service, CancellationToken cancellationToken) =>
        (await service.ProposeFromGitHubAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> ReadDocumentTextAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        if (request.ContentLength > DocumentLimits.MaxFileBytes)
        {
            return DocumentTextReader.TooLarge.ToProblem();
        }

        using var body = new MemoryStream();
        var buffer = new byte[81920];
        while (true)
        {
            var remaining = (int)(DocumentLimits.MaxFileBytes - body.Length);
            var toRead = Math.Min(buffer.Length, remaining + 1);
            var read = await request.Body.ReadAsync(buffer.AsMemory(0, toRead), cancellationToken);
            if (read == 0)
            {
                break;
            }

            if (read > remaining)
            {
                return DocumentTextReader.TooLarge.ToProblem();
            }

            await body.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
        }

        return DocumentTextReader.Read(body.ToArray()).Match(TypedResults.Ok);
    }

    private static async Task<IResult> ProposeFromDocumentAsync(
        ProposeFromDocumentRequest request, ProposalService service, CancellationToken cancellationToken) =>
        (await service.ProposeFromDocumentAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static Ok<DocumentPrompt> DocumentPrompt(DocumentPromptRequest request, ProposalService service) =>
        TypedResults.Ok(service.DocumentPrompt(request));

    private static async Task<IResult> ProposeFromEntriesAsync(
        ProposeFromEntriesRequest request, ProposalService service, CancellationToken cancellationToken) =>
        (await service.ProposeFromEntriesAsync(request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> ApproveAsync(
        Guid id, ApproveProposalRequest? request, ProposalService service, CancellationToken cancellationToken) =>
        (await service.ApproveAsync(id, request, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> MergeAsync(
        Guid id, ProposalService service, CancellationToken cancellationToken) =>
        (await service.MergeAsync(id, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> DropAsync(
        Guid id, ProposalService service, CancellationToken cancellationToken) =>
        (await service.DropAsync(id, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<Ok<ApproveAllNewResponse>> ApproveAllNewAsync(
        ProposalService service, CancellationToken cancellationToken) =>
        TypedResults.Ok(await service.ApproveAllNewAsync(cancellationToken));
}
