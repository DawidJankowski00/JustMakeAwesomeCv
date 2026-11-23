using Jmac.Modules.Offers.Domain;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel.Offers;
using Jmac.SharedKernel.Urls;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>
/// Finds existing offers that are the same posting (hard duplicates: normalized URL or portal posting ID)
/// or probably the same job (soft duplicates: same company, similar title, last 90 days).
/// </summary>
public sealed class DuplicateFinder(OffersDbContext db, TimeProvider time)
{
    public async Task<Offer?> FindExactAsync(OfferUrl url, Guid? excludeId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(url);
        var hash = url.Hash;
        var query = db.Offers.AsNoTracking().Where(o => o.Id != excludeId);

        return url.ExternalId is { } externalId
            ? await query.FirstOrDefaultAsync(
                o => o.UrlHash == hash || (o.Source == url.Source && o.SourceExternalId == externalId), cancellationToken)
            : await query.FirstOrDefaultAsync(o => o.UrlHash == hash, cancellationToken);
    }

    public async Task<IReadOnlyList<SimilarOffer>> FindSimilarAsync(
        string company, string title, Guid? excludeId, CancellationToken cancellationToken)
    {
        var companyKey = DuplicateMatching.NormalizeCompany(company);
        if (companyKey.Length == 0)
        {
            return [];
        }

        var since = time.GetUtcNow() - DuplicateMatching.Window;
        var candidates = await db.Offers.AsNoTracking()
            .Where(o => o.CompanyKey == companyKey && o.CreatedAt >= since && o.Id != excludeId)
            .OrderByDescending(o => o.CreatedAt)
            .Take(50)
            .ToListAsync(cancellationToken);

        return candidates
            .Select(o => new SimilarOffer(o.ToSummary(), Math.Round(DuplicateMatching.TitleSimilarity(o.Title, title), 3)))
            .Where(match => match.TitleSimilarity >= DuplicateMatching.TitleSimilarityThreshold)
            .OrderByDescending(match => match.TitleSimilarity)
            .ToList();
    }
}
