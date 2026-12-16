using System.Text.Json;
using Jmac.Modules.Cv.Domain;
using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Cv.Features;

/// <summary>Saves generated CVs for the AI module.</summary>
internal sealed class GeneratedCvs(CvDbContext db, ICurrentUser currentUser, IIdGenerator ids) : IGeneratedCvs
{
    public async Task<Result<SavedGeneratedCv>> SaveAsync(string name, JsonElement content, Guid? sourceOfferId, CancellationToken cancellationToken)
    {
        var parsed = CvContent.Parse(content);
        if (!parsed.IsSuccess)
        {
            return parsed.Error;
        }

        var document = new CvDocument(ids.NewId(), currentUser.RequiredUserId, name, parsed.Value.Language, parsed.Value.TemplateId, sourceOfferId);
        db.Documents.Add(document);
        db.Versions.Add(document.AddVersion(ids.NewId(), parsed.Value, CvVersionAuthor.Ai, changeNote: null));
        await db.SaveChangesAsync(cancellationToken);
        return new SavedGeneratedCv(document.Id, document.Name, document.Language, document.CreatedAt);
    }

    // The first versions: they stay when the CV is deleted, so deleting does not make room for more.
    public Task<int> CountSinceAsync(DateTimeOffset since, CancellationToken cancellationToken) =>
        db.Versions.CountAsync(v => v.VersionNo == 1 && v.CreatedBy == CvVersionAuthor.Ai && v.CreatedAt >= since, cancellationToken);
}
