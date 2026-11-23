using System.Text.Json;
using System.Text.Json.Nodes;
using Jmac.Desktop.Core.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Writes every tool call to the call log the desktop app shows: when, which tool, its arguments without content and
/// whether it worked. Text the model sends (an offer's description, a file's content) is logged as its length only.
/// </summary>
public static class CallLogFilter
{
    /// <summary>Arguments that carry text rather than choices: logged as their length.</summary>
    private static readonly HashSet<string> ContentArguments = new(StringComparer.OrdinalIgnoreCase) { "content", "description" };

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Create(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        async (request, cancellationToken) =>
        {
            CallToolResult? result = null;
            string? error = null;
            try
            {
                result = await next(request, cancellationToken);
                return result;
            }
            catch (Exception exception) when (exception is not OperationCanceledException)
            {
                error = exception.Message;
                throw;
            }
            finally
            {
                await WriteAsync(request, result, error);
            }
        };

    internal static string Describe(IDictionary<string, JsonElement>? arguments)
    {
        var shown = new JsonObject();
        foreach (var (name, value) in arguments ?? new Dictionary<string, JsonElement>())
        {
            shown[name] = ContentArguments.Contains(name) && value.ValueKind == JsonValueKind.String
                ? $"({value.GetString()!.Length} characters)"
                : JsonNode.Parse(value.GetRawText());
        }

        return shown.ToJsonString();
    }

    private static async Task WriteAsync(RequestContext<CallToolRequestParams> request, CallToolResult? result, string? error)
    {
        var services = request.Services;
        var data = services?.GetService<LocalData>();
        if (services is null || data is null || !data.Available)
        {
            // No database to write to: the tools say so themselves.
            return;
        }

        var failed = error is not null || result?.IsError == true;
        var message = error ?? (result?.IsError == true ? string.Concat(result.Content.OfType<TextContentBlock>().Select(c => c.Text)) : null);
        try
        {
            // Not the request's token: a call the client gave up on still belongs in the log.
            await data.CallLog.AddAsync(
                new McpCall(services.GetRequiredService<TimeProvider>().GetUtcNow(), request.Params?.Name ?? "?", Describe(request.Params?.Arguments), !failed, failed ? message : null),
                CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The log must never break a call (a locked database answers the next time).
        }
    }
}
