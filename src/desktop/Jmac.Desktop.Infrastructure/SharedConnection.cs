using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jmac.Desktop.Infrastructure;

/// <summary>
/// What the local MCP server needs to reach the desktop app's local API: the API's address. The desktop app writes it
/// at every start (and when the local port changes), so the MCP server follows the configured port.
/// </summary>
public sealed record SharedConnection(Uri ApiBaseUrl)
{
    public const string FileName = "connection.json";

    public static SharedConnection From(Uri apiBaseUrl) => new(apiBaseUrl);

    /// <summary>Writes the file whole (a reader never sees half of it).</summary>
    public void Save(string dataDirectory)
    {
        var path = Path.Combine(dataDirectory, FileName);
        var temporary = path + ".tmp";
        File.WriteAllBytes(temporary, JsonSerializer.SerializeToUtf8Bytes(this, SharedConnectionContext.Default.SharedConnection));
        File.Move(temporary, path, overwrite: true);
    }

    /// <summary>The connection the desktop app wrote, or null (never written, unreadable or not valid).</summary>
    public static SharedConnection? Read(string dataDirectory)
    {
        try
        {
            using var stream = File.OpenRead(Path.Combine(dataDirectory, FileName));
            var connection = JsonSerializer.Deserialize(stream, SharedConnectionContext.Default.SharedConnection);
            return connection is { ApiBaseUrl: { IsAbsoluteUri: true, Scheme: "https" or "http" } } ? connection : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
        {
            return null;
        }
    }
}

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(SharedConnection))]
internal sealed partial class SharedConnectionContext : JsonSerializerContext;
