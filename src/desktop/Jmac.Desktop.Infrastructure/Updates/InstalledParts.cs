using System.Reflection;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.LocalApi;
using Jmac.Desktop.Infrastructure.Mcp;

namespace Jmac.Desktop.Infrastructure.Updates;

/// <summary>
/// The versions as they are on this computer: the installed app, the server that answers on the local port, and the
/// extension and MCP server in the data folder, each compared with what came with this app.
/// </summary>
internal sealed class InstalledParts(
    IAppUpdates updates,
    DesktopOptions options,
    ILocalApi localApi,
    IExtensionSetup extension,
    IMcpServerSetup mcp,
    ILocalAdminClient? admin = null,
    LocalApiOptions? server = null) : IInstalledParts
{
    /// <summary>How long the server may take to answer before it counts as not running.</summary>
    internal TimeSpan AnswerTimeout { get; init; } = HttpLocalApiProbe.DefaultTimeout;

    public async Task<IReadOnlyList<PartVersion>> ReadAsync(CancellationToken cancellationToken)
    {
        var parts = new List<PartVersion> { App() };
        var answers = false;
        if (localApi.Enabled)
        {
            var found = await ServerAsync(cancellationToken);
            answers = found.State != PartState.NotRunning;
            parts.Add(found);
        }

        parts.Add(await ExtensionAsync(answers, cancellationToken));
        parts.Add(await McpAsync(cancellationToken));
        return parts;
    }

    /// <summary>Without the commit a build adds after the plus sign.</summary>
    internal static string? Readable(string? version)
    {
        var number = version?.Split('+')[0].Trim();
        return string.IsNullOrEmpty(number) ? null : number;
    }

    private PartVersion App()
    {
        var version = Readable(updates.CurrentVersion
            ?? typeof(InstalledParts).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        return updates.Downloaded is { } next
            ? new PartVersion(AppPart.App, PartState.Waiting, version, next.Version)
            : new PartVersion(AppPart.App, PartState.Current, version);
    }

    private async Task<PartVersion> ServerAsync(CancellationToken cancellationToken)
    {
        using var probe = new HttpLocalApiProbe(AnswerTimeout);
        var live = await probe.CheckLiveAsync(localApi.BaseAddress, cancellationToken);
        if (!live.Reachable)
        {
            return new PartVersion(AppPart.Server, PartState.NotRunning, null);
        }

        // As the host decides whether a running server is its own: the whole version, with the commit.
        var expected = server?.ExpectedVersion;
        return string.IsNullOrWhiteSpace(expected) || string.Equals(live.Version, expected, StringComparison.OrdinalIgnoreCase)
            ? new PartVersion(AppPart.Server, PartState.Current, Readable(live.Version))
            : new PartVersion(AppPart.Server, PartState.Behind, Readable(live.Version), Readable(expected));
    }

    private async Task<PartVersion> ExtensionAsync(bool serverAnswers, CancellationToken cancellationToken)
    {
        try
        {
            await extension.InstallAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // What is in the folder says whether it is behind.
        }

        var installed = ExtensionSetup.ReadVersion(ExtensionSetup.InstalledManifest(options.DataDirectory));
        if (installed is null)
        {
            return new PartVersion(AppPart.Extension, PartState.NotInstalled, null);
        }

        var shipped = ExtensionSetup.ReadVersion(Path.Combine(options.ExtensionDirectory, ExtensionSetup.ManifestFileName));
        if (shipped is not null && shipped != installed)
        {
            return new PartVersion(AppPart.Extension, PartState.Behind, installed, shipped);
        }

        return serverAnswers && await HasNoBrowserAsync(cancellationToken)
            ? new PartVersion(AppPart.Extension, PartState.NotConnected, installed)
            : new PartVersion(AppPart.Extension, PartState.Current, installed);
    }

    private async Task<bool> HasNoBrowserAsync(CancellationToken cancellationToken)
    {
        if (admin is null)
        {
            return false;
        }

        try
        {
            return !(await admin.ListClientsAsync(cancellationToken)).Any(client => client is { Kind: LocalClientKind.Extension, RevokedAt: null });
        }
        catch (Exception exception) when (exception is ApiUnavailableException or ApiRejectedException or SessionExpiredException)
        {
            // Not known: nothing is claimed.
            return false;
        }
    }

    private async Task<PartVersion> McpAsync(CancellationToken cancellationToken)
    {
        McpServerInstall? install = null;
        try
        {
            install = await mcp.InstallAsync(cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The installed program says whether it is behind.
        }

        var path = McpServerSetup.InstalledServer(options.DataDirectory);
        if (!File.Exists(path))
        {
            return new PartVersion(AppPart.Mcp, PartState.NotInstalled, null);
        }

        var installed = Readable(McpServerSetup.ReadVersion(path));
        var shippedPath = Path.Combine(options.McpServerDirectory, McpServerSetup.ExecutableName);
        var shipped = File.Exists(shippedPath) ? Readable(McpServerSetup.ReadVersion(shippedPath)) : null;
        if (install is { UpdateWaiting: true } || (shipped is not null && shipped != installed))
        {
            return new PartVersion(AppPart.Mcp, PartState.Behind, installed, shipped);
        }

        return new PartVersion(AppPart.Mcp, install is { OlderRunning: true } ? PartState.Waiting : PartState.Current, installed);
    }
}
