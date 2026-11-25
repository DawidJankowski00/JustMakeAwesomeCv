using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The sync engine against the in-memory server.</summary>
public sealed class OfferSyncTests : IDisposable
{
    private readonly FakeServer _server = new();
    private readonly Device _device;

    public OfferSyncTests() => _device = new Device(_server);

    public void Dispose() => _device.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NewOffer Offer(string title, string? url = null) =>
        new(url, title, "Acme", null, WorkMode.Remote, null, StageId.Applied);

    private Task<OfferDetail> CreateHereAsync(string title, string? url = null) =>
        _device.Sync.CreateLocallyAsync(Offer(title, url), Guid.CreateVersion7(), Ct);

    [Fact]
    public async Task Offline_changes_wait_on_this_computer_and_are_sent_in_order()
    {
        _device.Network.IsOnline = false;
        var created = await CreateHereAsync("Developer");
        await _device.Sync.ChangeStageLocallyAsync(created.Summary.Id, StageId.TechnicalInterview, Ct);

        var offline = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncResult(SyncOutcome.Offline, 2, []), offline with { Problems = [] });
        Assert.Equal(StageId.TechnicalInterview, _device.Store.Offers[created.Summary.Id].Summary.Stage);
        Assert.Empty(_device.Link.Calls);

