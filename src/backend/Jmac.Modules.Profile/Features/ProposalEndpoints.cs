using Jmac.Endpoints;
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
