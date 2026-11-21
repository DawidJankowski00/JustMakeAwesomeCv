namespace Jmac.SharedKernel.Contracts;

/// <summary>What the AI module needs of an offer (the current user's only).</summary>
public sealed record OfferForAi(Guid Id, string Title, string Company, string? Description, string? CvLanguage, string? SourceUrl);

/// <summary>Public contract between modules: reads one of the current user's offers. Implemented by the offers module.</summary>
public interface IOfferReader
{
    Task<OfferForAi?> GetAsync(Guid offerId, CancellationToken cancellationToken);
}

/// <summary>A CV of the current user: its current content in the CVMaker JSON schema.</summary>
public sealed record CvForAi(Guid Id, string Name, string Language, string ContentJson);

/// <summary>Public contract between modules: reads the current user's CVs. Implemented by the CV module.</summary>
public interface ICvReader
{
    /// <summary>The CV with <paramref name="cvId"/>, or the main CV in <paramref name="language"/> when no ID is given.</summary>
    Task<CvForAi?> GetAsync(Guid? cvId, string language, CancellationToken cancellationToken);
}

/// <summary>A skill of the user's profile, with its catalogue entry.</summary>
public sealed record LibrarySkill(Guid SkillId, string Name, string Category, byte? Level, decimal? YearsOfExperience, bool IsHighlighted);

/// <summary>A bilingual row of the library (an experience bullet or a project element).</summary>
public sealed record LibraryText(Guid Id, string? TextPl, string? TextEn);

public sealed record LibraryExperience(
    Guid Id, string Role, string Company, string? Location, string? Start, string? End, string? Summary, string? Tech,
    IReadOnlyList<LibraryText> Bullets);

public sealed record LibraryProject(
    Guid Id, string Name, string? Link, string? DescriptionPl, string? DescriptionEn, string? Tech, bool IsPublic,
    IReadOnlyList<LibraryText> Elements);

public sealed record LibraryCertification(Guid Id, string Name, string? Issuer, string? Date);

public sealed record LibraryEducation(Guid Id, string Degree, string? School, string? Start, string? End, string? Location, string? Description);

public sealed record LibraryLanguage(Guid Id, string Name, string? Level);

/// <summary>The whole profile library of the current user, in CV order: the only facts a tailored CV may use.</summary>
public sealed record ProfileLibrarySnapshot(
    IReadOnlyList<LibrarySkill> Skills,
    IReadOnlyList<LibraryExperience> Experiences,
    IReadOnlyList<LibraryProject> Projects,
    IReadOnlyList<LibraryCertification> Certifications,
    IReadOnlyList<LibraryEducation> Educations,
    IReadOnlyList<LibraryLanguage> Languages);

/// <summary>Public contract between modules: reads the current user's profile library. Implemented by the profile module.</summary>
public interface IProfileLibraryReader
{
    Task<ProfileLibrarySnapshot> LoadAsync(CancellationToken cancellationToken);
}
