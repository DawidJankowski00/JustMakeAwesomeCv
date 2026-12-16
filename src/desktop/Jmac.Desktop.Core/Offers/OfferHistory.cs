namespace Jmac.Desktop.Core.Offers;

/// <summary>A change of an offer's stage; <see cref="From"/> is null for the stage the offer was added with.</summary>
public sealed record StageChange(StageId? From, StageId To, DateTimeOffset ChangedAt, string? Note);

/// <summary>The stages an offer went through (the API keeps them; they are not in the local copy).</summary>
public interface IOfferHistory
{
    Task<IReadOnlyList<StageChange>> GetHistoryAsync(Guid id, CancellationToken cancellationToken);
}
