using System.Security.Cryptography;
using FluentValidation;
using Jmac.Endpoints;
using Jmac.Infrastructure.Files;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Files;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>The CV an offer goes with; no <see cref="CvId"/>: none. Without <see cref="VersionNo"/>: its current version.</summary>
public sealed record SetOfferCvRequest(Guid? CvId, int? VersionNo = null);

/// <summary>An offer and the saved CV version it goes with.</summary>
public sealed record OfferCvUse(Guid OfferId, string Title, string Company, Guid CvId, int VersionNo);

public sealed class SetOfferCvRequestValidator : AbstractValidator<SetOfferCvRequest>
{
    public SetOfferCvRequestValidator()
    {
        RuleFor(r => r.VersionNo).GreaterThan(0).When(r => r.VersionNo is not null);
        RuleFor(r => r.VersionNo).Null().When(r => r.CvId is null).WithMessage("A version needs its CV.");
    }
}

/// <summary>The saved CV version an offer goes with, and its PDF in the offer's CV folder.</summary>
internal static class OfferCvEndpoints
{
    private const string FolderName = "CV";

    public static RouteGroupBuilder MapOfferCvEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/offers/cv-uses", ListUsesAsync).WithName("ListOfferCvUses").WithTags("Offers").RequireAuthorization()
            .WithSummary("Lists the offers that go with a saved CV, with the CV and its version; CVs deleted since are left out.");

