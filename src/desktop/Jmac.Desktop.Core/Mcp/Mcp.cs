using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Mcp;

/// <summary>
/// One call Claude made to the local MCP server: when, which tool, its arguments without any content (no offer text, no file
/// content) and whether it worked.
/// </summary>
public sealed record McpCall(DateTimeOffset At, string Tool, string Arguments, bool Succeeded, string? Error);

/// <summary>The MCP server's calls, kept on this computer so the user can see what Claude read and changed.</summary>
public interface IMcpCallLog
{
    Task AddAsync(McpCall call, CancellationToken cancellationToken);

    /// <summary>The latest calls, the newest first.</summary>
    Task<IReadOnlyList<McpCall>> GetRecentAsync(int count, CancellationToken cancellationToken);
}

/// <summary>The MCP server's settings on this computer (shared by the desktop app and the server, read at every call).</summary>
public sealed class McpSettings(ISettingsStore store)
{
    private const string WritesKey = "mcp.writes";

    /// <summary>Claude may make changes (new offers, stage changes, files in offer folders): off by default.</summary>
    public async Task<bool> GetWritesAllowedAsync(CancellationToken cancellationToken) =>
        await store.GetAsync(WritesKey, cancellationToken) == "on";

    public Task SetWritesAllowedAsync(bool allowed, CancellationToken cancellationToken) =>
        store.SetAsync(WritesKey, allowed ? "on" : null, cancellationToken);
}

/// <summary>The MCP server installed on this computer, in its own folder outside the app's (so a running server never blocks an update).</summary>
/// <param name="ExecutablePath">What Claude starts.</param>
/// <param name="UpdateWaiting">A newer server came with the app, but the installed one could not be replaced yet (it is running).</param>
/// <param name="DataDirectory">The data folder to pass to the server; null when the server finds it by itself.</param>
/// <param name="OlderRunning">The installed server is the new one, but Claude still runs the one it replaced.</param>
public sealed record McpServerInstall(string ExecutablePath, bool UpdateWaiting, string? DataDirectory = null, bool OlderRunning = false);

/// <summary>Installs the MCP server that comes with the app and prepares the ways to connect Claude to it.</summary>
public interface IMcpServerSetup
{
    /// <summary>Copies the server that came with the app to its own folder when it changed; null when this build has none.</summary>
    Task<McpServerInstall?> InstallAsync(CancellationToken cancellationToken);

    /// <summary>A Claude Desktop extension (.mcpb) with the installed server, ready to open; null when this build has no server.</summary>
    Task<string?> CreateBundleAsync(CancellationToken cancellationToken);
}

/// <summary>How Claude Code adds the server: for every folder (the user's scope), under the name "jmac".</summary>
public static class ClaudeConnection
{
    public const string ServerName = "jmac";

    public static string CodeCommand(string executablePath, string? dataDirectory = null)
    {
        var command = $"claude mcp add --scope user {ServerName} -- {Quote(executablePath, OperatingSystem.IsWindows())}";
        return dataDirectory is null ? command : $"{command} --data-dir {Quote(dataDirectory, OperatingSystem.IsWindows())}";
    }

    /// <summary>
    /// The path as a terminal takes it, never expanded: in double quotes when nothing in it means anything to a shell (cmd,
    /// PowerShell and bash read it alike), otherwise in single quotes, escaped for PowerShell on Windows and for bash or zsh
    /// elsewhere.
    /// </summary>
    public static string Quote(string path, bool windows)
    {
        ArgumentNullException.ThrowIfNull(path);
        var special = windows ? "\"$`'%!" : "\"$`'%!\\";
        if (path.IndexOfAny(special.ToCharArray()) < 0)
        {
            return $"\"{path}\"";
        }

        return windows ? $"'{path.Replace("'", "''", StringComparison.Ordinal)}'" : $"'{path.Replace("'", "'\\''", StringComparison.Ordinal)}'";
    }
}
