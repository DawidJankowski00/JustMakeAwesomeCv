using Jmac.SharedKernel.Domain;
using Jmac.SharedKernel.Offers;
using Jmac.SharedKernel.Urls;

namespace Jmac.Modules.Offers.Domain;

/// <summary>Editable data of an offer (everything except identity, URL and stage).</summary>
public sealed record OfferData(
    string Title,
    string Company,
    string? Location,
    WorkMode WorkMode,
    string? ContractTypes,
    string? Seniority,
    decimal? SalaryMin,
    decimal? SalaryMax,
    string? SalaryCurrency,
    SalaryPeriod? SalaryPeriod,
    bool? SalaryIsGross,
    string? DescriptionText,
    string? DescriptionMarkdown,
    string? ApplyUrl,
    string? CvLanguage,
    DateTimeOffset? ExpiresAt,
    string? Notes,
    byte? Rating);

/// <summary>
/// A job offer the user saved or applied to — the successor of an Offers_administrator folder with
/// <c>info.txt</c>. Content is stored as plain text and Markdown, never as HTML.
/// </summary>
public sealed class Offer : UserOwnedEntity, ISoftDeletable
{
    private Offer()
    {
    }

    private Offer(Guid id, Guid userId)
        : base(id, userId)
    {
    }

    public OfferSource Source { get; private set; }

    public string? SourceUrl { get; private set; }

    public string? NormalizedUrl { get; private set; }

    public byte[]? UrlHash { get; private set; }

    public string? SourceExternalId { get; private set; }

    public string? ApplyUrl { get; private set; }

    public string Title { get; private set; } = string.Empty;

    public string Company { get; private set; } = string.Empty;

    /// <summary>Normalized company name used to find similar offers (soft duplicates).</summary>
    public string CompanyKey { get; private set; } = string.Empty;

    public string? Location { get; private set; }

    public WorkMode WorkMode { get; private set; }

    public string? ContractTypes { get; private set; }

    public string? Seniority { get; private set; }

    public decimal? SalaryMin { get; private set; }

    public decimal? SalaryMax { get; private set; }

    public string? SalaryCurrency { get; private set; }

    public SalaryPeriod? SalaryPeriod { get; private set; }

    public bool? SalaryIsGross { get; private set; }

    public string? DescriptionText { get; private set; }

    public string? DescriptionMarkdown { get; private set; }

    public StageId StageId { get; private set; }

    public DateTimeOffset? AppliedAt { get; private set; }

    public string? CvLanguage { get; private set; }

    /// <summary>Snapshot of the CV that was sent (CV module ID; no cross-module foreign key).</summary>
    public Guid? SentCvVersionId { get; private set; }

    /// <summary>What the CV was called when it was chosen ("Backend CV v3"): stays when the CV is renamed or deleted.</summary>
    public string? SentCvLabel { get; private set; }

    public DateTimeOffset? ExpiresAt { get; private set; }

    public string? Notes { get; private set; }

    public byte? Rating { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public static (Offer Offer, OfferStageHistory History) Create(
        Guid id,
        Guid userId,
        string? sourceUrl,
        OfferUrl? url,
        OfferData data,
        StageId stage,
        DateTimeOffset? appliedAt,
        ChangeSource changeSource,
        Guid historyId,
        DateTimeOffset now)
    {
        var offer = new Offer(id, userId) { StageId = stage };
        offer.SetUrl(sourceUrl, url);
        offer.Update(data);
        offer.AppliedAt = appliedAt ?? (stage == StageId.Saved ? null : now);

        var history = new OfferStageHistory(historyId, userId, id, fromStageId: null, stage, now, note: null, changeSource);
        return (offer, history);
    }

    public void SetUrl(string? sourceUrl, OfferUrl? url)
    {
        SourceUrl = string.IsNullOrWhiteSpace(sourceUrl) ? null : sourceUrl.Trim();
        NormalizedUrl = url?.Normalized;
        UrlHash = url?.Hash;
        SourceExternalId = url?.ExternalId;
        Source = url?.Source ?? OfferSource.Manual;
    }

    public void Update(OfferData data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Title = data.Title.Trim();
        Company = data.Company.Trim();
        CompanyKey = DuplicateMatching.NormalizeCompany(Company);
        Location = Clean(data.Location);
        WorkMode = data.WorkMode;
        ContractTypes = Clean(data.ContractTypes);
        Seniority = Clean(data.Seniority);
        SalaryMin = data.SalaryMin;
        SalaryMax = data.SalaryMax;
        SalaryCurrency = Clean(data.SalaryCurrency)?.ToUpperInvariant();
        SalaryPeriod = data.SalaryPeriod;
        SalaryIsGross = data.SalaryIsGross;
        DescriptionText = Clean(data.DescriptionText);
        DescriptionMarkdown = Clean(data.DescriptionMarkdown);
        ApplyUrl = Clean(data.ApplyUrl);
        CvLanguage = Clean(data.CvLanguage)?.ToLowerInvariant();
        ExpiresAt = data.ExpiresAt;
        Notes = Clean(data.Notes);
        Rating = data.Rating;
    }

    /// <summary>Moves the offer to another stage; returns the history entry, or null when nothing changed.</summary>
    public OfferStageHistory? ChangeStage(StageId to, string? note, ChangeSource source, Guid historyId, DateTimeOffset now)
    {
        if (to == StageId)
        {
            return null;
        }

        var from = StageId;
        StageId = to;
        if (AppliedAt is null && to != StageId.Saved)
        {
            AppliedAt = now;
        }

        return new OfferStageHistory(historyId, UserId, Id, from, to, now, Clean(note), source);
    }

    /// <summary>The longest notes of an offer.</summary>
    public const int MaxNotesLength = 20_000;

    /// <summary>
    /// Adds a note after the offer's notes (a blank line between); the notes written before are never changed. False, and
    /// nothing changed, when the notes would grow beyond <see cref="MaxNotesLength"/>.
    /// </summary>
    public bool AppendNote(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var note = text.Trim();
        var notes = Notes is null ? note : $"{Notes}\n\n{note}";
        if (notes.Length > MaxNotesLength)
        {
            return false;
        }

        Notes = notes;
        return true;
    }

    /// <summary>The longest label of a CV: its name and version.</summary>
    public const int MaxCvLabelLength = 220;

    public void AttachCv(Guid cvVersionId, string name, int versionNo)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var label = string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{name.Trim()} v{versionNo}");
        SentCvVersionId = cvVersionId;
        SentCvLabel = label.Length <= MaxCvLabelLength ? label : label[..MaxCvLabelLength];
    }

    public void ClearCv()
    {
        SentCvVersionId = null;
        SentCvLabel = null;
    }

    public void MarkDeleted(DateTimeOffset at) => DeletedAt ??= at;

    private static string? Clean(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
