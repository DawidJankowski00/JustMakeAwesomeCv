using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Cv.Domain;

/// <summary>
/// A CV ("saved CV" in CVMaker). Its content lives in immutable <see cref="CvDocumentVersion"/> rows, so the
/// full history is kept — the successor of the <c>masters/archiwum</c> folder in Offers_administrator.
/// </summary>
public sealed class CvDocument : UserOwnedEntity, ISoftDeletable
{
    private CvDocument()
    {
    }

    public CvDocument(Guid id, Guid userId, string name, string language, string templateId, Guid? sourceOfferId)
        : base(id, userId)
    {
        Rename(name);
        Language = language;
        TemplateId = templateId;
        SourceOfferId = sourceOfferId;
    }

    public string Name { get; private set; } = string.Empty;

    /// <summary><c>pl</c> or <c>en</c> (CVMaker <c>settings.lang</c>).</summary>
    public string Language { get; private set; } = "pl";

    public string TemplateId { get; private set; } = "awesome";

    /// <summary>Main CV for its language (one per language), used by default when applying.</summary>
    public bool IsMaster { get; private set; }

    public Guid? CurrentVersionId { get; private set; }

    public int CurrentVersionNo { get; private set; }

    /// <summary>Offer the CV was tailored to (offers module ID; no cross-module foreign key).</summary>
    public Guid? SourceOfferId { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public void Rename(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        Name = name.Trim();
    }

    /// <summary>Adds the next version and makes it the current one. standsFor: the version an undo or a redo goes to.</summary>
    public CvDocumentVersion AddVersion(Guid versionId, CvContent content, CvVersionAuthor author, string? changeNote, int? standsFor = null)
    {
        ArgumentNullException.ThrowIfNull(content);
        var version = new CvDocumentVersion(versionId, UserId, Id, CurrentVersionNo + 1, content, author, changeNote, standsFor);
        CurrentVersionId = version.Id;
        CurrentVersionNo = version.VersionNo;
        Language = content.Language;
        TemplateId = content.TemplateId;
        return version;
    }

    public void SetMaster(bool isMaster) => IsMaster = isMaster;

    public void MarkDeleted(DateTimeOffset at)
    {
        DeletedAt ??= at;
        IsMaster = false;
    }
}

public enum CvVersionAuthor : byte
{
    User = 0,
    Ai = 1,
    Import = 2,
    Restore = 3,
}

/// <summary>Immutable snapshot of a CV's content.</summary>
public sealed class CvDocumentVersion : UserOwnedEntity
{
    private CvDocumentVersion()
    {
    }

    internal CvDocumentVersion(
        Guid id, Guid userId, Guid cvDocumentId, int versionNo, CvContent content, CvVersionAuthor author, string? changeNote, int? standsFor)
        : base(id, userId)
    {
        CvDocumentId = cvDocumentId;
        VersionNo = versionNo;
        SchemaVersion = content.SchemaVersion;
        Content = content.Json;
        CreatedBy = author;
        ChangeNote = string.IsNullOrWhiteSpace(changeNote) ? null : changeNote.Trim();
        StandsForVersionNo = standsFor;
    }

    public Guid CvDocumentId { get; private set; }

    public int VersionNo { get; private set; }

    public int SchemaVersion { get; private set; }

    /// <summary>JSON in the CVMaker schema (settings, personal, summary, experience, …) plus <c>schemaVersion</c>.</summary>
    public string Content { get; private set; } = "{}";

    /// <summary>Blob key of a server-rendered PDF of this version, when generated.</summary>
    public string? PdfBlobKey { get; private set; }

    public CvVersionAuthor CreatedBy { get; private set; }

    public string? ChangeNote { get; private set; }

    /// <summary>
    /// The earlier version this one brought back by an undo or a redo; null for a change of its own (also a restore from the
    /// history, which can be undone like any other). The version it names is always a change of its own.
    /// </summary>
    public int? StandsForVersionNo { get; private set; }

    /// <summary>Where the CV stands in its changes with this version.</summary>
    public int Position => StandsForVersionNo ?? VersionNo;

    /// <summary>Records the server-rendered PDF of this version.</summary>
    public void AttachPdf(string blobKey)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(blobKey);
        PdfBlobKey = blobKey;
    }
}
