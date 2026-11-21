using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Cv.Features;

/// <summary>Exposes the current content of the user's CVs to the AI module.</summary>
internal sealed class CvReader(CvDbContext db) : ICvReader
{
    public Task<CvForAi?> GetAsync(Guid? cvId, string language, CancellationToken cancellationToken)
    {
        var documents = db.Documents.AsNoTracking();
        documents = cvId is { } id
            ? documents.Where(d => d.Id == id)
            : documents.Where(d => d.IsMaster && d.Language == language);

        return (from document in documents
                join version in db.Versions.AsNoTracking() on document.CurrentVersionId equals version.Id
                select new CvForAi(document.Id, document.Name, document.Language, version.Content))
            .FirstOrDefaultAsync(cancellationToken);
    }
}
