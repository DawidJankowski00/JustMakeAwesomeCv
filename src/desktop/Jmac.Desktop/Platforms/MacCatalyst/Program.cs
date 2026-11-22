using UIKit;
using Velopack;

namespace Jmac.Desktop;

public static class Program
{
    private static void Main(string[] args)
    {
        // Velopack first: the installer and the updater start the app with their own arguments.
        VelopackApp.Build().Run();
        UIApplication.Main(args, null, typeof(AppDelegate));
    }
}
