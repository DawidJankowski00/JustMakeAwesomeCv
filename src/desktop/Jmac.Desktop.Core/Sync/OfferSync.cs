using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.SharedKernel.Urls;
using OfferSource = Jmac.Desktop.Core.Offers.OfferSource;

namespace Jmac.Desktop.Core.Sync;

/// <summary>
/// Offline-first offers. A change is made on this computer at once (the list shows it) and queued; a sync
/// sends the queue in order, then pulls what changed on the server since the last sync.
/// <list type="bullet">
/// <item>New offers get their ID here (UUIDv7) and keep one idempotency key, so a retry after a lost answer
/// never saves an offer twice.</item>
/// <item>Stage: the later change wins. A change refused because the offer changed elsewhere is sent again
/// on the latest version (the API keeps the stage history, so nothing is lost).</item>
/// <item>An offer added here that was already saved (the same posting), a change of an offer deleted
/// elsewhere, or a change the API refuses is dropped with the offer's other waiting changes and reported;
/// after a refusal the local copy is read again from the server, so it never keeps a state the server
/// does not have.</item>
/// <item>Offers with changes still waiting keep their local state when the server's version arrives.</item>
/// <item>The offer files follow the offers (<see cref="IFileSync"/>), in the same sync.</item>
/// </list>
/// One sync runs at a time. The local writes (a change made here, an answer of the server, a pulled page)
/// take turns, so none of them overwrites another, and clearing the local copy first stops a running sync.
/// With <see cref="ILocalLocks"/> this holds across processes too: the desktop app and the MCP server never sync
/// at once, a clearing waits for the other process's sync, and a change saved by one is never split by the other.
/// </summary>
public sealed class OfferSync(
    IOfferStore store,
    IPendingChanges queue,
    IOfferClient client,
    ISyncFeed feed,
    ISettingsStore settings,
    INetworkStatus network,
    TimeProvider time,
    IFileSync? files = null,
    ILocalLocks? locks = null,
    IReminderStore? reminders = null) : IDisposable
{
    /// <summary>Where the change feed continues (cleared with the local copy).</summary>
    public const string TokenKey = "sync.offers.token";

    /// <summary>The API's problem code for an offer ID that is already used.</summary>
    public const string OfferIdTaken = "offer_id_taken";

    /// <summary>Pages of the change feed in one sync at most (a feed that never ends is a broken one).</summary>
    public const int MaxPages = 1000;

    /// <summary>
    /// What the stored token was read for: an app that read only offers reads the feed again from the start once,
    /// so it gets the folders and files it skipped.
    /// </summary>
    public const string FeedVersionKey = "sync.feedVersion";

    public const string FeedVersion = "3";

    private readonly SemaphoreSlim _running = new(1, 1);
    private readonly SemaphoreSlim _writing = new(1, 1);
    private CancellationTokenSource? _stop;

    public void Dispose()
    {
        _running.Dispose();
        _writing.Dispose();
    }

    /// <summary>
    /// Saves a new offer on this computer and queues it. The idempotency key (and the offer's ID, when it has one)
    /// may come from an attempt whose answer was lost, so sending the queued copy cannot save it twice.
    /// </summary>
    public async Task<OfferDetail> CreateLocallyAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var now = time.GetUtcNow();
        var id = offer.Id ?? Guid.CreateVersion7(now);
        var source = OfferUrl.TryParse(offer.Url, out var url) && Enum.TryParse<OfferSource>(url!.Source.ToString(), out var known)
            ? known
            : OfferSource.Manual;
        var summary = new OfferSummary(
            id, offer.Title, offer.Company, offer.Location, offer.WorkMode, source, offer.Url, offer.Stage,
            offer.Stage == StageId.Saved ? null : now, null, null, null, null, null, null, now, now);
        var detail = new OfferDetail(summary, null, null, offer.DescriptionText, null, null, null, ETag: null);

        // Queued first: if the app stops in between, the offer is still sent (and saved here by the sync).
        await WriteAsync(
            async () =>
            {
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.CreateOffer, id, offer with { Id = id }, null, idempotencyKey, now),
                    cancellationToken);
                await store.SaveAsync(detail, cancellationToken);
            },
            cancellationToken);
        return detail;
    }

    /// <summary>Changes the stage on this computer and queues the change.</summary>
    /// <exception cref="OfferNotFoundException">The offer is not in the local copy.</exception>
    public async Task<OfferDetail> ChangeStageLocallyAsync(Guid offerId, StageId stage, CancellationToken cancellationToken)
    {
        OfferDetail? updated = null;
        await WriteAsync(
            async () =>
            {
                var local = await store.GetOfferAsync(offerId, cancellationToken) ?? throw new OfferNotFoundException();
                var now = time.GetUtcNow();
                updated = local with
                {
                    Summary = local.Summary with
                    {
                        Stage = stage,
                        AppliedAt = local.Summary.AppliedAt ?? (stage == StageId.Saved ? null : now),
                        UpdatedAt = now,
                    },
                };

                // Queued first, like a new offer.
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.ChangeStage, offerId, null, stage, Guid.CreateVersion7(now), now),
                    cancellationToken);
                await store.SaveAsync(updated, cancellationToken);
            },
            cancellationToken);
        return updated!;
    }

    /// <summary>
    /// Chooses the CV an offer goes with (null: none) on this computer and queues it; the sync that sends it also has the
    /// server put the CV's PDF into the offer's CV folder.
    /// </summary>
    /// <exception cref="OfferNotFoundException">The offer is not in the local copy.</exception>
    public async Task<OfferDetail> SetCvLocallyAsync(Guid offerId, OfferCv? cv, CancellationToken cancellationToken)
    {
        OfferDetail? updated = null;
        await WriteAsync(
            async () =>
            {
                var local = await store.GetOfferAsync(offerId, cancellationToken) ?? throw new OfferNotFoundException();
                var now = time.GetUtcNow();
                updated = local with { CvLabel = cv?.Label, Summary = local.Summary with { UpdatedAt = now } };

                // Queued first, like a new offer.
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.SetCv, offerId, null, null, Guid.CreateVersion7(now), now, Cv: cv),
                    cancellationToken);
                await store.SaveAsync(updated, cancellationToken);
            },
            cancellationToken);
        return updated!;
    }

    /// <summary>The longest notes of an offer (the API's limit).</summary>
    public const int MaxNotesLength = 20_000;

    /// <summary>The longest note added at once (the API's limit).</summary>
    public const int MaxNoteLength = 5000;

    /// <summary>The notes with a note added after them, as the API adds it (a blank line between).</summary>
    public static string WithNote(string? notes, string note)
    {
        ArgumentNullException.ThrowIfNull(note);
        return string.IsNullOrWhiteSpace(notes) ? note.Trim() : $"{notes}\n\n{note.Trim()}";
    }

    /// <summary>Adds a note after the offer's notes on this computer and queues it; the notes written before stay.</summary>
    /// <exception cref="OfferNotFoundException">The offer is not in the local copy.</exception>
    /// <exception cref="ArgumentException">The note is empty or too long, or the notes would grow too long.</exception>
    public async Task<OfferDetail> AppendNoteLocallyAsync(Guid offerId, string note, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(note);
        var text = note.Trim();
        if (text.Length is 0 or > MaxNoteLength)
        {
            throw new ArgumentException($"A note has 1 to {MaxNoteLength} characters.", nameof(note));
        }

        OfferDetail? updated = null;
        await WriteAsync(
            async () =>
            {
                var local = await store.GetOfferAsync(offerId, cancellationToken) ?? throw new OfferNotFoundException();
                var notes = WithNote(local.Notes, text);
                if (notes.Length > MaxNotesLength)
                {
                    throw new ArgumentException($"The offer's notes would be longer than {MaxNotesLength} characters.");
                }

                var now = time.GetUtcNow();
                updated = local with { Notes = notes, Summary = local.Summary with { UpdatedAt = now } };

                // Queued first, like a new offer.
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.AppendNote, offerId, null, null, Guid.CreateVersion7(now), now, text),
                    cancellationToken);
                await store.SaveAsync(updated, cancellationToken);
            },
            cancellationToken);
        return updated!;
    }

    /// <summary>Adds a reminder of an offer on this computer and queues it.</summary>
    /// <exception cref="OfferNotFoundException">The offer is not in the local copy.</exception>
    /// <exception cref="ArgumentException">The text is empty or too long.</exception>
    public async Task<Reminder> AddReminderLocallyAsync(Guid offerId, DateTimeOffset dueAt, string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var trimmed = text.Trim();
        if (trimmed.Length is 0 or > Reminder.MaxTextLength)
        {
            throw new ArgumentException($"A reminder has 1 to {Reminder.MaxTextLength} characters.", nameof(text));
        }

        var reminderStore = RemindersOrThrow();
        Reminder? reminder = null;
        await WriteAsync(
            async () =>
            {
                _ = await store.GetOfferAsync(offerId, cancellationToken) ?? throw new OfferNotFoundException();
                var now = time.GetUtcNow();
                reminder = new Reminder(Guid.CreateVersion7(now), offerId, dueAt, trimmed, null);
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.CreateReminder, offerId, null, null, Guid.CreateVersion7(now), now, Reminder: reminder),
                    cancellationToken);
                await reminderStore.SaveAsync(reminder, cancellationToken);
            },
            cancellationToken);
        return reminder!;
    }

    /// <summary>Marks a reminder done on this computer and queues it; false when there is no such reminder.</summary>
    public async Task<bool> CompleteReminderLocallyAsync(Guid reminderId, CancellationToken cancellationToken)
    {
        var reminderStore = RemindersOrThrow();
        var completed = false;
        await WriteAsync(
            async () =>
            {
                if (await reminderStore.GetAsync(reminderId, cancellationToken) is not { DoneAt: null } open)
                {
                    return;
                }

                var now = time.GetUtcNow();
                var done = open with { DoneAt = now };
                await queue.AddAsync(
                    new PendingChange(Guid.CreateVersion7(now), PendingKind.CompleteReminder, open.OfferId, null, null, Guid.CreateVersion7(now), now, Reminder: done),
                    cancellationToken);
                await reminderStore.SaveAsync(done, cancellationToken);
                completed = true;
            },
            cancellationToken);
        return completed;
    }

    private IReminderStore RemindersOrThrow() =>
        reminders ?? throw new InvalidOperationException("This sync engine has no reminder store.");

    /// <summary>
    /// Sends a reminder change. Saved before (an answer lost after its idempotency key expired), or gone with its offer
    /// elsewhere: it is done; refused: reported, and the local copy follows the server at the next pull.
    /// </summary>
    private async Task PushReminderAsync(PendingChange change, List<SyncProblem> problems, CancellationToken cancellationToken)
    {
        var reminder = change.Reminder ?? throw new InvalidOperationException("A waiting reminder change without its reminder.");
        Reminder? saved = null;
        var gone = false;
        try
        {
            saved = change.Kind == PendingKind.CreateReminder
                ? await client.CreateReminderAsync(reminder, change.IdempotencyKey, cancellationToken)
                : await client.CompleteReminderAsync(reminder.Id, change.IdempotencyKey, cancellationToken);
        }
        catch (ApiRejectedException taken) when (taken.Code == ReminderIdTaken)
        {
            // Saved by an earlier attempt: the next pull brings the server's copy.
        }
        catch (OfferNotFoundException)
        {
            gone = true;
        }
        catch (ApiRejectedException)
        {
            var title = (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
            problems.Add(new SyncProblem(SyncProblemKind.Refused, change.OfferId, title));
            gone = change.Kind == PendingKind.CreateReminder;
        }

        await WriteAsync(
            async () =>
            {
                await queue.CompleteAsync(change.Id, cancellationToken);
                var reminderStore = RemindersOrThrow();
                if (gone)
                {
                    await reminderStore.RemoveAsync(reminder.Id, cancellationToken);
                }
                else if (saved is not null && !(await queue.GetAsync(cancellationToken)).Any(c => c.Reminder?.Id == reminder.Id))
                {
                    await reminderStore.SaveAsync(saved, cancellationToken);
                }
            },
            cancellationToken);
    }

    /// <summary>The server's reminders, except those with changes still waiting here (they keep the user's state).</summary>
    private async Task ApplyRemindersAsync(IReadOnlyList<RemoteReminder> remote, CancellationToken cancellationToken)
    {
        if (reminders is null || remote.Count == 0)
        {
            return;
        }

        var waiting = (await queue.GetAsync(cancellationToken)).Where(c => c.Reminder is not null).Select(c => c.Reminder!.Id).ToHashSet();
        foreach (var change in remote.Where(r => !waiting.Contains(r.Id)))
        {
            if (change.Reminder is { } reminder)
            {
                await reminders.SaveAsync(reminder, cancellationToken);
            }
            else
            {
                await reminders.RemoveAsync(change.Id, cancellationToken);
            }
        }
    }

    /// <summary>The API's problem code for a reminder ID that is already used.</summary>
    public const string ReminderIdTaken = "reminder_id_taken";

    /// <summary>
    /// Stops a running sync, then clears the local copy: the offers, the waiting changes and the sync position
    /// (another account, or signing out). A sync that was running writes nothing afterwards.
    /// </summary>
    public async Task ClearLocalCopyAsync(CancellationToken cancellationToken)
    {
        try
        {
            if (Volatile.Read(ref _stop) is { } running)
            {
                await running.CancelAsync();
            }
        }
        catch (ObjectDisposedException)
        {
            // The sync has just finished.
        }

        await _running.WaitAsync(cancellationToken);
        try
        {
            // Another process's sync finishes first, so it cannot write the account's data back afterwards.
            await using var shared = await SharedSyncLockAsync(cancellationToken);
            await WriteAsync(
                async () =>
                {
                    await store.ClearAsync(cancellationToken);
                    if (reminders is not null)
                    {
                        await reminders.ClearAsync(cancellationToken);
                    }
                    await queue.ClearAsync(cancellationToken);
                    await settings.SetAsync(TokenKey, null, cancellationToken);
                    if (files is not null)
                    {
                        await files.ClearAsync(cancellationToken);
                    }
                },
                cancellationToken);
        }
        finally
        {
            _running.Release();
        }
    }

    /// <summary>Sends the waiting changes, then pulls the server's changes.</summary>
    /// <exception cref="SessionExpiredException">The session ended (sign in again; nothing waiting is lost).</exception>
    public Task<SyncResult> SyncAsync(CancellationToken cancellationToken) => SyncAsync(mayRun: null, cancellationToken);

    /// <summary>Sends the waiting changes, then pulls the server's changes, if <paramref name="mayRun"/> agrees.</summary>
    /// <param name="mayRun">
    /// Asked once this sync holds the computer's sync lock, when no other sync and no clearing can run: false stops the sync
    /// before anything is sent or saved (e.g. the local copy is another account's now).
    /// </param>
    /// <param name="cancellationToken">Stops the sync (what was sent so far stays sent).</param>
    /// <exception cref="SessionExpiredException">The session ended (sign in again; nothing waiting is lost).</exception>
    public async Task<SyncResult> SyncAsync(Func<CancellationToken, Task<bool>>? mayRun, CancellationToken cancellationToken)
    {
        if (!network.IsOnline)
        {
            return await ResultAsync(SyncOutcome.Offline, [], cancellationToken);
        }

        await _running.WaitAsync(cancellationToken);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        Volatile.Write(ref _stop, stop);
        var problems = new List<SyncProblem>();
        try
        {
            await using var shared = await SharedSyncLockAsync(stop.Token);
            if (mayRun is not null && !await mayRun(stop.Token))
            {
                return new SyncResult(SyncOutcome.Stopped, 0, []);
            }

            await PushAsync(problems, stop.Token);
            await PullAsync(stop.Token);
            if (files is not null)
            {
                problems.AddRange((await files.SyncAsync(stop.Token)).Select(problem => new SyncProblem(
                    problem.Kind == FileProblemKind.Conflict ? SyncProblemKind.FileConflict : SyncProblemKind.FileRefused,
                    problem.OfferId,
                    problem.FileName)));
            }

            return await ResultAsync(SyncOutcome.Synced, problems, cancellationToken);
        }
        catch (ApiUnavailableException)
        {
            return await ResultAsync(SyncOutcome.Unavailable, problems, cancellationToken);
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // The local copy is being cleared.
            return new SyncResult(SyncOutcome.Stopped, 0, []);
        }
        finally
        {
            Volatile.Write(ref _stop, null);
            _running.Release();
        }
    }

    private async Task PushAsync(List<SyncProblem> problems, CancellationToken cancellationToken)
    {
        // An offer whose change could not be sent keeps its later changes waiting (they depend on it).
        var blocked = new HashSet<Guid>();
        var dropped = new HashSet<Guid>();
        foreach (var change in await queue.GetAsync(cancellationToken))
        {
            if (blocked.Contains(change.OfferId) || dropped.Contains(change.OfferId))
            {
                continue;
            }

            if (change.Kind is PendingKind.CreateReminder or PendingKind.CompleteReminder)
            {
                // A reminder never blocks the offer's other changes, and they never block it.
                await PushReminderAsync(change, problems, cancellationToken);
                continue;
            }

            try
            {
                var saved = change.Kind switch
                {
                    PendingKind.CreateOffer => await CreateOnServerAsync(change, cancellationToken),
                    PendingKind.AppendNote => await client.AppendNoteAsync(change.OfferId, change.Note ?? string.Empty, change.IdempotencyKey, cancellationToken),
                    PendingKind.ChangeStage => await OnLatestVersionAsync(
                        change.OfferId, eTag => client.ChangeStageAsync(change.OfferId, change.Stage!.Value, eTag, cancellationToken), cancellationToken),
                    PendingKind.SetCv => await OnLatestVersionAsync(
                        change.OfferId, eTag => client.SetCvAsync(change.OfferId, change.Cv, eTag, cancellationToken), cancellationToken),
                    _ => throw new InvalidOperationException($"A waiting change of an unknown kind: {change.Kind}."),
                };
                await WriteAsync(
                    async () =>
                    {
                        await queue.CompleteAsync(change.Id, cancellationToken);
                        await SaveAnswerAsync(saved, cancellationToken);
                    },
                    cancellationToken);
                if (change is { Kind: PendingKind.SetCv, Cv: not null })
                {
                    await AddCvPdfAsync(saved, problems, cancellationToken);
                }
            }
            catch (DuplicateOfferException duplicate)
            {
                problems.Add(new SyncProblem(SyncProblemKind.Duplicate, change.OfferId, change.Offer?.Title ?? string.Empty, duplicate.ExistingOfferId));
                await DropAsync(change.OfferId, readAgain: false, cancellationToken);
                dropped.Add(change.OfferId);
            }
            catch (OfferNotFoundException)
            {
                var title = (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
                problems.Add(new SyncProblem(SyncProblemKind.Deleted, change.OfferId, title));
                await DropAsync(change.OfferId, readAgain: false, cancellationToken);
                dropped.Add(change.OfferId);
            }
            catch (OfferChangedException)
            {
                // Changed elsewhere again between the two attempts: the next sync tries once more.
                blocked.Add(change.OfferId);
            }
            catch (ApiRejectedException) when (change.Kind is PendingKind.AppendNote or PendingKind.SetCv)
            {
                // Nothing after it depends on it: only this change goes (the notes are full, or the CV was deleted, on the server).
                var title = (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
                problems.Add(new SyncProblem(SyncProblemKind.Refused, change.OfferId, title));
                await WriteAsync(
                    async () =>
                    {
                        await queue.CompleteAsync(change.Id, cancellationToken);

                        // The local copy shows the change: the pull reads everything again.
                        await settings.SetAsync(TokenKey, null, cancellationToken);
                    },
                    cancellationToken);
            }
            catch (ApiRejectedException)
            {
                var title = change.Offer?.Title ?? (await store.GetOfferAsync(change.OfferId, cancellationToken))?.Summary.Title ?? string.Empty;
                problems.Add(new SyncProblem(SyncProblemKind.Refused, change.OfferId, title));

                // The local copy had the refused change: the pull reads everything again (the offer comes back
                // as the server has it, unless it was never saved there).
                await DropAsync(change.OfferId, readAgain: true, cancellationToken);
                dropped.Add(change.OfferId);
            }
        }
    }

    /// <summary>
    /// Saves the server's answer, unless a newer change of the offer was made here meanwhile: then the local
    /// state stays (it is what the user sees) and only the version is taken, so that change is based on it.
    /// </summary>
    private async Task SaveAnswerAsync(OfferDetail saved, CancellationToken cancellationToken)
    {
        var id = saved.Summary.Id;
        if ((await queue.GetAsync(cancellationToken)).Any(c => c.OfferId == id)
            && await store.GetOfferAsync(id, cancellationToken) is { } local)
        {
            await store.SaveAsync(local with { ETag = saved.ETag }, cancellationToken);
            return;
        }

        await store.SaveAsync(saved, cancellationToken);
    }

    /// <summary>Drops the offer's waiting changes and its local copy (read again from the server if asked).</summary>
    private Task DropAsync(Guid offerId, bool readAgain, CancellationToken cancellationToken) =>
        WriteAsync(
            async () =>
            {
                await queue.DiscardForOfferAsync(offerId, cancellationToken);
                await store.RemoveAsync(offerId, cancellationToken);
                if (reminders is not null)
                {
                    await reminders.RemoveForOfferAsync(offerId, cancellationToken);
                }
                if (readAgain)
                {
                    await settings.SetAsync(TokenKey, null, cancellationToken);
                }
            },
            cancellationToken);

    /// <summary>
    /// Creates the offer with its own ID. The answer to an earlier attempt may have been lost: when the server
    /// already has an offer with this ID (the idempotency key may have expired), or names this very offer as
    /// the saved duplicate (the API checks the link before the ID), it was saved before and the server's copy
    /// is used.
    /// </summary>
    private async Task<OfferDetail> CreateOnServerAsync(PendingChange change, CancellationToken cancellationToken)
    {
        try
        {
            return await client.CreateAsync(change.Offer!, change.IdempotencyKey, cancellationToken);
        }
        catch (ApiRejectedException refused) when (refused.Code == OfferIdTaken)
        {
            return await client.GetOfferAsync(change.OfferId, cancellationToken);
        }
        catch (DuplicateOfferException duplicate) when (duplicate.ExistingOfferId == change.OfferId)
        {
            return await client.GetOfferAsync(change.OfferId, cancellationToken);
        }
    }

    /// <summary>
    /// Has the server put the PDF of the CV just chosen into the offer's CV folder; the pull that follows brings the file.
    /// The choice is saved whatever happens to the PDF, so a PDF that cannot be made now is only reported: it never holds
    /// up the other changes.
    /// </summary>
    private async Task AddCvPdfAsync(OfferDetail offer, List<SyncProblem> problems, CancellationToken cancellationToken)
    {
        try
        {
            await client.AddCvPdfAsync(offer.Summary.Id, cancellationToken);
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException or OfferNotFoundException)
        {
            problems.Add(new SyncProblem(SyncProblemKind.CvPdf, offer.Summary.Id, offer.Summary.Title));
        }
    }

    /// <summary>The later change wins: on a version conflict the change is sent again on the latest version.</summary>
    private async Task<OfferDetail> OnLatestVersionAsync(Guid offerId, Func<string, Task<OfferDetail>> send, CancellationToken cancellationToken)
    {
        var eTag = (await store.GetOfferAsync(offerId, cancellationToken))?.ETag
            ?? (await client.GetOfferAsync(offerId, cancellationToken)).ETag
            ?? throw new ApiRejectedException(null, "The API sent no version of the offer.");
        try
        {
            return await send(eTag);
        }
        catch (OfferChangedException)
        {
            var latest = await client.GetOfferAsync(offerId, cancellationToken);
            return await send(latest.ETag ?? throw new ApiRejectedException(null, "The API sent no version of the offer."));
        }
    }

    private async Task PullAsync(CancellationToken cancellationToken)
    {
        if ((await store.GetStagesAsync(cancellationToken)).Count == 0)
        {
            var stages = await client.GetStagesAsync(cancellationToken);
            await WriteAsync(() => store.SaveStagesAsync(stages, cancellationToken), cancellationToken);
        }

        var token = await settings.GetAsync(FeedVersionKey, cancellationToken) == FeedVersion
            ? await settings.GetAsync(TokenKey, cancellationToken)
            : null;
        ChangesPage page;
        var pages = 0;
        do
        {
            var since = token;
            try
            {
                page = await feed.GetChangesAsync(since, cancellationToken);
            }
            catch (ApiRejectedException) when (since is not null)
            {
                // The token is no longer valid (e.g. the server's data was restored): read everything again.
                since = null;
                page = await feed.GetChangesAsync(since, cancellationToken);
            }

            // Offers with changes waiting keep the state the user gave them; checked and saved in one turn, so a
            // change made here meanwhile is never overwritten.
            await WriteAsync(
                async () =>
                {
                    var waiting = (await queue.GetAsync(cancellationToken)).Select(c => c.OfferId).ToHashSet();
                    foreach (var remote in page.Offers.Where(o => !waiting.Contains(o.Id)))
                    {
                        if (remote.Offer is { } offer)
                        {
                            await store.SaveAsync(offer, cancellationToken);
                        }
                        else
                        {
                            await store.RemoveAsync(remote.Id, cancellationToken);
                            if (reminders is not null)
                            {
                                await reminders.RemoveForOfferAsync(remote.Id, cancellationToken);
                            }
                        }
                    }

                    if (files is not null)
                    {
                        await files.ApplyAsync(page.Folders, page.Files, cancellationToken);
                    }

                    await ApplyRemindersAsync(page.Reminders, cancellationToken);

                    await settings.SetAsync(TokenKey, page.Token, cancellationToken);
                    await settings.SetAsync(FeedVersionKey, FeedVersion, cancellationToken);
                },
                cancellationToken);

            if (page.HasMore && (page.Token == since || ++pages >= MaxPages))
            {
                // More pages that start where this one did, or pages without end: the feed is broken; what was
                // read so far is kept and the next sync tries again.
                throw new ApiUnavailableException("The change feed does not move on.");
            }

            token = page.Token;
        }
        while (page.HasMore);
    }

    private async Task WriteAsync(Func<Task> write, CancellationToken cancellationToken)
    {
        await _writing.WaitAsync(cancellationToken);
        try
        {
            await using (await SharedWriteLockAsync(cancellationToken))
            {
                await write();
            }
        }
        finally
        {
            _writing.Release();
        }
    }

    private async Task<IAsyncDisposable> SharedSyncLockAsync(CancellationToken cancellationToken) =>
        locks is null ? NoLock.Instance : await locks.SyncAsync(cancellationToken);

    private async Task<IAsyncDisposable> SharedWriteLockAsync(CancellationToken cancellationToken) =>
        locks is null ? NoLock.Instance : await locks.WriteAsync(cancellationToken);

    /// <summary>Only this process uses the data (no <see cref="ILocalLocks"/>).</summary>
    private sealed class NoLock : IAsyncDisposable
    {
        public static readonly NoLock Instance = new();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }

    private async Task<SyncResult> ResultAsync(SyncOutcome outcome, IReadOnlyList<SyncProblem> problems, CancellationToken cancellationToken)
    {
        var changes = await queue.GetAsync(cancellationToken);
        return new SyncResult(outcome, changes.Count, problems);
    }
}
