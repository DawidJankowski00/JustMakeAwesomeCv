using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Platform;

/// <summary>
/// System notifications: Windows notifications (the Windows App SDK, also for this unpackaged app). Clicking one opens the
/// offer list with the offer it names; when the app was closed, Windows starts it and the list shows that offer. macOS has
/// none yet (the reminders stay marked in the offer list).
/// </summary>
internal sealed class SystemNotifications(IServiceProvider services) : ISystemNotifications
{
    private const string OfferArgument = "offer";
    private int _started;

#if WINDOWS
    public bool IsSupported => true;
#else
    public bool IsSupported => false;
#endif

    public Task ShowAsync(SystemNotice notice, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(notice);
#if WINDOWS
        Start();
        var builder = new Microsoft.Windows.AppNotifications.Builder.AppNotificationBuilder()
            .AddText(notice.Title)
            .AddText(notice.Body);
        if (notice.OfferId is { } offerId)
        {
            builder.AddArgument(OfferArgument, offerId.ToString("N"));
        }

        Microsoft.Windows.AppNotifications.AppNotificationManager.Default.Show(builder.BuildNotification());
#endif
        return Task.CompletedTask;
    }

    /// <summary>
    /// Registers for clicks once, at the start: a click while the app runs opens the offer, and the click that started the app
    /// selects the offer in the list it shows first.
    /// </summary>
    public void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1)
        {
            return;
        }

#if WINDOWS
        var manager = Microsoft.Windows.AppNotifications.AppNotificationManager.Default;
        manager.NotificationInvoked += (_, clicked) => Open(clicked.Arguments.TryGetValue(OfferArgument, out var offer) ? offer : null, navigate: true);
        manager.Register();

        var activation = Microsoft.Windows.AppLifecycle.AppInstance.GetCurrent().GetActivatedEventArgs();
        if (activation.Kind == Microsoft.Windows.AppLifecycle.ExtendedActivationKind.AppNotification
            && activation.Data is Microsoft.Windows.AppNotifications.AppNotificationActivatedEventArgs started)
        {
            Open(started.Arguments.TryGetValue(OfferArgument, out var offer) ? offer : null, navigate: false);
        }
#endif
    }

    private void Open(string? offer, bool navigate)
    {
        var offerId = Guid.TryParse(offer, out var parsed) ? parsed : (Guid?)null;
        MainThread.BeginInvokeOnMainThread(async () =>
        {
            if (offerId is { } selected)
            {
                services.GetRequiredService<OffersViewModel>().SelectWhenShown(selected);
            }

            // At the start the app shows the list itself once it has signed in.
            if (navigate)
            {
#if WINDOWS
                // The window may be minimized or hidden in the tray.
                TrayIcon.ShowWindow();
#endif
                await services.GetRequiredService<INavigator>().ShowOffersAsync(offerId);
            }
        });
    }
}
