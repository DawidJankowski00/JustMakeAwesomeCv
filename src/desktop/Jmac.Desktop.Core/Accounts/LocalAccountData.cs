using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;

namespace Jmac.Desktop.Core.Accounts;

/// <summary>
/// The local copy belongs to one account. Signing in with another account on this computer clears it
/// first, so nobody sees the previous account's offers (also offline) and no change waiting to be sent goes
/// to the wrong account; signing in again with the same account after the session ended keeps it all.
/// Signing out on purpose clears it.
/// </summary>
public sealed class LocalAccountData(IOfferStore offers, IPendingChanges queue, ISettingsStore settings)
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
            await ClearAsync(cancellationToken);
            await settings.SetAsync(OwnerKey, key, cancellationToken);
        }
    }

    /// <summary>Called when the user signs out: nothing of the account stays on this computer.</summary>
    public async Task ForgetAsync(CancellationToken cancellationToken)
    {
        await ClearAsync(cancellationToken);
        await settings.SetAsync(OwnerKey, null, cancellationToken);
    }

    /// <summary>Changes waiting to be sent (signing out drops them).</summary>
    public async Task<int> WaitingChangesAsync(CancellationToken cancellationToken) =>
        (await queue.GetAsync(cancellationToken)).Count;

    private async Task ClearAsync(CancellationToken cancellationToken)
    {
        await offers.ClearAsync(cancellationToken);
        await queue.ClearAsync(cancellationToken);
        await settings.SetAsync(OfferSync.TokenKey, null, cancellationToken);
    }
}
