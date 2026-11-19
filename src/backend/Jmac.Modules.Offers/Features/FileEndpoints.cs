using System.Buffers;
using FluentValidation;
using Jmac.Endpoints;
using Jmac.Infrastructure.Files;
using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

public sealed record RequestUploadRequest(Guid FolderId, string FileName, long SizeBytes, string Sha256, ChangeSource Source = ChangeSource.Api);

public sealed record UploadUrlResponse(Guid FileId, Uri UploadUrl, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string> RequiredHeaders);

public sealed record DownloadUrlResponse(Uri Url, DateTimeOffset ExpiresAt);

public sealed record UpdateFileRequest(string? FileName, Guid? FolderId);

public sealed record FileResponse(
    Guid Id, Guid OfferId, Guid FolderId, string FileName, string ContentType, long SizeBytes, string Sha256,
    FileStatus Status, DateTimeOffset? UploadedAt, ChangeSource UploadedFrom);

/// <summary>
/// File names become file names in the desktop app's working folder: no path separators, reserved
/// characters, control characters or relative path segments, and only allowed extensions.
/// </summary>
public sealed class FileNameValidator : AbstractValidator<string>
{
    private static readonly SearchValues<char> Invalid = SearchValues.Create("<>:\"/\\|?*");

    public FileNameValidator()
    {
        RuleFor(name => name).NotEmpty().MaximumLength(255)
            .Must(name => name.AsSpan().IndexOfAny(Invalid) < 0 && !name.Any(char.IsControl))
            .WithMessage("The file name cannot contain < > : \" / \\ | ? * or control characters.")
            .Must(name => name.Trim().Trim('.').Length > 0 && !name.EndsWith(' ') && !name.EndsWith('.'))
            .WithMessage("The file name cannot be made of dots or end with a dot or space.")
            .Must(name => FileRules.ContentTypeFor(name) is not null)
            .WithMessage("Allowed file types: PDF, DOCX, ZIP, PNG, JPG, TXT, MD, EML.");
    }
}

public sealed class RequestUploadRequestValidator : AbstractValidator<RequestUploadRequest>
{
    public RequestUploadRequestValidator()
    {
        RuleFor(r => r.FileName).SetValidator(new FileNameValidator());
        RuleFor(r => r.SizeBytes).InclusiveBetween(1, FileRules.MaxSizeBytes).WithMessage("Files must be between 1 byte and 25 MB.");
        RuleFor(r => r.Sha256).NotEmpty().Matches("^[0-9a-fA-F]{64}$").WithMessage("Expected a hex-encoded SHA-256 hash.");
        RuleFor(r => r.Source).IsInEnum();
    }
}

public sealed class UpdateFileRequestValidator : AbstractValidator<UpdateFileRequest>
{
    public UpdateFileRequestValidator()
    {
        RuleFor(r => r).Must(r => r.FileName is not null || r.FolderId is not null).WithMessage("Nothing to change.");
        RuleFor(r => r.FileName!).SetValidator(new FileNameValidator()).When(r => r.FileName is not null);
    }
}

internal static class FileEndpoints
{
    public static RouteGroupBuilder MapFileEndpoints(this RouteGroupBuilder api)
    {
        var offerFiles = api.MapGroup("/offers/{offerId:guid}/files").WithTags("Offer files").RequireAuthorization();
        offerFiles.MapGet("/", ListAsync).WithName("ListOfferFiles").Produces<List<FileResponse>>().ProducesProblem(StatusCodes.Status404NotFound);
        offerFiles.MapPost("/upload-url", RequestUploadAsync).WithName("RequestFileUpload").Validate<RequestUploadRequest>().Idempotent()
            .Produces<UploadUrlResponse>().ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Registers a file and returns a 5-minute URL for uploading it directly to storage.");

        var files = api.MapGroup("/files").WithTags("Offer files").RequireAuthorization();
        files.MapPost("/{id:guid}/confirm", ConfirmAsync).WithName("ConfirmFileUpload").Produces<FileResponse>().ProducesProblem(StatusCodes.Status404NotFound)
            .WithSummary("Verifies the uploaded content (size and file signature) and makes the file available.");
        files.MapGet("/{id:guid}/download-url", GetDownloadUrlAsync).WithName("GetFileDownloadUrl").Produces<DownloadUrlResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        files.MapPut("/{id:guid}", UpdateAsync).WithName("UpdateFile").Validate<UpdateFileRequest>().Idempotent()
            .Produces<FileResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        files.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteFile").Idempotent()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> ListAsync(Guid offerId, OffersDbContext db, CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == offerId, cancellationToken))
        {
            return OfferEndpoints.NotFound(offerId).ToProblem();
        }

        var files = await db.Files.AsNoTracking()
            .Where(f => f.OfferId == offerId && f.Status == FileStatus.Available)
            .OrderBy(f => f.FileName)
            .ToListAsync(cancellationToken);
        return TypedResults.Ok(files.Select(ToResponse).ToList());
    }

