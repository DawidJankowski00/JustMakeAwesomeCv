using System.ComponentModel;
using System.Text.Json;
using FluentValidation;

namespace Jmac.Modules.Ai.Features;

/// <summary>
/// Tailor a CV to an offer. The base CV gives everything the library does not hold (personal data,
/// template, education and languages); without one the main CV in the language is used.
/// </summary>
/// <param name="BaseCvId">The CV to start from; null for the main CV in <paramref name="Language"/>.</param>
/// <param name="Language">CV language (<c>pl</c> or <c>en</c>); null takes the offer's CV language, then the base CV's.</param>
public sealed record TailorCvRequest(Guid? BaseCvId = null, string? Language = null);

/// <summary>A proposal from another provider (e.g. Claude Code on the user's computer) to check and assemble.</summary>
public sealed record ValidateTailoringRequest(TailoringSelection Selection, Guid? BaseCvId = null, string? Language = null);

/// <summary>The facts chosen for the tailored CV: IDs of the profile library only.</summary>
public sealed record TailoringSelection(
    string? Title,
    string? Summary,
    IReadOnlyList<SkillGroupSelection> SkillGroups,
    IReadOnlyList<ExperienceSelection> Experiences,
    IReadOnlyList<ProjectSelection> Projects,
    IReadOnlyList<Guid> CertificationIds,
    IReadOnlyList<string> Notes);

public sealed record SkillGroupSelection(string Category, IReadOnlyList<Guid> SkillIds);

public sealed record ExperienceSelection(Guid ExperienceId, IReadOnlyList<Guid> BulletIds);

public sealed record ProjectSelection(Guid ProjectId, IReadOnlyList<Guid> ElementIds);

/// <summary>
/// How well the profile covers the offer's skills (no AI: the offer's extracted skills against the profile).
/// The score is 0–100, or null when the offer names no skills.
/// </summary>
public sealed record MatchResult(
    int? Score, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing, IReadOnlyList<string> NiceToHaveMissing);

/// <summary>A sentence of the summary or title that names a technology the profile does not have: the user should check it.</summary>
public sealed record TailoringWarning(string Field, string Text, IReadOnlyList<string> Technologies);

/// <summary>
/// A tailored CV ready to review: the chosen facts, the content assembled on the base CV in the CVMaker
/// JSON schema, and what to check. Match is null when the proposal came from another provider.
/// </summary>
public sealed record TailoringResponse(
    Guid OfferId,
    Guid? BaseCvId,
    string Language,
    MatchResult? Match,
    TailoringSelection Selection,
    JsonElement Content,
    IReadOnlyList<TailoringWarning> Warnings,
    ExtractionSource Source);

/// <summary>A CV draft waiting for the user's review.</summary>
public sealed record TailoringDraftSummary(Guid Id, Guid OfferId, Guid? BaseCvId, string Language, string Source, DateTimeOffset CreatedAt);

/// <summary>A CV draft and the tailored CV it makes, to review like the server's own tailoring.</summary>
public sealed record TailoringDraftResponse(TailoringDraftSummary Draft, TailoringResponse Tailoring);

/// <summary>The model's answer: the short library IDs of the prompt, mapped back to library IDs on the server.</summary>
[Description("Facts chosen from the profile library for a CV tailored to the offer.")]
public sealed record TailoringOutput(
    [property: Description("Headline position, or null.")] string? Title,
    [property: Description("3 to 5 sentences in the CV language, only facts from the library.")] string? Summary,
    [property: Description("Chosen skills in categories, most relevant first.")] IReadOnlyList<TailoringOutputSkillGroup>? SkillGroups,
    [property: Description("Chosen positions in library order, each with its chosen bullets.")] IReadOnlyList<TailoringOutputExperience>? Experiences,
    [property: Description("Chosen projects (at most 2), each with its chosen elements.")] IReadOnlyList<TailoringOutputProject>? Projects,
    [property: Description("IDs of chosen certificates (C…).")] IReadOnlyList<string>? CertificationIds,
    [property: Description("Short remarks for the person.")] IReadOnlyList<string>? Notes);

