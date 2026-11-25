using Jmac.Modules.Offers.Domain;
using Jmac.SharedKernel.Urls;

namespace Jmac.Modules.Offers.Features;

/// <summary>Fields shared by create and update requests (validated by <see cref="OfferFieldsValidator{T}"/>).</summary>
public interface IOfferFields
{
    string? Url { get; }

    string Title { get; }

    string Company { get; }

    string? Location { get; }

    WorkMode WorkMode { get; }

    string? ContractTypes { get; }

    string? Seniority { get; }

    decimal? SalaryMin { get; }

    decimal? SalaryMax { get; }

    string? SalaryCurrency { get; }

    SalaryPeriod? SalaryPeriod { get; }

    bool? SalaryIsGross { get; }

    string? DescriptionText { get; }

    string? DescriptionMarkdown { get; }

    string? ApplyUrl { get; }

    string? CvLanguage { get; }

    DateTimeOffset? ExpiresAt { get; }

    string? Notes { get; }

    byte? Rating { get; }
}

public sealed record CreateOfferRequest(
    string? Url,
    string Title,
    string Company,
    string? Location = null,
    WorkMode WorkMode = WorkMode.Unknown,
    string? ContractTypes = null,
    string? Seniority = null,
    decimal? SalaryMin = null,
    decimal? SalaryMax = null,
    string? SalaryCurrency = null,
    SalaryPeriod? SalaryPeriod = null,
    bool? SalaryIsGross = null,
    string? DescriptionText = null,
    string? DescriptionMarkdown = null,
    string? ApplyUrl = null,
    string? CvLanguage = null,
    DateTimeOffset? ExpiresAt = null,
    string? Notes = null,
    byte? Rating = null,
    StageId Stage = StageId.Applied,
    DateTimeOffset? AppliedAt = null,
    ChangeSource Source = ChangeSource.Api,
    Guid? Id = null,
    Guid? CvId = null,
    int? CvVersionNo = null) : IOfferFields;

public sealed record UpdateOfferRequest(
    string? Url,
    string Title,
    string Company,
    string? Location = null,
    WorkMode WorkMode = WorkMode.Unknown,
    string? ContractTypes = null,
    string? Seniority = null,
    decimal? SalaryMin = null,
    decimal? SalaryMax = null,
    string? SalaryCurrency = null,
    SalaryPeriod? SalaryPeriod = null,
    bool? SalaryIsGross = null,
    string? DescriptionText = null,
    string? DescriptionMarkdown = null,
    string? ApplyUrl = null,
    string? CvLanguage = null,
    DateTimeOffset? ExpiresAt = null,
    string? Notes = null,
    byte? Rating = null) : IOfferFields;

/// <summary>A note added after the offer's notes (the desktop app, the MCP server for Claude).</summary>
public sealed record AppendNoteRequest(string Text);

public sealed record ChangeStageRequest(StageId Stage, string? Note = null, ChangeSource Source = ChangeSource.Api);

public sealed record StageResponse(
    StageId Id, string Code, string LabelPl, string LabelEn, string Icon, string Color,
    int SortPriority, bool IsActivePipeline, bool IsTerminal);

public sealed record OfferSummary(
    Guid Id,
    string Title,
    string Company,
    string? Location,
    WorkMode WorkMode,
    OfferSource Source,
    string? SourceUrl,
    StageId Stage,
    DateTimeOffset? AppliedAt,
    decimal? SalaryMin,
    decimal? SalaryMax,
    string? SalaryCurrency,
    SalaryPeriod? SalaryPeriod,
    byte? Rating,
    string? CvLanguage,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record FolderResponse(Guid Id, Guid? ParentId, string Name, FolderKind Kind, int SortOrder);

public sealed record OfferDetails(
    Guid Id,
    OfferSource Source,
    string? SourceUrl,
    string? NormalizedUrl,
    string? SourceExternalId,
    string? ApplyUrl,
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
    StageId Stage,
    DateTimeOffset? AppliedAt,
    string? CvLanguage,
    Guid? SentCvVersionId,
    string? SentCvLabel,
    DateTimeOffset? ExpiresAt,
    string? Notes,
    byte? Rating,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<FolderResponse> Folders);

public sealed record TimelineEntry(Guid Id, StageId? FromStage, StageId ToStage, DateTimeOffset ChangedAt, string? Note, ChangeSource Source);

public sealed record DuplicateCheckResponse(OfferSummary? Exact, IReadOnlyList<SimilarOffer> Similar);

public sealed record SimilarOffer(OfferSummary Offer, double TitleSimilarity);

internal static class OfferMapping
{
    public static OfferData ToData(this IOfferFields fields) => new(
        fields.Title,
        fields.Company,
        fields.Location,
        fields.WorkMode,
        fields.ContractTypes,
        fields.Seniority,
        fields.SalaryMin,
        fields.SalaryMax,
        fields.SalaryCurrency,
        fields.SalaryPeriod,
        fields.SalaryIsGross,
        fields.DescriptionText,
        fields.DescriptionMarkdown,
        fields.ApplyUrl,
        fields.CvLanguage,
        fields.ExpiresAt,
        fields.Notes,
        fields.Rating);

    public static OfferSummary ToSummary(this Offer offer) => new(
        offer.Id, offer.Title, offer.Company, offer.Location, offer.WorkMode, offer.Source, offer.SourceUrl, offer.StageId,
        offer.AppliedAt, offer.SalaryMin, offer.SalaryMax, offer.SalaryCurrency, offer.SalaryPeriod, offer.Rating,
        offer.CvLanguage, offer.CreatedAt, offer.UpdatedAt);

    public static OfferDetails ToDetails(this Offer offer, IEnumerable<OfferFolder> folders) => new(
        offer.Id, offer.Source, offer.SourceUrl, offer.NormalizedUrl, offer.SourceExternalId, offer.ApplyUrl,
        offer.Title, offer.Company, offer.Location, offer.WorkMode, offer.ContractTypes, offer.Seniority,
        offer.SalaryMin, offer.SalaryMax, offer.SalaryCurrency, offer.SalaryPeriod, offer.SalaryIsGross,
        offer.DescriptionText, offer.DescriptionMarkdown, offer.StageId, offer.AppliedAt, offer.CvLanguage,
        offer.SentCvVersionId, offer.SentCvLabel, offer.ExpiresAt, offer.Notes, offer.Rating, offer.CreatedAt, offer.UpdatedAt,
        folders.OrderBy(f => f.SortOrder).Select(f => new FolderResponse(f.Id, f.ParentId, f.Name, f.Kind, f.SortOrder)).ToList());

    public static StageResponse ToResponse(this ApplicationStage stage) => new(
        stage.Id, stage.Code, stage.LabelPl, stage.LabelEn, stage.Icon, stage.Color,
        stage.SortPriority, stage.IsActivePipeline, stage.IsTerminal);
}
