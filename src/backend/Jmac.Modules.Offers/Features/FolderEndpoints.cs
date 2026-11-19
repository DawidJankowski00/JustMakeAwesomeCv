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
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

public sealed record CreateFolderRequest(string Name, Guid? ParentId = null, FolderKind Kind = FolderKind.Custom, Guid? Id = null);

public sealed record RenameFolderRequest(string Name);

public sealed class CreateFolderRequestValidator : AbstractValidator<CreateFolderRequest>
{
    public CreateFolderRequestValidator()
    {
        RuleFor(r => r.Name).SetValidator(new FolderNameValidator());
        RuleFor(r => r.Kind).IsInEnum();
        RuleFor(r => r.Id).Must(id => id!.Value.Version == 7).When(r => r.Id is not null)
            .WithMessage("Client-generated IDs must be UUID version 7.");
    }
}

public sealed class RenameFolderRequestValidator : AbstractValidator<RenameFolderRequest>
{
    public RenameFolderRequestValidator() => RuleFor(r => r.Name).SetValidator(new FolderNameValidator());
}

/// <summary>Folder names become directory names in the desktop app's working folder.</summary>
public sealed class FolderNameValidator : AbstractValidator<string>
{
    private static readonly SearchValues<char> Invalid = SearchValues.Create("<>:\"/\\|?*");

    public FolderNameValidator()
    {
        RuleFor(name => name).NotEmpty().MaximumLength(120)
            .Must(name => name.AsSpan().IndexOfAny(Invalid) < 0 && !name.Any(char.IsControl))
            .WithMessage("Folder names cannot contain < > : \" / \\ | ? * or control characters.")
            .Must(name => name.Trim() is not ("." or ".."))
            .WithMessage("Folder names cannot be '.' or '..'.");
    }
}

internal static class FolderEndpoints
{
    public static RouteGroupBuilder MapFolderEndpoints(this RouteGroupBuilder api)
    {
        var offers = api.MapGroup("/offers/{offerId:guid}/folders").WithTags("Offer files").RequireAuthorization();
        offers.MapPost("/", CreateAsync).WithName("CreateFolder").Validate<CreateFolderRequest>().Idempotent()
            .Produces<FolderResponse>(StatusCodes.Status201Created).ProducesProblem(StatusCodes.Status404NotFound).ProducesProblem(StatusCodes.Status409Conflict);

        var folders = api.MapGroup("/folders").WithTags("Offer files").RequireAuthorization();
        folders.MapPut("/{id:guid}", RenameAsync).WithName("RenameFolder").Validate<RenameFolderRequest>().Idempotent()
            .Produces<FolderResponse>().ProducesProblem(StatusCodes.Status404NotFound);
        folders.MapDelete("/{id:guid}", DeleteAsync).WithName("DeleteFolder").Idempotent()
            .Produces(StatusCodes.Status204NoContent).ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }

    private static async Task<IResult> CreateAsync(
        Guid offerId,
        CreateFolderRequest request,
        OffersDbContext db,
        ICurrentUser currentUser,
        IIdGenerator ids,
        CancellationToken cancellationToken)
    {
        if (!await db.Offers.AnyAsync(o => o.Id == offerId, cancellationToken))
        {
            return OfferEndpoints.NotFound(offerId).ToProblem();
        }

        if (request.ParentId is { } parentId
            && !await db.Folders.AnyAsync(f => f.Id == parentId && f.OfferId == offerId, cancellationToken))
        {
            return Error.Validation("folder_parent_invalid", "The parent folder does not belong to this offer.").ToProblem();
        }

        var sortOrder = await db.Folders.Where(f => f.OfferId == offerId).Select(f => (int?)f.SortOrder).MaxAsync(cancellationToken) ?? -1;
        var folder = new OfferFolder(
            request.Id ?? ids.NewId(), currentUser.RequiredUserId, offerId, request.ParentId, request.Name, request.Kind, sortOrder + 1);
        db.Folders.Add(folder);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException exception) when (exception.InnerException is SqlException { Number: 2601 or 2627 })
        {
            return Error.Conflict("folder_id_taken", "A folder with this ID already exists.").ToProblem();
        }

        return TypedResults.Created(
            $"/api/v1/offers/{offerId}",
            new FolderResponse(folder.Id, folder.ParentId, folder.Name, folder.Kind, folder.SortOrder));
    }

    private static async Task<IResult> RenameAsync(Guid id, RenameFolderRequest request, OffersDbContext db, CancellationToken cancellationToken)
    {
        var folder = await db.Folders.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (folder is null)
        {
            return FolderNotFound(id).ToProblem();
        }

        folder.Rename(request.Name);
        await db.SaveChangesAsync(cancellationToken);
        return TypedResults.Ok(new FolderResponse(folder.Id, folder.ParentId, folder.Name, folder.Kind, folder.SortOrder));
    }

    private static async Task<IResult> DeleteAsync(
        Guid id, OffersDbContext db, IFileStorage storage, TimeProvider time, CancellationToken cancellationToken)
    {
        var folder = await db.Folders.FirstOrDefaultAsync(f => f.Id == id, cancellationToken);
        if (folder is null)
        {
            return FolderNotFound(id).ToProblem();
        }

        var now = time.GetUtcNow();
        var all = await db.Folders.Where(f => f.OfferId == folder.OfferId).ToListAsync(cancellationToken);
        var deleted = Descendants(folder, all).ToList();
        foreach (var descendant in deleted)
        {
            descendant.MarkDeleted(now);
        }

        var deletedIds = deleted.Select(f => f.Id).ToList();
        var files = await db.Files.Where(f => deletedIds.Contains(f.FolderId)).ToListAsync(cancellationToken);
        foreach (var file in files)
        {
            file.MarkDeleted(now);
        }

        await db.SaveChangesAsync(cancellationToken);
        await FileEndpoints.DeleteBlobsAsync(storage, files, cancellationToken);
        return TypedResults.NoContent();
    }

    private static IEnumerable<OfferFolder> Descendants(OfferFolder root, List<OfferFolder> all)
    {
        var stack = new Stack<OfferFolder>([root]);
        while (stack.TryPop(out var current))
        {
            yield return current;
            foreach (var child in all.Where(f => f.ParentId == current.Id))
            {
                stack.Push(child);
            }
        }
    }

    private static Error FolderNotFound(Guid id) => Error.NotFound("folder_not_found", $"Folder {id} was not found.");
}
