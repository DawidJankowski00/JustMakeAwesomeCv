using System.Text.RegularExpressions;
using Jmac.SharedKernel.Results;

namespace Jmac.SharedKernel.Contracts;

/// <summary>
/// Public contract between modules: reads public GitHub repositories and turns them into grounded
/// project and technology candidates for the profile proposals inbox. Implemented by the AI module,
/// consumed by the profile module. Nothing is saved here.
/// </summary>
public interface IGitHubProfileSource
{
    /// <summary>Maximum number of repositories scanned in a single call without AI.</summary>
    public const int MaxRepositoriesPerScan = 10;

    /// <summary>
    /// Maximum number of repositories described with AI in a single call, so the request stays well
    /// below client timeouts; any remaining repositories are returned in <see cref="GitHubProfileScan.RemainingRepositories"/>.
    /// </summary>
    public const int MaxAiRepositoriesPerScan = 3;

    /// <summary>
    /// Reads public repositories for <paramref name="account"/> (either the named subset or the most
    /// recently pushed public non-fork repositories, up to <see cref="MaxRepositoriesPerScan"/>).
    /// </summary>
    Task<Result<GitHubProfileScan>> ScanAsync(
        string account,
        IReadOnlyList<string>? repositories,
        bool useAi,
        CancellationToken cancellationToken);
}

public sealed record GitHubProfileScan(
    string Account,
    IReadOnlyList<GitHubProjectCandidate> Projects,
    bool Truncated,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> RemainingRepositories);

public sealed record GitHubProjectCandidate(
    string Account,
    string Name,
    string Url,
    string? RepositoryDescription,
    string? DescriptionPl,
    string? DescriptionEn,
    IReadOnlyList<GitHubCandidateElement> Elements,
    IReadOnlyList<GitHubCandidateTechnology> Technologies,
    IReadOnlyList<string> UnknownTechnologies,
    IReadOnlyList<GitHubCandidateWarning> Warnings,
    bool UsedAi,
    bool ReadmeTruncated);

public sealed record GitHubCandidateElement(
    string? TextPl,
    string? TextEn,
    byte Kind,
    string Source,
    string Evidence);

public sealed record GitHubCandidateTechnology(Guid SkillId, string Name, string Source);

public sealed record GitHubCandidateWarning(string Kind, string Value);

/// <summary>Shared GitHub repository link normalization ("account/name" in lower case).</summary>
public static partial class GitHubLink
{
    public static string? Normalize(string? link)
    {
        if (string.IsNullOrWhiteSpace(link))
        {
            return null;
        }

        var match = LinkPattern().Match(link.Trim());
        if (!match.Success)
        {
            return null;
        }

        var account = match.Groups["account"].Value;
        var name = match.Groups["name"].Value;
        if (name.EndsWith(".git", StringComparison.OrdinalIgnoreCase))
        {
            name = name[..^4];
        }

        return IsAccount(account) && IsRepository(name)
            ? $"{account}/{name}".ToLowerInvariant()
            : null;
    }

    public static bool IsAccount(string? value) => value is not null && AccountPattern().IsMatch(value);

    public static bool IsRepository(string? value) => value is not null and not "." and not ".." && RepositoryPattern().IsMatch(value);

    [GeneratedRegex("^[A-Za-z0-9](?:[A-Za-z0-9]|-(?=[A-Za-z0-9])){0,38}\\z")]
    private static partial Regex AccountPattern();

    [GeneratedRegex("^[A-Za-z0-9._-]{1,100}\\z")]
    private static partial Regex RepositoryPattern();

    [GeneratedRegex("^(?:https?://)?(?:www\\.)?github\\.com/(?<account>[^/?#]+)/(?<name>[^/?#]+?)/?(?:[?#].*)?\\z", RegexOptions.IgnoreCase)]
    private static partial Regex LinkPattern();
}
