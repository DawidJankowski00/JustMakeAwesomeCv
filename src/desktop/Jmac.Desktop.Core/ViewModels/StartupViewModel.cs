using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>
/// The first page: starts the local API (local edition), restores the sign-in and opens the right page — the
/// first-run page once, then the offers; a server build without a remembered account goes to the sign-in page.
/// </summary>
public sealed partial class StartupViewModel(
    ILocalApi localApi,
    IAuthService auth,
    LocalAccountData accountData,
    SettingsService settings,
    INavigator navigator,
    IDesktopShell shell,
    PendingWebApp? pendingWebApp = null,
    ILocalAdminClient? localAdmin = null) : ObservableObject
{
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(StartCommand))]
    public partial bool IsStarting { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasError))]
    public partial string? Error { get; set; }

    public bool HasError => Error is not null;

    public bool CanOpenLog => localApi.Enabled;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task StartAsync(CancellationToken cancellationToken)
    {
        Error = null;
        IsStarting = true;
        try
        {
            if (localApi.Enabled)
            {
                var started = await localApi.StartAsync(cancellationToken);
                if (!started.Ready)
                {
                    Error = Texts.Format("startup.failed", started.Message ?? string.Empty);
                    return;
                }
            }

            if (await auth.RestoreAsync(cancellationToken) && auth.Current is { } account)
            {
                await accountData.UseAsync(account, cancellationToken);
                if (localApi.Enabled && !await settings.IsFirstRunDoneAsync(cancellationToken))
                {
                    await navigator.ShowFirstRunAsync();
                    return;
                }

                await navigator.ShowMainAsync();
                await OpenPendingWebAppAsync(cancellationToken);
                return;
            }

            if (localApi.Enabled)
            {
                // The API runs but refused this computer's key: nothing the user can type helps here.
                Error = Texts.Get("startup.signInFailed");
                return;
            }

            await navigator.ShowSignInAsync();
        }
        finally
        {
            IsStarting = false;
        }
    }

    /// <summary>The app was started by the web app's sign-in button: its page opens signed in.</summary>
    private async Task OpenPendingWebAppAsync(CancellationToken cancellationToken)
    {
        if (pendingWebApp?.Take() is not { } returnPath || !localApi.Enabled || localAdmin is null)
        {
            return;
        }

        try
        {
            var ticket = await localAdmin.CreateBrowserTicketAsync(cancellationToken);
            await shell.OpenAsync(LocalWebAppUrl.ForTicket(localApi.BaseAddress, ticket.Ticket, returnPath));
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            // The app is open now: its settings and the tray open the web app too, and say what is wrong.
        }
    }

    private bool CanStart() => !IsStarting;

    [RelayCommand]
    private Task OpenLogAsync() => shell.OpenPathAsync(localApi.LogPath);
}
