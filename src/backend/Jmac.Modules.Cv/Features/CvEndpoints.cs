using System.Text.Json;
using FluentValidation;
using Jmac.Endpoints;
using Jmac.Infrastructure.Files;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Cv.Features;

public sealed record CreateCvRequest(string Name, JsonElement Content, bool IsMaster = false, Guid? SourceOfferId = null, CvVersionAuthor Author = CvVersionAuthor.User);

public sealed record UpdateCvRequest(string? Name, JsonElement Content, string? ChangeNote = null);

/// <summary>Changes of chosen places of a CV, applied in their order: all of them, or none. ChangeNote: what changed, for the version history; by default the places.</summary>
public sealed record EditCvRequest(IReadOnlyList<CvEdit> Edits, string? ChangeNote = null);

/// <summary>
/// The CV after the edits, every change that was made, and the places that now name technologies the profile does not have
/// (saved all the same: the user is told). Their positions are those of the CV after the edits.
/// </summary>
public sealed record EditCvResponse(CvResponse Cv, IReadOnlyList<CvChange> Changes, IReadOnlyList<CvTechnologyWarning> Warnings);

public sealed record SetMasterRequest(Guid CvId);

/// <summary>A CV in the list. GeneratedByAi: it began as an AI proposal (its first version); later edits by the user do not change that.</summary>
public sealed record CvSummary(
    Guid Id, string Name, string Language, string TemplateId, bool IsMaster, int CurrentVersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt,
    bool GeneratedByAi, DateTimeOffset CreatedAt);

/// <summary>A CV with the content of one version. GeneratedByAi, CreatedAt, CanUndo and CanRedo describe the CV, not the version.</summary>
public sealed record CvResponse(
    Guid Id, string Name, string Language, string TemplateId, bool IsMaster, int VersionNo, Guid? VersionId, Guid? SourceOfferId,
    DateTimeOffset UpdatedAt, JsonElement Content, bool GeneratedByAi, DateTimeOffset CreatedAt, bool CanUndo, bool CanRedo);

/// <summary>A version in the history. StandsForVersionNo: the earlier version an undo or a redo brought back; null for a change of its own.</summary>
public sealed record CvVersionSummary(Guid Id, int VersionNo, CvVersionAuthor CreatedBy, string? ChangeNote, DateTimeOffset CreatedAt, int? StandsForVersionNo);

/// <summary>A short-lived link to the PDF of a CV version.</summary>
public sealed record CvPdfResponse(Uri Url, DateTimeOffset ExpiresAt);

public sealed class CreateCvRequestValidator : AbstractValidator<CreateCvRequest>
{
    public CreateCvRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200);
        RuleFor(r => r.Author).IsInEnum();
    }
}

public sealed class UpdateCvRequestValidator : AbstractValidator<UpdateCvRequest>
{
    public UpdateCvRequestValidator()
    {
        RuleFor(r => r.Name).NotEmpty().MaximumLength(200).When(r => r.Name is not null);
        RuleFor(r => r.ChangeNote).MaximumLength(500);
    }
}

public sealed class EditCvRequestValidator : AbstractValidator<EditCvRequest>
{
    public const int MaxEdits = 50;

    public EditCvRequestValidator()
    {
        RuleFor(r => r.Edits).NotEmpty();
        RuleFor(r => r.Edits.Count).LessThanOrEqualTo(MaxEdits).When(r => r.Edits is not null).OverridePropertyName(nameof(EditCvRequest.Edits));
        RuleForEach(r => r.Edits).NotNull().ChildRules(edit =>
        {
            edit.RuleFor(e => e.Op).IsInEnum();
            edit.RuleFor(e => e.Place).NotEmpty().MaximumLength(100);
        });
        RuleFor(r => r.ChangeNote).MaximumLength(500);
    }
}

