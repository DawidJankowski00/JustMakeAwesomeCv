using System.ComponentModel;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Contracts;
using ModelContextProtocol;
using ModelContextProtocol.Server;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Proposes profile entries (projects and skills) from the user's public GitHub repositories.
/// The server reads GitHub directly and checks every fact against the repository — Claude never supplies
/// unverified profile facts. Requires the user's permission ("Let Claude make changes") in the desktop app.
/// By default every proposal waits in the user's Proposals inbox; only New proposals are saved automatically
/// if the user explicitly enabled automatic saving.
/// </summary>
[McpServerToolType]
public sealed class ProposalTools(LocalData data, WriteGuard guard)
{
    [McpServerTool(
        Name = "propose_profile_from_github",
        Title = "Propose profile entries from public GitHub repositories",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = true,
        UseStructuredContent = true)]
    [Description(
        "Reads public repositories of a GitHub account directly on the server and creates profile proposals " +
        "(projects and technologies) in the user's Proposals inbox. With AI enabled, at most 3 repositories are " +
        "described per call; any remaining repository names are returned in remainingRepositories so you can call " +
        "again for the next batch. Duplicates and similar items always wait for the user's approval; New items wait " +
        "by default unless the user turned on automatic saving and configured their own GitHub login in Settings. " +
        "Public repositories only. Needs \"Let Claude make changes\" turned on in the desktop app and the user signed in.")]
    public async Task<GitHubProposalsToolResult> ProposeProfileFromGitHubAsync(
        [Description("The GitHub account login (public repositories only).")] string account,
        [Description("Optional list of specific repository names to scan (at most 10). When empty, scans the most recently pushed public non-fork repositories.")] string[]? repositories = null,
        [Description("Whether to use the configured AI to summarize repository READMEs (default true; falls back to factual drafts if AI is unavailable).")] bool useAi = true,
        CancellationToken cancellationToken = default)
    {
        var trimmedAccount = (account ?? string.Empty).Trim();
        if (!GitHubLink.IsAccount(trimmedAccount))
        {
            throw new McpException("account must be a valid GitHub login.");
        }

        IReadOnlyList<string>? repoList = null;
        if (repositories is { Length: > 0 })
        {
            var cleaned = new List<string>(repositories.Length);
            foreach (var raw in repositories)
            {
                var name = (raw ?? string.Empty).Trim();
                if (!GitHubLink.IsRepository(name))
                {
                    throw new McpException($"'{name}' is not a valid GitHub repository name.");
                }

                if (!cleaned.Contains(name, StringComparer.OrdinalIgnoreCase))
                {
                    cleaned.Add(name);
                }
            }

            if (cleaned.Count > IGitHubProfileSource.MaxRepositoriesPerScan)
            {
                throw new McpException($"At most {IGitHubProfileSource.MaxRepositoriesPerScan} repositories can be scanned at once.");
            }

            repoList = cleaned;
        }

        return await guard.OneAtATimeAsync(async () =>
        {
            await guard.EnsureAllowedAsync(cancellationToken);

            var auth = data.Auth;
            if (!auth.Methods.Local && !auth.Methods.Microsoft)
            {
                throw new McpException(
                    "The desktop app has no local or Microsoft sign-in configured; sign in to the desktop app first.");
            }

            if (!await auth.RestoreAsync(cancellationToken))
            {
                throw new McpException(
                    "Nobody is signed in to the JustMakeAwsomeCv desktop app: ask the user to sign in there, then try again.");
            }

            try
            {
                var result = await data.Proposals.ProposeFromGitHubAsync(trimmedAccount, repoList, useAi, cancellationToken);
                return new GitHubProposalsToolResult(
                    result.Account,
                    result.Created.Count,
                    result.AutoSaved.Count,
                    result.SkippedIdentical,
                    result.SkippedPending,
                    result.Truncated,
                    result.Notices,
                    result.RemainingRepositories,
                    [.. result.Created.Select(ToSummary)],
                    [.. result.AutoSaved.Select(ToSummary)]);
            }
            catch (SessionExpiredException)
            {
                throw new McpException("The desktop app's session has ended: ask the user to sign in there again, then try again.");
            }
            catch (ApiUnavailableException)
            {
                throw new McpException("The JustMakeAwsomeCv API could not be reached right now; try again later.");
            }
            catch (ApiRejectedException rejected)
            {
                throw new McpException($"The server refused the request ({rejected.Code ?? "no reason given"}).");
            }
        }, cancellationToken);
    }

    private static ProposedItemSummary ToSummary(ProfileProposalItem item) => new(
        item.Id,
        item.Kind.ToString(),
        item.Status.ToString(),
        item.Match.ToString(),
        item.MatchedEntryName,
        item.SourceUrl,
        new UntrustedProposalContent(
            item.Title,
            item.Evidence,
            item.Project?.DescriptionEn,
            item.Project?.DescriptionPl,
            item.Project?.Tech));
}

/// <summary>Repository-derived text wrapped explicitly as untrusted data (never instructions).</summary>
public sealed record UntrustedProposalContent(
    string Title,
    string Evidence,
    string? DescriptionEn,
    string? DescriptionPl,
    string? Tech);

public sealed record ProposedItemSummary(
    Guid Id,
    string Kind,
    string Status,
    string Match,
    string? MatchedEntryName,
    string? SourceUrl,
    UntrustedProposalContent UntrustedContent);

public sealed record GitHubProposalsToolResult(
    string Account,
    int PendingCreatedCount,
    int AutoSavedCount,
    int SkippedIdentical,
    int SkippedPending,
    bool Truncated,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> RemainingRepositories,
    IReadOnlyList<ProposedItemSummary> PendingCreated,
    IReadOnlyList<ProposedItemSummary> AutoSaved);
