namespace Jmac.Desktop.Core.Offers;

/// <summary>A reminder of an offer: on <see cref="DueAt"/> the user wants to act; <see cref="DoneAt"/> once done.</summary>
public sealed record Reminder(Guid Id, Guid OfferId, DateTimeOffset DueAt, string Text, DateTimeOffset? DoneAt)
{
    /// <summary>The longest reminder text (the API's limit).</summary>
    public const int MaxTextLength = 500;

    public bool IsDone => DoneAt is not null;
}

/// <summary>A reminder changed on the server since the last sync; <see cref="Reminder"/> is null for a deleted one.</summary>
public sealed record RemoteReminder(Guid Id, Reminder? Reminder);

/// <summary>The reminders kept on this computer (the local copy, also offline).</summary>
public interface IReminderStore
{
    /// <summary>The offer's reminders, the earliest first.</summary>
    Task<IReadOnlyList<Reminder>> GetForOfferAsync(Guid offerId, CancellationToken cancellationToken);

    /// <summary>Every reminder not done yet, the earliest first.</summary>
    Task<IReadOnlyList<Reminder>> GetOpenAsync(CancellationToken cancellationToken);

    Task<Reminder?> GetAsync(Guid id, CancellationToken cancellationToken);

    Task SaveAsync(Reminder reminder, CancellationToken cancellationToken);

    Task RemoveAsync(Guid id, CancellationToken cancellationToken);

    Task RemoveForOfferAsync(Guid offerId, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);
}
