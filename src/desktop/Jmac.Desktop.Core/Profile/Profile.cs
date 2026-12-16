namespace Jmac.Desktop.Core.Profile;

/// <summary>A skill of the user with how well and how recently they used it. CV tailoring chooses skills by <c>SkillId</c>.</summary>
public sealed record ProfileSkill(Guid SkillId, string Name, string Category, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note);

/// <summary>A line of the profile in Polish and English (a position's bullet); CV tailoring chooses lines by ID.</summary>
public sealed record ProfileText(Guid Id, string? TextPl, string? TextEn);

public sealed record ProfileExperience(
    Guid Id, string Role, string Company, string? Location, string? Start, string? End, string? Summary, string? Tech, IReadOnlyList<ProfileText> Bullets);

/// <summary>An element of a project (a feature, a challenge, a result…).</summary>
public sealed record ProfileProjectElement(Guid Id, string? TextPl, string? TextEn, string Kind);

public sealed record ProfileProject(
    Guid Id, string Name, string? Link, string? DescriptionPl, string? DescriptionEn, string? Tech, bool IsPublic, IReadOnlyList<ProfileProjectElement> Elements);

public sealed record ProfileCertification(Guid Id, string Name, string? Issuer, string? Date, string? CredentialUrl);

public sealed record ProfileEducation(Guid Id, string Degree, string? School, string? Start, string? End, string? Location, string? Description);

public sealed record ProfileLanguage(Guid Id, string Name, string? Level);

/// <summary>The user's profile library: the facts a CV is made of. It has no contact data (that is in each CV).</summary>
public sealed record ProfileLibrary(
    IReadOnlyList<ProfileSkill> Skills,
    IReadOnlyList<ProfileExperience> Experiences,
    IReadOnlyList<ProfileProject> Projects,
    IReadOnlyList<ProfileCertification> Certifications,
    IReadOnlyList<ProfileEducation> Educations,
    IReadOnlyList<ProfileLanguage> Languages);

/// <summary>The user's profile library through the API (it is not kept on this computer).</summary>
/// <remarks>
/// Throws <see cref="Users.ApiUnavailableException"/> (no server) or <see cref="Users.SessionExpiredException"/> (sign in
/// again).
/// </remarks>
public interface IProfileClient
{
    Task<ProfileLibrary> GetProfileAsync(CancellationToken cancellationToken);
}
