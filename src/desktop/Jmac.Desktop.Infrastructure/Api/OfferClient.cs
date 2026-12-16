using System.Globalization;
using System.Net;
using System.Text.Json;
using Jmac.Desktop.Core.Offers;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record StageDto(StageId Id, string Code, string LabelPl, string LabelEn, string Icon, string Color, int SortPriority, bool IsActivePipeline, bool IsTerminal);

public sealed record PageDto<T>(IReadOnlyList<T> Items, string? NextCursor);

/// <summary>The API's offer details (the fields the app uses).</summary>
public sealed record OfferDetailsDto(
    Guid Id,
    OfferSource Source,
    string? SourceUrl,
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
    string? DescriptionText,
    StageId Stage,
    DateTimeOffset? AppliedAt,
    string? CvLanguage,
    DateTimeOffset? ExpiresAt,
    string? Notes,
    byte? Rating,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt,
    string? SentCvLabel = null)
{
    public OfferDetail ToDetail(string? eTag) => new(
        new OfferSummary(
            Id, Title, Company, Location, WorkMode, Source, SourceUrl, Stage, AppliedAt,
            SalaryMin, SalaryMax, SalaryCurrency, SalaryPeriod, Rating, CvLanguage, CreatedAt, UpdatedAt),
        ContractTypes, Seniority, DescriptionText, ApplyUrl, ExpiresAt, Notes, eTag, SentCvLabel);
}

/// <summary>The API request to save a new offer; the source tells the history it came from the desktop app.</summary>
public sealed record CreateOfferDto(string? Url, string Title, string Company, string? Location, WorkMode WorkMode, string? DescriptionText, StageId Stage, string Source = "Desktop", Guid? Id = null, DateTimeOffset? AppliedAt = null);

public sealed record AppendNoteDto(string Text);

public sealed record SetOfferCvDto(Guid? CvId, int? VersionNo);

public sealed record ReminderDto(Guid Id, Guid OfferId, DateTimeOffset DueAt, string Text, DateTimeOffset? DoneAt)
{
    public Reminder ToReminder() => new(Id, OfferId, DueAt, Text, DoneAt);
}

public sealed record CreateReminderDto(DateTimeOffset DueAt, string Text, Guid Id, string Source = "Desktop");

public sealed record TimelineEntryDto(StageId? FromStage, StageId ToStage, DateTimeOffset ChangedAt, string? Note);

public sealed record ChangeStageDto(StageId Stage, string? Note = null, string Source = "Desktop");

/// <summary>The offer endpoints of the API.</summary>
public interface IOffersApi
{
    [Get("/api/v1/stages")]
    Task<List<StageDto>> GetStagesAsync(CancellationToken cancellationToken);

    [Get("/api/v1/offers")]
    Task<PageDto<OfferSummary>> GetOffersAsync(string? cursor, int limit, CancellationToken cancellationToken);

    [Get("/api/v1/offers/{id}")]
    Task<IApiResponse<OfferDetailsDto>> GetOfferAsync(Guid id, CancellationToken cancellationToken);

    [Get("/api/v1/offers/{id}/timeline")]
    Task<List<TimelineEntryDto>> GetTimelineAsync(Guid id, CancellationToken cancellationToken);

    [Post("/api/v1/offers/{id}/stage")]
    Task<IApiResponse<OfferDetailsDto>> ChangeStageAsync(Guid id, [Body] ChangeStageDto request, [Header("If-Match")] string eTag, CancellationToken cancellationToken);

    [Put("/api/v1/offers/{id}/cv")]
    Task<IApiResponse<OfferDetailsDto>> SetCvAsync(Guid id, [Body] SetOfferCvDto request, [Header("If-Match")] string eTag, CancellationToken cancellationToken);

    [Post("/api/v1/offers/{id}/notes")]
    Task<IApiResponse<OfferDetailsDto>> AppendNoteAsync(Guid id, [Body] AppendNoteDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/offers/{offerId}/reminders")]
    Task<IApiResponse<ReminderDto>> CreateReminderAsync(Guid offerId, [Body] CreateReminderDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/reminders/{id}/done")]
    Task<IApiResponse<ReminderDto>> CompleteReminderAsync(Guid id, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/offers")]
    Task<IApiResponse<OfferDetailsDto>> CreateAsync([Body] CreateOfferDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Get("/api/v1/offers/duplicates")]
    Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken);
}

/// <summary>
/// The printing of an offer's CV: a client of its own without retries, because a PDF that cannot be made now must not hold
/// up the sync that asked for it, nor count as a failure of the offers API.
/// </summary>
public interface IOfferCvPdfApi
{
    [Post("/api/v1/offers/{id}/cv/pdf")]
    Task<IApiResponse<FileDto>> AddAsync(Guid id, CancellationToken cancellationToken);
}

/// <summary>Offers through the API, with the API's answers turned into the app's cases.</summary>
internal sealed class OfferClient(IOffersApi api, IOfferCvPdfApi pdfs) : IOfferClient, IOfferHistory
{
    /// <summary>The API's largest page.</summary>
    private const int PageSize = 200;

    /// <summary>200 000 offers: far beyond one person's applications, a stop for a broken cursor.</summary>
    internal const int MaxPages = 1000;

    public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) =>
        Call<IReadOnlyList<Stage>>(async () =>
            [.. (await api.GetStagesAsync(cancellationToken)).Select(s => new Stage(s.Id, s.LabelPl, s.LabelEn, s.Color, s.SortPriority, s.IsActivePipeline, s.IsTerminal))],
            cancellationToken);

    public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) =>
        Call<IReadOnlyList<OfferSummary>>(async () =>
        {
            // Stops at the last page, and on an empty or repeated cursor (a cursor must move forward).
            var offers = new List<OfferSummary>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            string? cursor = null;
            for (var page = 0; page < MaxPages; page++)
            {
                var result = await api.GetOffersAsync(cursor, PageSize, cancellationToken);
                offers.AddRange(result.Items);
                if (string.IsNullOrEmpty(result.NextCursor) || !seen.Add(result.NextCursor))
                {
                    break;
                }

                cursor = result.NextCursor;
            }

            return offers;
        }, cancellationToken);

