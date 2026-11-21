using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>Exposes the current user's offers to the AI module (row-level security limits them to the user).</summary>
internal sealed class OfferReader(OffersDbContext db) : IOfferReader
{
    public Task<OfferForAi?> GetAsync(Guid offerId, CancellationToken cancellationToken) =>
        db.Offers.AsNoTracking()
            .Where(o => o.Id == offerId)
            .Select(o => new OfferForAi(o.Id, o.Title, o.Company, o.DescriptionText, o.CvLanguage, o.SourceUrl))
            .FirstOrDefaultAsync(cancellationToken);
}
