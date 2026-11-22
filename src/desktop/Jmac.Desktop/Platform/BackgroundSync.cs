using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.ViewModels;
using Jmac.Desktop.Infrastructure.Files;
using Microsoft.Maui.Networking;

namespace Jmac.Desktop.Platform;

/// <summary>
/// Syncs the offers while the app is open: every two minutes, as soon as the network comes back and when
/// files in the offer folders change, only when someone is signed in. It runs the offer list's load (which also checks whose data is shown), so the
/// list, the status line and the "not sent yet" markers follow; a sync already running is not started twice.
/// </summary>
public sealed class BackgroundSync(OffersViewModel offers, IAuthService auth, WorkingFolderWatcher watcher) : IDisposable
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
        watcher.Changed += OnFilesChanged;

        // The working folder is watched from the start, not from the first timed sync.
        _ = WatchAsync();
    }

    public void Dispose()
    {
        _timer?.Stop();
        Connectivity.Current.ConnectivityChanged -= OnConnectivityChanged;
        watcher.Changed -= OnFilesChanged;
    }

    private void OnFilesChanged(object? sender, EventArgs e) => MainThread.BeginInvokeOnMainThread(Run);

    private void OnConnectivityChanged(object? sender, ConnectivityChangedEventArgs e)
    {
        if (e.NetworkAccess == NetworkAccess.Internet)
        {
            MainThread.BeginInvokeOnMainThread(Run);
        }
    }

    private void Run()
    {
        if (auth.Current is null)
        {
            return;
        }

        // Watches the working folder from the settings (it may have changed since the last run).
        _ = WatchAsync();
        if (offers.LoadCommand.CanExecute(null))
        {
            offers.LoadCommand.Execute(null);
        }
    }

    private async Task WatchAsync()
    {
        try
        {
            await watcher.StartAsync(CancellationToken.None);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A folder that cannot be watched: the timed sync still runs.
        }
    }
}
