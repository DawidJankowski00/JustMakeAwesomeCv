using Jmac.Desktop.Infrastructure.Updates;
using Microsoft.UI.Dispatching;
using Velopack;

namespace Jmac.Desktop.WinUI;

/// <summary>
/// The app's own Main (the XAML-generated one is turned off): Velopack runs first, because the installer and the updater
/// start the app with their own arguments and expect it to end before any window opens.
/// </summary>
public static class Program
{
    [STAThread]
    private static void Main(string[] args)
    {
        Jmac.Desktop.App.StartMinimized = args.Any(arg => string.Equals(arg, Jmac.Desktop.Infrastructure.LocalApi.WindowsAutoStart.MinimizedArgument, StringComparison.OrdinalIgnoreCase));
        UpdateStartup.StopLocalApiIfUpdatePending();

        // Here, not in a library: the packaging tool checks that the app's own Main makes this call.
        VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ => UpdateStartup.StopLocalApiBeforeUninstall())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }
}
