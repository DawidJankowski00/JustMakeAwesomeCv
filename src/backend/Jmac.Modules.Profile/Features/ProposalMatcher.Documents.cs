namespace Jmac.Modules.Profile.Features;

/// <summary>Duplicates and similar entries for the kinds a document proposes besides skills and projects.</summary>
internal static partial class ProposalMatcher
{
    public sealed record ExistingExperience(
        Guid Id, string Role, string Company, string? Location, string? Start, string? End, string? Tech, IReadOnlyList<string> NormalizedBullets);

    public sealed record ExistingCertification(Guid Id, string Name, string? Issuer, string? Date, string? CredentialUrl);

    public sealed record ExistingEducation(Guid Id, string Degree, string? School, string? Start, string? End, string? Location, string? Description);

    public sealed record ExistingLanguage(Guid Id, string Name, string? Level);

    /// <summary>The same role at the same company: "you have it" (identical when it adds nothing); the same company or a similar role there: similar.</summary>
    public static MatchOutcome MatchExperience(ExperienceProposalPayload candidate, IReadOnlyList<ExistingExperience> existing)
    {
        var role = NormalizeName(candidate.Role);
        var company = NormalizeName(candidate.Company);
        var entry = existing.FirstOrDefault(e => role == NormalizeName(e.Role) && SameOrSimilar(company, NormalizeName(e.Company)));
        if (entry is not null)
        {
            var adds = Adds(entry.Location, candidate.Location) || Adds(entry.Start, candidate.Start) || Adds(entry.End, candidate.End)
                || !string.Equals(MergeTech(entry.Tech, candidate.Tech) ?? string.Empty, entry.Tech ?? string.Empty, StringComparison.Ordinal)
                || candidate.Bullets.Any(b => !entry.NormalizedBullets.Contains(NormalizeElement(b.TextEn, b.TextPl)));
            return new MatchOutcome(!adds, Domain.ProposalMatch.Duplicate, entry.Id, $"{entry.Role}, {entry.Company}");
        }

        var similar = existing.FirstOrDefault(e => SameOrSimilar(company, NormalizeName(e.Company)));
        return similar is null
            ? new MatchOutcome(false, Domain.ProposalMatch.New, null, null)
            : new MatchOutcome(false, Domain.ProposalMatch.Similar, similar.Id, $"{similar.Role}, {similar.Company}");
    }

    public static MatchOutcome MatchCertification(CertificationProposalPayload candidate, IReadOnlyList<ExistingCertification> existing)
    {
        var name = NormalizeName(candidate.Name);
        var same = existing.FirstOrDefault(e => NormalizeName(e.Name) == name);
        if (same is not null)
        {
            var adds = Adds(same.Issuer, candidate.Issuer) || Adds(same.Date, candidate.Date) || Adds(same.CredentialUrl, candidate.CredentialUrl);
            return new MatchOutcome(!adds, Domain.ProposalMatch.Duplicate, same.Id, same.Name);
        }

        var similar = existing.FirstOrDefault(e => AreSimilarNames(name, NormalizeName(e.Name)));
        return similar is null
            ? new MatchOutcome(false, Domain.ProposalMatch.New, null, null)
            : new MatchOutcome(false, Domain.ProposalMatch.Similar, similar.Id, similar.Name);
    }

    public static MatchOutcome MatchEducation(EducationProposalPayload candidate, IReadOnlyList<ExistingEducation> existing)
    {
        var degree = NormalizeName(candidate.Degree);
        var school = NormalizeName(candidate.School);
        var same = existing.FirstOrDefault(e => NormalizeName(e.Degree) == degree && NormalizeName(e.School) == school);
        if (same is not null)
        {
            var adds = Adds(same.Start, candidate.Start) || Adds(same.End, candidate.End) || Adds(same.Location, candidate.Location)
                || Adds(same.Description, candidate.Description);
            return new MatchOutcome(!adds, Domain.ProposalMatch.Duplicate, same.Id, Label(same.Degree, same.School));
        }

        var similar = existing.FirstOrDefault(e =>
            (school.Length > 0 && SameOrSimilar(school, NormalizeName(e.School))) || AreSimilarNames(degree, NormalizeName(e.Degree)));
        return similar is null
            ? new MatchOutcome(false, Domain.ProposalMatch.New, null, null)
            : new MatchOutcome(false, Domain.ProposalMatch.Similar, similar.Id, Label(similar.Degree, similar.School));
    }

    public static MatchOutcome MatchLanguage(LanguageProposalPayload candidate, IReadOnlyList<ExistingLanguage> existing)
    {
        var same = existing.FirstOrDefault(e => NormalizeName(e.Name) == NormalizeName(candidate.Name));
        return same is null
            ? new MatchOutcome(false, Domain.ProposalMatch.New, null, null)
            : new MatchOutcome(!Adds(same.Level, candidate.Level), Domain.ProposalMatch.Duplicate, same.Id, same.Name);
    }

    /// <summary>True when the candidate has a value where the existing entry has none.</summary>
    private static bool Adds(string? existing, string? candidate) => string.IsNullOrWhiteSpace(existing) && !string.IsNullOrWhiteSpace(candidate);

    private static bool SameOrSimilar(string left, string right) => left.Length > 0 && (left == right || AreSimilarNames(left, right));

    private static string Label(string first, string? second) => string.IsNullOrWhiteSpace(second) ? first : $"{first}, {second}";
}
