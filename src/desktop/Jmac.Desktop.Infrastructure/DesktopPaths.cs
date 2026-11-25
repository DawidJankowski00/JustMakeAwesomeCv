namespace Jmac.Desktop.Infrastructure;

/// <summary>Where the desktop app keeps its data: one rule for the app and the local MCP server, which reads the same data.</summary>
public static class DesktopPaths
{
    /// <summary>
    /// The folder of the local database, logs and the sign-in cache:
    /// <list type="bullet">
    /// <item>Windows: <c>%UserProfile%\JustMakeAwsomeCv</c>.</item>
    /// <item>macOS: <c>~/Library/Application Support/com.justmakeawsomecv.desktop</c> (the app is not sandboxed, so MAUI's
    /// folder would be the user's Library itself).</item>
    /// <item>Elsewhere (tests): <c>~/.local/share/JustMakeAwsomeCv</c>.</item>
    /// </list>
    /// </summary>
    public static string DefaultDataDirectory() => Jmac.SharedKernel.Local.LocalDataPaths.DefaultDataDirectory();

    /// <summary>The folder the data is in now: the default one, or where earlier versions kept it until the desktop app has moved it.</summary>
    public static string CurrentDataDirectory() => Data.DataFolder.Default.Resolve();
}
