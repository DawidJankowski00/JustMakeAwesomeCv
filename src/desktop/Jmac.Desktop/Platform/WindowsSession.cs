#if WINDOWS
using System.Runtime.InteropServices;

namespace Jmac.Desktop.Platform;

/// <summary>Whether Windows is signing the user out or shutting down.</summary>
internal static class WindowsSession
{
    private const int ShuttingDown = 0x2000;

    public static bool IsEnding => GetSystemMetrics(ShuttingDown) != 0;

    [DllImport("user32.dll")]
#pragma warning disable SYSLIB1054 // The app project has no unsafe code, which the generated marshalling needs.
    private static extern int GetSystemMetrics(int index);
#pragma warning restore SYSLIB1054
}
#endif
