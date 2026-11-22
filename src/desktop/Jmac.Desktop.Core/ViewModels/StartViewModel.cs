using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>Whether the app can talk to the API right now.</summary>
public enum ConnectionState
{
    Unknown,
    Online,
    Offline,
    Unavailable,
}

/// <summary>The start page: the signed-in account, the connection to the API, sign-out.</summary>
public sealed partial class StartViewModel(IUserClient users, IAuthService auth, INavigator navigator, INetworkStatus network, LocalAccountData accountData) : ObservableObject
{
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SignedInAs), nameof(AiQuota))]
    public partial CurrentUser? User { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ConnectionText))]
    public partial ConnectionState Connection { get; set; }

    [ObservableProperty]
    public partial bool IsLoading { get; set; }

    /// <summary>Shown after the first "Sign out" while changes wait to be sent; a second click signs out.</summary>
    [ObservableProperty]
    public partial string? SignOutWarning { get; set; }

    /// <summary>How many waiting changes the warning named (0: no warning).</summary>
    private int _warnedFor;

    /// <summary>The account name: from the API, or from the sign-in while the API cannot be reached.</summary>
    public string? SignedInAs =>
        (User?.DisplayName ?? User?.Email ?? auth.Current?.Name ?? auth.Current?.Email) is { } name
            ? Texts.Format("start.signedInAs", name)
            : null;

    public string? AiQuota => User is null ? null : Texts.Format("start.aiQuota", User.AiDailyRequestQuota);

    public string? ConnectionText => Connection switch
    {
        ConnectionState.Online => Texts.Get("status.online"),
        ConnectionState.Offline => Texts.Get("status.offline"),
        ConnectionState.Unavailable => Texts.Get("status.unavailable"),
        _ => null,
    };

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        // The warning was about the changes waiting then; it is checked again on the next click.
        SignOutWarning = null;
        _warnedFor = 0;
        if (!network.IsOnline)
        {
            Connection = ConnectionState.Offline;
            OnPropertyChanged(nameof(SignedInAs));
            return;
        }

        IsLoading = true;
        try
        {
            User = await users.GetCurrentUserAsync(cancellationToken);
            Connection = ConnectionState.Online;
        }
        catch (Exception failure) when (failure is ApiUnavailableException or ApiRejectedException)
        {
            Connection = ConnectionState.Unavailable;
            OnPropertyChanged(nameof(SignedInAs));
        }
        catch (SessionExpiredException)
        {
            await auth.SignOutAsync(cancellationToken);
            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsLoading = false;
        }
    }

    [RelayCommand]
    private async Task SignOutAsync(CancellationToken cancellationToken)
    {
        // Changes not sent yet would be lost: the first click says so, the second signs out anyway. If the number
        // changed since the warning (sent in the background, or new ones), the user is told again.
        var waiting = await accountData.WaitingChangesAsync(cancellationToken);
        if (waiting > 0 && waiting != _warnedFor)
        {
            SignOutWarning = Texts.Format("start.signOutWaiting", waiting);
            _warnedFor = waiting;
            return;
        }

        SignOutWarning = null;
        _warnedFor = 0;

        // Signing out on purpose leaves nothing of the account on this computer.
        await accountData.ForgetAsync(cancellationToken);
        await auth.SignOutAsync(cancellationToken);
        User = null;
        await navigator.ShowSignInAsync();
    }
}