        var cv = api.MapGroup("/offers/{id:guid}/cv").WithTags("Offers").RequireAuthorization();
        cv.MapPut("/", SetAsync).WithName("SetOfferCv").Validate<SetOfferCvRequest>().Idempotent()
            .WithSummary("Sets or clears the CV version the offer goes with. Send If-Match with the ETag to avoid overwriting newer changes.")
            .Produces<OfferDetails>().ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status412PreconditionFailed);
        cv.MapPost("/pdf", AddPdfAsync).WithName("AddOfferCvPdf")
            .WithSummary("Puts the PDF of the offer's CV version into its CV folder (once: the same PDF is not added again).")
            .Produces<FileResponse>().ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity).ProducesProblem(StatusCodes.Status503ServiceUnavailable);
        return api;
    }

    /// <summary>The version a request names, or the error to answer with.</summary>
    internal static async Task<Result<CvVersionInfo>> FindAsync(ICvVersions versions, Guid cvId, int? versionNo, CancellationToken cancellationToken) =>
        await versions.FindAsync(cvId, versionNo, cancellationToken) is { } found
            ? Result<CvVersionInfo>.Success(found)
            : Error.Validation("cv_version_invalid", "The CV version does not exist.");

    private static async Task<Ok<List<OfferCvUse>>> ListUsesAsync(OffersDbContext db, ICvVersions versions, CancellationToken cancellationToken)
    {
        var offers = await db.Offers.AsNoTracking()
            .Where(o => o.SentCvVersionId != null)
            .OrderByDescending(o => o.UpdatedAt)
            .Select(o => new { o.Id, o.Title, o.Company, VersionId = o.SentCvVersionId!.Value })
            .ToListAsync(cancellationToken);
        var found = (await versions.FindAllAsync([.. offers.Select(o => o.VersionId).Distinct()], cancellationToken)).ToDictionary(v => v.VersionId);
        return TypedResults.Ok(offers
            .Where(o => found.ContainsKey(o.VersionId))
            .Select(o => new OfferCvUse(o.Id, o.Title, o.Company, found[o.VersionId].CvId, found[o.VersionId].VersionNo))
            .ToList());
    }

    private static async Task<IResult> SetAsync(
        Guid id, SetOfferCvRequest request, HttpContext http, OffersDbContext db, ICvVersions versions, CancellationToken cancellationToken)
    {
        var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return OfferEndpoints.NotFound(id).ToProblem();
        }

        if (OfferEndpoints.CheckPrecondition(http, db, offer) is { } precondition)
        {
            return precondition.ToProblem();
        }

        if (request.CvId is { } cvId)
        {
            var version = await FindAsync(versions, cvId, request.VersionNo, cancellationToken);
            if (!version.IsSuccess)
            {
                return version.Error.ToProblem();
            }

            offer.AttachCv(version.Value.VersionId, version.Value.Name, version.Value.VersionNo);
        }
        else
        {
            offer.ClearCv();
        }

        if (await OfferEndpoints.SaveAsync(db, cancellationToken) is { } error)
        {
            return error.ToProblem();
        }

        var folders = await db.Folders.AsNoTracking().Where(f => f.OfferId == id).ToListAsync(cancellationToken);
        http.Response.SetETag(offer.RowVersion);
        return TypedResults.Ok(offer.ToDetails(folders));
    }

    private static async Task<IResult> AddPdfAsync(
        Guid id,
        OffersDbContext db,
        ICvVersions versions,
        IFileStorage storage,
        ICurrentUser currentUser,
        IIdGenerator ids,
        TimeProvider time,
        CancellationToken cancellationToken)
    {
        var offer = await db.Offers.AsNoTracking().FirstOrDefaultAsync(o => o.Id == id, cancellationToken);
        if (offer is null)
        {
            return OfferEndpoints.NotFound(id).ToProblem();
        }

        if (offer.SentCvVersionId is not { } versionId)
        {
            return Error.Conflict("offer_without_cv", "No CV is chosen for this offer.").ToProblem();
        }

        // Printed before the write lock is taken: it can take seconds.
        var pdf = await versions.GetPdfAsync(versionId, cancellationToken);
        if (pdf is not { } printed)
        {
            return Error.Conflict("cv_version_gone", "The chosen CV was deleted. Choose another one.").ToProblem();
        }

        if (!printed.IsSuccess)
        {
            return printed.Error.ToProblem();
        }

        var strategy = db.Database.CreateExecutionStrategy();
        return await strategy.ExecuteAsync(() => AddFileAsync(db, storage, currentUser.RequiredUserId, offer, printed.Value, ids, time, cancellationToken));
    }

    /// <summary>In one transaction (it holds the write lock from its start), so two requests at once add one file.</summary>
    private static async Task<IResult> AddFileAsync(
        OffersDbContext db, IFileStorage storage, Guid userId, Offer offer, byte[] pdf, IIdGenerator ids, TimeProvider time, CancellationToken cancellationToken)
    {
        db.ChangeTracker.Clear();
        await using var transaction = await db.Database.BeginTransactionAsync(cancellationToken);
        var hash = SHA256.HashData(pdf);
        var folder = await db.Folders
            .Where(f => f.OfferId == offer.Id && f.Kind == FolderKind.Cv && f.ParentId == null)
            .OrderBy(f => f.SortOrder)
            .FirstOrDefaultAsync(cancellationToken);
        if (folder is null)
        {
            var last = await db.Folders.Where(f => f.OfferId == offer.Id).MaxAsync(f => (int?)f.SortOrder, cancellationToken);
            folder = new OfferFolder(ids.NewId(), userId, offer.Id, parentId: null, FolderName, FolderKind.Cv, (last ?? -1) + 1);
            db.Folders.Add(folder);
        }

        var files = await db.Files.Where(f => f.OfferId == offer.Id && f.FolderId == folder.Id && f.Status == FileStatus.Available).ToListAsync(cancellationToken);
        if (files.Find(f => f.Sha256.AsSpan().SequenceEqual(hash)) is { } existing)
        {
            return TypedResults.Ok(FileEndpoints.ToResponse(existing));
        }

        var name = OfferCvFileName.For(offer.SentCvLabel ?? FolderName, [.. files.Select(f => f.FileName)]);
        var file = new OfferFile(ids.NewId(), userId, offer.Id, folder.Id, name, "application/pdf", pdf.Length, hash, ChangeSource.Api);
        file.MarkAvailable(time.GetUtcNow());
        db.Files.Add(file);
        await storage.PutAsync(file.BlobKey, pdf, file.ContentType, cancellationToken);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        }
        catch
        {
            // Without its row the content would stay behind unreachable.
            await FileEndpoints.DeleteBlobsAsync(storage, [file], CancellationToken.None);
            throw;
        }

        return TypedResults.Ok(FileEndpoints.ToResponse(file));
    }
}

/// <summary>The file name of a CV's PDF in an offer's folder: the CV's label as the API's file name rules allow it.</summary>
internal static class OfferCvFileName
{
    private const string Extension = ".pdf";

    /// <summary>Leaves room for the number of a name that is taken.</summary>
    private const int MaxLength = FileRules.MaxFileNameLength - 10;

    public static string For(string label, IReadOnlyCollection<string> taken)
    {
        var characters = label.Select(c => char.IsControl(c) || FileRules.InvalidNameCharacters.Contains(c) ? '-' : c).ToArray();
        var name = new string(characters).Trim().Trim('.').Trim();
        if (name.Length == 0)
        {
            name = "CV";
        }

        if (name.Length > MaxLength - Extension.Length)
        {
            name = name[..(MaxLength - Extension.Length)].TrimEnd();
        }

        var candidate = name + Extension;
        var number = 1;
        while (taken.Contains(candidate, StringComparer.OrdinalIgnoreCase))
        {
            number++;
            candidate = $"{name} ({number}){Extension}";
        }

        return candidate;
    }
}
