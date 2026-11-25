namespace Jmac.SharedKernel.Local;

/// <summary>
/// Where the local edition keeps the user's data: one rule for the API, the desktop app and the MCP server, which
/// share the folder.
/// </summary>
public static class LocalDataPaths
{
    /// <summary>The folder that belongs to the API (database, keys, logs, backups).</summary>
    public const string ServerFolder = "server";

    /// <summary>The protected local client secret the desktop app and the MCP server exchange for tokens.</summary>
    public const string ClientKeyFile = "local-client.key";

    /// <summary>
    /// The default data folder:
    /// <list type="bullet">
    /// <item>Windows: <c>%UserProfile%\JustMakeAwsomeCv</c>, outside <c>AppData</c>: a packaged app that starts the MCP server
    /// gives it a private copy of what is there.</item>
    /// <item>macOS: <c>~/Library/Application Support/com.justmakeawsomecv.desktop</c>.</item>
    /// <item>Elsewhere (tests): <c>~/.local/share/JustMakeAwsomeCv</c>.</item>
    /// </list>
    /// </summary>
    public static string DefaultDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "JustMakeAwsomeCv");
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Library", "Application Support", "com.justmakeawsomecv.desktop");
        }

        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JustMakeAwsomeCv");
    }

    /// <summary>Where earlier versions kept the data on Windows (null elsewhere); the desktop app moves it once.</summary>
    public static string? LegacyDataDirectory() => OperatingSystem.IsWindows()
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Jmac.Desktop", "Jmac.Desktop", "Data")
        : null;

    /// <summary>The API's folder inside <paramref name="dataDirectory"/>.</summary>
    public static string ServerDirectory(string dataDirectory) => Path.Combine(dataDirectory, ServerFolder);

    /// <summary>The local client secret inside <paramref name="dataDirectory"/>.</summary>
    public static string ClientKeyPath(string dataDirectory) => Path.Combine(dataDirectory, ServerFolder, ClientKeyFile);
}
