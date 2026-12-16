using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Platform;

/// <summary>
/// The tray icon (Windows): a click brings the window back, and its menu opens the local web app (local edition),
/// starts a new offer from the clipboard, or quits the app. Other systems have none.
/// </summary>
public sealed class TrayIcon(IServiceProvider services) : IDisposable
{
#if WINDOWS
    private H.NotifyIcon.TaskbarIcon? _icon;
#endif

    /// <summary>Shows the icon once the app's window exists.</summary>
    public void Start()
    {
#if WINDOWS
        if (_icon is not null)
        {
            return;
        }

        var menu = new Microsoft.UI.Xaml.Controls.MenuFlyout();
        menu.Items.Add(Item("tray.open", ShowWindow));
        if (services.GetService<ILocalApi>() is { Enabled: true })
        {
            menu.Items.Add(Item("tray.openWebApp", () => _ = OpenWebAppAsync()));
        }

        menu.Items.Add(Item("tray.newFromClipboard", () => _ = NewOfferFromClipboardAsync()));
        menu.Items.Add(new Microsoft.UI.Xaml.Controls.MenuFlyoutSeparator());
        menu.Items.Add(Item("tray.quit", Quit));

        _icon = new H.NotifyIcon.TaskbarIcon
        {
            ToolTipText = Texts.Get("app.title"),
            ContextFlyout = menu,
            MenuActivation = H.NotifyIcon.Core.PopupActivationMode.RightClick,
            NoLeftClickDelay = true,
            LeftClickCommand = new CommunityToolkit.Mvvm.Input.RelayCommand(ShowWindow),
        };

        // The app's icon (next to the program in the installed app); a plain letter otherwise.
        var file = Path.Combine(AppContext.BaseDirectory, "appicon.ico");
        if (File.Exists(file))
        {
            _icon.Icon = new System.Drawing.Icon(file);
        }
        else
        {
            _icon.IconSource = new H.NotifyIcon.GeneratedIconSource { Text = "J", Foreground = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.White), Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(255, 0x1D, 0x4E, 0xD8)) };
        }

        // Not in the window's visual tree: created by hand, and kept out of efficiency mode (the app keeps working).
        _icon.ForceCreate(enablesEfficiencyMode: false);
#endif
    }

    public void Dispose()
    {
#if WINDOWS
        _icon?.Dispose();
        _icon = null;
#endif
    }

#if WINDOWS
    /// <summary>The close button and Alt+F4 hide the window in the tray; see <see cref="CloseToTray"/> for when they end the app.</summary>
    public void KeepOnClose(Microsoft.UI.Windowing.AppWindow window)
    {
        var closing = services.GetRequiredService<CloseToTray>();
        window.Closing += (sender, args) =>
        {
            if (closing.Hides(trayIconShown: _icon is { IsCreated: true }, WindowsSession.IsEnding))
            {
                args.Cancel = true;
                sender.Hide();
                _ = closing.TellOnceAsync(CancellationToken.None);
            }
        };
    }

    private void Quit()
    {
        services.GetRequiredService<CloseToTray>().Quit();
        Application.Current?.Quit();
    }

    private static Microsoft.UI.Xaml.Controls.MenuFlyoutItem Item(string text, Action action)
    {
        var item = new Microsoft.UI.Xaml.Controls.MenuFlyoutItem { Text = Texts.Get(text) };
        item.Click += (_, _) => action();
        return item;
    }

    /// <summary>The app's window in front, restored when it was minimized or hidden in the tray.</summary>
    internal static void ShowWindow()
    {
        if ((Application.Current?.Windows is { Count: > 0 } windows ? windows[0] : null)?.Handler?.PlatformView is not Microsoft.UI.Xaml.Window window)
        {
            return;
        }

        window.AppWindow.Show();
        if (window.AppWindow.Presenter is Microsoft.UI.Windowing.OverlappedPresenter { State: Microsoft.UI.Windowing.OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }

        window.Activate();
    }

    /// <summary>Requests a one-time ticket from the local API and opens the web app in the default browser.</summary>
    private async Task OpenWebAppAsync()
    {
        var localApi = services.GetService<ILocalApi>();
        var admin = services.GetService<ILocalAdminClient>();
        var shell = services.GetService<IDesktopShell>();
        if (localApi is not { Enabled: true } || admin is null || shell is null)
        {
            return;
        }

        try
        {
            var ticket = await admin.CreateBrowserTicketAsync(CancellationToken.None);
            await shell.OpenAsync(LocalWebAppUrl.ForTicket(localApi.BaseAddress, ticket.Ticket));
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // Fall back to opening the local web app without a ticket if the API is not ready yet.
            await shell.OpenAsync(localApi.BaseAddress);
        }
    }

    /// <summary>A new offer started from the clipboard's text (signed in only: the form needs the account).</summary>
    private async Task NewOfferFromClipboardAsync()
    {
        ShowWindow();
        if (services.GetRequiredService<IAuthService>().Current is null)
        {
            return;
        }

        var text = Clipboard.Default.HasText ? await Clipboard.Default.GetTextAsync() : null;
        services.GetRequiredService<NewOfferDraft>().Set(text);
        await services.GetRequiredService<INavigator>().ShowNewOfferAsync();
    }
#endif
}