        _device.Network.IsOnline = true;
        var synced = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Synced, synced.Outcome);
        Assert.Equal(0, synced.Waiting);
        Assert.Equal(StageId.TechnicalInterview, _server.Get(created.Summary.Id).Summary.Stage);
        Assert.Equal(_server.Get(created.Summary.Id).ETag, _device.Store.Offers[created.Summary.Id].ETag);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_lost_answer_never_saves_an_offer_twice()
    {
        var created = await CreateHereAsync("Developer");
        _device.Link.Faults = call => call.StartsWith("create:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;

        var lost = await _device.Sync.SyncAsync(Ct);
        _device.Link.Faults = _ => Fault.None;
        var retried = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Unavailable, lost.Outcome);
        Assert.Equal(1, lost.Waiting);
        Assert.Equal(SyncOutcome.Synced, retried.Outcome);
        Assert.Equal(1, _server.Creates);
        Assert.Equal(created.Summary.Id, Assert.Single(_server.Live).Summary.Id);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task An_offer_saved_before_its_key_expired_is_taken_from_the_server()
    {
        var created = await CreateHereAsync("Developer");
        _device.Link.Faults = call => call.StartsWith("create:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;
        await _device.Sync.SyncAsync(Ct);
        _server.ForgetIdempotencyKeys();
        _device.Link.Faults = _ => Fault.None;

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal(1, _server.Creates);
        Assert.NotNull(_device.Store.Offers[created.Summary.Id].ETag);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task An_offer_saved_before_with_the_same_link_is_not_its_own_duplicate()
    {
        var created = await CreateHereAsync("Developer", "https://justjoin.it/job-offer/acme-net");
        _device.Link.Faults = call => call.StartsWith("create:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;
        await _device.Sync.SyncAsync(Ct);
        await _device.Sync.ChangeStageLocallyAsync(created.Summary.Id, StageId.Rejected, Ct);
        _server.ForgetIdempotencyKeys();
        _device.Link.Faults = _ => Fault.None;

        // The API checks the link first: it names this very offer as the saved one.
        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal(StageId.Rejected, _server.Get(created.Summary.Id).Summary.Stage);
        Assert.Equal(StageId.Rejected, _device.Store.Offers[created.Summary.Id].Summary.Stage);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task Clearing_the_local_copy_stops_a_running_sync_so_it_writes_nothing_back()
    {
        _server.Create(Offer("Developer"), Guid.NewGuid());
        var data = new Jmac.Desktop.Core.Accounts.LocalAccountData(_device.Sync, _device.Queue, _device.Settings);
        var slowFeed = new TaskCompletionSource();
        _device.Link.Hold = ("changes:", slowFeed);

        var syncing = _device.Sync.SyncAsync(Ct);
        await data.ForgetAsync(Ct);
        slowFeed.SetResult();
        var result = await syncing;

        Assert.Equal(SyncOutcome.Stopped, result.Outcome);
        Assert.Empty(_device.Store.Offers);
        Assert.Empty(_device.Store.Stages);
        Assert.False(_device.Settings.Values.ContainsKey(OfferSync.TokenKey));
    }

    [Fact]
    public async Task An_answer_never_overwrites_a_newer_change_made_here_meanwhile()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.HrContact, Ct);
        var slowStage = new TaskCompletionSource();
        _device.Link.Hold = ("stage:", slowStage);

        var syncing = _device.Sync.SyncAsync(Ct);
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        slowStage.SetResult();
        await syncing;

        // The newer stage stays on screen, based on the version the answer brought.
        var local = _device.Store.Offers[offer.Summary.Id];
        Assert.Equal(StageId.Rejected, local.Summary.Stage);
        Assert.Equal(_server.Get(offer.Summary.Id).ETag, local.ETag);
        Assert.Equal(StageId.Rejected, Assert.Single(_device.Queue.Changes).Stage);

        _device.Link.Hold = null;
        var next = await _device.Sync.SyncAsync(Ct);

        Assert.Empty(next.Problems);
        Assert.Equal(StageId.Rejected, _server.Get(offer.Summary.Id).Summary.Stage);
    }

    [Fact]
    public async Task An_offer_is_still_sent_when_the_app_stops_while_saving_it_here()
    {
        var store = new StoppingStore(_device.Store) { StopAtNextSave = true };
        using var sync = new OfferSync(store, _device.Queue, _device.Link, _device.Link, _device.Settings, _device.Network, TimeProvider.System);

        await Assert.ThrowsAsync<IOException>(() => sync.CreateLocallyAsync(Offer("Developer"), Guid.CreateVersion7(), Ct));
        await sync.SyncAsync(Ct);

        var saved = Assert.Single(_server.Live);
        Assert.Equal("Developer", saved.Summary.Title);
        Assert.Equal(saved.ETag, _device.Store.Offers[saved.Summary.Id].ETag);
    }

    [Fact]
    public async Task A_change_feed_that_does_not_move_on_stops_the_sync_instead_of_running_forever()
    {
        var feed = new StuckFeed();
        using var sync = new OfferSync(_device.Store, _device.Queue, _device.Link, feed, _device.Settings, _device.Network, TimeProvider.System);

        var result = await sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Unavailable, result.Outcome);
        Assert.Equal(2, feed.Calls);
        Assert.Equal("same", _device.Settings.Values[OfferSync.TokenKey]);
    }

    /// <summary>Always says there is more, from the same place (gives up after a few calls, so a test cannot hang).</summary>
    private sealed class StuckFeed : ISyncFeed
    {
        public int Calls { get; private set; }

        public Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken) =>
            ++Calls > 10
                ? throw new InvalidOperationException("The sync keeps reading a feed that does not move on.")
                : Task.FromResult(new ChangesPage([], "same", HasMore: true));
    }

    /// <summary>The app stops (an I/O error) at the next save of an offer; afterwards it works.</summary>
    private sealed class StoppingStore(MemoryOfferStore inner) : IOfferStore
    {
        public bool StopAtNextSave { get; set; }

        public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) => inner.GetStagesAsync(cancellationToken);

        public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) => inner.GetOffersAsync(cancellationToken);

        public Task<OfferDetail?> GetOfferAsync(Guid id, CancellationToken cancellationToken) => inner.GetOfferAsync(id, cancellationToken);

        public Task SaveStagesAsync(IReadOnlyList<Stage> stages, CancellationToken cancellationToken) => inner.SaveStagesAsync(stages, cancellationToken);

        public Task SaveAsync(OfferDetail offer, CancellationToken cancellationToken)
        {
            if (StopAtNextSave)
            {
                StopAtNextSave = false;
                return Task.FromException(new IOException("The app stopped."));
            }

            return inner.SaveAsync(offer, cancellationToken);
        }

        public Task RemoveAsync(Guid id, CancellationToken cancellationToken) => inner.RemoveAsync(id, cancellationToken);

        public Task ClearAsync(CancellationToken cancellationToken) => inner.ClearAsync(cancellationToken);
    }

    [Fact]
    public async Task Drops_and_reports_an_offer_added_here_that_another_device_saved_first()
    {
        var other = _server.Create(Offer("Saved on the web", "https://justjoin.it/job-offer/acme-net"), Guid.NewGuid());
        var created = await CreateHereAsync("Added offline", "https://justjoin.it/job-offer/acme-net?utm_source=x");
        await _device.Sync.ChangeStageLocallyAsync(created.Summary.Id, StageId.Rejected, Ct);

        var result = await _device.Sync.SyncAsync(Ct);

        var problem = Assert.Single(result.Problems);
        Assert.Equal(new SyncProblem(SyncProblemKind.Duplicate, created.Summary.Id, "Added offline", other.Summary.Id), problem);
        Assert.Empty(_device.Queue.Changes);
        Assert.Equal(other.Summary.Id, Assert.Single(_device.Store.Offers.Keys));
    }

    [Fact]
    public async Task The_later_stage_change_wins_when_another_device_changed_the_offer()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        _device.Network.IsOnline = false;
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        _server.ChangeStage(offer.Summary.Id, StageId.TechnicalInterview, _server.Get(offer.Summary.Id).ETag!);
        _device.Network.IsOnline = true;

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Empty(result.Problems);
        Assert.Equal(StageId.Rejected, _server.Get(offer.Summary.Id).Summary.Stage);
        Assert.Equal(StageId.Rejected, _device.Store.Offers[offer.Summary.Id].Summary.Stage);
    }

    [Fact]
    public async Task Drops_and_reports_a_change_of_an_offer_deleted_elsewhere()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        _device.Network.IsOnline = false;
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        _server.Delete(offer.Summary.Id);
        _device.Network.IsOnline = true;

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(SyncProblemKind.Deleted, Assert.Single(result.Problems).Kind);
        Assert.Empty(_device.Store.Offers);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_note_is_shown_here_at_once_and_added_after_the_notes_written_elsewhere_once_even_when_the_answer_is_lost()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        _server.AppendNote(offer.Summary.Id, "From the web app", Guid.NewGuid());

        var local = await _device.Sync.AppendNoteLocallyAsync(offer.Summary.Id, "  Asked about the salary.  ", Ct);

        Assert.Equal("Asked about the salary.", local.Notes);
        Assert.Equal("Asked about the salary.", _device.Store.Offers[offer.Summary.Id].Notes);
        var waiting = Assert.Single(_device.Queue.Changes);
        Assert.Equal((PendingKind.AppendNote, "Asked about the salary."), (waiting.Kind, waiting.Note));

        _device.Link.Faults = call => call.StartsWith("note:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;
        Assert.Equal(SyncOutcome.Unavailable, (await _device.Sync.SyncAsync(Ct)).Outcome);
        _device.Link.Faults = _ => Fault.None;
        Assert.Equal(SyncOutcome.Synced, (await _device.Sync.SyncAsync(Ct)).Outcome);

        // Sent with the same key both times: added once, after the note written elsewhere, which stays.
        Assert.Equal("From the web app\n\nAsked about the salary.", _server.Get(offer.Summary.Id).Notes);
        Assert.Equal(_server.Get(offer.Summary.Id).Notes, _device.Store.Offers[offer.Summary.Id].Notes);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_note_that_does_not_fit_is_refused_here_or_reported_when_the_server_refuses_it()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        var id = offer.Summary.Id;
        await _device.Sync.SyncAsync(Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => _device.Sync.AppendNoteLocallyAsync(id, "   ", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => _device.Sync.AppendNoteLocallyAsync(id, new string('n', OfferSync.MaxNoteLength + 1), Ct));
        _device.Store.Offers[id] = _device.Store.Offers[id] with { Notes = new string('o', OfferSync.MaxNotesLength - 3) };
        await Assert.ThrowsAsync<ArgumentException>(() => _device.Sync.AppendNoteLocallyAsync(id, "ab", Ct));
        Assert.Empty(_device.Queue.Changes);
        _device.Store.Offers[id] = _device.Store.Offers[id] with { Notes = null };

        // The web app filled the notes meanwhile: the server refuses the note, which is dropped and reported.
        for (var i = 0; i < 3; i++)
        {
            _server.AppendNote(id, new string('w', OfferSync.MaxNoteLength), Guid.NewGuid());
        }

        _server.AppendNote(id, new string('w', OfferSync.MaxNoteLength - 10), Guid.NewGuid());
        await _device.Sync.AppendNoteLocallyAsync(id, "Mine", Ct);
        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Refused, id, "Developer"), Assert.Single(result.Problems));
        Assert.Empty(_device.Queue.Changes);
        Assert.Equal(_server.Get(id).Notes, _device.Store.Offers[id].Notes);
        Assert.DoesNotContain("Mine", _server.Get(id).Notes, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_refused_note_goes_alone_and_the_stage_change_made_after_it_is_still_sent()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        var id = offer.Summary.Id;
        await _device.Sync.SyncAsync(Ct);
        for (var i = 0; i < 3; i++)
        {
            _server.AppendNote(id, new string('w', OfferSync.MaxNoteLength), Guid.NewGuid());
        }

        _server.AppendNote(id, new string('w', OfferSync.MaxNoteLength - 10), Guid.NewGuid());
        await _device.Sync.AppendNoteLocallyAsync(id, "Mine", Ct);
        await _device.Sync.ChangeStageLocallyAsync(id, StageId.TechnicalInterview, Ct);

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Refused, id, "Developer"), Assert.Single(result.Problems));
        Assert.Equal(StageId.TechnicalInterview, _server.Get(id).Summary.Stage);
        Assert.Empty(_device.Queue.Changes);
        Assert.Equal(_server.Get(id).Notes, _device.Store.Offers[id].Notes);
        Assert.Equal(StageId.TechnicalInterview, _device.Store.Offers[id].Summary.Stage);
    }

    [Fact]
    public async Task A_note_of_an_offer_added_here_is_sent_after_the_offer()
    {
        var created = await CreateHereAsync("Developer");
        await _device.Sync.AppendNoteLocallyAsync(created.Summary.Id, "Found on a meetup.", Ct);

        Assert.Equal(SyncOutcome.Synced, (await _device.Sync.SyncAsync(Ct)).Outcome);

        Assert.Equal("Found on a meetup.", _server.Get(created.Summary.Id).Notes);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_reminder_made_here_is_sent_once_even_when_the_answer_is_lost_and_marked_done_later()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        var due = DateTimeOffset.UtcNow.AddDays(3);

        var reminder = await _device.Sync.AddReminderLocallyAsync(offer.Summary.Id, due, "  Call back  ", Ct);
        Assert.Equal("Call back", _device.Reminders.Reminders[reminder.Id].Text);

        _device.Link.Faults = call => call.StartsWith("reminder:", StringComparison.Ordinal) ? Fault.LostAnswer : Fault.None;
        Assert.Equal(SyncOutcome.Unavailable, (await _device.Sync.SyncAsync(Ct)).Outcome);
        _device.Link.Faults = _ => Fault.None;

        // The key expired meanwhile: the server says the ID is taken, which means it was saved; the reminder stays here.
        _server.ForgetIdempotencyKeys();
        var retried = await _device.Sync.SyncAsync(Ct);
        Assert.Equal(SyncOutcome.Synced, retried.Outcome);
        Assert.Empty(retried.Problems);
        Assert.True(_device.Reminders.Reminders.ContainsKey(reminder.Id));

        var saved = Assert.Single(_server.Reminders.Values);
        Assert.Equal((reminder.Id, offer.Summary.Id, "Call back"), (saved.Reminder.Id, saved.Reminder.OfferId, saved.Reminder.Text));
        Assert.Empty(_device.Queue.Changes);

        Assert.True(await _device.Sync.CompleteReminderLocallyAsync(reminder.Id, Ct));
        Assert.False(await _device.Sync.CompleteReminderLocallyAsync(reminder.Id, Ct));
        Assert.NotNull(_device.Reminders.Reminders[reminder.Id].DoneAt);
        await _device.Sync.SyncAsync(Ct);
        Assert.NotNull(_server.Reminders[reminder.Id].Reminder.DoneAt);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task Reminders_made_or_deleted_elsewhere_arrive_and_go_with_their_offer()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        var other = _server.Create(Offer("Tester"), Guid.NewGuid());
        var fromWeb = _server.CreateReminder(new Reminder(Guid.CreateVersion7(), offer.Summary.Id, DateTimeOffset.UtcNow.AddDays(1), "From the web app", null), Guid.NewGuid());
        var ofOther = _server.CreateReminder(new Reminder(Guid.CreateVersion7(), other.Summary.Id, DateTimeOffset.UtcNow.AddDays(1), "Of the tester offer", null), Guid.NewGuid());

        await _device.Sync.SyncAsync(Ct);
        Assert.Equal(["From the web app", "Of the tester offer"], _device.Reminders.Reminders.Values.Select(r => r.Text).Order());

        _server.DeleteReminder(fromWeb.Id);
        _server.Delete(other.Summary.Id);
        await _device.Sync.SyncAsync(Ct);

        Assert.Empty(_device.Reminders.Reminders);
        Assert.False(_device.Reminders.Reminders.ContainsKey(ofOther.Id));
    }

    [Fact]
    public async Task A_reminder_of_an_offer_deleted_elsewhere_goes_quietly_and_never_holds_the_offers_other_changes()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        var kept = _server.Create(Offer("Tester"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);

        var lost = await _device.Sync.AddReminderLocallyAsync(offer.Summary.Id, DateTimeOffset.UtcNow.AddDays(1), "Call back", Ct);
        await _device.Sync.AddReminderLocallyAsync(kept.Summary.Id, DateTimeOffset.UtcNow.AddDays(1), "Send the task", Ct);
        await _device.Sync.ChangeStageLocallyAsync(kept.Summary.Id, StageId.HrContact, Ct);
        _server.Delete(offer.Summary.Id);

        var result = await _device.Sync.SyncAsync(Ct);

        Assert.Equal(SyncOutcome.Synced, result.Outcome);
        Assert.False(_device.Reminders.Reminders.ContainsKey(lost.Id));
        Assert.Equal(StageId.HrContact, _server.Get(kept.Summary.Id).Summary.Stage);
        Assert.Equal("Send the task", Assert.Single(_server.Reminders.Values).Reminder.Text);
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task A_wrong_reminder_is_refused_here_and_clearing_the_local_copy_removes_the_reminders()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);

        await Assert.ThrowsAsync<ArgumentException>(() => _device.Sync.AddReminderLocallyAsync(offer.Summary.Id, DateTimeOffset.UtcNow, "   ", Ct));
        await Assert.ThrowsAsync<ArgumentException>(() => _device.Sync.AddReminderLocallyAsync(offer.Summary.Id, DateTimeOffset.UtcNow, new string('r', Reminder.MaxTextLength + 1), Ct));
        await Assert.ThrowsAsync<OfferNotFoundException>(() => _device.Sync.AddReminderLocallyAsync(Guid.CreateVersion7(), DateTimeOffset.UtcNow, "Call back", Ct));
        Assert.Empty(_device.Queue.Changes);

        await _device.Sync.AddReminderLocallyAsync(offer.Summary.Id, DateTimeOffset.UtcNow.AddDays(1), "Call back", Ct);
        await _device.Sync.ClearLocalCopyAsync(Ct);

        Assert.Empty(_device.Reminders.Reminders);
    }

    [Fact]
    public async Task A_refused_change_is_dropped_and_the_offer_shows_the_server_version_again()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        var other = await CreateHereAsync("Other");
        var refusing = new RefusingLink(_device.Link, "stage:", () => new ApiRejectedException("validation_failed", "400"));
        using var sync = new OfferSync(_device.Store, _device.Queue, refusing, _device.Link, _device.Settings, _device.Network, TimeProvider.System);

        var result = await sync.SyncAsync(Ct);

        Assert.Equal(new SyncProblem(SyncProblemKind.Refused, offer.Summary.Id, "Developer"), Assert.Single(result.Problems));
        Assert.Equal(StageId.Applied, _device.Store.Offers[offer.Summary.Id].Summary.Stage);
        Assert.Equal(offer.ETag, _device.Store.Offers[offer.Summary.Id].ETag);
        Assert.True(_server.Rows.ContainsKey(other.Summary.Id));
        Assert.Empty(_device.Queue.Changes);
    }

    [Fact]
    public async Task Keeps_the_local_state_of_offers_with_changes_still_waiting()
    {
        var offer = _server.Create(Offer("Developer"), Guid.NewGuid());
        await _device.Sync.SyncAsync(Ct);
        await _device.Sync.ChangeStageLocallyAsync(offer.Summary.Id, StageId.Rejected, Ct);
        _server.ChangeStage(offer.Summary.Id, StageId.TechnicalInterview, _server.Get(offer.Summary.Id).ETag!);

        // Changed elsewhere on every attempt: the change keeps waiting while the pull brings the server's version.
        var conflicting = new RefusingLink(_device.Link, "stage:", () => new OfferChangedException());
        using var sync = new OfferSync(_device.Store, _device.Queue, conflicting, _device.Link, _device.Settings, _device.Network, TimeProvider.System);
        var result = await sync.SyncAsync(Ct);

        Assert.Equal(new SyncResult(SyncOutcome.Synced, 1, []), result with { Problems = [] });
        Assert.Empty(result.Problems);
        Assert.Equal(StageId.Rejected, _device.Store.Offers[offer.Summary.Id].Summary.Stage);
    }

    [Fact]
    public async Task Pulls_every_page_and_removes_offers_deleted_elsewhere()
    {
        var offers = Enumerable.Range(1, 7).Select(i => _server.Create(Offer($"Offer {i}"), Guid.NewGuid())).ToList();
        await _device.Sync.SyncAsync(Ct);
        Assert.Equal(7, _device.Store.Offers.Count);
        Assert.Equal(OfferData.Stages.Length, _device.Store.Stages.Count);

        _server.Delete(offers[0].Summary.Id);
        _device.Link.Calls.Clear();
        await _device.Sync.SyncAsync(Ct);

        Assert.Equal(6, _device.Store.Offers.Count);
        Assert.DoesNotContain(offers[0].Summary.Id, _device.Store.Offers.Keys);
        Assert.Equal(["changes:7"], _device.Link.Calls);
        Assert.Equal("8", _device.Settings.Values[OfferSync.TokenKey]);
    }

    [Fact]
    public async Task Reads_everything_again_when_the_token_is_refused()
    {
        _server.Create(Offer("Developer"), Guid.NewGuid());
        _device.Settings.Values[OfferSync.TokenKey] = "bad";
        var refusing = new RefusingLink(_device.Link, "changes:bad", () => new ApiRejectedException("invalid_token", "400"));
        using var sync = new OfferSync(_device.Store, _device.Queue, _device.Link, refusing, _device.Settings, _device.Network, TimeProvider.System);

        await sync.SyncAsync(Ct);

        Assert.Single(_device.Store.Offers);
        Assert.Equal("1", _device.Settings.Values[OfferSync.TokenKey]);
    }

    /// <summary>Fails the stage changes ("stage:") or the feed request with a token ("changes:token"); passes the others on.</summary>
    private sealed class RefusingLink(ServerLink link, string prefix, Func<Exception> failure) : IOfferClient, ISyncFeed
    {
        public Task<IReadOnlyList<Stage>> GetStagesAsync(CancellationToken cancellationToken) => link.GetStagesAsync(cancellationToken);

        public Task<IReadOnlyList<OfferSummary>> GetOffersAsync(CancellationToken cancellationToken) => link.GetOffersAsync(cancellationToken);

        public Task<OfferDetail> GetOfferAsync(Guid id, CancellationToken cancellationToken) => link.GetOfferAsync(id, cancellationToken);

        public Task<OfferDetail> ChangeStageAsync(Guid id, StageId stage, string eTag, CancellationToken cancellationToken) =>
            prefix == "stage:" ? Task.FromException<OfferDetail>(failure()) : link.ChangeStageAsync(id, stage, eTag, cancellationToken);

        public Task<OfferDetail> SetCvAsync(Guid id, OfferCv? cv, string eTag, CancellationToken cancellationToken) =>
            link.SetCvAsync(id, cv, eTag, cancellationToken);

        public Task AddCvPdfAsync(Guid id, CancellationToken cancellationToken) =>
            prefix == "cvPdf:" ? Task.FromException(failure()) : link.AddCvPdfAsync(id, cancellationToken);

        public Task<OfferDetail> CreateAsync(NewOffer offer, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.CreateAsync(offer, idempotencyKey, cancellationToken);

        public Task<Reminder> CreateReminderAsync(Reminder reminder, Guid idempotencyKey, CancellationToken cancellationToken) =>
            prefix == "reminder:" ? Task.FromException<Reminder>(failure()) : link.CreateReminderAsync(reminder, idempotencyKey, cancellationToken);

        public Task<Reminder> CompleteReminderAsync(Guid reminderId, Guid idempotencyKey, CancellationToken cancellationToken) =>
            link.CompleteReminderAsync(reminderId, idempotencyKey, cancellationToken);

        public Task<OfferDetail> AppendNoteAsync(Guid id, string note, Guid idempotencyKey, CancellationToken cancellationToken) =>
            prefix == "note:" ? Task.FromException<OfferDetail>(failure()) : link.AppendNoteAsync(id, note, idempotencyKey, cancellationToken);

        public Task<DuplicateCheck> FindDuplicatesAsync(string? url, string? company, string? title, CancellationToken cancellationToken) =>
            link.FindDuplicatesAsync(url, company, title, cancellationToken);

        public Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken) =>
            $"changes:{since}" == prefix ? Task.FromException<ChangesPage>(failure()) : link.GetChangesAsync(since, cancellationToken);
    }
}
