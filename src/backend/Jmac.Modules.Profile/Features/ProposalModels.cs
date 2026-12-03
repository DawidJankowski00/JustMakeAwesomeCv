using FluentValidation;
using Jmac.Modules.Profile.Domain;
using Jmac.SharedKernel.Contracts;

namespace Jmac.Modules.Profile.Features;

public sealed record SkillProposalPayload(
    Guid? SkillId,
    string Name,
    string? Category,
    string? Note);

public sealed record ProjectProposalElementPayload(
    string? TextPl,
    string? TextEn,
    ProjectElementKind Kind,
    string? Source,
    string? Evidence);

public sealed record ProjectProposalPayload(
    string Name,
    string? Link,
    string? DescriptionPl,
    string? DescriptionEn,
    string? Tech,
    bool IsPublic,
    IReadOnlyList<ProjectProposalElementPayload> Elements);

public sealed record ProposalWarningItem(string Kind, string Value);

public sealed record ProfileProposalResponse(
    Guid Id,
    ProposalKind Kind,
    ProposalStatus Status,
    ProposalMatch Match,
    Guid? MatchedEntryId,
    string? MatchedEntryName,
    Guid? SavedEntryId,
    string SourceKind,
    string SourceLabel,
    string? SourceUrl,
    string Title,
    string Evidence,
    SkillProposalPayload? Skill,
    ProjectProposalPayload? Project,
    IReadOnlyList<ProposalWarningItem> Warnings,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt,
    ExperienceProposalPayload? Experience = null,
    CertificationProposalPayload? Certification = null,
    EducationProposalPayload? Education = null,
    LanguageProposalPayload? Language = null);

public sealed record ProposalSettingsResponse(bool AutoSaveNew, string? GitHubAccount);

public sealed record UpdateProposalSettingsRequest(bool AutoSaveNew, string? GitHubAccount = null);

public sealed record ProposalsInboxResponse(
    IReadOnlyList<ProfileProposalResponse> Pending,
    IReadOnlyList<ProfileProposalResponse> AutoSaved,
    IReadOnlyList<ProfileProposalResponse> RecentResolved,
    ProposalSettingsResponse Settings);

public sealed record ProposeFromGitHubRequest(
    string Account,
    IReadOnlyList<string>? Repositories = null,
    bool UseAi = true);

public sealed record ProposeFromGitHubResponse(
    string Account,
    IReadOnlyList<ProfileProposalResponse> Created,
    IReadOnlyList<ProfileProposalResponse> AutoSaved,
    int SkippedIdentical,
    int SkippedPending,
    bool Truncated,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> RemainingRepositories);

public sealed class UpdateProposalSettingsRequestValidator : AbstractValidator<UpdateProposalSettingsRequest>
{
    public UpdateProposalSettingsRequestValidator()
    {
        RuleFor(r => r.GitHubAccount)
            .Must(account => string.IsNullOrWhiteSpace(account) || GitHubLink.IsAccount(account.Trim()))
            .WithMessage("GitHub account must be a valid GitHub login.");
    }
}

/// <summary>Optional edits supplied when approving a pending proposal.</summary>
public sealed record ApproveProposalRequest(
    SkillProposalPayload? Skill = null,
    ProjectProposalPayload? Project = null);

public sealed record ApproveAllNewResponse(int Approved, int Skipped);

public sealed class ProposeFromGitHubRequestValidator : AbstractValidator<ProposeFromGitHubRequest>
{
    public ProposeFromGitHubRequestValidator()
    {
        RuleFor(r => r.Account)
            .NotEmpty()
            .Must(GitHubLink.IsAccount)
            .WithMessage("A valid GitHub account name is required.");

        RuleFor(r => r.Repositories)
            .Must(list => list is null || list.Count <= IGitHubProfileSource.MaxRepositoriesPerScan)
            .WithMessage($"At most {IGitHubProfileSource.MaxRepositoriesPerScan} repositories can be scanned at once.");

        RuleForEach(r => r.Repositories)
            .Must(GitHubLink.IsRepository)
            .WithMessage("Each repository name must be a valid GitHub repository name.")
            .When(r => r.Repositories is not null);
    }
}

public sealed class ApproveProposalRequestValidator : AbstractValidator<ApproveProposalRequest>
{
    public ApproveProposalRequestValidator()
    {
        When(r => r.Skill is not null, () =>
        {
            RuleFor(r => r.Skill!.Name).NotEmpty().MaximumLength(100);
            RuleFor(r => r.Skill!.Category).MaximumLength(20);
            RuleFor(r => r.Skill!.Note).MaximumLength(300);
        });

        When(r => r.Project is not null, () =>
        {
            RuleFor(r => r.Project!.Name).NotEmpty().MaximumLength(200);
            RuleFor(r => r.Project!.Link).MaximumLength(500);
            RuleFor(r => r.Project!.DescriptionPl).MaximumLength(2000);
            RuleFor(r => r.Project!.DescriptionEn).MaximumLength(2000);
            RuleFor(r => r.Project!.Tech).MaximumLength(1000);
            RuleFor(r => r.Project!.Elements).NotNull().Must(e => e.Count <= 40).WithMessage("At most 40 elements.");
            RuleForEach(r => r.Project!.Elements).ChildRules(element =>
            {
                element.RuleFor(e => e)
                    .Must(e => !string.IsNullOrWhiteSpace(e.TextPl) || !string.IsNullOrWhiteSpace(e.TextEn))
                    .WithMessage("Text in at least one language is required.");
                element.RuleFor(e => e.TextPl).MaximumLength(1000);
                element.RuleFor(e => e.TextEn).MaximumLength(1000);
                element.RuleFor(e => e.Kind).IsInEnum();
            });
        });
    }
}
