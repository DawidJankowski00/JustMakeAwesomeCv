using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.ViewModels;
using Microsoft.Maui.Networking;

namespace Jmac.Desktop.Platform;

/// <summary>
/// Syncs the offers while the app is open: every two minutes and as soon as the network comes back, only
/// when someone is signed in. It runs the offer list's load (which also checks whose data is shown), so the
/// list, the status line and the "not sent yet" markers follow; a sync already running is not started twice.
/// </summary>
public sealed class BackgroundSync(OffersViewModel offers, IAuthService auth) : IDisposable
{
    public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2);

    private IDispatcherTimer? _timer;

    public void Start(IDispatcher dispatcher)
    {
        if (_timer is not null)
        {
            return;
        }

        _timer = dispatcher.CreateTimer();
        _timer.Interval = Interval;
        _timer.Tick += (_, _) => Run();
        _timer.Start();
        Connectivity.Current.ConnectivityChanged += OnConnectivityChanged;
    }

    public void Dispose()
    {
        _timer?.Stop();
        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
    }

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        if (e.NetworkAccess == NetworkAccess.Internet)
        {
            MainThread.BeginInvokeOnMainThread(Run);
        }
    }

    private void Run()
    {
        if (auth.Current is not null && offers.LoadCommand.CanExecute(null))
        {
            offers.LoadCommand.Execute(null);
        }
    }
}
