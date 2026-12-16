using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Modules.Offers.Features;

/// <summary>Chooses a new CV for an offer on behalf of the AI module.</summary>
internal sealed class OfferCvs(OffersDbContext db, ICvVersions versions) : IOfferCvs
{
    private const int MaxAttempts = 3;

    public async Task<bool> ChooseWhenNoneAsync(Guid offerId, Guid cvId, CancellationToken cancellationToken)
    {
        if (await versions.FindAsync(cvId, versionNo: null, cancellationToken) is not { } version)
        {
            return false;
        }

        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var offer = await db.Offers.FirstOrDefaultAsync(o => o.Id == offerId, cancellationToken);
            if (offer is null or { SentCvVersionId: not null })
            {
                return false;
            }

            offer.AttachCv(version.VersionId, version.Name, version.VersionNo);
            try
            {
                await db.SaveChangesAsync(cancellationToken);
                return true;
            }
            catch (DbUpdateConcurrencyException)
            {
                // The offer changed meanwhile, maybe by choosing a CV: look at it again.
                db.ChangeTracker.Clear();
            }
        }

        return false;
    }
}
