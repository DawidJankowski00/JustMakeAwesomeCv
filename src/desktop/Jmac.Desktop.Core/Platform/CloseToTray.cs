using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Platform;

/// <summary>
/// What closing the window does: it hides it in the tray, so the local server, the web app and the browser extension keep
/// working. Only <see cref="Quit"/>, Windows signing out, or a missing tray icon make it end the app.
/// </summary>
public sealed class CloseToTray(ISettingsStore settings, ISystemNotifications? notifications = null)
{
    private const string ToldKey = "tray.closeTold";

    private bool _quitting;
    private bool _told;

    /// <summary>The user chose to end the app: the window is not kept any more.</summary>
    public void Quit() => _quitting = true;

    /// <summary>
    /// True when the window is only hidden. Without a tray icon there would be no way back to a hidden window, and a
    /// computer that shuts down must not wait for this app.
    /// </summary>
    public bool Hides(bool trayIconShown, bool systemEnding) => trayIconShown && !systemEnding && !_quitting;

    /// <summary>Says where the app went the first time its window is closed on this computer (it never throws).</summary>
    public async Task TellOnceAsync(CancellationToken cancellationToken)
    {
        if (_told || notifications is not { IsSupported: true })
        {
            return;
        }

        _told = true;
        try
        {
            if (await settings.GetAsync(ToldKey, cancellationToken) == "true")
            {
                return;
            }

            await notifications.ShowAsync(new SystemNotice(Texts.Get("tray.closed.title"), Texts.Get("tray.closed.body"), null), cancellationToken);
            await settings.SetAsync(ToldKey, "true", cancellationToken);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Only a hint: the window is hidden either way, and the next start may say it.
        }
    }
}
