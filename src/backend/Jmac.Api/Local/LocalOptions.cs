namespace Jmac.Api.Local;

/// <summary>Configuration for the local edition API (section <c>Local</c>).</summary>
public sealed class LocalOptions
{
    public const string SectionName = "Local";

    /// <summary>
    /// Root user data folder. When omitted, defaults to the shared desktop data directory so the API,
    /// desktop app and MCP server agree on one location.
    /// </summary>
    public string? DataDirectory { get; init; }

    public string ResolveDataDirectory() =>
        !string.IsNullOrWhiteSpace(DataDirectory) ? DataDirectory : DefaultDataDirectory();

    public string ServerDirectory => Path.Combine(ResolveDataDirectory(), "server");

    public string KeysDirectory => Path.Combine(ServerDirectory, "keys");

    public string ClientKeyPath => Path.Combine(ServerDirectory, "local-client.key");

    public string TokenSigningKeyPath => Path.Combine(ServerDirectory, "token-signing.key");

    public string GeminiKeyPath => Path.Combine(ServerDirectory, "gemini-api.key");

    public string KeyInitLockPath => Path.Combine(ServerDirectory, "keys.lock");

    internal static string DefaultDataDirectory()
    {
        if (OperatingSystem.IsWindows())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Jmac.Desktop",
                "Jmac.Desktop",
                "Data");
        }

        if (OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst())
        {
            return Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                "Library",
                "Application Support",
                "com.justmakeawsomecv.desktop");
        }

        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "JustMakeAwsomeCv");
    }
}
