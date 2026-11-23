using Jmac.Desktop.Core.Mcp;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>A call of the MCP server (the <c>McpCalls</c> table).</summary>
public sealed class LocalMcpCall
{
    public long Sequence { get; set; }

    public DateTimeOffset At { get; set; }

    public required string Tool { get; set; }

    public required string Arguments { get; set; }

    public bool Succeeded { get; set; }

    public string? Error { get; set; }
}

/// <summary>The MCP server's call log in the local database; only the latest calls are kept.</summary>
internal sealed class McpCallLogStore(IDbContextFactory<LocalDbContext> contexts) : IMcpCallLog
{
    /// <summary>The calls kept; older ones are removed as new ones come.</summary>
    public const int Kept = 1000;

    public const int MaxArgumentsLength = 1000;
    public const int MaxErrorLength = 500;

    public async Task AddAsync(McpCall call, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(call);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        db.McpCalls.Add(new LocalMcpCall
        {
            At = call.At,
            Tool = Clip(call.Tool, 100)!,
            Arguments = Clip(call.Arguments, MaxArgumentsLength)!,
            Succeeded = call.Succeeded,
            Error = Clip(call.Error, MaxErrorLength),
        });
        await db.SaveChangesAsync(cancellationToken);

        // A short log: the oldest calls beyond the limit go.
        var oldestKept = await db.McpCalls.OrderByDescending(c => c.Sequence).Skip(Kept - 1).Select(c => (long?)c.Sequence).FirstOrDefaultAsync(cancellationToken);
        if (oldestKept is { } sequence)
        {
            await db.McpCalls.Where(c => c.Sequence < sequence).ExecuteDeleteAsync(cancellationToken);
        }
    }

    public async Task<IReadOnlyList<McpCall>> GetRecentAsync(int count, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        return await db.McpCalls.AsNoTracking()
            .OrderByDescending(c => c.Sequence)
            .Take(count)
            .Select(c => new McpCall(c.At, c.Tool, c.Arguments, c.Succeeded, c.Error))
            .ToListAsync(cancellationToken);
    }

    private static string? Clip(string? value, int length) => value is null || value.Length <= length ? value : value[..length];
}
