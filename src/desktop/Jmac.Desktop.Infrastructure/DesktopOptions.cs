namespace Jmac.Desktop.Infrastructure;

/// <summary>Settings of the desktop app build (its embedded appsettings.json), not the user's preferences.</summary>
public sealed class DesktopOptions
{
    /// <summary>The folder of the local database, logs and the sign-in cache.</summary>
    public string DataDirectory { get; set; } = string.Empty;

    /// <summary>The API used until the user picks another server in the settings.</summary>
    public Uri ApiBaseUrl { get; set; } = new("https://localhost:7180/");

    public MicrosoftSignInOptions MicrosoftSignIn { get; set; } = new();

    /// <summary>Offer the local API's development sign-in (debug builds against a local API).</summary>
    public bool DevelopmentSignIn { get; set; }

    /// <summary>
    /// The local edition: the app starts its own API on <c>127.0.0.1</c> (<see cref="LocalApiPort"/>), signs in with this
    /// computer's key and offers no server address or Microsoft sign-in.
    /// </summary>
    public bool LocalEdition { get; set; }

    /// <summary>The local API's port (local edition).</summary>
    public int LocalApiPort { get; set; } = LocalApi.LocalApiOptions.DefaultPort;

    /// <summary>The local API to start instead of <c>api/Jmac.Api.exe</c> next to the app (development: a built <c>Jmac.Api.dll</c>).</summary>
    public string? LocalApiExecutable { get; set; }

    /// <summary>The web app until the user picks another address in the settings (null: the API's address).</summary>
    public Uri? WebBaseUrl { get; set; }

    /// <summary>The working folder until the user picks another one in the settings.</summary>
    public string DefaultWorkingFolder { get; set; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "JustMakeAwsomeCv");

    /// <summary>
    /// Where the installed app looks for new versions (a public GitHub repository, an https folder or a local folder);
    /// null: no updates in this build.
    /// </summary>
    public string? UpdateUrl { get; set; }

    /// <summary>Where the app's own files hold the MCP server for Claude (the installed app has it; a development build does not).</summary>
    public string McpServerDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "mcp");

    /// <summary>Where the app's own files hold the unpacked local-edition browser extension (bundled in release builds).</summary>
    public string ExtensionDirectory { get; set; } = Path.Combine(AppContext.BaseDirectory, "extension");

    /// <summary>Names the copy from this computer when a file was changed here and elsewhere.</summary>
    public string ComputerName { get; set; } = Environment.MachineName;
}

/// <summary>The public client registration in Microsoft Entra External ID; without a client ID the option is hidden.</summary>
public sealed class MicrosoftSignInOptions
{
    public string? ClientId { get; set; }

    /// <summary>E.g. https://contoso.ciamlogin.com/&lt;tenant-id&gt;/v2.0 (the same as the API's Auth:Authority).</summary>
    public string? Authority { get; set; }

    /// <summary>The API scopes, e.g. api://jmac/cv.readwrite.</summary>
    public IReadOnlyList<string> Scopes { get; set; } = [];

    /// <summary>The loopback address the system browser returns to (registered for the public client).</summary>
    public string RedirectUri { get; set; } = "http://localhost";

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ClientId) && !string.IsNullOrWhiteSpace(Authority) && Scopes.Count > 0;
}
