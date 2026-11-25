using System.Globalization;

namespace Jmac.Desktop.Core.Offers;

// The names match the API's JSON (enums as strings).
public enum StageId
{
    Saved = 1,
    Applied = 2,
    HrContact = 3,
    RecruitmentTask = 4,
    TechnicalInterview = 5,
    FinalStage = 6,
    JobOffer = 7,
    Rejected = 8,
    Withdrawn = 9,
}

public enum WorkMode
{
    Unknown = 0,
    Remote = 1,
    Hybrid = 2,
    OnSite = 3,
}

public enum OfferSource
{
    Other = 0,
    Manual = 1,
    JustJoinIt = 2,
    TheProtocol = 3,
    Olx = 4,
    PracaPl = 5,
    LinkedIn = 6,
}

public enum SalaryPeriod
{
    Month = 1,
    Hour = 2,
    Day = 3,
    Year = 4,
}

/// <summary>A recruitment stage with its labels and colour (from the API, the same everywhere).</summary>
public sealed record Stage(StageId Id, string LabelPl, string LabelEn, string Color, int SortPriority, bool IsActivePipeline, bool IsTerminal)
{
    public string Label(CultureInfo culture)
    {
        ArgumentNullException.ThrowIfNull(culture);
        return culture.TwoLetterISOLanguageName == "pl" ? LabelPl : LabelEn;
    }
}

/// <summary>An offer as the list shows it.</summary>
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

/// <summary>The saved CV version an offer goes with; <see cref="Label"/> is how the API names it ("Backend CV v3").</summary>
public sealed record OfferCv(Guid CvId, int VersionNo, string Label);

/// <summary>
/// The whole offer. <see cref="ETag"/> is the version a change is based on (null when read from the local copy);
/// <see cref="CvLabel"/> names the CV the offer goes with, if one was chosen.
/// </summary>
public sealed record OfferDetail(
    OfferSummary Summary,
    string? ContractTypes,
    string? Seniority,
    string? DescriptionText,
    string? ApplyUrl,
    DateTimeOffset? ExpiresAt,
    string? Notes,
    string? ETag,
    string? CvLabel = null);

/// <summary>A new offer typed by the user; <see cref="Id"/> is set when it was created on this computer first.</summary>
public sealed record NewOffer(
    string? Url,
    string Title,
    string Company,
    string? Location,
    WorkMode WorkMode,
    string? DescriptionText,
    StageId Stage,
    Guid? Id = null,
    DateTimeOffset? AppliedAt = null);

/// <summary>Offers already saved that look like the one being added.</summary>
public sealed record DuplicateCheck(OfferSummary? Exact, IReadOnlyList<SimilarOffer> Similar)
{
    public static DuplicateCheck None { get; } = new(null, []);

    public bool Any => Exact is not null || Similar.Count > 0;
}

public sealed record SimilarOffer(OfferSummary Offer, double TitleSimilarity);

/// <summary>The offer was saved before (the same posting); <see cref="ExistingOfferId"/> is the saved one.</summary>
public sealed class DuplicateOfferException(Guid existingOfferId) : Exception("This offer is already saved.")
{
    public Guid ExistingOfferId { get; } = existingOfferId;
}

/// <summary>The offer changed elsewhere since it was read; reload it before changing it again.</summary>
public sealed class OfferChangedException() : Exception("The offer was changed elsewhere.");

/// <summary>The offer no longer exists (deleted on another device).</summary>
public sealed class OfferNotFoundException() : Exception("The offer no longer exists.");

/// <summary>The local copy of the offers on this computer: what the app shows, also offline.</summary>
public interface IOfferStore
{
    Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken);

    /// <summary>The offer with its version (ETag) as last known from the server, or null.</summary>
    Task<OfferDetail?> GetOfferAsync(Guid id, CancellationToken cancellationToken);

    Task SaveStagesAsync(IReadOnlyList<Stage> stages, CancellationToken cancellationToken);

    /// <summary>Saves the offer with its version (null for one created here and not sent yet).</summary>
    Task SaveAsync(OfferDetail offer, CancellationToken cancellationToken);

    Task RemoveAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Removes every offer and stage (another account signs in, or the user signs out).</summary>
    Task ClearAsync(CancellationToken cancellationToken);
}

/// <summary>The offers in the API (the signed-in user's).</summary>
/// <remarks>
/// Every call may throw <see cref="Users.ApiUnavailableException"/>, <see cref="Users.SessionExpiredException"/> or
/// <see cref="Users.ApiRejectedException"/>; nothing of the HTTP client leaks out.
/// </remarks>
public interface IOfferClient
{
    Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken);

    /// <summary>All offers, page by page.</summary>
    Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken);

    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Changes the stage of the version the offer was read in; there is no change without a version.</summary>
    /// <exception cref="OfferChangedException">The offer changed since <paramref name="eTag"/>.</exception>
    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken);

    /// <summary>Sets the CV the version of the offer goes with, or clears it (null).</summary>
    /// <exception cref="OfferChangedException">The offer changed since <paramref name="eTag"/>.</exception>
    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task<OfferDetail> SetCvAsync(Guid id, OfferCv? cv, string eTag, CancellationToken cancellationToken);

    /// <summary>Puts the PDF of the offer's CV into its CV folder on the server (once; printing can take seconds).</summary>
    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task AddCvPdfAsync(Guid id, CancellationToken cancellationToken);

    /// <summary>Adds a note after the offer's notes (the notes written before are never changed).</summary>
    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Saves a reminder of the offer with its own ID (made here, maybe offline).</summary>
    /// <exception cref="OfferNotFoundException">The offer no longer exists.</exception>
    Task<Reminder> CreateReminderAsync(Reminder reminder, Guid idempotencyKey, CancellationToken cancellationToken);

    /// <summary>Marks a reminder done.</summary>
    /// <exception cref="OfferNotFoundException">The reminder (or its offer) no longer exists.</exception>
    Task<Reminder> CompleteReminderAsync(Guid reminderId, Guid idempotencyKey, CancellationToken cancellationToken);

    /// <exception cref="DuplicateOfferException">The same posting is already saved.</exception>
    Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken);

    Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken);
}
