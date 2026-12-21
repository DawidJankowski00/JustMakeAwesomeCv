using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Jmac.Mcp.Tools;

/// <summary>Where the desktop app's data is, and whether it can be used (the app may never have run on this computer).</summary>
public sealed class LocalDataLocation(string dataDirectory, bool available, bool redirected = false)
{
    public string DataDirectory { get; } = dataDirectory;

    /// <summary>The server would work on a packaged app's private copy of the data, not on the data itself.</summary>
    public bool Redirected { get; } = redirected;

    public bool Available => available && Problem is null;

    /// <summary>Why the database there cannot be used (it could not be opened or updated at start).</summary>
    public string? Problem { get; private set; }

    public void Fail(string problem) => Problem = problem;
}

/// <summary>
/// The desktop app's data for the tools. Without it (the app never ran, or another folder) every tool answers with what to
/// do instead of failing: the server still starts, so the client lists its tools. The services are asked for only when the
/// data is there, so nothing creates a database in a folder that has none.
/// </summary>
public sealed class LocalData(IServiceProvider services, LocalDataLocation location)
{
    public IOfferStore Offers => Get<IOfferStore>();

    public IOfferFiles Files => Get<IOfferFiles>();

    public SettingsService Settings => Get<SettingsService>();

    public FollowUps FollowUps => Get<FollowUps>();

    /// <summary>Changes made here: saved on this computer and queued for the desktop app's sync.</summary>
    public OfferSync Sync => Get<OfferSync>();

    public McpSettings McpSettings => Get<McpSettings>();

    /// <summary>The offers' reminders on this computer.</summary>
    public IReminderStore Reminders => Get<IReminderStore>();

    public IMcpCallLog CallLog => Get<IMcpCallLog>();

    /// <summary>Whose the local copy is (changes are allowed only while somebody is signed in).</summary>
    public LocalAccountData Account => Get<LocalAccountData>();

    /// <summary>The user's profile library in the account (not kept on this computer).</summary>
    public Jmac.Desktop.Core.Profile.IProfileClient Profile => Get<Jmac.Desktop.Core.Profile.IProfileClient>();

    /// <summary>Profile proposals inbox and GitHub repository scanning.</summary>
    public Jmac.Desktop.Core.Profile.IProfileProposalsClient Proposals => Get<Jmac.Desktop.Core.Profile.IProfileProposalsClient>();

    public Jmac.Desktop.Core.Profile.IProfileDocuments Documents => Get<Jmac.Desktop.Core.Profile.IProfileDocuments>();

    /// <summary>The user's CVs in the account.</summary>
    public ICvClient Cvs => Get<ICvClient>();

    /// <summary>Changes of chosen places of a CV, undo and redo.</summary>
    public ICvEditClient CvEdits => Get<ICvEditClient>();

    /// <summary>Addresses of the web app's pages.</summary>
    public WebApp WebApp => Get<WebApp>();

    /// <summary>Complete CVs made of chosen profile facts, in the account.</summary>
    public IGeneratedCvClient GeneratedCvs => Get<IGeneratedCvClient>();

    /// <summary>The desktop app's sign-in (read from its shared token cache; the server never signs in by itself).</summary>
    public IAuthService Auth => Get<IAuthService>();

    /// <summary>Whether the data can be used now (the call log is written only then).</summary>
    public bool Available => location.Available;

    private T Get<T>()
        where T : notnull
    {
        if (location.Problem is { } problem)
        {
            throw new McpException(
                $"The desktop app's database in \"{location.DataDirectory}\" could not be opened ({problem}). Open the JustMakeAwsomeCv " +
                "desktop app to repair it, then restart this server (in Claude, reconnect it).");
        }

        if (location.Redirected)
        {
            throw new McpException(
                $"The program that started this server is a packaged app: Windows gives it a private, old copy of \"{location.DataDirectory}\" " +
                "instead of the JustMakeAwsomeCv data. Start the JustMakeAwsomeCv desktop app from the Start menu once (it moves the data out of " +
                "AppData), then connect Claude again in its Settings -> Claude (MCP server).");
        }

        return location.Available
            ? services.GetRequiredService<T>()
            : throw new McpException(
                $"The desktop app's data was not found in \"{location.DataDirectory}\". Open the JustMakeAwsomeCv desktop app on this " +
                "computer once and sign in, or start the server with --data-dir <the app's data folder>.");
    }
}
