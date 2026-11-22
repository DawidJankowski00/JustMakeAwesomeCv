using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Platform;

namespace Jmac.Desktop;

public partial class AppShell : Shell
{
    private readonly IAuthService _auth;
    private readonly INavigator _navigator;
    private readonly LocalAccountData _accountData;
    private bool _started;

    public AppShell(IAuthService auth, INavigator navigator, LocalAccountData accountData)
    {
        _accountData = accountData;
        InitializeComponent();
        Routing.RegisterRoute(Platform.ShellNavigator.NewOfferRoute, typeof(Views.NewOfferPage));
        _auth = auth;
        _navigator = navigator;
    }

    /// <summary>A remembered Microsoft account opens the app directly; otherwise the sign-in page stays.</summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        if (_started)
        {
            return;
        }

        _started = true;
        if (await _auth.RestoreAsync(CancellationToken.None) && _auth.Current is { } account)
        {
            await _accountData.UseAsync(account, CancellationToken.None);
            await _navigator.ShowMainAsync();
        }
    }
}
