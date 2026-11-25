using System.Text.RegularExpressions;

namespace Jmac.Desktop.Core.Profile;

/// <summary>Where in a repository something was found (the names match the API's JSON).</summary>
public enum RepositorySource
{
    Languages,
    Topics,
    Description,
    Readme,
}

/// <summary>A public repository; every text is written by others. <see cref="ProjectId"/> is the project made from it before.</summary>
public sealed record GitHubRepository(
    string Account, string Name, string Url, string? Description, string? Language, IReadOnlyList<string> Topics, int Stars, bool IsFork, bool IsArchived, Guid? ProjectId);

public sealed record GitHubRepositories(string Account, IReadOnlyList<GitHubRepository> Repositories, bool Truncated);

public sealed record RepositoryTechnology(Guid SkillId, string Name, RepositorySource Source);

public sealed record ProposedElement(string? TextPl, string? TextEn, ElementKind Kind, RepositorySource Source, string Evidence);

/// <summary>Something the API left out of a proposal, and why.</summary>
public sealed record ProposalWarning(string Code, string Text);

/// <summary>
/// A project proposed from a repository; without AI (<see cref="Provider"/> is null) only its name, link and technologies.
/// </summary>
public sealed record ProjectProposal(
    GitHubRepository Repository,
    string? DescriptionPl,
    string? DescriptionEn,
    IReadOnlyList<ProposedElement> Elements,
    IReadOnlyList<RepositoryTechnology> Technologies,
    IReadOnlyList<ProposalWarning> Warnings,
    bool ReadmeTruncated,
    Ai.AiProvider? Provider);

/// <summary>GitHub refused or cannot be reached; the code is the API's ("github_rate_limited" comes with a time).</summary>
public sealed class GitHubException(string code, DateTimeOffset? availableAt, Exception? inner = null) : Exception(code, inner)
{
    public string Code { get; } = code;

    public DateTimeOffset? AvailableAt { get; } = availableAt;
}

/// <summary>Projects from public repositories, read by the API only when the user asks.</summary>
/// <remarks>
/// Throws <see cref="GitHubException"/>, the API's cases (<see cref="Users.ApiUnavailableException"/>,
/// <see cref="Users.ApiRejectedException"/>, <see cref="Users.SessionExpiredException"/>) and, with Claude Code,
/// <see cref="Ai.LocalAiException"/>.
/// </remarks>
public interface IGitHubProjects
{
    Task<GitHubRepositories> ListAsync(string account, CancellationToken cancellationToken);

    /// <summary>The name, link and technologies, without AI.</summary>
    Task<ProjectProposal> DraftAsync(GitHubRepository repository, CancellationToken cancellationToken);

    /// <summary>A proposal of the provider chosen in the settings, or of the server when asked; the API checks either.</summary>
    Task<ProjectProposal> DescribeAsync(GitHubRepository repository, bool onServer, CancellationToken cancellationToken);
}

/// <summary>Makes the form of a project from a proposal.</summary>
public static partial class GitHubDrafts
{
    private const int MaxTechLength = 1000;

    /// <summary>The same rule as the API (and GitHub) for account names.</summary>
    public static bool IsAccount(string value) => Account().IsMatch(value);

    /// <summary>"https://github.com/ada/…", "@ada" or "ada" → "ada".</summary>
    public static string AccountOf(string typed)
    {
        ArgumentNullException.ThrowIfNull(typed);
        var value = typed.Trim();
        var link = Link().Match(value);
        value = link.Success ? link.Groups[1].Value : value;
        return value.StartsWith('@') ? value[1..] : value;
    }

    /// <summary>
    /// The entry to edit. What the user wrote before is never replaced: an update keeps their name, link, descriptions and
    /// elements (with their IDs) and adds what is new.
    /// </summary>
    public static ProfileEntry Merge(ProfileEntry? existing, ProjectProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        var fields = existing is null ? new Dictionary<string, string>(StringComparer.Ordinal) : new Dictionary<string, string>(existing.Fields, StringComparer.Ordinal);
        Fill(fields, "name", proposal.Repository.Name);
        Fill(fields, "link", proposal.Repository.Url);
        Fill(fields, "descriptionPl", proposal.DescriptionPl);
        Fill(fields, "descriptionEn", proposal.DescriptionEn);
        var tech = MergeTech(fields.GetValueOrDefault("tech"), proposal.Technologies);
        if (tech.Length > 0)
        {
            fields["tech"] = tech;
        }

        var own = existing?.Items ?? [];
        var added = proposal.Elements
            .Where(element => !own.Any(item => (element.TextPl is not null && Same(item.TextPl, element.TextPl)) || (element.TextEn is not null && Same(item.TextEn, element.TextEn))))
            .Select(element => new EntryItem(null, element.TextPl, element.TextEn, element.Kind));
        var room = Math.Max(0, ProfileForms.Form(EntryKind.Projects).MaxItems - own.Count);
        return new ProfileEntry(EntryKind.Projects, existing?.Id, existing?.SortOrder ?? 0, fields, existing?.IsPublic ?? true, [.. own, .. added.Take(room)]);
    }

    /// <summary>The proposed descriptions when the project has its own, which stays in the form.</summary>
    public static bool KeepsOwnDescription(ProfileEntry? existing, ProjectProposal proposal)
    {
        ArgumentNullException.ThrowIfNull(proposal);
        return Differs(existing?.Field("descriptionPl"), proposal.DescriptionPl) || Differs(existing?.Field("descriptionEn"), proposal.DescriptionEn);
    }

    /// <summary>The technologies already written, then the new ones.</summary>
    public static string MergeTech(string? current, IReadOnlyList<RepositoryTechnology> technologies)
    {
        ArgumentNullException.ThrowIfNull(technologies);
        var listed = (current ?? string.Empty).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList();
        var added = technologies.Select(technology => technology.Name).Where(name => !listed.Exists(other => Same(other, name)));
        var text = string.Join(", ", listed.Concat(added));
        return text.Length <= MaxTechLength ? text : text[..MaxTechLength];
    }

    private static void Fill(Dictionary<string, string> fields, string name, string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && !fields.ContainsKey(name))
        {
            fields[name] = value;
        }
    }

    private static bool Differs(string? own, string? proposed) => own is not null && proposed is not null && !Same(own, proposed);

    private static bool Same(string? first, string? second) =>
        string.Equals(first?.Trim() ?? string.Empty, second?.Trim() ?? string.Empty, StringComparison.OrdinalIgnoreCase);

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\\z")]
    private static partial Regex Account();

    [GeneratedRegex("^(?:https?://)?(?:www\\.)?github\\.com/([^/?#]+)", RegexOptions.IgnoreCase)]
    private static partial Regex Link();
}
