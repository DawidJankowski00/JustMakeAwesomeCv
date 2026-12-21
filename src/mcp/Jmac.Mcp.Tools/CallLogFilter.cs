using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jmac.Desktop.Core.Mcp;
using Microsoft.Extensions.DependencyInjection;
using ModelContextProtocol.Protocol;
using ModelContextProtocol.Server;

namespace Jmac.Mcp.Tools;

/// <summary>
/// Writes every tool call to the call log the desktop app shows: when, which tool, its arguments without content and
/// whether it worked. Text the model sends (an offer's description, a file's content) is logged as its length only.
/// </summary>
public static partial class CallLogFilter
{
    /// <summary>What the log says of a call the client gave up on before it finished.</summary>
    public const string Cancelled = "Cancelled before it finished.";

    /// <summary>Arguments that carry text rather than choices: logged as their length.</summary>
    private static readonly HashSet<string> ContentArguments = new(StringComparer.OrdinalIgnoreCase) { "content", "description", "text" };

    public static McpRequestHandler<CallToolRequestParams, CallToolResult> Create(McpRequestHandler<CallToolRequestParams, CallToolResult> next) =>
        (request, cancellationToken) => RecordAsync(request.Services, request.Params?.Name, request.Params?.Arguments, () => next(request, cancellationToken));

    /// <summary>Makes the call and logs it, however it ends.</summary>
    internal static async ValueTask<CallToolResult> RecordAsync(
        IServiceProvider? services,
        string? tool,
        IDictionary<string, JsonElement>? arguments,
        Func<ValueTask<CallToolResult>> call)
    {
        CallToolResult? result = null;
        string? error = null;
        try
        {
            result = await call();
            return result;
        }
        catch (OperationCanceledException)
        {
            error = Cancelled;
            throw;
        }
        catch (Exception exception)
        {
            error = exception.Message;
            throw;
        }
        finally
        {
            await WriteAsync(services, tool, arguments, result, error);
        }
    }

    internal static string Describe(IDictionary<string, JsonElement>? arguments)
    {
        var shown = new JsonObject();
        foreach (var (name, value) in arguments ?? new Dictionary<string, JsonElement>())
        {
            shown[name] = Shown(name, value);
        }

        return shown.ToJsonString();
    }

    private static JsonNode? Shown(string name, JsonElement value)
    {
        if (name.Equals("edits", StringComparison.OrdinalIgnoreCase))
        {
            return ShownEdits(value);
        }

        if (!ContentArguments.Contains(name) || value.ValueKind == JsonValueKind.Null)
        {
            return JsonNode.Parse(value.GetRawText());
        }

        // Content that is not text (a wrong call) stays out of the log too, whatever it holds.
        return value.ValueKind == JsonValueKind.String ? $"({value.GetString()!.Length} characters)" : "(not text)";
    }

    /// <summary>What the edits of a CV do and where, never the texts: "set summary, move experience[0]".</summary>
    private static string ShownEdits(JsonElement edits)
    {
        if (edits.ValueKind != JsonValueKind.Array)
        {
            return "(not a list)";
        }

        static string Word(JsonElement edit, string name) =>
            edit.ValueKind == JsonValueKind.Object && edit.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            && value.GetString() is { } text && PlaceOrOperation().IsMatch(text) ? text : "?";

        return string.Join(", ", edits.EnumerateArray().Take(50).Select(edit => $"{Word(edit, "op")} {Word(edit, "place")}"));
    }

    /// <summary>Only what looks like a place of a CV or an operation: anything else could be a text put in the wrong field.</summary>
    [GeneratedRegex(@"^(?:(?:set|replaceText|add|remove|move)|(?:summary|skills|interests|consent|personal|extra|settings|experience|education|projects|certifications|languages)(?:\[\d{1,3}\])?(?:\.[A-Za-z]{1,30}){0,2})\z", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceOrOperation();

    private static async Task WriteAsync(IServiceProvider? services, string? tool, IDictionary<string, JsonElement>? arguments, CallToolResult? result, string? error)
    {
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
                new McpCall(services.GetRequiredService<TimeProvider>().GetUtcNow(), tool ?? "?", Describe(arguments), !failed, failed ? message : null),
                CancellationToken.None);
        }
        catch (Exception exception) when (exception is not OutOfMemoryException)
        {
            // The log must never break a call (a locked database answers the next time).
        }
    }
}
