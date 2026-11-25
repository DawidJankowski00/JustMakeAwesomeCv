using Jmac.Desktop.Core.Offers;

namespace Jmac.Desktop.Core.Sync;

public enum PendingKind
{
    CreateOffer,
    ChangeStage,

    /// <summary>A note added after the offer's notes (<see cref="PendingChange.Note"/>).</summary>
    AppendNote,

    /// <summary>A reminder added here (<see cref="PendingChange.Reminder"/>).</summary>
    CreateReminder,

    /// <summary>A reminder marked done here (<see cref="PendingChange.Reminder"/>).</summary>
    CompleteReminder,

    /// <summary>The CV the offer goes with, chosen or cleared here (<see cref="PendingChange.Cv"/>).</summary>
    SetCv,

    /// <summary>
    /// A change a newer version of the app (or of the MCP server) made: this version cannot send it, so it is left waiting
    /// for that version and never read.
    /// </summary>
    Unknown,
}

/// <summary>
/// A change made on this computer and not yet sent. Changes are sent in the order they were made (the ID is
/// a UUIDv7). <see cref="IdempotencyKey"/> stays the same for every attempt, so a request whose answer was
/// lost cannot be applied twice.
/// </summary>
public sealed record PendingChange(
    Guid Id,
    PendingKind Kind,
    Guid OfferId,
    NewOffer? Offer,
    StageId? Stage,
    Guid IdempotencyKey,
    DateTimeOffset CreatedAt,
    string? Note = null,
    Offers.Reminder? Reminder = null,
    OfferCv? Cv = null);

/// <summary>The changes made on this computer that wait to be sent (the local database).</summary>
public interface IPendingChanges
{
    Task AddAsync(PendingChange change, CancellationToken cancellationToken);

    /// <summary>All waiting changes, failed ones included, in the order they were made.</summary>
    Task<IReadOnlyList<PendingChange>> GetAsync(CancellationToken cancellationToken);

    Task CompleteAsync(Guid id, CancellationToken cancellationToken);


    /// <summary>Drops every waiting change of an offer (it was deleted elsewhere, or was a duplicate).</summary>
    Task DiscardForOfferAsync(Guid offerId, CancellationToken cancellationToken);

    Task ClearAsync(CancellationToken cancellationToken);
}

/// <summary>An offer changed on the server since the last sync; <see cref="Offer"/> is null for a deleted one.</summary>
public sealed record RemoteOffer(Guid Id, OfferDetail? Offer)
{
    public bool Deleted => Offer is null;
}

/// <summary>A page of the API's change feed. <see cref="Token"/> is where the next sync continues.</summary>
public sealed record ChangesPage(IReadOnlyList<RemoteOffer> Offers, string Token, bool HasMore)
{
    public IReadOnlyList<Files.RemoteFolder> Folders { get; init; } = [];

    public IReadOnlyList<Files.RemoteFile> Files { get; init; } = [];

    public IReadOnlyList<Offers.RemoteReminder> Reminders { get; init; } = [];
}

/// <summary>The API's change feed (<c>GET /sync/changes</c>): offers, their folders and files.</summary>
/// <remarks>May throw the same exceptions as <see cref="IOfferClient"/>.</remarks>
public interface ISyncFeed
{
    Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken);
}

public enum SyncOutcome
{
    /// <summary>Everything waiting was sent (or refused) and the local copy is up to date.</summary>
    Synced,

    /// <summary>No network: nothing was sent.</summary>
    Offline,

    /// <summary>The server could not be reached during the sync; what was sent so far stays sent.</summary>
    Unavailable,

    /// <summary>
    /// Stopped because the local copy is being cleared (signing out, another account), or it may not run now (the local copy
    /// belongs to another account).
    /// </summary>
    Stopped,
}

public enum SyncProblemKind
{
    /// <summary>An offer added on this computer was already saved (the same posting).</summary>
    Duplicate,

    /// <summary>The offer was deleted on another device; its change was dropped.</summary>
    Deleted,

    /// <summary>
    /// The API refused the change: it was dropped with the offer's other waiting changes, and the offer is read
    /// again from the server (or removed, if it was never saved there).
    /// </summary>
    Refused,

    /// <summary>A file was changed here and elsewhere: both versions are kept (<see cref="SyncProblem.Title"/> is the file).</summary>
    FileConflict,

    /// <summary>The CV was chosen, but its PDF could not be put into the CV folder (choosing it again tries again).</summary>
    CvPdf,

    /// <summary>The server refused a file; it stays on this computer (<see cref="SyncProblem.Title"/> is the file).</summary>
    FileRefused,
}

/// <summary>Something the user should know about a change made on this computer.</summary>
public sealed record SyncProblem(SyncProblemKind Kind, Guid OfferId, string Title, Guid? ExistingOfferId = null);

public sealed record SyncResult(SyncOutcome Outcome, int Waiting, IReadOnlyList<SyncProblem> Problems);

/// <summary>
/// Locks shared by every process that uses the local data on this computer (the desktop app and the MCP server for
/// Claude). Each process also keeps its own order inside; these only make the processes take turns.
/// </summary>
public interface ILocalLocks
{
    /// <summary>One sync, or one clearing of the local copy, at a time on this computer.</summary>
    Task<IAsyncDisposable> SyncAsync(CancellationToken cancellationToken);

    /// <summary>One local write at a time (a waiting change and the offer it changes are saved together).</summary>
    Task<IAsyncDisposable> WriteAsync(CancellationToken cancellationToken);
}
