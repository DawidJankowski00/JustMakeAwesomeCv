using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jmac.Desktop.Infrastructure;

/// <summary>
/// What the local MCP server needs to use the desktop app's account: the API's address and the Microsoft sign-in
/// registration. These are public values (the sign-in itself stays in the system-encrypted token cache both read). The
/// desktop app writes them at every start, so the server follows the app's build and the server address the user chose.
/// </summary>
public sealed record SharedConnection(Uri ApiBaseUrl, string? ClientId, string? Authority, IReadOnlyList<string> Scopes, string RedirectUri)
{
    public const string FileName = "connection.json";

    public static SharedConnection From(Uri apiBaseUrl, MicrosoftSignInOptions signIn)
    {
        ArgumentNullException.ThrowIfNull(signIn);
        return new SharedConnection(apiBaseUrl, signIn.ClientId, signIn.Authority, signIn.Scopes, signIn.RedirectUri);
    }

    public MicrosoftSignInOptions SignIn() => new() { ClientId = ClientId, Authority = Authority, Scopes = Scopes, RedirectUri = RedirectUri };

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
