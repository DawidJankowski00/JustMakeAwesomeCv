using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;

namespace Jmac.Desktop.Core.Accounts;

/// <summary>
/// The local copy belongs to one account. Signing in with another account on this computer clears it
/// first, so nobody sees the previous account's offers (also offline) and no change waiting to be sent goes
/// to the wrong account; signing in again with the same account after the session ended keeps it all.
/// Signing out on purpose clears it.
/// </summary>
public sealed class LocalAccountData(OfferSync sync, IPendingChanges queue, ISettingsStore settings, Cvs.ICvPdfs? pdfs = null)
{
    private const string OwnerKey = "account.owner";

    /// <summary>The account's identity on this computer: the sign-in method and the e-mail address.</summary>
    public static string Key(Account account)
    {
        ArgumentNullException.ThrowIfNull(account);
        return $"{account.Method}:{(account.Email ?? account.Name ?? string.Empty).Trim().ToUpperInvariant()}";
    }

    /// <summary>Called after every sign-in, before the app shows any data.</summary>
    public async Task UseAsync(Account account, CancellationToken cancellationToken)
    {
        var key = Key(account);
        if (await settings.GetAsync(OwnerKey, cancellationToken) != key)
        {
            // Nobody's first: another process (the MCP server) that syncs for the previous account stops at its next sync,
            // and none starts between the clearing and the new owner.
            await settings.SetAsync(OwnerKey, null, cancellationToken);
            await ClearAsync(cancellationToken);
            await settings.SetAsync(OwnerKey, key, cancellationToken);
        }
    }

    /// <summary>Called when the user signs out: nothing of the account stays on this computer.</summary>
    public async Task ForgetAsync(CancellationToken cancellationToken)
    {
        await settings.SetAsync(OwnerKey, null, cancellationToken);
        await ClearAsync(cancellationToken);
    }

    /// <summary>
    /// Clears the offline copy, pending changes, cached PDFs and sync position while keeping the signed-in account
    /// (for example after restoring an older server database backup, so the next sync starts from version 0).
    /// </summary>
    public Task ResetLocalCopyAsync(CancellationToken cancellationToken) => ClearAsync(cancellationToken);

    /// <summary>Whether the local copy is this account's (another process may sync it for the account then).</summary>
    public async Task<bool> IsOwnerAsync(Account account, CancellationToken cancellationToken) =>
        await settings.GetAsync(OwnerKey, cancellationToken) == Key(account);

    /// <summary>
    /// Whether the local copy belongs to an account: false after signing out (or before the first sign-in), when the next
    /// sign-in clears it.
    /// </summary>
    public async Task<bool> HasOwnerAsync(CancellationToken cancellationToken) =>
        await settings.GetAsync(OwnerKey, cancellationToken) is not null;

    /// <summary>Changes waiting to be sent (signing out drops them).</summary>
    public async Task<int> WaitingChangesAsync(CancellationToken cancellationToken) =>
        (await queue.GetAsync(cancellationToken)).Count;

    /// <summary>Stops a running sync first, so it cannot write the account's data back afterwards.</summary>
    private async Task ClearAsync(CancellationToken cancellationToken)
    {
        await sync.ClearLocalCopyAsync(cancellationToken);
        if (pdfs is not null)
        {
            await pdfs.ClearAsync(cancellationToken);
        }
    }
}
