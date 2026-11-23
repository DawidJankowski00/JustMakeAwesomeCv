using System.Diagnostics;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Jmac.Desktop.Core.Mcp;

namespace Jmac.Desktop.Infrastructure.Mcp;

/// <summary>
/// The MCP server that comes with the app (a self-contained program in the app's <c>mcp</c> folder), installed in the data
/// folder's <c>mcp</c> folder, outside the app's version folder: Claude keeps one path across updates, and a server Claude
/// is running never blocks an update of the app. A running server's program is moved aside (Windows lets a running program
/// be renamed, not replaced), so the new one is used the next time Claude starts the server.
/// </summary>
public sealed partial class McpServerSetup(DesktopOptions options) : IMcpServerSetup
{
    public const string BundleFileName = "jmac.mcpb";

    /// <summary>The bundle format Claude Desktop reads (MCPB manifest version).</summary>
    public const string ManifestVersion = "0.3";

    public static string ExecutableName => OperatingSystem.IsWindows() ? "Jmac.Mcp.exe" : "Jmac.Mcp";

    public string InstallDirectory => Path.Combine(options.DataDirectory, "mcp");

    public Task<McpServerInstall?> InstallAsync(CancellationToken cancellationToken) => Task.Run(Install, cancellationToken);

    public async Task<string?> CreateBundleAsync(CancellationToken cancellationToken)
    {
        if (await InstallAsync(cancellationToken) is not { } install)
        {
            return null;
        }

        return await Task.Run(() => WriteBundle(install.ExecutablePath), cancellationToken);
    }

    /// <summary>The manifest of the Claude Desktop extension: the server and where the desktop app's data is.</summary>
    internal JsonObject Manifest(string executablePath) => new()
    {
        ["manifest_version"] = ManifestVersion,
        ["name"] = ClaudeConnection.ServerName,
        ["display_name"] = "JustMakeAwsomeCv",
        ["version"] = Version(executablePath),
        ["description"] = "Your job offers, recruitment stages, offer files, profile and CVs from the JustMakeAwsomeCv desktop app.",
        ["author"] = new JsonObject { ["name"] = "JustMakeAwsomeCv" },
        ["server"] = new JsonObject
        {
            ["type"] = "binary",
            ["entry_point"] = $"server/{ExecutableName}",
            ["mcp_config"] = new JsonObject
            {
                ["command"] = $"${{__dirname}}/server/{ExecutableName}",
                ["args"] = new JsonArray("--data-dir", options.DataDirectory),
                ["env"] = new JsonObject(),
            },
        },
        ["compatibility"] = new JsonObject { ["platforms"] = new JsonArray(OperatingSystem.IsWindows() ? "win32" : "darwin") },
    };

    private McpServerInstall? Install()
    {
        var source = new FileInfo(Path.Combine(options.McpServerDirectory, ExecutableName));
        if (!source.Exists)
        {
            return null;
        }

        Directory.CreateDirectory(InstallDirectory);
        var target = new FileInfo(Path.Combine(InstallDirectory, ExecutableName));
        var aside = target.FullName + ".old";
        TryDelete(aside);
        if (target.Exists && target.Length == source.Length && target.LastWriteTimeUtc == source.LastWriteTimeUtc)
        {
            return new McpServerInstall(target.FullName, UpdateWaiting: false);
        }

        var incoming = target.FullName + ".new";
        try
        {
            source.CopyTo(incoming, overwrite: true);
            File.SetLastWriteTimeUtc(incoming, source.LastWriteTimeUtc);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(incoming, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
            }

            if (target.Exists)
            {
                // A running server cannot be replaced on Windows, but it can be renamed: it keeps running from there.
                File.Move(target.FullName, aside, overwrite: true);
            }

            File.Move(incoming, target.FullName);
            return new McpServerInstall(target.FullName, UpdateWaiting: false);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Held by a running server: the installed one stays until the next try.
            TryDelete(incoming);
            target.Refresh();
            return target.Exists ? new McpServerInstall(target.FullName, UpdateWaiting: true) : null;
        }
    }

    private string WriteBundle(string executablePath)
    {
        var bundle = Path.Combine(InstallDirectory, BundleFileName);
        var temporary = bundle + ".tmp";
        using (var zip = ZipFile.Open(temporary, ZipArchiveMode.Create))
        {
            var manifest = zip.CreateEntry("manifest.json");
            using (var stream = manifest.Open())
            {
                JsonSerializer.Serialize(stream, Manifest(executablePath), ManifestJson);
            }

            var server = zip.CreateEntryFromFile(executablePath, $"server/{ExecutableName}", CompressionLevel.Optimal);

            // Executable when the bundle is unpacked on macOS (rwxr-xr-x).
            server.ExternalAttributes = Convert.ToInt32("755", 8) << 16;
        }

        File.Move(temporary, bundle, overwrite: true);
        return bundle;
    }

    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true };

    /// <summary>The server's version as a semantic version (the bundle's version), from its file.</summary>
    private static string Version(string executablePath)
    {
        var product = FileVersionInfo.GetVersionInfo(executablePath).ProductVersion ?? string.Empty;
        return SemanticVersion().Match(product) is { Success: true } match ? match.Value : "1.0.0";
    }

    [GeneratedRegex(@"^\d+\.\d+\.\d+")]
    private static partial Regex SemanticVersion();

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Still in use (a server running from it): removed at a later start.
        }
    }
}