public sealed record TailoringOutputSkillGroup(
    [property: Description("Category name in the CV language.")] string Category,
    [property: Description("Skill IDs (S…).")] IReadOnlyList<string> SkillIds);

public sealed record TailoringOutputExperience(
    [property: Description("Position ID (E…).")] string ExperienceId,
    [property: Description("IDs of this position's bullets (B…).")] IReadOnlyList<string> BulletIds);

public sealed record TailoringOutputProject(
    [property: Description("Project ID (P…).")] string ProjectId,
    [property: Description("IDs of this project's elements (X…).")] IReadOnlyList<string> ElementIds);

public sealed class TailorCvRequestValidator : AbstractValidator<TailorCvRequest>
{
    public TailorCvRequestValidator() =>
        RuleFor(r => r.Language).Must(l => l is "pl" or "en").When(r => r.Language is not null).WithMessage("Use pl or en.");
}

public sealed class ValidateTailoringRequestValidator : AbstractValidator<ValidateTailoringRequest>
{
    public ValidateTailoringRequestValidator()
    {
        RuleFor(r => r.Selection).NotNull();
        RuleFor(r => r.Language).Must(l => l is "pl" or "en").When(r => r.Language is not null).WithMessage("Use pl or en.");
        RuleFor(r => r.Selection.Title).MaximumLength(200).When(r => r.Selection is not null);
        RuleFor(r => r.Selection.Summary).MaximumLength(2000).When(r => r.Selection is not null);
        RuleFor(r => r.Selection.SkillGroups).NotNull().When(r => r.Selection is not null);
        RuleFor(r => r.Selection.Experiences).NotNull().When(r => r.Selection is not null);
        RuleFor(r => r.Selection.Projects).NotNull().When(r => r.Selection is not null);
        RuleFor(r => r.Selection.CertificationIds).NotNull().When(r => r.Selection is not null);
        RuleFor(r => r.Selection.Notes).NotNull().When(r => r.Selection is not null);

        // Every item and every nested list must be there: a null inside the proposal is a bad request.
        RuleForEach(r => r.Selection.SkillGroups).NotNull().ChildRules(group =>
        {
            group.RuleFor(g => g.Category).NotEmpty().MaximumLength(100);
            group.RuleFor(g => g.SkillIds).NotNull().Must(ids => ids is null || ids.Count <= 100);
        }).When(r => r.Selection?.SkillGroups is not null);
        RuleForEach(r => r.Selection.Experiences).NotNull().ChildRules(experience =>
            experience.RuleFor(e => e.BulletIds).NotNull().Must(ids => ids is null || ids.Count <= 100))
            .When(r => r.Selection?.Experiences is not null);
        RuleForEach(r => r.Selection.Projects).NotNull().ChildRules(project =>
            project.RuleFor(p => p.ElementIds).NotNull().Must(ids => ids is null || ids.Count <= 100))
            .When(r => r.Selection?.Projects is not null);
        RuleForEach(r => r.Selection.Notes).NotNull().MaximumLength(1000).When(r => r.Selection?.Notes is not null);
        RuleFor(r => r.Selection.Experiences.Count).LessThanOrEqualTo(100).When(r => r.Selection?.Experiences is not null);
        RuleFor(r => r.Selection.Projects.Count).LessThanOrEqualTo(100).When(r => r.Selection?.Projects is not null);
        RuleFor(r => r.Selection.SkillGroups.Count).LessThanOrEqualTo(50).When(r => r.Selection?.SkillGroups is not null);
        RuleFor(r => r.Selection.CertificationIds.Count).LessThanOrEqualTo(100).When(r => r.Selection?.CertificationIds is not null);
        RuleFor(r => r.Selection.Notes.Count).LessThanOrEqualTo(20).When(r => r.Selection?.Notes is not null);
    }
}
