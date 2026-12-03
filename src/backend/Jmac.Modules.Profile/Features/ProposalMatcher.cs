using System.Text.RegularExpressions;
using Jmac.Modules.Profile.Domain;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Profile.Features;

/// <summary>Outcome of comparing a candidate proposal against the user's current profile library.</summary>
internal readonly record struct MatchOutcome(
    bool IsIdentical,
    ProposalMatch Match,
    Guid? MatchedEntryId,
    string? MatchedEntryName);

/// <summary>
/// Compares candidate skills and projects against the user's existing profile library.
/// Identical items are skipped; same repository with new facts is <see cref="ProposalMatch.Duplicate"/>;
/// similar names are <see cref="ProposalMatch.Similar"/>; everything else is <see cref="ProposalMatch.New"/>.
/// </summary>
internal static partial class ProposalMatcher
{
    public sealed record ExistingSkill(Guid UserSkillId, Guid SkillId, string Slug, string Name, string AliasKey);

    public sealed record ExistingProject(
        Guid ProjectId,
        string Name,
        string? Link,
        string? NormalizedGitHubLink,
        string? DescriptionPl,
        string? DescriptionEn,
        string? Tech,
        IReadOnlyList<string> NormalizedElements);

    public static MatchOutcome MatchSkill(
        Guid? resolvedSkillId,
        string candidateName,
        IReadOnlyList<ExistingSkill> existingSkills)
    {
        var candidateAlias = Skill.ToAliasKey(candidateName);
        var candidateNorm = NormalizeName(candidateName);

        // 1. Exact catalogue SkillId match or exact normalized alias key match → already in profile.
        foreach (var existing in existingSkills)
        {
            if ((resolvedSkillId is not null && existing.SkillId == resolvedSkillId.Value)
                || string.Equals(existing.AliasKey, candidateAlias, StringComparison.Ordinal))
            {
                return new MatchOutcome(IsIdentical: true, ProposalMatch.Duplicate, existing.UserSkillId, existing.Name);
            }
        }

        // 2. Similar name match (e.g. private skill "Postgres" vs "PostgreSQL", or "React" vs "React Native").
        var similar = existingSkills.FirstOrDefault(existing => AreSimilarNames(candidateNorm, NormalizeName(existing.Name)));
        if (similar is not null)
        {
            return new MatchOutcome(IsIdentical: false, ProposalMatch.Similar, similar.UserSkillId, similar.Name);
        }

        return new MatchOutcome(IsIdentical: false, ProposalMatch.New, null, null);
    }

    public static MatchOutcome MatchProject(
        ProjectProposalPayload candidate,
        IReadOnlyList<ExistingProject> existingProjects)
    {
        var candidateLink = GitHubLink.Normalize(candidate.Link);
        var candidateName = NormalizeName(candidate.Name);

        // 1. Same normalized GitHub link: identical if it adds no new facts, otherwise Duplicate ("you have it").
        if (candidateLink is not null)
        {
            var sameLink = existingProjects.FirstOrDefault(p =>
                string.Equals(p.NormalizedGitHubLink, candidateLink, StringComparison.Ordinal));
            if (sameLink is not null)
            {
                var addsFacts = AddsProjectFacts(sameLink, candidate);
                return new MatchOutcome(
                    IsIdentical: !addsFacts,
                    ProposalMatch.Duplicate,
                    sameLink.ProjectId,
                    sameLink.Name);
            }
        }

        // 2. Same normalized name or similar name: Similar ("similar to X"), unless completely identical.
        foreach (var existing in existingProjects)
        {
            var existingName = NormalizeName(existing.Name);
            if (string.Equals(candidateName, existingName, StringComparison.Ordinal))
            {
                var addsFacts = AddsProjectFacts(existing, candidate);
                return new MatchOutcome(
                    IsIdentical: !addsFacts && string.Equals(existing.NormalizedGitHubLink, candidateLink, StringComparison.Ordinal),
                    ProposalMatch.Similar,
                    existing.ProjectId,
                    existing.Name);
            }

            if (AreSimilarNames(candidateName, existingName))
            {
                return new MatchOutcome(
                    IsIdentical: false,
                    ProposalMatch.Similar,
                    existing.ProjectId,
                    existing.Name);
            }
        }

        return new MatchOutcome(IsIdentical: false, ProposalMatch.New, null, null);
    }

