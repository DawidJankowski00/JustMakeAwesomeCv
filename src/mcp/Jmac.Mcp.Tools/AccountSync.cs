using System.Threading.Channels;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Jmac.Mcp.Tools;

/// <summary>How the server's last sync with the user's account went.</summary>
public enum AccountSyncState
{
    /// <summary>Not tried yet.</summary>
    None,

    /// <summary>The desktop app's build has no Microsoft sign-in (or never ran): only the desktop app syncs.</summary>
    NotConfigured,

    /// <summary>Nobody is signed in to the desktop app (or the session ended): nothing is synced until the user signs in there.</summary>
    SignedOut,

    /// <summary>The local copy is not the signed-in account's (it is being switched): nothing was synced.</summary>
    NotOwner,

    Synced,

    Offline,

    /// <summary>The server could not be reached; the next sync tries again.</summary>
    Unavailable,

    Failed,
}

/// <summary>
/// Syncs the local data with the user's account while Claude uses the server, so its changes reach the account (and changes
/// made elsewhere reach Claude) without the desktop app open. It uses the desktop app's sign-in (the shared, system-encrypted
/// token cache; the server never signs in by itself) and the same sync engine, which never runs at once with the desktop
/// app's and syncs only a local copy that belongs to the signed-in account.
/// </summary>
public sealed partial class AccountSync(LocalData data, TimeProvider time, ILogger<AccountSync> logger) : BackgroundService
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    /// <summary>After a change the sync comes soon, not at once, so a few changes in a row go together.</summary>
    public static readonly TimeSpan AfterChange = TimeSpan.FromSeconds(5);

    private readonly Channel<bool> _requests = Channel.CreateBounded<bool>(new BoundedChannelOptions(1) { FullMode = BoundedChannelFullMode.DropWrite });

    public AccountSyncState LastState { get; private set; }

    /// <summary>Asks for a sync soon (a change was saved here).</summary>
    public void Request() => _requests.Writer.TryWrite(true);

    /// <summary>One sync with the account, when the desktop app's sign-in allows it.</summary>
    public async Task<AccountSyncState> RunOnceAsync(CancellationToken cancellationToken)
    {
        var previous = LastState;
        LastState = await TryRunAsync(cancellationToken);
        if (LastState != previous)
        {
            // Written when it changes, not every few minutes.
            Log.Changed(logger, LastState);
        }

        return LastState;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!data.Available)
        {
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            await RunOnceAsync(stoppingToken);
            if (await WaitAsync(stoppingToken))
            {
                await Task.Delay(AfterChange, time, stoppingToken);
            }
        }
    }

    /// <summary>Waits for the next sync; true when a change asked for it.</summary>
    private async Task<bool> WaitAsync(CancellationToken stoppingToken)
    {
        using var wait = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
        var timer = Task.Delay(Interval, time, wait.Token);
        var request = _requests.Reader.WaitToReadAsync(wait.Token).AsTask();
        var first = await Task.WhenAny(timer, request);
        await wait.CancelAsync();
        stoppingToken.ThrowIfCancellationRequested();
        var requested = first == request && _requests.Reader.TryRead(out _);
        return requested;
    }

    private async Task<AccountSyncState> TryRunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var auth = data.Auth;
            if (!auth.Methods.Local && !auth.Methods.Microsoft)
            {
                return AccountSyncState.NotConfigured;
            }

            // Read again every time: the user may have signed out or into another account in the desktop app meanwhile.
            if (!await auth.RestoreAsync(cancellationToken) || auth.Current is not { } account)
            {
                return AccountSyncState.SignedOut;
            }

            // Checked while the sync holds the computer's sync lock, so the desktop app cannot switch accounts in between.
            var result = await data.Sync.SyncAsync(token => data.Account.IsOwnerAsync(account, token), cancellationToken);
            return result.Outcome switch
            {
                SyncOutcome.Synced => AccountSyncState.Synced,
                SyncOutcome.Offline => AccountSyncState.Offline,
                SyncOutcome.Unavailable => AccountSyncState.Unavailable,
                _ => AccountSyncState.NotOwner,
            };
        }
        catch (SessionExpiredException)
        {
            return AccountSyncState.SignedOut;
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            // The next sync tries again; the tools keep working on the local data.
            Log.Failed(logger, exception);
            return AccountSyncState.Failed;
        }
    }

    private static partial class Log
    {
        [LoggerMessage(Level = LogLevel.Information, Message = "Sync with the account: {State}")]
        public static partial void Changed(ILogger logger, AccountSyncState state);

        [LoggerMessage(Level = LogLevel.Warning, Message = "The sync with the account failed")]
        public static partial void Failed(ILogger logger, Exception exception);
    }
}
