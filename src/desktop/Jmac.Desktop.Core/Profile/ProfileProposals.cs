using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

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
    DateTimeOffset? ResolvedAt,
    ExperienceProposalData? Experience = null,
    CertificationProposalData? Certification = null,
    EducationProposalData? Education = null,
    LanguageProposalData? Language = null);

public sealed record ExperienceBulletData(string? TextPl, string? TextEn);

public sealed record ExperienceProposalData(
    string Role, string Company, string? Location, string? Start, string? End, string? Tech, IReadOnlyList<ExperienceBulletData> Bullets);

public sealed record CertificationProposalData(string Name, string? Issuer, string? Date, string? CredentialUrl);

public sealed record EducationProposalData(string Degree, string? School, string? Start, string? End, string? Location, string? Description);

public sealed record LanguageProposalData(string Name, string? Level);

/// <summary>One entry of a CV as Claude (or a model) read it, with the quote it comes from; the API checks it against the text.</summary>
public sealed record DocumentEntryData(
    string? Kind,
    string? Quote,
    string? Name,
    string? Organization = null,
    string? Location = null,
    string? Start = null,
    string? End = null,
    string? Level = null,
    string? Link = null,
    string? Description = null,
    string? Tech = null,
    IReadOnlyList<string>? Bullets = null);

public sealed record RefusedEntryData(string? Kind, string? Name, string Reason);

public sealed record ProposeFromDocumentResult(
    string Source,
    string Language,
    IReadOnlyList<ProfileProposalItem> Created,
    IReadOnlyList<ProfileProposalItem> AutoSaved,
    int SkippedIdentical,
    int SkippedPending,
    IReadOnlyList<RefusedEntryData> Refused,
    IReadOnlyList<string> UnknownSkills,
    IReadOnlyList<string> Notices);

/// <summary>
/// Proposals from a CV or LinkedIn PDF: the API reads the PDF's text on this computer, the configured AI (the server's
/// model or Claude Code) lists the entries with their quotes, and the API keeps only what is written in the text.
/// </summary>
public interface IProfileDocuments
{
    Task<ProposeFromDocumentResult> ProposeFromPdfAsync(string path, CancellationToken cancellationToken);

    /// <summary>Entries Claude read itself (MCP), checked by the API against <paramref name="text"/>.</summary>
    Task<ProposeFromDocumentResult> ProposeFromEntriesAsync(
        string source, string text, IReadOnlyList<DocumentEntryData> entries, CancellationToken cancellationToken);
}

public static class ProfileDocuments
{
    /// <summary>The largest PDF the API reads.</summary>
    public const long MaxFileBytes = 5 * 1024 * 1024;

    public const string TooLarge = "document_too_large";

    /// <summary>The codes the API answers with for a PDF it cannot use, each with its own message.</summary>
    public static readonly IReadOnlyList<string> Reasons =
        ["document_too_large", "document_not_pdf", "document_too_many_pages", "document_too_long", "document_no_text", "document_unreadable"];

    /// <summary>What the user sees when reading a PDF failed.</summary>
    public static string Failure(Exception failure) => failure switch
    {
        ApiRejectedException { Code: ProfileTranslation.NotConfigured } => Texts.Get("translate.setup"),
        ApiRejectedException { Code: { } code } when Reasons.Contains(code) => Texts.Get($"proposals.pdf.{code}"),
        LocalAiException local => Texts.Get($"fill.local.{local.Code}"),
        ApiUnavailableException => Texts.Get("fill.unavailable"),
        SessionExpiredException => Texts.Get("error.sessionExpired"),
        IOException or UnauthorizedAccessException => Texts.Get("proposals.pdf.cannotOpen"),
        _ => Texts.Get("proposals.pdf.failed"),
    };
}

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