internal static class CvEndpoints
{
    public static RouteGroupBuilder MapCvEndpoints(this RouteGroupBuilder api)
    {
        var cvs = api.MapGroup("/cvs").WithTags("CVs").RequireAuthorization();

        cvs.MapGet("/", ListAsync).WithName("ListCvs").Produces<List<CvSummary>>()
            .WithSummary("Lists the CVs, main ones first. Filters: generatedByAi (true: only CVs that began as an AI proposal, false: only the others) and sourceOfferId (only CVs made for that offer).");
        cvs.MapPost("/", CreateAsync).WithName("CreateCv").Validate<CreateCvRequest>().Idempotent()
            .Produces<CvResponse>(StatusCodes.Status201Created)
            .WithSummary("Creates a CV from CVMaker JSON (also used to import old CVMaker files).");
        cvs.MapGet("/{id:guid}", GetAsync).WithName("GetCv").Produces<CvResponse>().Produces(StatusCodes.Status304NotModified).ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Returns the CV with its current content. With If-None-Match and the ETag of the CV the client has: 304 while it is still the current one.");
        cvs.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateCv").Validate<UpdateCvRequest>().Idempotent()
            .Produces<CvResponse>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .WithSummary("Saves new content as a new version. Send If-Match with the ETag to avoid overwriting newer changes.");
        cvs.MapPost("/{id:guid}/edits", EditAsync).WithName("EditCv").Validate<EditCvRequest>().Idempotent()
            .Produces<EditCvResponse>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed).ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .WithSummary("Changes chosen places of a CV for the connected assistant and saves one new version, or nothing when an edit does not fit. Needs If-Match with the ETag of the CV the edits were made for.");
        cvs.MapPost("/{id:guid}/undo", UndoAsync).WithName("UndoCv").Idempotent()
            .Produces<CvResponse>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .WithSummary("Takes back the last change of the CV, as a new version; again: the change before it, back to the first version. Needs If-Match with the ETag of the CV the user sees.");
        cvs.MapPost("/{id:guid}/redo", RedoAsync).WithName("RedoCv").Idempotent()
            .Produces<CvResponse>().ProducesProblem(StatusCodes.Status400BadRequest).ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict).ProducesProblem(StatusCodes.Status412PreconditionFailed)
            .WithSummary("Makes the change taken back last again, as a new version. A new change ends the steps forward. Needs If-Match with the ETag of the CV the user sees.");
        cvs.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteCv").Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);
        cvs.MapGet("/{id:guid}/versions", ListVersionsAsync).WithName("ListCvVersions").Produces<List<CvVersionSummary>>().ProducesProblem(StatusCodes.Status404NotFound);
        cvs.MapGet("/{id:guid}/versions/{versionNo:int}", GetVersionAsync).WithName("GetCvVersion").Produces<CvResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        cvs.MapGet("/{id:guid}/versions/{versionNo:int}/warnings", WarningsAsync).WithName("GetCvVersionWarnings")
            .Produces<List<CvTechnologyWarning>>().ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("The places where the version named technologies that neither the version before it nor the profile as it is now has. Nothing for the first version.");
        cvs.MapPost("/{id:guid}/versions/{versionNo:int}/restore", RestoreAsync).WithName("RestoreCvVersion")
            .Produces<CvResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        cvs.MapPost("/{id:guid}/versions/{versionNo:int}/pdf", PdfAsync).WithName("GetCvVersionPdf")
            .Produces<CvPdfResponse>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity).ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .WithSummary("Prints the version to PDF on the server, with the same templates as the preview, and returns a short-lived download link. The PDF is kept: later requests for the same version reuse it.");
        cvs.MapPut("/masters/{language}", SetMasterAsync).WithName("SetMasterCv")
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .WithSummary("Makes the CV the main CV for the language (pl or en).");

        return api;
    }

    private static async Task<IResult> ListAsync(CvDbContext db, CancellationToken cancellationToken, bool? generatedByAi = null, Guid? sourceOfferId = null)
    {
        var generated = GeneratedByAi(db);
        var query = db.Documents.AsNoTracking();
        if (sourceOfferId is not null)
        {
            query = query.Where(d => d.SourceOfferId == sourceOfferId);
        }

        if (generatedByAi is not null)
        {
            query = query.Where(d => generated.Any(v => v.CvDocumentId == d.Id) == generatedByAi);
        }

        var documents = await query
            .OrderByDescending(d => d.IsMaster).ThenByDescending(d => d.UpdatedAt)
            .Select(d => new CvSummary(
                d.Id, d.Name, d.Language, d.TemplateId, d.IsMaster, d.CurrentVersionNo, d.SourceOfferId, d.UpdatedAt,
                generated.Any(v => v.CvDocumentId == d.Id), d.CreatedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(documents);
    }

    private static async Task<IResult> CreateAsync(
        CreateCvRequest request, HttpContext http, CvDbContext db, ICurrentUser currentUser, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var content = CvContent.Parse(request.Content);
        if (!content.IsSuccess)
        {
            return content.Error.ToProblem();
        }

        var document = new CvDocument(ids.NewId(), currentUser.RequiredUserId, request.Name, content.Value.Language, content.Value.TemplateId, request.SourceOfferId);
        var version = document.AddVersion(ids.NewId(), content.Value, request.Author, changeNote: null);
        db.Documents.Add(document);
        db.Versions.Add(version);

        if (request.IsMaster)
        {
            if (await MakeMasterAsync(db, document, cancellationToken) is { } error)
            {
                return error.ToProblem();
            }
        }
        else
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Created($"/api/v1/cvs/{document.Id}", ToResponse(document, version, request.Author == CvVersionAuthor.Ai, CvSteps.None));
    }

    private static async Task<IResult> GetAsync(Guid id, HttpContext http, CvDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        http.Response.SetETag(document.RowVersion);
        if (http.Request.HasIfNoneMatch(document.RowVersion))
        {
            return TypedResults.StatusCode(StatusCodes.Status304NotModified);
        }

        var version = await db.Versions.AsNoTracking().FirstAsync(v => v.Id == document.CurrentVersionId, cancellationToken);
        return TypedResults.Ok(await ToResponseAsync(db, document, version, cancellationToken));
    }

    private static async Task<IResult> UpdateAsync(
        Guid id, UpdateCvRequest request, HttpContext http, CvDbContext db, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        if (http.Request.GetIfMatchRowVersion() is { } expected)
        {
            if (expected != document.RowVersion)
            {
                return Stale();
            }

            db.Entry(document).Property(d => d.RowVersion).OriginalValue = expected;
        }

        var content = CvContent.Parse(request.Content);
        if (!content.IsSuccess)
        {
            return content.Error.ToProblem();
        }

        if (content.Value.Language != document.Language && document.IsMaster)
        {
            return MainCvLanguage();
        }

        if (request.Name is not null)
        {
            document.Rename(request.Name);
        }

        var (version, conflict) = await SaveVersionAsync(db, document, ids, content.Value, CvVersionAuthor.User, request.ChangeNote, cancellationToken);
        if (conflict is not null)
        {
            return conflict;
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(await ToResponseAsync(db, document, version!, cancellationToken));
    }

    private static async Task<IResult> EditAsync(
        Guid id, EditCvRequest request, HttpContext http, CvDbContext db, CvWarnings warnings, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        // The edits name positions and texts of the CV the caller read: without its ETag they could hit another one.
        if (RequireCurrent(http, db, document) is { } refused)
        {
            return refused;
        }

        var current = await db.Versions.AsNoTracking().FirstAsync(v => v.Id == document.CurrentVersionId, cancellationToken);
        var edited = CvEdits.Apply(current.Content, request.Edits);
        if (!edited.IsSuccess)
        {
            return edited.Error.ToProblem();
        }

        var content = CvContent.Parse(edited.Value.Content);
        if (!content.IsSuccess)
        {
            return content.Error.ToProblem();
        }

        if (content.Value.Language != document.Language && document.IsMaster)
        {
            return MainCvLanguage();
        }

        var changes = edited.Value.Changes;
        var outsideProfile = await warnings.OfChangeAsync(current.Content, content.Value.Json, cancellationToken);
        var (version, conflict) = await SaveVersionAsync(db, document, ids, content.Value, CvVersionAuthor.Ai, Note(request.ChangeNote, changes), cancellationToken);
        if (conflict is not null)
        {
            return conflict;
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(new EditCvResponse(await ToResponseAsync(db, document, version!, cancellationToken), changes, outsideProfile));
    }

    private static Task<IResult> UndoAsync(Guid id, HttpContext http, CvDbContext db, IIdGenerator ids, CancellationToken cancellationToken) =>
        StepAsync(id, http, db, ids, CvHistory.UndoTargetAsync, "Undo", Error.Conflict("cv_nothing_to_undo", "This is the first version of the CV: there is no change to take back."), cancellationToken);

    private static Task<IResult> RedoAsync(Guid id, HttpContext http, CvDbContext db, IIdGenerator ids, CancellationToken cancellationToken) =>
        StepAsync(id, http, db, ids, CvHistory.RedoTargetAsync, "Redo", Error.Conflict("cv_nothing_to_redo", "There is no change that was taken back last."), cancellationToken);

    /// <summary>Goes to the version the step leads to, by a new version with its content: nothing leaves the history.</summary>
    private static async Task<IResult> StepAsync(
        Guid id, HttpContext http, CvDbContext db, IIdGenerator ids,
        Func<CvDbContext, CvDocumentVersion, CancellationToken, Task<CvDocumentVersion?>> findTarget, string step, Error nothing, CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        // Without the ETag, a step could take back a change the user has not seen.
        if (RequireCurrent(http, db, document) is { } refused)
        {
            return refused;
        }

        var current = await db.Versions.AsNoTracking().FirstAsync(v => v.Id == document.CurrentVersionId, cancellationToken);
        if (await findTarget(db, current, cancellationToken) is not { } target)
        {
            return nothing.ToProblem();
        }

        var content = CvContent.Parse(JsonDocument.Parse(target.Content).RootElement);
        if (!content.IsSuccess)
        {
            return content.Error.ToProblem();
        }

        if (content.Value.Language != document.Language && document.IsMaster)
        {
            return MainCvLanguage();
        }

        var (version, conflict) = await SaveVersionAsync(
            db, document, ids, content.Value, CvVersionAuthor.Restore, $"{step}: version {target.VersionNo}", cancellationToken, standsFor: target.VersionNo);
        if (conflict is not null)
        {
            return conflict;
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(await ToResponseAsync(db, document, version!, cancellationToken));
    }

    /// <summary>
    /// Adds a new version and saves it. Two saves of the same CV at once can fail either on the document's row version
    /// or on the unique index of the version number; either way the caller is told to reload (412).
    /// </summary>
    private static async Task<(CvDocumentVersion? Version, IResult? Conflict)> SaveVersionAsync(
        CvDbContext db, CvDocument document, IIdGenerator ids, CvContent content, CvVersionAuthor author, string? changeNote,
        CancellationToken cancellationToken, int? standsFor = null)
    {
        var version = document.AddVersion(ids.NewId(), content, author, changeNote, standsFor);
        db.Versions.Add(version);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            return (version, null);
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException || DbErrors.IsUniqueViolation(exception.InnerException))
        {
            return (null, Stale());
        }
    }

    /// <summary>The refusal when the request does not name the CV as it is now; the save checks it again.</summary>
    private static IResult? RequireCurrent(HttpContext http, CvDbContext db, CvDocument document)
    {
        if (http.Request.GetIfMatchRowVersion() is not { } expected)
        {
            return Error.Validation("cv_if_match_required", "Send If-Match with the ETag of the CV the change is made for.").ToProblem();
        }

        if (expected != document.RowVersion)
        {
            return Stale();
        }

        db.Entry(document).Property(d => d.RowVersion).OriginalValue = expected;
        return null;
    }

    /// <summary>The caller's note, else the places that changed; never the texts.</summary>
    private static string Note(string? note, IReadOnlyList<CvChange> changes)
    {
        const int maxLength = 500;
        var text = string.IsNullOrWhiteSpace(note) ? string.Join(", ", changes.Select(c => c.Place).Distinct(StringComparer.Ordinal)) : note;
        return text.Length <= maxLength ? text : $"{text[..(maxLength - 1)]}…";
    }

    private static async Task<IResult> DeleteAsync(Guid id, CvDbContext db, TimeProvider time, CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        document.MarkDeleted(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task<IResult> ListVersionsAsync(Guid id, CvDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Documents.AnyAsync(d => d.Id == id, cancellationToken))
        {
            return NotFound(id);
        }

        var versions = await db.Versions.AsNoTracking()
            .Where(v => v.CvDocumentId == id)
            .OrderByDescending(v => v.VersionNo)
            .Select(v => new CvVersionSummary(v.Id, v.VersionNo, v.CreatedBy, v.ChangeNote, v.CreatedAt, v.StandsForVersionNo))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(versions);
    }

    private static async Task<IResult> GetVersionAsync(Guid id, int versionNo, CvDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        var version = document is null
            ? null
            : await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.CvDocumentId == id && v.VersionNo == versionNo, cancellationToken);
        return version is null
            ? NotFound(id, versionNo)
            : TypedResults.Ok(await ToResponseAsync(db, document!, version, cancellationToken));
    }

    private static async Task<IResult> WarningsAsync(Guid id, int versionNo, CvDbContext db, CvWarnings warnings, CancellationToken cancellationToken)
    {
        // Through the document too: the versions of a deleted CV are gone for its user.
        var contents = await db.Documents.AnyAsync(d => d.Id == id, cancellationToken)
            ? await db.Versions.AsNoTracking()
                .Where(v => v.CvDocumentId == id && (v.VersionNo == versionNo || v.VersionNo == versionNo - 1))
                .ToDictionaryAsync(v => v.VersionNo, v => v.Content, cancellationToken)
            : [];
        if (!contents.TryGetValue(versionNo, out var content))
        {
            return NotFound(id, versionNo);
        }

        return TypedResults.Ok(contents.TryGetValue(versionNo - 1, out var before) ? await warnings.OfChangeAsync(before, content, cancellationToken) : []);
    }

    private static async Task<IResult> PdfAsync(
        Guid id, int versionNo, CvDbContext db, CvPdfs pdfs, IFileStorage storage, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        var version = document is null
            ? null
            : await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.CvDocumentId == id && v.VersionNo == versionNo, cancellationToken);
        if (version is null)
        {
            return NotFound(id, versionNo);
        }

        var key = await pdfs.GetOrPrintAsync(version, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error.ToProblem();
        }

        var link = await storage.GetDownloadUrlAsync(key.Value, $"{document!.Name.Trim()} v{versionNo}.pdf", cancellationToken);
        return TypedResults.Ok(new CvPdfResponse(link.Url, link.ExpiresAt));
    }

    private static async Task<IResult> RestoreAsync(
        Guid id, int versionNo, HttpContext http, CvDbContext db, IIdGenerator ids, CancellationToken cancellationToken)
    {
        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        var old = document is null
            ? null
            : await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.CvDocumentId == id && v.VersionNo == versionNo, cancellationToken);
        if (old is null)
        {
            return NotFound(id, versionNo);
        }

        var content = CvContent.Parse(JsonDocument.Parse(old.Content).RootElement);
        if (!content.IsSuccess)
        {
            return content.Error.ToProblem();
        }

        if (content.Value.Language != document!.Language && document.IsMaster)
        {
            return MainCvLanguage();
        }

        var (version, conflict) = await SaveVersionAsync(db, document, ids, content.Value, CvVersionAuthor.Restore, $"Restored version {versionNo}", cancellationToken);
        if (conflict is not null)
        {
            return conflict;
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(await ToResponseAsync(db, document, version!, cancellationToken));
    }

    private static async Task<IResult> SetMasterAsync(string language, SetMasterRequest request, CvDbContext db, CancellationToken cancellationToken)
    {
        language = language.ToLowerInvariant();
        if (language is not ("pl" or "en"))
        {
            return Error.Validation("cv_language_invalid", "Supported languages: pl, en.").ToProblem();
        }

        var document = await db.Documents.FirstOrDefaultAsync(d => d.Id == request.CvId, cancellationToken);
        if (document is null)
        {
            return NotFound(request.CvId);
        }

        if (document.Language != language)
        {
            return Error.Validation("cv_master_language", $"The CV is in '{document.Language}', not '{language}'.").ToProblem();
        }

        return await MakeMasterAsync(db, document, cancellationToken) is { } error ? error.ToProblem() : TypedResults.NoContent();
    }

    /// <summary>
    /// Makes the document the main CV of its language. Clearing the previous main CV and saving the new one
    /// run in one transaction (the filtered unique index allows one main CV per language); a concurrent switch
    /// that wins the race results in 409.
    /// </summary>
    private static async Task<Error?> MakeMasterAsync(CvDbContext db, CvDocument document, CancellationToken cancellationToken)
    {
        var strategy = db.Database.CreateExecutionStrategy();
        try
        {
            await strategy.ExecuteAsync(async () =>
            {
                // Two saves: the previous main CVs are cleared (with new row versions) before the new one is set,
                // so the filtered unique index never sees two main CVs.
                await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
                var previous = await db.Documents
                    .Where(d => d.IsMaster && d.Language == document.Language && d.Id != document.Id)
                    .ToListAsync(cancellationToken);
                foreach (var other in previous)
                {
                    other.SetMaster(false);
                }

                await db.SaveChangesAsync(cancellationToken);
                document.SetMaster(true);
                await db.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            });
            return null;
        }
        catch (DbUpdateException exception) when (exception is DbUpdateConcurrencyException
            || DbErrors.IsUniqueViolation(exception.InnerException))
        {
            return Error.Conflict("cv_master_conflict", "Another main CV was set at the same time. Reload and try again.");
        }
    }

    /// <summary>
    /// First versions written by the AI. The first version never changes, so it tells how the CV began whatever happened later.
    /// </summary>
    private static IQueryable<CvDocumentVersion> GeneratedByAi(CvDbContext db) =>
        db.Versions.Where(v => v.VersionNo == 1 && v.CreatedBy == CvVersionAuthor.Ai);

    private static Task<bool> IsGeneratedAsync(CvDbContext db, Guid id, CancellationToken cancellationToken) =>
        GeneratedByAi(db).AnyAsync(v => v.CvDocumentId == id, cancellationToken);

    private static async Task<CvResponse> ToResponseAsync(CvDbContext db, CvDocument document, CvDocumentVersion version, CancellationToken cancellationToken)
    {
        // An old version is shown with the steps of the CV as it is now.
        var current = version.Id == document.CurrentVersionId
            ? version
            : await db.Versions.AsNoTracking().FirstAsync(v => v.Id == document.CurrentVersionId, cancellationToken);
        return ToResponse(
            document, version, await IsGeneratedAsync(db, document.Id, cancellationToken), await CvHistory.StepsAsync(db, current, cancellationToken));
    }

    private static CvResponse ToResponse(CvDocument document, CvDocumentVersion version, bool generatedByAi, CvSteps steps) => new(
        document.Id, document.Name, document.Language, document.TemplateId, document.IsMaster, version.VersionNo, version.Id,
        document.SourceOfferId, document.UpdatedAt, JsonDocument.Parse(version.Content).RootElement.Clone(), generatedByAi, document.CreatedAt, steps.CanUndo, steps.CanRedo);

    private static IResult NotFound(Guid id, int? versionNo = null) =>
        Error.NotFound("cv_not_found", versionNo is null ? $"CV {id} was not found." : $"Version {versionNo} of CV {id} was not found.").ToProblem();

    private static IResult MainCvLanguage() =>
        Error.Validation("cv_master_language", "Change the language of a main CV by choosing another main CV first.").ToProblem();

    private static IResult Stale() =>
        Error.PreconditionFailed("precondition_failed", "The CV was changed by someone else. Reload it and try again.").ToProblem();
}