    public Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken) =>
        Call(async () => Detail(await api.GetOfferAsync(id, cancellationToken), cancellationToken), cancellationToken);

    public Task<IReadOnlyList<StageChange>> GetHistoryAsync(Guid id, CancellationToken cancellationToken) =>
        Call<IReadOnlyList<StageChange>>(async () =>
            [.. (await api.GetTimelineAsync(id, cancellationToken)).Select(e => new StageChange(e.FromStage, e.ToStage, e.ChangedAt, e.Note))],
            cancellationToken);

    public Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken)
    {
        // Never "*": a change without the version it is based on could overwrite a newer one.
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return Call(async () => Detail(await api.ChangeStageAsync(id, new ChangeStageDto(stage), eTag, cancellationToken), cancellationToken), cancellationToken);
    }

    public Task<OfferDetail> SetCvAsync(Guid id, OfferCv? cv, string eTag, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(eTag);
        return Call(async () => Detail(
            await api.SetCvAsync(id, new SetOfferCvDto(cv?.CvId, cv?.VersionNo), eTag, cancellationToken), cancellationToken), cancellationToken);
    }

    public Task AddCvPdfAsync(Guid id, CancellationToken cancellationToken) =>
        Call(
            async () =>
            {
                using var response = await pdfs.AddAsync(id, cancellationToken);
                if (response.IsSuccessful)
                {
                    return true;
                }

                if (response.StatusCode == HttpStatusCode.NotFound)
                {
                    throw new OfferNotFoundException();
                }

                throw response.Error is { } error
                    ? ApiFailures.Classify(error, cancellationToken) ?? error
                    : new InvalidOperationException($"The API answered {(int?)response.StatusCode} without content.");
            },
            cancellationToken);

    public Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(note);
        return Call(async () => Detail(
            await api.AppendNoteAsync(id, new AppendNoteDto(note), idempotencyKey.ToString("D", CultureInfo.InvariantCulture), cancellationToken),
            cancellationToken), cancellationToken);
    }

    public Task<Reminder> CreateReminderAsync(Reminder reminder, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(reminder);
        return Call(async () => ReminderOf(
            await api.CreateReminderAsync(reminder.OfferId, new CreateReminderDto(reminder.DueAt, reminder.Text, reminder.Id), idempotencyKey.ToString("D", CultureInfo.InvariantCulture), cancellationToken),
            cancellationToken), cancellationToken);
    }

    public Task<Reminder> CompleteReminderAsync(Guid reminderId, Guid idempotencyKey, CancellationToken cancellationToken) =>
        Call(async () => ReminderOf(
            await api.CompleteReminderAsync(reminderId, idempotencyKey.ToString("D", CultureInfo.InvariantCulture), cancellationToken),
            cancellationToken), cancellationToken);

    public Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var request = new CreateOfferDto(offer.Url, offer.Title, offer.Company, offer.Location, offer.WorkMode, offer.DescriptionText, offer.Stage, Id: offer.Id, AppliedAt: offer.AppliedAt);
        return Call(async () => Detail(
            await api.CreateAsync(request, idempotencyKey.ToString("D", CultureInfo.InvariantCulture), cancellationToken),
            cancellationToken), cancellationToken);
    }

    public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
        Call(() => api.FindDuplicatesAsync(url, company, title, cancellationToken), cancellationToken);

    /// <summary>The offer from a successful answer (with its ETag), or the app's exception for a refused one.</summary>
    private static OfferDetail Detail(IApiResponse<OfferDetailsDto> response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessful && response.Content is { } offer)
        {
            return offer.ToDetail(response.Headers.ETag?.Tag);
        }

        throw response.StatusCode switch
        {
            HttpStatusCode.NotFound => new OfferNotFoundException(),
            HttpStatusCode.PreconditionFailed => new OfferChangedException(),
            HttpStatusCode.Conflict when ExistingOfferId((response.Error as ApiException)?.Content) is { } existing => new DuplicateOfferException(existing),
            _ => response.Error is { } error
                ? ApiFailures.Classify(error, cancellationToken) ?? error
                : new InvalidOperationException($"The API answered {(int?)response.StatusCode} without content."),
        };
    }

    /// <summary>The reminder from a successful answer, or the app's exception for a refused one (404: the reminder or its offer is gone).</summary>
    private static Reminder ReminderOf(IApiResponse<ReminderDto> response, CancellationToken cancellationToken)
    {
        if (response.IsSuccessful && response.Content is { } reminder)
        {
            return reminder.ToReminder();
        }

        if (response.StatusCode == HttpStatusCode.NotFound)
        {
            throw new OfferNotFoundException();
        }

        throw response.Error is { } error
            ? ApiFailures.Classify(error, cancellationToken) ?? error
            : new InvalidOperationException($"The API answered {(int?)response.StatusCode} without content.");
    }

    /// <summary>The saved offer named by an "offer_duplicate" problem.</summary>
    private static Guid? ExistingOfferId(string? problem)
    {
        if (ApiFailures.ProblemCode(problem) != "offer_duplicate")
        {
            return null;
        }

        using var json = JsonDocument.Parse(problem!);
        return json.RootElement.TryGetProperty("existingOfferId", out var id) && id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var existing)
            ? existing
            : null;
    }

    private static async Task<T> Call<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}
