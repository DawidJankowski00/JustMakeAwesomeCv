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
public sealed class ProposalTools(LocalData data, WriteGuard guard, FileTools files)
{
    private const int MaxEntries = 150;

    private const int MaxFileName = 200;

    private const int MaxTextLength = 60_000;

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

        return await SignedInAsync(async () =>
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
        }, cancellationToken);
    }

    [McpServerTool(
        Name = "propose_profile_entries",
        Title = "Propose profile entries from a CV or LinkedIn PDF",
        ReadOnly = false,
        Destructive = false,
        Idempotent = false,
        OpenWorld = false,
        UseStructuredContent = true)]
    [Description(
        "Creates profile proposals from the user's own CV or LinkedIn profile saved as PDF (LinkedIn: More > Save to PDF), " +
        "which the user gave you. Read the document and pass its entries, each with \"quote\": a passage copied exactly " +
        "from the document that shows the entry. Kinds: experience (name = role, organization = company, location, start, " +
        "end, bullets copied word for word, tech), education (name = degree, organization = school, start, end), " +
        "certification (name, organization = issuer, start = date, link), language (name, level), project (name, link, " +
        "description, tech, bullets) and skill (name). Pass the document's full text in \"text\", or the offerId and " +
        "fileId of a file in an offer folder. The server keeps only entries whose quote and facts are in the text, never " +
        "anything about other people (recommendations, references), marks what the user already has, and puts the rest " +
        "in the Proposals inbox (new items are saved at once only if the user turned on automatic saving). Never add " +
        "anything that is not written in the document. Needs \"Let Claude make changes\" turned on in the desktop app.")]
    public async Task<DocumentProposalsToolResult> ProposeProfileEntriesAsync(
        [Description("The document's file name as the user gave it (shown as the proposals' source).")] string fileName,
        [Description("The entries read from the document, each with its exact quote.")] DocumentEntryData[] entries,
        [Description("The full text of the document as you read it (leave out when offerId and fileId are given).")] string? text = null,
        [Description("The offer whose folder holds the file (with fileId).")] Guid? offerId = null,
        [Description("The file's id from list_offer_files (with offerId).")] string? fileId = null,
        CancellationToken cancellationToken = default)
    {
        var source = (fileName ?? string.Empty).Trim();
        if (source.Length is 0 or > MaxFileName)
        {
            throw new McpException($"fileName must have 1 to {MaxFileName} characters.");
        }

        if (entries is null || entries.Length > MaxEntries)
        {
            throw new McpException($"Pass at most {MaxEntries} entries.");
        }

        if ((text is null) == (offerId is null || fileId is null))
        {
            throw new McpException("Pass either the document's text, or offerId and fileId.");
        }

        if (text?.Length > MaxTextLength)
        {
            throw new McpException($"The document has more than {MaxTextLength} characters of text; pass a CV of a few pages.");
        }

        return await SignedInAsync(async () =>
        {
            var documentText = text;
            if (documentText is null)
            {
                var (_, path) = await files.FindAsync(offerId!.Value, fileId!, cancellationToken);
                documentText = TextExtractor.Read(path);
            }

            if (documentText.Length > MaxTextLength)
            {
                throw new McpException($"The document has more than {MaxTextLength} characters of text; pass a CV of a few pages.");
            }

            var result = await data.Documents.ProposeFromEntriesAsync(source, documentText, entries, cancellationToken);
            return new DocumentProposalsToolResult(
                result.Source,
                result.Language,
                result.Created.Count,
                result.AutoSaved.Count,
                result.SkippedIdentical,
                result.SkippedPending,
                [.. result.Refused.Select(r => new RefusedEntrySummary(r.Kind, r.Name, r.Reason))],
                result.UnknownSkills,
                [.. result.Created.Select(ToSummary)],
                [.. result.AutoSaved.Select(ToSummary)]);
        }, cancellationToken);
    }

    /// <summary>Runs a change one at a time, when the user allows changes and is signed in to the desktop app.</summary>
    private async Task<T> SignedInAsync<T>(Func<Task<T>> work, CancellationToken cancellationToken) =>
        await guard.OneAtATimeAsync(async () =>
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
                return await work();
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
            item.Project?.Tech ?? item.Experience?.Tech));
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

public sealed record RefusedEntrySummary(string? Kind, string? Name, string Reason);

public sealed record DocumentProposalsToolResult(
    string Source,
    string Language,
    int PendingCreatedCount,
    int AutoSavedCount,
    int SkippedIdentical,
    int SkippedPending,
    IReadOnlyList<RefusedEntrySummary> Refused,
    IReadOnlyList<string> UnknownSkills,
    IReadOnlyList<ProposedItemSummary> PendingCreated,
    IReadOnlyList<ProposedItemSummary> AutoSaved);