    /// <summary>True when the candidate carries at least one fact (link, description, tech token or element) missing from the existing project.</summary>
    public static bool AddsProjectFacts(ExistingProject existing, ProjectProposalPayload candidate)
    {
        if (string.IsNullOrWhiteSpace(existing.Link) && !string.IsNullOrWhiteSpace(candidate.Link))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(existing.DescriptionPl) && !string.IsNullOrWhiteSpace(candidate.DescriptionPl))
        {
            return true;
        }

        if (string.IsNullOrWhiteSpace(existing.DescriptionEn) && !string.IsNullOrWhiteSpace(candidate.DescriptionEn))
        {
            return true;
        }

        var existingTech = ParseTechTokens(existing.Tech);
        if (ParseTechTokens(candidate.Tech).Any(token => !existingTech.Contains(token)))
        {
            return true;
        }

        var existingElements = new HashSet<string>(existing.NormalizedElements, StringComparer.Ordinal);
        foreach (var element in candidate.Elements)
        {
            var key = NormalizeElement(element.TextEn, element.TextPl);
            if (key.Length > 0 && !existingElements.Contains(key))
            {
                return true;
            }
        }

        return false;
    }

    public static string? MergeTech(string? existingTech, string? incomingTech)
    {
        var merged = new List<string>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        void AddFrom(string? source)
        {
            if (string.IsNullOrWhiteSpace(source))
            {
                return;
            }

            foreach (var part in source.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var cleaned = part.Trim();
                if (cleaned.Length > 0 && seen.Add(cleaned))
                {
                    merged.Add(cleaned);
                }
            }
        }

        AddFrom(existingTech);
        AddFrom(incomingTech);
        if (merged.Count == 0)
        {
            return null;
        }

        var joined = string.Join(", ", merged);
        return joined.Length <= 1000 ? joined : joined[..1000].TrimEnd(',', ' ');
    }

    public static string NormalizeElement(string? textEn, string? textPl) =>
        NormalizeName(!string.IsNullOrWhiteSpace(textEn) ? textEn : textPl ?? string.Empty);

    public static string NormalizeName(string? text) =>
        NonAlnum().Replace((text ?? string.Empty).Trim().ToLowerInvariant(), " ").Trim();

    private static HashSet<string> ParseTechTokens(string? tech)
    {
        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(tech))
        {
            return set;
        }

        foreach (var part in tech.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var token = Skill.ToAliasKey(part);
            if (token.Length > 0)
            {
                set.Add(token);
            }
        }

        return set;
    }

    private static bool AreSimilarNames(string left, string right)
    {
        if (left.Length == 0 || right.Length == 0)
        {
            return false;
        }

        if (string.Equals(left, right, StringComparison.Ordinal))
        {
            return true;
        }

        // Prefix/word containment for names of reasonable length (e.g. "postgres" vs "postgresql", "my app" vs "my app api").
        var shorter = left.Length <= right.Length ? left : right;
        var longer = left.Length <= right.Length ? right : left;
        if (shorter.Length >= 4 && longer.StartsWith(shorter, StringComparison.Ordinal))
        {
            var next = longer[shorter.Length];
            if (next == ' ' || shorter.Length >= 6)
            {
                return true;
            }
        }

        // Compact form equality ("my-app" vs "myapp").
        var compactLeft = left.Replace(" ", string.Empty, StringComparison.Ordinal);
        var compactRight = right.Replace(" ", string.Empty, StringComparison.Ordinal);
        if (compactLeft.Length >= 4 && string.Equals(compactLeft, compactRight, StringComparison.Ordinal))
        {
            return true;
        }

        // Small edit distance on longer names.
        if (Math.Min(compactLeft.Length, compactRight.Length) >= 5
            && Math.Abs(compactLeft.Length - compactRight.Length) <= 2
            && Levenshtein(compactLeft, compactRight) <= 2)
        {
            return true;
        }

        return false;
    }

    private static int Levenshtein(string a, string b)
    {
        var prev = new int[b.Length + 1];
        var curr = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            prev[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            curr[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                curr[j] = Math.Min(Math.Min(curr[j - 1] + 1, prev[j] + 1), prev[j - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[b.Length];
    }

    [GeneratedRegex("[^\\p{L}\\p{N}]+")]
    private static partial Regex NonAlnum();
}
