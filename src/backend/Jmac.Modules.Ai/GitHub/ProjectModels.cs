using System.ComponentModel;
using FluentValidation;
using Jmac.Modules.Ai.Features;

namespace Jmac.Modules.Ai.GitHub;

/// <summary>Where in the repository something was found.</summary>
public enum RepositorySource
{
    Languages,
    Topics,
    Description,
    Readme,
}

/// <summary>The kinds of project elements a repository can prove (a result of the user's work is never one of them).</summary>
public enum ProposedElementKind
{
    Feature,
    Architecture,
    Quality,
    Deployment,
}

/// <summary>A repository of the account; <c>ProjectId</c> is the library project made from it before, if any.</summary>
public sealed record GitHubRepositoryResponse(
    string Account,
    string Name,
    string Url,
    string? Description,
    string? Language,
    IReadOnlyList<string> Topics,
    int Stars,
    bool IsFork,
    bool IsArchived,
    DateTimeOffset? CreatedAt,
    DateTimeOffset? PushedAt,
    Guid? ProjectId);

/// <summary>The account's public repositories; <c>Truncated</c> when it has more than are read.</summary>
public sealed record GitHubRepositoriesResponse(string Account, IReadOnlyList<GitHubRepositoryResponse> Repositories, bool Truncated);

/// <summary>A technology of the catalogue that the repository names, and where.</summary>
public sealed record RepositoryTechnology(Guid SkillId, string Name, RepositorySource Source);

/// <summary>A project filled in without AI: its name, link and technologies.</summary>
public sealed record GitHubProjectDraft(GitHubRepositoryResponse Repository, IReadOnlyList<RepositoryTechnology> Technologies, bool HasReadme);

/// <summary>A proposed element with the passage of the repository it comes from.</summary>
public sealed record ProposedElement(string? TextPl, string? TextEn, ProposedElementKind Kind, RepositorySource Source, string Evidence);

/// <summary>Something the model proposed and the server left out: the reason's code and the text.</summary>
public sealed record ProposalWarning(string Code, string Text)
{
    /// <summary>The description names a technology or a number the repository does not have, or speaks of a person.</summary>
    public const string Description = "description_not_in_repository";

    /// <summary>The passage it names is not in the repository, or it names a technology or a number that is not there, or a person.</summary>
    public const string Element = "element_not_in_repository";

    public const string Technology = "technology_not_in_repository";

    /// <summary>The repository names it, but the skill catalogue does not know it (the user can add it by hand).</summary>
    public const string UnknownTechnology = "technology_not_in_catalogue";
}

/// <summary>
/// A proposed project: nothing is saved until the user approves it, and every field can be changed first.
/// </summary>
public sealed record ProjectProposal(
    GitHubRepositoryResponse Repository,
    string? DescriptionPl,
    string? DescriptionEn,
    IReadOnlyList<ProposedElement> Elements,
    IReadOnlyList<RepositoryTechnology> Technologies,
    IReadOnlyList<ProposalWarning> Warnings,
    bool ReadmeTruncated,
    ExtractionSource Source);

/// <summary>The JSON object the model is asked for (its schema is sent with the request).</summary>
[Description("A description of one software repository.")]
public sealed record ProjectOutput(
    [property: Description("What the project is and does, in Polish, or null.")] string? DescriptionPl,
    [property: Description("What the project is and does, in English, or null.")] string? DescriptionEn,
    [property: Description("Separate facts worth showing on a CV, at most 6.")] IReadOnlyList<ProjectOutputElement>? Elements,
    [property: Description("Technologies the repository says it uses, one short name each.")] IReadOnlyList<string>? Technologies);

public sealed record ProjectOutputElement(
    [property: Description("The fact in Polish.")] string? TextPl,
    [property: Description("The fact in English.")] string? TextEn,
    [property: Description("What kind of fact it is.")] ProposedElementKind? Kind,
    [property: Description("The passage of the repository it comes from, word for word.")] string? Evidence);

/// <summary>An answer to the project prompt made elsewhere, checked against the repository with the server's rules.</summary>
public sealed record ValidateProjectRequest(ProjectOutput Output, string Provider, string? Model, string PromptVersion);

public sealed class ValidateProjectRequestValidator : AbstractValidator<ValidateProjectRequest>
{
    public ValidateProjectRequestValidator()
    {
        RuleFor(r => r.Output).NotNull().SetValidator(new ExternalProjectOutputValidator());
        RuleFor(r => r.Provider).Must(p => ValidateExtractionRequestValidator.Providers.Contains(p)).WithMessage("Unknown provider.");
        RuleFor(r => r.Model).MaximumLength(100);
        RuleFor(r => r.PromptVersion).NotEmpty().MaximumLength(100);
    }
}

/// <summary>Bounds of an answer made elsewhere; the checks keep far less.</summary>
public sealed class ExternalProjectOutputValidator : AbstractValidator<ProjectOutput>
{
    public ExternalProjectOutputValidator()
    {
        const int items = ExternalOutputValidator.MaxItems;
        const int length = ExternalOutputValidator.MaxValueLength;
        RuleFor(o => o.DescriptionPl).MaximumLength(length);
        RuleFor(o => o.DescriptionEn).MaximumLength(length);
        RuleFor(o => o.Technologies).Must(t => t is null || (t.Count <= items && t.All(name => name is null || name.Length <= length)))
            .WithMessage($"At most {items} values of at most {length} characters.");
        RuleFor(o => o.Elements)
            .Must(e => e is null || (e.Count <= items && e.All(x => x is null || Math.Max(x.TextPl?.Length ?? 0, Math.Max(x.TextEn?.Length ?? 0, x.Evidence?.Length ?? 0)) <= length)))
            .WithMessage($"At most {items} elements of at most {length} characters per text.");
    }
}
