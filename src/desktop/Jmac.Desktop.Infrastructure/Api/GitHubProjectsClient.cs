using System.Globalization;
using System.Text.Json;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record GitHubDraftDto(GitHubRepository Repository, IReadOnlyList<RepositoryTechnology> Technologies, bool HasReadme);

public sealed record GitHubProposalDto(
    GitHubRepository Repository,
    string? DescriptionPl,
    string? DescriptionEn,
    IReadOnlyList<ProposedElement> Elements,
    IReadOnlyList<RepositoryTechnology> Technologies,
    IReadOnlyList<ProposalWarning> Warnings,
    bool ReadmeTruncated)
{
    public ProjectProposal ToProposal(AiProvider provider) =>
        new(Repository, DescriptionPl, DescriptionEn, Elements, Technologies, Warnings, ReadmeTruncated, provider);
}

/// <summary>The API's GitHub endpoints.</summary>
public interface IGitHubApi
{
    [Get("/api/v1/github/{account}/repositories")]
    Task<GitHubRepositories> ListAsync(string account, CancellationToken cancellationToken);

    [Get("/api/v1/github/{account}/repositories/{name}")]
    Task<GitHubDraftDto> DraftAsync(string account, string name, CancellationToken cancellationToken);

    [Post("/api/v1/ai/github/{account}/repositories/{name}/describe")]
    Task<GitHubProposalDto> DescribeAsync(string account, string name, CancellationToken cancellationToken);

    [Post("/api/v1/ai/github/{account}/repositories/{name}/describe/prompt")]
    Task<ExtractionPromptDto> PromptAsync(string account, string name, CancellationToken cancellationToken);

    [Post("/api/v1/ai/github/{account}/repositories/{name}/describe/validate")]
    Task<GitHubProposalDto> ValidateAsync(string account, string name, [Body] ValidateExtractionDto request, CancellationToken cancellationToken);
}

/// <summary>
/// Projects from repositories: the API reads GitHub and checks every proposal; the model is the server's or Claude Code on
/// this computer, as chosen in the settings.
/// </summary>
internal sealed class GitHubProjectsClient(IGitHubApi api, ILocalModel local, AiSettings settings) : IGitHubProjects
{
    public Task<GitHubRepositories> ListAsync(string account, CancellationToken cancellationToken) =>
        CallAsync(() => api.ListAsync(account, cancellationToken), cancellationToken);

    public async Task<ProjectProposal> DraftAsync(GitHubRepository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var draft = await CallAsync(() => api.DraftAsync(repository.Account, repository.Name, cancellationToken), cancellationToken);
        return new ProjectProposal(draft.Repository, null, null, [], draft.Technologies, [], ReadmeTruncated: false, Provider: null);
    }

    public async Task<ProjectProposal> DescribeAsync(GitHubRepository repository, bool onServer, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var (account, name) = (repository.Account, repository.Name);
        if (onServer || await settings.GetProviderAsync(cancellationToken) != AiProvider.ClaudeCode)
        {
            return (await CallAsync(() => api.DescribeAsync(account, name, cancellationToken), cancellationToken)).ToProposal(AiProvider.Server);
        }

        var prompt = await CallAsync(() => api.PromptAsync(account, name, cancellationToken), cancellationToken);
        var answer = await local.AnswerAsync(prompt.System, prompt.User, prompt.Schema.GetRawText(), cancellationToken);
        var checkedAnswer = await CallAsync(
            () => api.ValidateAsync(account, name, new ValidateExtractionDto(answer.Output, "claude-code", answer.Model, prompt.PromptVersion), cancellationToken),
            cancellationToken);
        return checkedAnswer.ToProposal(AiProvider.ClaudeCode);
    }

    /// <summary>Like the other clients, and what GitHub said (a "github_…" code) as its own case.</summary>
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await FilesClient.CallAsync(call, cancellationToken);
        }
        catch (Exception failure) when (failure is ApiRejectedException or ApiUnavailableException
            && failure.InnerException is ApiException { Content: { } problem }
            && ApiFailures.ProblemCode(problem) is { } code && code.StartsWith("github_", StringComparison.Ordinal))
        {
            throw new GitHubException(code, AvailableAt(((ApiException)failure.InnerException).Content!), failure);
        }
    }

    private static DateTimeOffset? AvailableAt(string problem)
    {
        using var json = JsonDocument.Parse(problem);
        return json.RootElement.TryGetProperty("availableAt", out var at) && at.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(at.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var time)
            ? time
            : null;
    }
}
