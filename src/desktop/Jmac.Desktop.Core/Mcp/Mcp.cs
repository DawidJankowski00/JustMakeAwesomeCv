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
