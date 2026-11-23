using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Offers.Domain;

/// <summary>
/// A reminder of an offer: on a day the user wants to act (follow up, prepare for an interview, send a task). The desktop
/// app tells about it with a system notification; marking it done keeps it in the offer's history.
/// </summary>
public sealed class OfferReminder : UserOwnedEntity, ISoftDeletable
{
    public const int MaxTextLength = 500;

    private OfferReminder()
    {
    }

    public OfferReminder(Guid id, Guid userId, Guid offerId, DateTimeOffset dueAt, string text, ChangeSource source)
        : base(id, userId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        OfferId = offerId;
        DueAt = dueAt;
        Text = text.Trim();
        Source = source;
    }

    public Guid OfferId { get; private set; }

    public DateTimeOffset DueAt { get; private set; }

    public string Text { get; private set; } = string.Empty;

    /// <summary>Where it was made (the web app, the desktop app, Claude through the MCP server).</summary>
    public ChangeSource Source { get; private set; }

    /// <summary>When the user marked it done; null while it waits.</summary>
    public DateTimeOffset? DoneAt { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public void Complete(DateTimeOffset at) => DoneAt ??= at;

    public void MarkDeleted(DateTimeOffset at) => DeletedAt ??= at;
}
