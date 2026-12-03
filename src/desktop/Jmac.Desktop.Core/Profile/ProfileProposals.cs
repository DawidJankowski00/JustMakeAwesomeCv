namespace Jmac.Desktop.Core.Profile;

public enum ProposalKind
{
    Skill,
    Project,
    Certification,
    Experience,
    Education,
    Language,
}

public enum ProposalStatus
{
    Pending,
    Approved,
    AutoSaved,
    Merged,
    Dropped,
}

public enum ProposalMatch
{
    New,
    Duplicate,
    Similar,
}

public sealed record SkillProposalData(
    Guid? SkillId,
    string Name,
    string? Category,
    string? Note);

public sealed record ProjectProposalElementData(
    string? TextPl,
    string? TextEn,
    string Kind,
    string? Source,
    string? Evidence);

public sealed record ProjectProposalData(
    string Name,
    string? Link,
    string? DescriptionPl,
    string? DescriptionEn,
    string? Tech,
    bool IsPublic,
    IReadOnlyList<ProjectProposalElementData> Elements);

public sealed record ProposalWarningData(string Kind, string Value);

public sealed record ProfileProposalItem(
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
    SkillProposalData? Skill,
    ProjectProposalData? Project,
    IReadOnlyList<ProposalWarningData> Warnings,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ResolvedAt);

public sealed record ProposalSettingsModel(bool AutoSaveNew, string? GitHubAccount = null);

public sealed record ProposalsInbox(
    IReadOnlyList<ProfileProposalItem> Pending,
    IReadOnlyList<ProfileProposalItem> AutoSaved,
    IReadOnlyList<ProfileProposalItem> RecentResolved,
    ProposalSettingsModel Settings);

public sealed record ProposeFromGitHubResult(
    string Account,
    IReadOnlyList<ProfileProposalItem> Created,
    IReadOnlyList<ProfileProposalItem> AutoSaved,
    int SkippedIdentical,
    int SkippedPending,
    bool Truncated,
    IReadOnlyList<string> Notices,
    IReadOnlyList<string> RemainingRepositories);

public sealed record ApproveProposalInput(
    SkillProposalData? Skill = null,
    ProjectProposalData? Project = null);

public sealed record ApproveAllNewResult(int Approved, int Skipped);

/// <summary>Client for the profile proposals inbox and GitHub proposal scanning.</summary>
public interface IProfileProposalsClient
{
    Task<ProposalsInbox> GetInboxAsync(CancellationToken cancellationToken = default);

    Task<ProposalSettingsModel> GetSettingsAsync(CancellationToken cancellationToken = default);

    Task<ProposalSettingsModel> UpdateSettingsAsync(bool autoSaveNew, string? gitHubAccount = null, CancellationToken cancellationToken = default);

    Task<ProposeFromGitHubResult> ProposeFromGitHubAsync(
        string account,
        IReadOnlyList<string>? repositories = null,
        bool useAi = true,
        CancellationToken cancellationToken = default);

    Task<ProfileProposalItem> ApproveAsync(
        Guid id,
        ApproveProposalInput? edit = null,
        CancellationToken cancellationToken = default);

    Task<ProfileProposalItem> MergeAsync(Guid id, CancellationToken cancellationToken = default);

    Task<ProfileProposalItem> DropAsync(Guid id, CancellationToken cancellationToken = default);

    Task<ApproveAllNewResult> ApproveAllNewAsync(CancellationToken cancellationToken = default);
}
