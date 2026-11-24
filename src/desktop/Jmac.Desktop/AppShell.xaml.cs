namespace Jmac.Desktop;

/// <summary>The window's pages; the start-up page decides where to go first (<see cref="Views.StartupPage"/>).</summary>
public partial class AppShell : Shell
{
    public AppShell()
    {
        InitializeComponent();
        Routing.RegisterRoute(Platform.ShellNavigator.NewOfferRoute, typeof(Views.NewOfferPage));
    }
}
