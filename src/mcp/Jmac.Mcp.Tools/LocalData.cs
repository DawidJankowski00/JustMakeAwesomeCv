using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol;

namespace Jmac.Mcp.Tools;

/// <summary>Where the desktop app's data is, and whether it is there (the app may never have run on this computer).</summary>
public sealed record LocalDataLocation(string DataDirectory, bool Available);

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

    private T Get<T>()
        where T : notnull =>
        location.Available
            ? services.GetRequiredService<T>()
            : throw new McpException(
                $"The desktop app's data was not found in \"{location.DataDirectory}\". Open the JustMakeAwsomeCv desktop app on this " +
                "computer once and sign in, or start the server with --data-dir <the app's data folder>.");
}
