using System.Reflection;
using Jmac.Desktop.Infrastructure.Mcp;
using Microsoft.Extensions.Logging;

namespace Jmac.Mcp;

/// <summary>
/// The server's command line: <c>--data-dir &lt;folder&gt;</c> (the desktop app's data folder; default: where the app keeps it) and
/// <c>--extension</c> (the copy in a Claude Desktop extension: it starts the installed server instead).
/// </summary>
internal sealed record ServerArguments(string? DataDirectory, bool IsExtension = false)
{
    public const string Usage = "Usage: Jmac.Mcp [--extension] [--data-dir <the desktop app's data folder>]";

    public static string Version { get; } =
        typeof(ServerArguments).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "0.0.0";

    public static bool TryParse(string[] args, out ServerArguments arguments, out string error)
    {
        arguments = new ServerArguments(DataDirectory: null);
        error = string.Empty;
        var remaining = new Queue<string>(args);
        while (remaining.TryDequeue(out var argument))
        {
            if (argument is McpServerSetup.ExtensionArgument)
            {
                arguments = arguments with { IsExtension = true };
                continue;
            }

            if (argument is "--data-dir" && remaining.TryDequeue(out var folder) && !string.IsNullOrWhiteSpace(folder))
            {
                arguments = arguments with { DataDirectory = Path.GetFullPath(folder) };
                continue;
            }

            error = $"Unknown or incomplete argument \"{argument}\". {Usage}";
            return false;
        }

        return true;
    }
}

internal static partial class ServerLog
{
    [LoggerMessage(Level = LogLevel.Information, Message = "JustMakeAwsomeCv MCP server started with the desktop app's data in {DataDirectory}.")]
    public static partial void Started(ILogger logger, string dataDirectory);

    [LoggerMessage(Level = LogLevel.Error, Message = "The desktop app's database in {DataDirectory} could not be opened or updated; the tools say so.")]
    public static partial void DatabaseFailed(ILogger logger, string dataDirectory, Exception exception);

    [LoggerMessage(Level = LogLevel.Warning, Message = "No desktop app data in {DataDirectory}: the tools say how to fix it. Open the desktop app once, or pass --data-dir.")]
    public static partial void NoData(ILogger logger, string dataDirectory);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Windows gives this server a private copy of {DataDirectory} (the program that started it is a packaged app); the tools say how to fix it.")]
    public static partial void Redirected(ILogger logger, string dataDirectory);
}
