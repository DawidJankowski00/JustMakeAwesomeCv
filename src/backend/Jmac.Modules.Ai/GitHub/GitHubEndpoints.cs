using Jmac.Endpoints;
using Jmac.Modules.Ai.Features;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace Jmac.Modules.Ai.GitHub;

internal static class GitHubEndpoints
{
    public static RouteGroupBuilder MapGitHubEndpoints(this RouteGroupBuilder api)
    {
        var github = api.MapGroup("/github").WithTags("GitHub").RequireAuthorization();

        github.MapGet("/{account}/repositories", ListAsync)
            .WithName("ListGitHubRepositories")
            .WithSummary("The public repositories of a GitHub account (read from GitHub when asked; kept for a short time).")
            .Produces<GitHubRepositoriesResponse>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        github.MapGet("/{account}/repositories/{name}", DraftAsync)
            .WithName("GetGitHubProjectDraft")
            .WithSummary("A repository as a project without AI: its name, link and the technologies it lists.")
            .Produces<GitHubProjectDraft>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        var ai = api.MapGroup("/ai/github/{account}/repositories/{name}/describe").WithTags("AI").RequireAuthorization();

        ai.MapPost("/", DescribeAsync)
            .WithName("DescribeGitHubProject")
            .WithSummary("Proposes a project from a public repository; only what the repository states is kept, and nothing is saved.")
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<ProjectProposal>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ai.MapPost("/prompt", PromptAsync)
            .WithName("GetProjectPrompt")
            .WithSummary("The prompt and answer schema for a repository, for a model run elsewhere (a local AI provider); no model call.")
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<ExtractionPrompt>()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        ai.MapPost("/validate", ValidateAsync)
            .WithName("ValidateProject")
            .WithSummary("Checks an answer made elsewhere (a local AI provider) against the repository, with the same rules and no model call.")
            .Validate<ValidateProjectRequest>()
            .RequireRateLimiting(AiEndpoints.RateLimitPolicy)
            .Produces<ProjectProposal>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return api;
    }

    private static async Task<IResult> ListAsync(string account, ProjectDescriber describer, CancellationToken cancellationToken) =>
        (await describer.ListAsync(account, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> DraftAsync(string account, string name, ProjectDescriber describer, CancellationToken cancellationToken) =>
        (await describer.DraftAsync(account, name, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> DescribeAsync(string account, string name, ProjectDescriber describer, CancellationToken cancellationToken) =>
        (await describer.DescribeAsync(account, name, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> PromptAsync(string account, string name, ProjectDescriber describer, CancellationToken cancellationToken) =>
        (await describer.PromptAsync(account, name, cancellationToken)).Match(TypedResults.Ok);

    private static async Task<IResult> ValidateAsync(
        string account, string name, ValidateProjectRequest request, ProjectDescriber describer, CancellationToken cancellationToken) =>
        (await describer.ValidateAsync(account, name, request, cancellationToken)).Match(TypedResults.Ok);
}