    private static async Task<IResult> RequestUploadAsync(
        Guid offerId,
        RequestUploadRequest request,
        OffersDbContext db,
        IFileStorage storage,
        ICurrentUser currentUser,
        IIdGenerator ids,
        CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == offerId, cancellationToken))
        {
            return OfferEndpoints.NotFound(offerId).ToProblem();
        }

        if (!await db.Folders.AnyAsync(f => f.Id == request.FolderId && f.OfferId == offerId, cancellationToken))
        {
            return Error.Validation("folder_invalid", "The folder does not belong to this offer.").ToProblem();
        }

        var contentType = FileRules.ContentTypeFor(request.FileName)!;
        var file = new OfferFile(
            ids.NewId(), currentUser.RequiredUserId, offerId, request.FolderId, request.FileName, contentType,
            request.SizeBytes, Convert.FromHexString(request.Sha256), request.Source);
        db.Files.Add(file);
        await db.SaveChangesAsync(cancellationToken);

        var url = await storage.GetUploadUrlAsync(file.BlobKey, contentType, cancellationToken);
        return TypedResults.Ok(new UploadUrlResponse(
            file.Id,
            url.Url,
            url.ExpiresAt,
            new Dictionary<string, string>(StringComparer.Ordinal) { ["x-ms-blob-type"] = "BlockBlob", ["Content-Type"] = contentType }));
    }

    private static async Task<IResult> ConfirmAsync(
        Guid id, OffersDbContext db, IFileStorage storage, TimeProvider time, CancellationToken cancellationToken)
    {
        var file = await db.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (file is null)
        {
            return FileNotFound(id);
        }

        if (file.Status == FileStatus.Available)
        {
            return TypedResults.Ok(ToResponse(file));
        }

        var stored = await storage.GetAsync(file.BlobKey, cancellationToken);
        if (stored is null)
        {
            return Error.Validation("file_not_uploaded", "The file content has not been uploaded yet.").ToProblem();
        }

        // The size is checked first: reading a range of an empty blob fails in Blob Storage.
        if (stored.SizeBytes != file.SizeBytes
            || !FileRules.MatchesSignature(file.FileName, await storage.ReadHeaderAsync(file.BlobKey, FileRules.HeaderLength, cancellationToken)))
        {
            await storage.DeleteAsync(file.BlobKey, cancellationToken);
            file.MarkDeleted(time.GetUtcNow());
            await db.SaveChangesAsync(cancellationToken);
            return Error.Validation("file_content_invalid", "The uploaded content does not match the declared size or file type.").ToProblem();
        }

        file.MarkAvailable(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(file));
    }

    private static async Task<IResult> GetDownloadUrlAsync(Guid id, OffersDbContext db, IFileStorage storage, CancellationToken cancellationToken)
    {
        var file = await db.Files.AsNoTracking().FirstOrDefaultAsync(f => f.Id == id && f.Status == FileStatus.Available, cancellationToken);
        if (file is null)
        {
            return FileNotFound(id);
        }

        var url = await storage.GetDownloadUrlAsync(file.BlobKey, file.FileName, cancellationToken);
        return TypedResults.Ok(new DownloadUrlResponse(url.Url, url.ExpiresAt));
    }

    private static async Task<IResult> UpdateAsync(Guid id, UpdateFileRequest request, OffersDbContext db, CancellationToken cancellationToken)
    {
        var file = await db.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (file is null)
        {
            return FileNotFound(id);
        }

        if (request.FolderId is { } folderId)
        {
            if (!await db.Folders.AnyAsync(f => f.Id == folderId && f.OfferId == file.OfferId, cancellationToken))
            {
                return Error.Validation("folder_invalid", "The folder does not belong to this offer.").ToProblem();
            }

            file.MoveTo(folderId);
        }

        if (request.FileName is not null)
        {
            if (!string.Equals(Path.GetExtension(request.FileName), Path.GetExtension(file.FileName), StringComparison.OrdinalIgnoreCase))
            {
                return Error.Validation("file_extension_changed", "Renaming cannot change the file type.").ToProblem();
            }

            file.Rename(request.FileName);
        }

        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(ToResponse(file));
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, OffersDbContext db, IFileStorage storage, TimeProvider time, CancellationToken cancellationToken)
    {
        var file = await db.Files.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (file is null)
        {
            return FileNotFound(id);
        }

        file.MarkDeleted(time.GetUtcNow());
        await db.SaveChangesAsync(cancellationToken);

        // Blob soft delete (7 days, configured on the storage account) keeps the content recoverable.
        await storage.DeleteAsync(file.BlobKey, cancellationToken);
        return TypedResults.NoContent();
    }

    /// <summary>
    /// Deletes the content of deleted files. Storage soft delete (7 days) keeps it recoverable; a failure
    /// here only leaves an orphaned blob, so it never fails the request.
    /// </summary>
    internal static async Task DeleteBlobsAsync(IFileStorage storage, IEnumerable<OfferFile> files, CancellationToken cancellationToken)
    {
        foreach (var file in files)
        {
            try
            {
                await storage.DeleteAsync(file.BlobKey, CancellationToken.None);
            }
            catch (Azure.RequestFailedException)
            {
                // Best effort; see summary.
            }

            cancellationToken.ThrowIfCancellationRequested();
        }
    }

    internal static FileResponse ToResponse(OfferFile f) => new(
        f.Id, f.OfferId, f.FolderId, f.FileName, f.ContentType, f.SizeBytes, Convert.ToHexStringLower(f.Sha256),
        f.Status, f.UploadedAt, f.UploadedFrom);

    private static IResult FileNotFound(Guid id) => Error.NotFound("file_not_found", $"File {id} was not found.").ToProblem();
}
