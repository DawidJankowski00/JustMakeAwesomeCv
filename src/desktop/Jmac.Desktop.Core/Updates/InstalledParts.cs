namespace Jmac.Desktop.Core.Updates;

/// <summary>What one installation is made of: an update of the app replaces all of them.</summary>
public enum AppPart
{
    App,

    /// <summary>The local API, which also serves the web app.</summary>
    Server,

    /// <summary>The files in the extension folder. Which version an open browser runs is known only to the browser.</summary>
    Extension,

    /// <summary>The one server that Claude Code and Claude Desktop start.</summary>
    Mcp,
}

public enum PartState
{
    /// <summary>The version that came with this app.</summary>
    Current,

    /// <summary>The newer version is in place and is used after a restart (of the app, or of Claude).</summary>
    Waiting,

    /// <summary>Older than what came with this app: it could not be replaced yet.</summary>
    Behind,

    /// <summary>The local server does not answer.</summary>
    NotRunning,

    /// <summary>Installed, but no browser is connected to it yet.</summary>
    NotConnected,

    /// <summary>Not on this computer.</summary>
    NotInstalled,
}

/// <summary>One part with the version it has now.</summary>
/// <param name="Part">Which part.</param>
/// <param name="State">Whether it is the version that came with this app.</param>
/// <param name="Version">The version in use; null when there is none or it cannot be read.</param>
/// <param name="Next">The version that replaces it, when one waits.</param>
public sealed record PartVersion(AppPart Part, PartState State, string? Version, string? Next = null);

/// <summary>Reads the version of every part of this installation.</summary>
public interface IInstalledParts
{
    /// <summary>
    /// The parts of this build, in a fixed order. Parts kept outside the app's folder (the extension and the MCP server)
    /// are brought up to date first, so one that is still behind could not be replaced.
    /// </summary>
    Task<IReadOnlyList<PartVersion>> ReadAsync(CancellationToken cancellationToken);
}
