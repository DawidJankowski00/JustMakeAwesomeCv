using Jmac.Endpoints;
using Jmac.Infrastructure.Files;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Urls;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

internal static class OfferEndpoints
{
    public const string DuplicateCode = "offer_duplicate";

    public static RouteGroupBuilder MapOfferEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/stages", GetStagesAsync)
            .WithTags("Offers")
            .WithName("GetStages")
            .WithSummary("Lists recruitment stages with labels, icons and colours.")
            .AllowAnonymous();

        var offers = api.MapGroup("/offers").WithTags("Offers").RequireAuthorization();

        offers.MapGet("/", ListAsync).WithName("ListOffers").WithSummary("Lists offers with filters, sorting and cursor paging.");
        offers.MapGet("/duplicates", FindDuplicatesAsync).WithName("FindDuplicates")
            .WithSummary("Finds offers with the same URL or posting ID and offers with a similar title at the same company.");
        offers.MapPost("/", CreateAsync).WithName("CreateOffer").Validate<CreateOfferRequest>().Idempotent()
            .Produces<OfferDetails>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status409Conflict);
        offers.MapGet("/{id:guid}", GetAsync).WithName("GetOffer").Produces<OfferDetails>().ProducesProblem(StatusCodes.Status404NotFound);
        offers.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateOffer").Validate<UpdateOfferRequest>().Idempotent()
            .Produces<OfferDetails>().ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Replaces the editable fields. Send If-Match with the ETag to avoid overwriting newer changes.")
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        offers.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteOffer").Idempotent()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        offers.MapPost("/{id:guid}/stage", ChangeStageAsync).WithName("ChangeOfferStage").Validate<ChangeStageRequest>().Idempotent()
            .Produces<OfferDetails>().ProducesProblem(StatusCodes.Status404NotFound);
        offers.MapPost("/{id:guid}/notes", AppendNoteAsync).WithName("AppendOfferNote").Validate<AppendNoteRequest>().Idempotent()
            .WithSummary("Adds a note after the offer's notes; the notes written before are never changed.")
            .Produces<OfferDetails>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        offers.MapGet("/{id:guid}/timeline", GetTimelineAsync).WithName("GetOfferTimeline").Produces<List<TimelineEntry>>().ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<Ok<List<StageResponse>>> GetStagesAsync(OffersDbContext db, CancellationToken cancellationToken)
    {
        var stages = await db.Stages.AsNoTracking().ToListAsync(cancellationToken);
        return TypedResults.Ok(stages.OrderBy(s => s.Id).Select(s => s.ToResponse()).ToList());
    }

    private static async Task<Ok<Page<OfferSummary>>> ListAsync(
        OffersDbContext db,
        StageId? stage,
        bool? inProgress,
        OfferSource? source,
        WorkMode? workMode,
        string? q,
        string? sort,
        string? dir,
        string? cursor,
        int? limit,
        CancellationToken cancellationToken)
    {
        var query = db.Offers.AsNoTracking();

        if (stage is not null)
        {
            query = query.Where(o => o.StageId == stage);
        }

        if (inProgress == true)
        {
            var active = ApplicationStage.All.Where(s => s.IsActivePipeline).Select(s => s.Id).ToList();
            query = query.Where(o => active.Contains(o.StageId));
        }

        if (source is not null)
        {
            query = query.Where(o => o.Source == source);
        }

        if (workMode is not null)
        {
            query = query.Where(o => o.WorkMode == workMode);
        }

        if (!string.IsNullOrWhiteSpace(q))
        {
            // Lower case without diacritics on both sides ("lodz" finds "Łódź"); % and _ in the query are literal.
            var pattern = SqlSearch.ContainsPattern(q.Trim());
            query = query.Where(o =>
                EF.Functions.Like(SqlSearch.Fold(o.Title), pattern, SqlSearch.Escape)
                || EF.Functions.Like(SqlSearch.Fold(o.Company), pattern, SqlSearch.Escape)
                || EF.Functions.Like(SqlSearch.Fold(o.SourceUrl), pattern, SqlSearch.Escape)
                || EF.Functions.Like(SqlSearch.Fold(o.DescriptionText), pattern, SqlSearch.Escape)
                || EF.Functions.Like(SqlSearch.Fold(o.Notes), pattern, SqlSearch.Escape));
        }

        var descending = !string.Equals(dir, "asc", StringComparison.OrdinalIgnoreCase);
        var ordered = Order(db, query, sort?.ToLowerInvariant(), descending);

        var offset = PageCursor.DecodeOffset(cursor);
        var take = PageCursor.ClampLimit(limit);
        var rows = await ordered
            .Skip(offset)
            .Take(take + 1)
            .ToListAsync(cancellationToken);

        return TypedResults.Ok(PageCursor.ToPage(rows.Select(o => o.ToSummary()).ToList(), offset, take));
    }

    private static IQueryable<Offer> Order(OffersDbContext db, IQueryable<Offer> query, string? sort, bool descending)
    {
        switch (sort)
        {
            case "stage":
                return OrderByStage(db, query, descending);
            case "title":
                return OrderBy(query, o => o.Title, descending);
            case "company":
                return OrderBy(query, o => o.Company, descending);
            case "applied":
                return OrderBy(query, o => o.AppliedAt, descending);
            case "created":
                return OrderBy(query, o => o.CreatedAt, descending);
            default:
                return OrderBy(query, o => o.UpdatedAt, descending);
        }
    }

    private static IQueryable<Offer> OrderBy<TKey>(
        IQueryable<Offer> query, System.Linq.Expressions.Expression<Func<Offer, TKey>> key, bool descending) =>
        (descending ? query.OrderByDescending(key) : query.OrderBy(key)).ThenBy(o => o.Id);

    private static IQueryable<Offer> OrderByStage(OffersDbContext db, IQueryable<Offer> query, bool descending)
    {
        var joined = query.Join(db.Stages, o => o.StageId, s => s.Id, (o, s) => new { Offer = o, s.SortPriority });
        var ordered = descending ? joined.OrderByDescending(x => x.SortPriority) : joined.OrderBy(x => x.SortPriority);
        return ordered.ThenByDescending(x => x.Offer.UpdatedAt).ThenBy(x => x.Offer.Id).Select(x => x.Offer);
    }

    private static async Task<Ok<DuplicateCheckResponse>> FindDuplicatesAsync(
        DuplicateFinder finder, string? url, string? company, string? title, Guid? excludeId, CancellationToken cancellationToken)
    {
        Offer? exact = null;
        if (OfferUrl.TryParse(url, out var offerUrl))
        {
            exact = await finder.FindExactAsync(offerUrl!, excludeId, cancellationToken);
        }

        IReadOnlyList<SimilarOffer> similar = [];
        if (!string.IsNullOrWhiteSpace(company) && !string.IsNullOrWhiteSpace(title))
        {
            similar = (await finder.FindSimilarAsync(company, title, excludeId, cancellationToken))
                .Where(match => match.Offer.Id != exact?.Id)
                .ToList();
        }

        return TypedResults.Ok(new DuplicateCheckResponse(exact?.ToSummary(), similar));
    }

    private static async Task<IResult> CreateAsync(
        CreateOfferRequest request,
        HttpContext http,
        OffersDbContext db,
        DuplicateFinder finder,
        IFolderTemplateProvider folderTemplate,
        ICvVersions cvVersions,
        ICurrentUser currentUser,
        IIdGenerator ids,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var userId = currentUser.RequiredUserId;
        var url = OfferUrl.TryParse(request.Url, out var parsedUrl) ? parsedUrl : null;

        if (url is not null && await finder.FindExactAsync(url, excludeId: null, cancellationToken) is { } existing)
        {
            return DuplicateError(existing).ToProblem();
        }

        var id = request.Id ?? ids.NewId();
        if (request.Id is not null && await db.Offers.IgnoreQueryFilters().AnyAsync(o => o.UserId == userId && o.Id == id, cancellationToken))
        {
            return Error.Conflict("offer_id_taken", "An offer with this ID already exists.").ToProblem();
        }

        var now = time.GetUtcNow();
        var (offer, history) = Offer.Create(
            id, userId, request.Url, url, request.ToData(), request.Stage, request.AppliedAt, request.Source, ids.NewId(), now);
        if (request.CvId is { } cvId)
        {
            var version = await OfferCvEndpoints.FindAsync(cvVersions, cvId, request.CvVersionNo, cancellationToken);
            if (!version.IsSuccess)
            {
                return version.Error.ToProblem();
            }

            offer.AttachCv(version.Value.VersionId, version.Value.Name, version.Value.VersionNo);
        }

        db.Offers.Add(offer);
        db.StageHistory.Add(history);

        var folders = (await folderTemplate.GetFolderTemplateAsync(cancellationToken))
            .Select((name, index) => new OfferFolder(ids.NewId(), userId, offer.Id, parentId: null, name, OfferFolder.KindFromName(name), index))
            .ToList();
        db.Folders.AddRange(folders);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            // Either a concurrent request saved the same posting between the check and the insert, or the
            // client-generated ID is already used (possibly by another user, whose row RLS hides).
            var winner = url is null ? null : await finder.FindExactAsync(url, excludeId: null, cancellationToken);
            return winner is null
                ? Error.Conflict("offer_id_taken", "An offer with this ID already exists.").ToProblem()
                : DuplicateError(winner).ToProblem();
        }

        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Created($"/api/v1/offers/{offer.Id}", offer.ToDetails(folders));
    }

    private static async Task<IResult> GetAsync(Guid id, HttpContext http, OffersDbContext db, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return NotFound(id).ToProblem();
        }

        var folders = await db.Folders.AsNoTracking().Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Ok(offer.ToDetails(folders));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, UpdateOfferRequest request, HttpContext http, OffersDbContext db, DuplicateFinder finder, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return NotFound(id).ToProblem();
        }

        if (CheckPrecondition(http, db, offer) is { } precondition)
        {
            return precondition.ToProblem();
        }

        var url = OfferUrl.TryParse(request.Url, out var parsedUrl) ? parsedUrl : null;
        if (url is not null && url.Normalized != offer.NormalizedUrl
            && await finder.FindExactAsync(url, excludeId: id, cancellationToken) is { } existing)
        {
            return DuplicateError(existing).ToProblem();
        }

        offer.SetUrl(request.Url, url);
        offer.Update(request.ToData());

        if (await SaveAsync(db, cancellationToken) is { } error)
        {
            return error.ToProblem();
        }

        var folders = await db.Folders.AsNoTracking().Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Ok(offer.ToDetails(folders));
    }

    private static async Task<IResult> ChangeStageAsync(
        Guid id,
        ChangeStageRequest request,
        HttpContext http,
        OffersDbContext db,
        IIdGenerator ids,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return NotFound(id).ToProblem();
        }

        if (CheckPrecondition(http, db, offer) is { } precondition)
        {
            return precondition.ToProblem();
        }

        var history = offer.ChangeStage(request.Stage, request.Note, request.Source, ids.NewId(), time.GetUtcNow());
        if (history is not null)
        {
            db.StageHistory.Add(history);
            if (await SaveAsync(db, cancellationToken) is { } error)
            {
                return error.ToProblem();
            }
        }

        var folders = await db.Folders.AsNoTracking().Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Ok(offer.ToDetails(folders));
    }

    private static async Task<IResult> AppendNoteAsync(
        Guid id, AppendNoteRequest request, HttpContext http, OffersDbContext db, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return NotFound(id).ToProblem();
        }

        if (CheckPrecondition(http, db, offer) is { } precondition)
        {
            return precondition.ToProblem();
        }

        if (!offer.AppendNote(request.Text))
        {
            return Error.Conflict("notes_full", $"The offer's notes would be longer than {Offer.MaxNotesLength} characters.").ToProblem();
        }

        if (await SaveAsync(db, cancellationToken) is { } error)
        {
            return error.ToProblem();
        }

        var folders = await db.Folders.AsNoTracking().Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Ok(offer.ToDetails(folders));
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, HttpContext http, OffersDbContext db, IFileStorage storage, TimeProvider time, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return NotFound(id).ToProblem();
        }

        if (CheckPrecondition(http, db, offer) is { } precondition)
        {
            return precondition.ToProblem();
        }

        var now = time.GetUtcNow();
        offer.MarkDeleted(now);
        foreach (var folder in await db.Folders.Where(f => f.OfferId == id).ToListAsync(cancellationToken))
        {
            folder.MarkDeleted(now);
        }

        var files = await db.Files.Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        foreach (var file in files)
        {
            file.MarkDeleted(now);
        }

        foreach (var reminder in await db.Reminders.Where(r => r.OfferId == id).ToListAsync(cancellationToken))
        {
            reminder.MarkDeleted(now);
        }

        if (await SaveAsync(db, cancellationToken) is { } error)
        {
            return error.ToProblem();
        }

        await FileEndpoints.DeleteBlobsAsync(storage, files, cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> GetTimelineAsync(Guid id, OffersDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == id, cancellationToken))
        {
            return NotFound(id).ToProblem();
        }

        var entries = await db.StageHistory.AsNoTracking()
            .Where(h => h.OfferId == id)
            .OrderBy(h => h.ChangedAt)
            .Select(h => new TimelineEntry(h.Id, h.FromStageId, h.ToStageId, h.ChangedAt, h.Note, h.Source))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(entries);
    }

    internal static Error? CheckPrecondition(HttpContext http, OffersDbContext db, Offer offer)
    {
        if (http.Request.GetIfMatchRowVersion() is not { } expected)
        {
            return null;
        }

        if (expected != offer.RowVersion)
        {
            return Error.PreconditionFailed("precondition_failed", "The offer was changed by someone else. Reload it and try again.");
        }

        db.Entry(offer).Property(o => o.RowVersion).OriginalValue = expected;
        return null;
    }

    internal static async Task<Error?> SaveAsync(OffersDbContext db, CancellationToken cancellationToken)
    {
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return null;
        }
        catch (DbUpdateConcurrencyException)
        {
            return Error.PreconditionFailed("precondition_failed", "The offer was changed by someone else. Reload it and try again.");
        }
        catch (DbUpdateException exception) when (IsUniqueViolation(exception))
        {
            return Error.Conflict(DuplicateCode, "Another offer already uses this URL or posting ID.");
        }
    }

    internal static Error NotFound(Guid id) => Error.NotFound("offer_not_found", $"Offer {id} was not found.");

    private static Error DuplicateError(Offer existing) => Error.Conflict(
        DuplicateCode,
        "This offer is already saved.",
        new Dictionary<string, object?> { ["existingOfferId"] = existing.Id, ["stage"] = existing.StageId });

    private static bool IsUniqueViolation(DbUpdateException exception) =>
        Jmac.Infrastructure.Persistence.DbErrors.IsUniqueViolation(exception.InnerException);
}
