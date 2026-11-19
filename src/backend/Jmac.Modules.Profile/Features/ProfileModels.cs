using FluentValidation;
using Jmac.Modules.Profile.Domain;

namespace Jmac.Modules.Profile.Features;

public sealed record SkillResponse(Guid Id, string Slug, string Name, string Category, bool IsApproved);

public sealed record UserSkillResponse(
    Guid Id, SkillResponse Skill, byte? Level, decimal? YearsOfExperience, short? LastUsedYear, bool IsHighlighted, string? Note);

public sealed record TextItemResponse(Guid Id, string? TextPl, string? TextEn, int SortOrder);

public sealed record ProjectElementResponse(Guid Id, string? TextPl, string? TextEn, ProjectElementKind Kind, int SortOrder);

public sealed record ExperienceResponse(
    Guid Id, string Role, string Company, string? Location, string? Start, string? End, DateOnly? StartDate, DateOnly? EndDate,
    string? Summary, string? Tech, int SortOrder, IReadOnlyList<TextItemResponse> Bullets);

public sealed record ProjectResponse(
    Guid Id, string Name, string? Link, string? DescriptionPl, string? DescriptionEn, string? Tech, bool IsPublic, int SortOrder,
    IReadOnlyList<ProjectElementResponse> Elements);

public sealed record CertificationResponse(Guid Id, string Name, string? Issuer, string? Date, string? CredentialUrl, DateOnly? ExpiresAt, int SortOrder);

public sealed record EducationResponse(Guid Id, string Degree, string? School, string? Start, string? End, string? Location, string? Description, int SortOrder);

public sealed record LanguageResponse(Guid Id, string Name, string? Level, int SortOrder);

/// <summary>The whole profile library of the signed-in user.</summary>
public sealed record ProfileResponse(
    IReadOnlyList<UserSkillResponse> Skills,
    IReadOnlyList<ExperienceResponse> Experiences,
    IReadOnlyList<ProjectResponse> Projects,
    IReadOnlyList<CertificationResponse> Certifications,
    IReadOnlyList<EducationResponse> Educations,
    IReadOnlyList<LanguageResponse> Languages);

/// <summary>A skill identified by catalogue ID or by name (resolved through aliases; unknown names are added unapproved).</summary>
public sealed record UserSkillRequest(
    Guid? SkillId, string? Name, byte? Level = null, decimal? YearsOfExperience = null, short? LastUsedYear = null,
    bool IsHighlighted = false, string? Note = null, string? Category = null);

public sealed record ReplaceSkillsRequest(IReadOnlyList<UserSkillRequest> Skills);

/// <summary>A child text row; send the existing ID to keep it (AI selections reference these IDs).</summary>
public sealed record TextItemRequest(Guid? Id, string? TextPl, string? TextEn);

public sealed record ProjectElementRequest(Guid? Id, string? TextPl, string? TextEn, ProjectElementKind Kind = ProjectElementKind.Feature);

public sealed record ExperienceRequest(
    string Role, string Company, string? Location, string? Start, string? End, DateOnly? StartDate, DateOnly? EndDate,
    string? Summary, string? Tech, int SortOrder, IReadOnlyList<TextItemRequest> Bullets);

public sealed record ProjectRequest(
    string Name, string? Link, string? DescriptionPl, string? DescriptionEn, string? Tech, bool IsPublic, int SortOrder,
    IReadOnlyList<ProjectElementRequest> Elements);

public sealed record CertificationRequest(string Name, string? Issuer, string? Date, string? CredentialUrl, DateOnly? ExpiresAt, int SortOrder);

public sealed record EducationRequest(string Degree, string? School, string? Start, string? End, string? Location, string? Description, int SortOrder);

public sealed record LanguageRequest(string Name, string? Level, int SortOrder);

public sealed record ImportResult(int Experiences, int Bullets, int Projects, int ProjectElements, int Certifications, int Educations, int Languages, int Skills, int NewCatalogSkills);

