using System.Text.Json;
using FluentValidation;
using Jmac.Endpoints;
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

public sealed record SetMasterRequest(Guid CvId);

public sealed record CvSummary(
    Guid Id, string Name, string Language, string TemplateId, bool IsMaster, int CurrentVersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt);

public sealed record CvResponse(
    Guid Id, string Name, string Language, string TemplateId, bool IsMaster, int VersionNo, Guid? VersionId, Guid? SourceOfferId,
    DateTimeOffset UpdatedAt, JsonElement Content);

public sealed record CvVersionSummary(Guid Id, int VersionNo, CvVersionAuthor CreatedBy, string? ChangeNote, DateTimeOffset CreatedAt);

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

internal static class CvEndpoints
{
    public static RouteGroupBuilder MapCvEndpoints(this RouteGroupBuilder api)
    {
        var cvs = api.MapGroup("/cvs").WithTags("CVs").RequireAuthorization();

        cvs.MapGet("/", ListAsync).WithName("ListCvs");
        cvs.MapPost("/", CreateAsync).WithName("CreateCv").Validate<CreateCvRequest>().Idempotent()
            .WithSummary("Creates a CV from CVMaker JSON (also used to import old CVMaker files).");
        cvs.MapGet("/{id:guid}", GetAsync).WithName("GetCv");
        cvs.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateCv").Validate<UpdateCvRequest>().Idempotent()
            .WithSummary("Saves new content as a new version. Send If-Match with the ETag to avoid overwriting newer changes.");
        cvs.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteCv");
        cvs.MapGet("/{id:guid}/versions", ListVersionsAsync).WithName("ListCvVersions");
        cvs.MapGet("/{id:guid}/versions/{versionNo:int}", GetVersionAsync).WithName("GetCvVersion");
        cvs.MapPost("/{id:guid}/versions/{versionNo:int}/restore", RestoreAsync).WithName("RestoreCvVersion");
        cvs.MapPut("/masters/{language}", SetMasterAsync).WithName("SetMasterCv")
            .WithSummary("Makes the CV the main CV for the language (pl or en).");

        return api;
    }

    private static async Task<IResult> ListAsync(CvDbContext db, CancellationToken cancellationToken)
    {
        var documents = await db.Documents.AsNoTracking()
            .OrderByDescending(d => d.IsMaster).ThenByDescending(d => d.UpdatedAt)
            .Select(d => new CvSummary(d.Id, d.Name, d.Language, d.TemplateId, d.IsMaster, d.CurrentVersionNo, d.SourceOfferId, d.UpdatedAt))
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
            await ClearMasterAsync(db, content.Value.Language, cancellationToken);
            document.SetMaster(true);
        }

        await db.SaveChangesAsync(cancellationToken);
        http.Response.SetETag(document.RowVersion);
        return TypedResults.Created($"/api/v1/cvs/{document.Id}", ToResponse(document, version));
    }

    private static async Task<IResult> GetAsync(Guid id, HttpContext http, CvDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        if (document is null)
        {
            return NotFound(id);
        }

        var version = await db.Versions.AsNoTracking().FirstAsync(v => v.Id == document.CurrentVersionId, cancellationToken);
        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(ToResponse(document, version));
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
            return Error.Validation("cv_master_language", "Change the language of a main CV by choosing another main CV first.").ToProblem();
        }

        if (request.Name is not null)
        {
            document.Rename(request.Name);
        }

        var version = document.AddVersion(ids.NewId(), content.Value, CvVersionAuthor.User, request.ChangeNote);
        db.Versions.Add(version);

        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Stale();
        }

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(ToResponse(document, version));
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
            .Select(v => new CvVersionSummary(v.Id, v.VersionNo, v.CreatedBy, v.ChangeNote, v.CreatedAt))
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(versions);
    }

    private static async Task<IResult> GetVersionAsync(Guid id, int versionNo, CvDbContext db, CancellationToken cancellationToken)
    {
        var document = await db.Documents.AsNoTracking().FirstOrDefaultAsync(d => d.Id == id, cancellationToken);
        var version = document is null
            ? null
            : await db.Versions.AsNoTracking().FirstOrDefaultAsync(v => v.CvDocumentId == id && v.VersionNo == versionNo, cancellationToken);
        return version is null ? NotFound(id, versionNo) : TypedResults.Ok(ToResponse(document!, version));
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
            return Error.Validation("cv_master_language", "Change the language of a main CV by choosing another main CV first.").ToProblem();
        }

        var version = document.AddVersion(ids.NewId(), content.Value, CvVersionAuthor.Restore, $"Restored version {versionNo}");
        db.Versions.Add(version);
        await db.SaveChangesAsync(cancellationToken);

        http.Response.SetETag(document.RowVersion);
        return TypedResults.Ok(ToResponse(document, version));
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

        await ClearMasterAsync(db, language, cancellationToken);
        document.SetMaster(true);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.NoContent();
    }

    private static async Task ClearMasterAsync(CvDbContext db, string language, CancellationToken cancellationToken)
    {
        // Two steps keep the filtered unique index satisfied: clear the old master, then set the new one.
        await db.Documents.Where(d => d.IsMaster && d.Language == language)
            .ExecuteUpdateAsync(set => set.SetProperty(d => d.IsMaster, false), cancellationToken);
    }

    private static CvResponse ToResponse(CvDocument document, CvDocumentVersion version) => new(
        document.Id, document.Name, document.Language, document.TemplateId, document.IsMaster, version.VersionNo, version.Id,
        document.SourceOfferId, document.UpdatedAt, JsonDocument.Parse(version.Content).RootElement.Clone());

    private static IResult NotFound(Guid id, int? versionNo = null) =>
        Error.NotFound("cv_not_found", versionNo is null ? $"CV {id} was not found." : $"Version {versionNo} of CV {id} was not found.").ToProblem();

    private static IResult Stale() =>
        Error.PreconditionFailed("precondition_failed", "The CV was changed by someone else. Reload it and try again.").ToProblem();
}
