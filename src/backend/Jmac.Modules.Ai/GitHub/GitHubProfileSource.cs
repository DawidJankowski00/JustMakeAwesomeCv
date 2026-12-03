using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;

namespace Jmac.Modules.Ai.GitHub;

/// <summary>
/// Implements <see cref="IGitHubProfileSource"/> by reusing <see cref="GitHubClient"/> and <see cref="ProjectDescriber"/>.
/// Public repositories only; every fact comes from GitHub itself, never from an external caller.
/// </summary>
internal sealed class GitHubProfileSource(GitHubClient github, ProjectDescriber describer) : IGitHubProfileSource
{
    public async Task<Result<GitHubProfileScan>> ScanAsync(
        string account,
        IReadOnlyList<string>? repositories,
        bool useAi,
        CancellationToken cancellationToken)
    {
        var trimmedAccount = account?.Trim() ?? string.Empty;
        if (!GitHubNames.IsAccount(trimmedAccount))
        {
            return Error.Validation("github_account_invalid", "This is not a GitHub account name.");
        }

        var notices = new List<string>();
        var truncated = false;
        List<string> selectedNames;
        List<string> remainingNames = [];
        var batchLimit = useAi ? IGitHubProfileSource.MaxAiRepositoriesPerScan : IGitHubProfileSource.MaxRepositoriesPerScan;

        if (repositories is { Count: > 0 })
        {
            selectedNames = [];
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in repositories)
            {
                var name = raw?.Trim() ?? string.Empty;
                if (!GitHubNames.IsRepository(name))
                {
                    return Error.Validation("github_repository_invalid", $"'{name}' is not a valid GitHub repository name.");
                }

                if (seen.Add(name))
                {
                    selectedNames.Add(name);
                }
            }

            if (selectedNames.Count > IGitHubProfileSource.MaxRepositoriesPerScan)
            {
                return Error.Validation(
                    "github_too_many_repositories",
                    $"At most {IGitHubProfileSource.MaxRepositoriesPerScan} repositories can be scanned in one request.");
            }

            if (selectedNames.Count > batchLimit)
            {
                remainingNames = selectedNames.Skip(batchLimit).ToList();
                selectedNames = selectedNames.Take(batchLimit).ToList();
                truncated = true;
                notices.Add("ai_batch_limited");
            }
        }
        else
        {
            var list = await github.ListAsync(trimmedAccount, cancellationToken);
            if (!list.IsSuccess)
            {
                return list.Error;
            }

            // Prefer public repositories the user owns that are neither forks nor archived.
            var candidates = list.Value.Repositories
                .Where(r => !r.IsFork && !r.IsArchived)
                .ToList();
            if (candidates.Count == 0)
            {
                candidates = list.Value.Repositories.Where(r => !r.IsFork).ToList();
            }

            truncated = list.Value.Truncated || candidates.Count > batchLimit;
            selectedNames = [.. candidates.Take(batchLimit).Select(r => r.Name)];
            remainingNames = [.. candidates.Skip(batchLimit).Take(IGitHubProfileSource.MaxRepositoriesPerScan - batchLimit).Select(r => r.Name)];
            if (useAi && remainingNames.Count > 0)
            {
                notices.Add("ai_batch_limited");
            }
        }

        var projects = new List<GitHubProjectCandidate>(selectedNames.Count);
        var aiAvailable = useAi;

        foreach (var repoName in selectedNames)
        {
            if (aiAvailable)
            {
                var described = await describer.DescribeAsync(trimmedAccount, repoName, cancellationToken);
                if (described.IsSuccess)
                {
                    projects.Add(FromProposal(described.Value));
                    continue;
                }

                if (IsGitHubError(described.Error))
                {
                    if (projects.Count == 0)
                    {
                        return described.Error;
                    }

                    notices.Add(described.Error.Code);
                    break;
                }

                // AI is unconfigured, unavailable or over quota: fall back to factual draft for this and remaining repos.
                aiAvailable = false;
                notices.Add($"ai_fallback:{described.Error.Code}");
            }

            var draft = await describer.DraftAsync(trimmedAccount, repoName, cancellationToken);
            if (draft.IsSuccess)
            {
                projects.Add(FromDraft(draft.Value));
                continue;
            }

            if (projects.Count == 0)
            {
                return draft.Error;
            }

            notices.Add(draft.Error.Code);
            break;
        }

        return new GitHubProfileScan(trimmedAccount, projects, truncated, notices, remainingNames);
    }

    private static bool IsGitHubError(Error error) =>
        error.Code.StartsWith("github_", StringComparison.Ordinal);

    private static GitHubProjectCandidate FromProposal(ProjectProposal proposal)
    {
        var repo = proposal.Repository;
        var unknownTech = proposal.Warnings
            .Where(w => string.Equals(w.Code, ProposalWarning.UnknownTechnology, StringComparison.Ordinal))
            .Select(w => w.Text)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        return new GitHubProjectCandidate(
            repo.Account,
            repo.Name,
            repo.Url,
            repo.Description,
            proposal.DescriptionPl,
            proposal.DescriptionEn ?? repo.Description,
            [.. proposal.Elements.Select(e => new GitHubCandidateElement(
                e.TextPl, e.TextEn, (byte)e.Kind, e.Source.ToString(), e.Evidence))],
            [.. proposal.Technologies.Select(t => new GitHubCandidateTechnology(t.SkillId, t.Name, t.Source.ToString()))],
            unknownTech,
            [.. proposal.Warnings.Select(w => new GitHubCandidateWarning(w.Code, w.Text))],
            UsedAi: true,
            proposal.ReadmeTruncated);
    }

    private static GitHubProjectCandidate FromDraft(GitHubProjectDraft draft)
    {
        var repo = draft.Repository;
        return new GitHubProjectCandidate(
            repo.Account,
            repo.Name,
            repo.Url,
            repo.Description,
            DescriptionPl: null,
            DescriptionEn: repo.Description,
            Elements: [],
            [.. draft.Technologies.Select(t => new GitHubCandidateTechnology(t.SkillId, t.Name, t.Source.ToString()))],
            UnknownTechnologies: [],
            Warnings: [],
            UsedAi: false,
            ReadmeTruncated: false);
    }
}