public sealed class ReplaceSkillsRequestValidator : AbstractValidator<ReplaceSkillsRequest>
{
    public ReplaceSkillsRequestValidator()
    {
        RuleFor(r => r.Skills).NotNull().Must(s => s.Count <= 300).WithMessage("At most 300 skills.");
        RuleForEach(r => r.Skills).ChildRules(skill =>
        {
            skill.RuleFor(s => s).Must(s => s.SkillId is not null || !string.IsNullOrWhiteSpace(s.Name))
                .WithMessage("Either skillId or name is required.");
            skill.RuleFor(s => s.Name).MaximumLength(100);
            skill.RuleFor(s => s.Level).InclusiveBetween((byte)1, (byte)5).When(s => s.Level is not null);
            skill.RuleFor(s => s.YearsOfExperience).InclusiveBetween(0, 60).When(s => s.YearsOfExperience is not null);
            skill.RuleFor(s => s.LastUsedYear).InclusiveBetween((short)1970, (short)2100).When(s => s.LastUsedYear is not null);
            skill.RuleFor(s => s.Note).MaximumLength(300);
            skill.RuleFor(s => s.Category).MaximumLength(20);
        });
    }
}

public sealed class ExperienceRequestValidator : AbstractValidator<ExperienceRequest>
{
    public ExperienceRequestValidator()
    {
        RuleFor(r => r.Role).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Company).NotEmpty().MaximumLength(300);
        RuleFor(r => r.Location).MaximumLength(400);
        RuleFor(r => r.Start).MaximumLength(40);
        RuleFor(r => r.End).MaximumLength(40);
        RuleFor(r => r.EndDate).GreaterThanOrEqualTo(r => r.StartDate).When(r => r.StartDate is not null && r.EndDate is not null);
        RuleFor(r => r.Summary).MaximumLength(2000);
        RuleFor(r => r.Tech).MaximumLength(1000);
        RuleFor(r => r.Bullets).NotNull().Must(b => b.Count <= 30).WithMessage("At most 30 bullets.");
        RuleForEach(r => r.Bullets).SetValidator(new TextItemRequestValidator());
    }
}

public sealed class ProjectRequestValidator : AbstractValidator<ProjectRequest>
{
    public ProjectRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Link).MaximumLength(500);
        RuleFor(r => r.DescriptionPl).MaximumLength(2000);
        RuleFor(r => r.DescriptionEn).MaximumLength(2000);
        RuleFor(r => r.Tech).MaximumLength(1000);
        RuleFor(r => r.Elements).NotNull().Must(e => e.Count <= 40).WithMessage("At most 40 elements.");
        RuleForEach(r => r.Elements).ChildRules(element =>
        {
            element.RuleFor(e => e).Must(e => !string.IsNullOrWhiteSpace(e.TextPl) || !string.IsNullOrWhiteSpace(e.TextEn))
                .WithMessage("Text in at least one language is required.");
            element.RuleFor(e => e.TextPl).MaximumLength(1000);
            element.RuleFor(e => e.TextEn).MaximumLength(1000);
            element.RuleFor(e => e.Kind).IsInEnum();
        });
    }
}

public sealed class TextItemRequestValidator : AbstractValidator<TextItemRequest>
{
    public TextItemRequestValidator()
    {
        RuleFor(r => r).Must(r => !string.IsNullOrWhiteSpace(r.TextPl) || !string.IsNullOrWhiteSpace(r.TextEn))
            .WithMessage("Text in at least one language is required.");
        RuleFor(r => r.TextPl).MaximumLength(1000);
        RuleFor(r => r.TextEn).MaximumLength(1000);
    }
}

public sealed class CertificationRequestValidator : AbstractValidator<CertificationRequest>
{
    public CertificationRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(300);
        RuleFor(r => r.Issuer).MaximumLength(200);
        RuleFor(r => r.Date).MaximumLength(40);
        RuleFor(r => r.CredentialUrl).MaximumLength(500);
    }
}

public sealed class EducationRequestValidator : AbstractValidator<EducationRequest>
{
    public EducationRequestValidator()
    {
        RuleFor(r => r.Degree).NotEmpty().MaximumLength(300);
        RuleFor(r => r.School).MaximumLength(300);
        RuleFor(r => r.Start).MaximumLength(40);
        RuleFor(r => r.End).MaximumLength(40);
        RuleFor(r => r.Location).MaximumLength(400);
        RuleFor(r => r.Description).MaximumLength(2000);
    }
}

public sealed class LanguageRequestValidator : AbstractValidator<LanguageRequest>
{
    public LanguageRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(100);
        RuleFor(r => r.Level).MaximumLength(40);
    }
}
