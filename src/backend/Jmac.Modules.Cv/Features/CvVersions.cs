using Jmac.Infrastructure.Files;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Cv.Features;

/// <summary>The PDFs of CV versions: printed once and kept.</summary>
internal sealed class CvPdfs(CvDbContext db, IPdfRenderer renderer, IFileStorage storage)
{
    /// <summary>The storage key of the version's PDF, printed first when there is none.</summary>
    public async Task<Result<string>> GetOrPrintAsync(CvDocumentVersion version, CancellationToken cancellationToken)
    {
        // Versions never change, so a PDF made once stays right for that version. Two requests at the same
        // time may both print it: the blob key is the same, and recording it is idempotent (no row-version
        // check that would fail the second request).
        if (version.PdfBlobKey is { } kept && await storage.GetAsync(kept, cancellationToken) is not null)
        {
            return Result<string>.Success(kept);
        }

        var pdf = await renderer.RenderAsync(version.Content, cancellationToken);
        if (!pdf.IsSuccess)
        {
            return pdf.Error;
        }

        var key = $"users/{version.UserId}/cv/{version.Id}.pdf";
        await storage.PutAsync(key, pdf.Value, "application/pdf", cancellationToken);
        await db.Versions
            .Where(v => v.Id == version.Id && v.PdfBlobKey == null)
            .ExecuteUpdateWithNewVersionAsync(db, set => set.SetProperty(v => v.PdfBlobKey, key), cancellationToken);
        return Result<string>.Success(key);
    }
}

/// <summary>Exposes the user's CV versions and their PDFs to the offers module.</summary>
internal sealed class CvVersions(CvDbContext db, CvPdfs pdfs, IFileStorage storage) : ICvVersions
{
    public Task<CvVersionInfo?> FindAsync(Guid cvId, int? versionNo, CancellationToken cancellationToken) =>
        (from document in db.Documents.AsNoTracking()
         join version in db.Versions.AsNoTracking() on document.Id equals version.CvDocumentId
         where document.Id == cvId && (versionNo == null ? version.Id == document.CurrentVersionId : version.VersionNo == versionNo)
         select new CvVersionInfo(version.Id, document.Id, document.Name, version.VersionNo, document.Language))
        .FirstOrDefaultAsync(cancellationToken);

    public async Task<IReadOnlyList<CvVersionInfo>> FindAllAsync(IReadOnlyCollection<Guid> versionIds, CancellationToken cancellationToken) =>
        await (from document in db.Documents.AsNoTracking()
               join version in db.Versions.AsNoTracking() on document.Id equals version.CvDocumentId
               where versionIds.Contains(version.Id)
               select new CvVersionInfo(version.Id, document.Id, document.Name, version.VersionNo, document.Language))
            .ToListAsync(cancellationToken);

    public async Task<Result<byte[]>?> GetPdfAsync(Guid versionId, CancellationToken cancellationToken)
    {
        // Through the document too: the versions of a deleted CV are gone for its user.
        var version = await (from document in db.Documents.AsNoTracking()
                             join candidate in db.Versions.AsNoTracking() on document.Id equals candidate.CvDocumentId
                             where candidate.Id == versionId
                             select candidate).FirstOrDefaultAsync(cancellationToken);
        if (version is null)
        {
            return null;
        }

        var key = await pdfs.GetOrPrintAsync(version, cancellationToken);
        if (!key.IsSuccess)
        {
            return key.Error;
        }

        return await storage.ReadAllAsync(key.Value, cancellationToken) is { } content
            ? Result<byte[]>.Success(content)
            : Error.Unavailable("pdf_unavailable", "The PDF could not be read right now. Try again in a minute.", TimeSpan.FromSeconds(30));
    }
}
