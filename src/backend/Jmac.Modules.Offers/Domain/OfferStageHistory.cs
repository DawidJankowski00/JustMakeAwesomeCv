using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Offers.Domain;

/// <summary>One stage transition of an offer — the recruitment timeline and funnel statistics.</summary>
public sealed class OfferStageHistory : UserOwnedEntity
{
    private OfferStageHistory()
    {
    }

    internal OfferStageHistory(
        Guid id, Guid userId, Guid offerId, StageId? fromStageId, StageId toStageId,
        DateTimeOffset changedAt, string? note, ChangeSource source)
        : base(id, userId)
    {
        OfferId = offerId;
        FromStageId = fromStageId;
        ToStageId = toStageId;
        ChangedAt = changedAt;
        Note = note;
        Source = source;
    }

    public Guid OfferId { get; private set; }

    public StageId? FromStageId { get; private set; }

    public StageId ToStageId { get; private set; }

    public DateTimeOffset ChangedAt { get; private set; }

    public string? Note { get; private set; }

    public ChangeSource Source { get; private set; }
}
