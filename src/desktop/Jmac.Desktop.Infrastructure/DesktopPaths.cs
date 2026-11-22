namespace Jmac.Desktop.Infrastructure;

/// <summary>Where the desktop app keeps its data: one rule for the app and the local MCP server, which reads the same data.</summary>
public static class DesktopPaths
{
    /// <summary>
    /// The folder of the local database, logs and the sign-in cache:
    /// <list type="bullet">
    /// <item>Windows: <c>%LocalAppData%\Jmac.Desktop\Jmac.Desktop\Data</c> (where MAUI kept it for the unpackaged app).</item>
    /// <item>macOS: <c>~/Library/Application Support/com.justmakeawsomecv.desktop</c> (the app is not sandboxed, so MAUI's
    /// folder would be the user's Library itself).</item>
    /// <item>Elsewhere (tests): <c>~/.local/share/JustMakeAwsomeCv</c>.</item>
    /// </list>
    /// </summary>
    public static string DefaultDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jmac.Desktop", "Jmac.Desktop", "Data");
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "com.justmakeawsomecv.desktop");
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JustMakeAwsomeCv");
    }
}
