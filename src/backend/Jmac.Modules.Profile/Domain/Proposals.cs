using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Profile.Domain;

/// <summary>Which profile library section a proposal targets. Extensible for file/document sources.</summary>
public enum ProposalKind : byte
{
    Skill = 0,
    Project = 1,
    Certification = 2,
    Experience = 3,
    Education = 4,
    Language = 5,
}

public enum ProposalStatus : byte
{
    Pending = 0,
    Approved = 1,
    AutoSaved = 2,
    Merged = 3,
    Dropped = 4,
}

/// <summary>How a proposal compares against what the user already has in their profile library.</summary>
public enum ProposalMatch : byte
{
    New = 0,
    Duplicate = 1,
    Similar = 2,
}

/// <summary>
/// A proposed addition or update to the user's profile library (from GitHub or another verified source).
/// Always carries factual evidence; stays <see cref="ProposalStatus.Pending"/> until the user approves,
/// edits, merges or drops it (unless the user turned on automatic saving for <see cref="ProposalMatch.New"/> items).
/// </summary>
public sealed class ProfileProposal : UserOwnedEntity
{
    private ProfileProposal()
    {
    }

    public ProfileProposal(
        Guid id,
        Guid userId,
        ProposalKind kind,
        ProposalMatch match,
        Guid? matchedEntryId,
        string? matchedEntryName,
        string sourceKind,
        string sourceLabel,
        string? sourceUrl,
        string title,
        string evidence,
        string payloadJson,
        string? warningsJson,
        string dedupKey)
        : base(id, userId)
    {
        Kind = kind;
        Status = ProposalStatus.Pending;
        Match = match;
        MatchedEntryId = matchedEntryId;
        MatchedEntryName = Text.Clean(matchedEntryName);
        SourceKind = sourceKind.Trim();
        SourceLabel = sourceLabel.Trim();
        SourceUrl = Text.Clean(sourceUrl);
        Title = title.Trim();
        Evidence = evidence.Trim();
        PayloadJson = payloadJson;
        WarningsJson = Text.Clean(warningsJson);
        DedupKey = dedupKey.Trim();
    }

    public ProposalKind Kind { get; private set; }

    public ProposalStatus Status { get; private set; }

    public ProposalMatch Match { get; private set; }

    /// <summary>Existing library entry ID (<c>UserSkill.Id</c> or <c>Project.Id</c>) when Duplicate or Similar.</summary>
    public Guid? MatchedEntryId { get; private set; }

    public string? MatchedEntryName { get; private set; }

    /// <summary>Library entry ID created or updated when Approved, AutoSaved or Merged.</summary>
    public Guid? SavedEntryId { get; private set; }

    /// <summary>Origin kind, e.g. <c>github</c>.</summary>
    public string SourceKind { get; private set; } = string.Empty;

    /// <summary>Human-readable origin, e.g. <c>account/repo</c>.</summary>
    public string SourceLabel { get; private set; } = string.Empty;

    public string? SourceUrl { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Evidence { get; private set; } = string.Empty;

    public string PayloadJson { get; private set; } = string.Empty;

    public string? WarningsJson { get; private set; }

    /// <summary>Normalized key used to avoid duplicate pending proposals for the same item.</summary>
    public string DedupKey { get; private set; } = string.Empty;

    public DateTimeOffset? ResolvedAt { get; private set; }

    public void UpdatePayload(string title, string payloadJson)
    {
        Title = title.Trim();
        PayloadJson = payloadJson;
    }

    public void MarkApproved(Guid savedEntryId, DateTimeOffset at)
    {
        Status = ProposalStatus.Approved;
        SavedEntryId = savedEntryId;
        ResolvedAt = at;
    }

    public void MarkAutoSaved(Guid savedEntryId, DateTimeOffset at)
    {
        Status = ProposalStatus.AutoSaved;
        SavedEntryId = savedEntryId;
        ResolvedAt = at;
    }

    public void MarkMerged(Guid savedEntryId, DateTimeOffset at)
    {
        Status = ProposalStatus.Merged;
        SavedEntryId = savedEntryId;
        ResolvedAt = at;
    }

    public void MarkDropped(DateTimeOffset at)
    {
        Status = ProposalStatus.Dropped;
        ResolvedAt = at;
    }
}

/// <summary>Per-user preferences for profile proposals. Automatic saving is off by default and applies only to the user's own GitHub account.</summary>
public sealed class ProposalSettings : UserOwnedEntity
{
    private ProposalSettings()
    {
    }

    public ProposalSettings(Guid id, Guid userId, bool autoSaveNew = false, string? gitHubAccount = null)
        : base(id, userId)
    {
        AutoSaveNew = autoSaveNew;
        GitHubAccount = Text.Clean(gitHubAccount);
    }

    /// <summary>When true, new proposals that pass server checks are saved immediately for <see cref="GitHubAccount"/>; duplicates and similar items always wait for approval.</summary>
    public bool AutoSaveNew { get; private set; }

    /// <summary>The user's own GitHub login; automatic saving applies only when scanning this account.</summary>
    public string? GitHubAccount { get; private set; }

    public void Update(bool autoSaveNew, string? gitHubAccount)
    {
        AutoSaveNew = autoSaveNew;
        GitHubAccount = Text.Clean(gitHubAccount);
    }
}
