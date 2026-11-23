using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The computer's locks as a list of what happened: "sync+" taken, "sync-" released (with the state then).</summary>
internal sealed class RecordingLocks(Func<string> state) : ILocalLocks
{
    public List<string> Events { get; } = [];

    public Task<IAsyncDisposable> SyncAsync(CancellationToken cancellationToken) => TakeAsync("sync");

    public Task<IAsyncDisposable> WriteAsync(CancellationToken cancellationToken) => TakeAsync("write");

    private Task<IAsyncDisposable> TakeAsync(string name)
    {
        Events.Add($"{name}+ {state()}");
        return Task.FromResult<IAsyncDisposable>(new Release(() => Events.Add($"{name}- {state()}")));
    }

    private sealed class Release(Action released) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            released();
            return ValueTask.CompletedTask;
        }
    }
}

/// <summary>
/// The sync engine and the account's local data with the locks the desktop app and the MCP server share: what each
/// holds them for.
/// </summary>
public sealed class LocalLocksTests : IDisposable
{
    private readonly MemoryOfferStore _store = new();
    private readonly MemoryPendingChanges _queue = new();
    private readonly MemorySettingsStore _settings = new();
    private readonly FakeOfferClient _client = new();
    private readonly RecordingLocks _locks;
    private readonly OfferSync _sync;

    public LocalLocksTests()
    {
        _locks = new RecordingLocks(() => $"{_queue.Changes.Count}/{_store.Offers.Count}");
        _sync = new OfferSync(_store, _queue, _client, _client, _settings, new FakeNetwork(), TimeProvider.System, locks: _locks);
    }

    public void Dispose() => _sync.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static NewOffer Offer() => new(null, "Developer", "Acme", null, WorkMode.Remote, null, StageId.Applied);

    [Fact]
    public async Task A_change_made_here_is_saved_whole_while_the_computers_write_lock_is_held()
    {
        var created = await _sync.CreateLocallyAsync(Offer(), Guid.CreateVersion7(), Ct);
        await _sync.ChangeStageLocallyAsync(created.Summary.Id, StageId.HrContact, Ct);

        // The waiting change and the offer are saved inside one hold: another process never sees one without the other.
        Assert.Equal(["write+ 0/0", "write- 1/1", "write+ 1/1", "write- 2/1"], _locks.Events);
    }

    [Fact]
    public async Task A_sync_holds_the_computers_sync_lock_and_asks_whether_it_may_run_while_holding_it()
    {
        await _sync.CreateLocallyAsync(Offer(), Guid.CreateVersion7(), Ct);
        _locks.Events.Clear();

        var stopped = await _sync.SyncAsync(
            _ =>
            {
                _locks.Events.Add("may run?");
                return Task.FromResult(false);
            },
            Ct);

        Assert.Equal(SyncOutcome.Stopped, stopped.Outcome);
        Assert.Equal(["sync+ 1/1", "may run?", "sync- 1/1"], _locks.Events);
        Assert.DoesNotContain(_client.Calls, call => call.StartsWith("create", StringComparison.Ordinal));
        Assert.Single(_queue.Changes);

        _locks.Events.Clear();
        var synced = await _sync.SyncAsync(_ => Task.FromResult(true), Ct);

        Assert.Equal(SyncOutcome.Synced, synced.Outcome);
        Assert.Equal("sync+ 1/1", _locks.Events[0]);
        Assert.Equal("sync- 0/1", _locks.Events[^1]);
        Assert.Contains("write+ 1/1", _locks.Events);
        Assert.Empty(_queue.Changes);
    }

    [Fact]
    public async Task Clearing_the_local_copy_waits_for_the_computers_sync_lock()
    {
        await _sync.CreateLocallyAsync(Offer(), Guid.CreateVersion7(), Ct);
        _locks.Events.Clear();

        await _sync.ClearLocalCopyAsync(Ct);

        // Another process's sync finishes first and cannot write the account's data back afterwards.
        Assert.Equal(["sync+ 1/1", "write+ 1/1", "write- 0/0", "sync- 0/0"], _locks.Events);
    }

    [Fact]
    public async Task Switching_accounts_leaves_the_local_copy_ownerless_while_it_is_cleared()
    {
        var owner = new RecordingLocks(() => _settings.Values.GetValueOrDefault("account.owner") ?? "nobody");
        using var sync = new OfferSync(_store, _queue, _client, _client, _settings, new FakeNetwork(), TimeProvider.System, locks: owner);
        var accounts = new LocalAccountData(sync, _queue, _settings);
        var ada = new Account("ada@example.com", null, SignInMethod.Microsoft);
        var bob = new Account("bob@example.com", null, SignInMethod.Microsoft);
        await accounts.UseAsync(ada, Ct);
        Assert.True(await accounts.IsOwnerAsync(ada, Ct));
        owner.Events.Clear();

        await accounts.UseAsync(bob, Ct);

        // A sync for Ada in another process checks the owner under the sync lock: while clearing there is none.
        Assert.Equal(["sync+ nobody", "write+ nobody", "write- nobody", "sync- nobody"], owner.Events);
        Assert.True(await accounts.IsOwnerAsync(bob, Ct));
        Assert.False(await accounts.IsOwnerAsync(ada, Ct));

        owner.Events.Clear();
        await accounts.ForgetAsync(Ct);

        Assert.Equal(["sync+ nobody", "write+ nobody", "write- nobody", "sync- nobody"], owner.Events);
        Assert.False(await accounts.IsOwnerAsync(bob, Ct));
    }
}
