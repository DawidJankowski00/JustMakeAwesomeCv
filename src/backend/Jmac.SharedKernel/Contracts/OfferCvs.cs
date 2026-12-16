namespace Jmac.SharedKernel.Contracts;

/// <summary>Public contract between modules: the CV an offer of the current user goes with. Implemented by the offers module.</summary>
public interface IOfferCvs
{
    /// <summary>
    /// Chooses the CV's current version for an offer that has no chosen CV. A CV chosen before stays, also one that was
    /// deleted afterwards: replacing it is the user's decision.
    /// </summary>
    /// <returns>Whether the offer goes with this CV now.</returns>
    Task<bool> ChooseWhenNoneAsync(Guid offerId, Guid cvId, CancellationToken cancellationToken);
}
