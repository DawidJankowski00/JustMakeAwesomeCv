using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Infrastructure;
using Jmac.Desktop.Infrastructure.LocalApi;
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
        if (OpenWebAppOnly(args))
        {
            return;
        }

        // Before anything that stops the local API or applies an update: both belong to the app that already runs.
        if (SingleInstance.Applies(args))
        {
            var minimized = Jmac.Desktop.App.StartMinimized;
            if (Task.Run(() => SingleInstance.StartAsync(DataDirectory(), minimized)).GetAwaiter().GetResult() is not { } instance)
            {
                return;
            }

            Jmac.Desktop.App.Instance = instance;
        }

        UpdateStartup.StopLocalApiIfUpdatePending();

        // Here, not in a library: the packaging tool checks that the app's own Main makes this call. An address any web
        // page can open never reaches the updater's own arguments.
        VelopackApp.Build()
            .SetArgs(args.Any(WebAppLink.IsLink) ? [] : args)
            .OnBeforeUninstallFastCallback(_ => UpdateStartup.StopLocalApiBeforeUninstall())
            .Run();

        WinRT.ComWrappersSupport.InitializeComWrappers();
        Microsoft.UI.Xaml.Application.Start(callback =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            _ = new App();
        });
    }

    /// <summary>
    /// The web app's sign-in button started the program: when the app already runs (or is just starting), its API gives the
    /// ticket and no second app opens; otherwise the app starts and opens the page itself.
    /// </summary>
    private static bool OpenWebAppOnly(string[] args)
    {
        if (WebAppLink.FindReturnPath(args) is not { } returnPath)
        {
            return false;
        }

        Jmac.Desktop.App.WebAppAtStart = returnPath;
        using var current = System.Diagnostics.Process.GetCurrentProcess();
        var running = System.Diagnostics.Process.GetProcessesByName(current.ProcessName).Length > 1;
        return Task.Run(() => new WebAppOpener(DataDirectory()).TryOpenAsync(returnPath, running ? TimeSpan.FromSeconds(25) : TimeSpan.Zero)).GetAwaiter().GetResult();
    }

    private static string DataDirectory() =>
        Environment.GetEnvironmentVariable("JMAC_DATA_DIR") is { Length: > 0 } custom ? custom : DesktopPaths.CurrentDataDirectory();
}
