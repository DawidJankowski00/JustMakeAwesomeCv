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
public sealed partial class McpServerSetup(DesktopOptions options) : IMcpServerSetup, IDisposable
{
    public const string BundleFileName = "jmac.mcpb";

    /// <summary>The bundle format Claude Desktop reads (MCPB manifest version).</summary>
    public const string ManifestVersion = "0.3";

    /// <summary>Tells the server that it is the copy in a Claude Desktop extension.</summary>
    public const string ExtensionArgument = "--extension";

    /// <summary>One install or bundle at a time in this app (the start installs in the background while the settings may open).</summary>
    private readonly SemaphoreSlim _working = new(1, 1);

    public static string ExecutableName => OperatingSystem.IsWindows() ? "Jmac.Mcp.exe" : "Jmac.Mcp";

    public string InstallDirectory => Path.Combine(options.DataDirectory, "mcp");

    /// <summary>Where the app keeps the installed server of a data folder up to date.</summary>
    public static string InstalledServer(string dataDirectory) => Path.Combine(dataDirectory, "mcp", ExecutableName);

    /// <summary>Passed to the server only when it would not find the folder by itself: it follows the data when the app moves it.</summary>
    private string? DataDirectoryArgument =>
        string.Equals(Path.GetFullPath(options.DataDirectory), Path.GetFullPath(DesktopPaths.CurrentDataDirectory()), StringComparison.OrdinalIgnoreCase)
            ? null
            : options.DataDirectory;

    /// <summary>Puts the new server in place of the installed one (a seam for the case where that fails).</summary>
    internal Action<string, string> PutInPlace { get; init; } = (incoming, target) => File.Move(incoming, target);

    public void Dispose() => _working.Dispose();

    public Task<McpServerInstall?> InstallAsync(CancellationToken cancellationToken) => OneAtATimeAsync(Install, cancellationToken);

    public Task<string?> CreateBundleAsync(CancellationToken cancellationToken) =>
        OneAtATimeAsync(() => Install() is { } install ? WriteBundle(install.ExecutablePath) : null, cancellationToken);

    private async Task<T> OneAtATimeAsync<T>(Func<T> work, CancellationToken cancellationToken)
    {
        await _working.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(work, cancellationToken);
        }
        finally
        {
            _working.Release();
        }
    }

    /// <summary>
    /// The manifest of the Claude Desktop extension. The extension's own copy of the server only starts the installed one
    /// (<see cref="ExtensionArgument"/>), so an update of the app reaches Claude Desktop without adding the extension again.
    /// </summary>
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
                ["args"] = DataDirectoryArgument is { } folder ? new JsonArray(ExtensionArgument, "--data-dir", folder) : new JsonArray(ExtensionArgument),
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
            return Installed(target.FullName, aside);
        }

        // Its own name: another copy of the app may be installing at the same moment.
        var incoming = $"{target.FullName}.{Guid.NewGuid():N}.new";
        var movedAside = false;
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
                movedAside = true;
            }

            PutInPlace(incoming, target.FullName);
            TryDelete(aside);
            return Installed(target.FullName, aside);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Held by a running server, or the new one could not be put in place (a virus scan holding it): the installed
            // one stays, back in its place, until the next try.
            TryDelete(incoming);
            if (movedAside)
            {
                TryMove(aside, target.FullName);
            }

            target.Refresh();
            return target.Exists ? new McpServerInstall(target.FullName, UpdateWaiting: true, DataDirectoryArgument) : null;
        }
    }

    /// <summary>The server moved aside can be deleted unless something still runs it.</summary>
    private McpServerInstall Installed(string executablePath, string aside) =>
        new(executablePath, UpdateWaiting: false, DataDirectoryArgument, OlderRunning: File.Exists(aside));

    private string WriteBundle(string executablePath)
    {
        var bundle = Path.Combine(InstallDirectory, BundleFileName);

        // Its own name, removed when anything fails: a half-written bundle never blocks the next one.
        var temporary = $"{bundle}.{Guid.NewGuid():N}.tmp";
        try
        {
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
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(temporary);
            throw;
        }
    }

    private static void TryMove(string from, string to)
    {
        try
        {
            File.Move(from, to);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Nothing more to do: the settings say the server is missing.
        }
    }

    private static readonly JsonSerializerOptions ManifestJson = new() { WriteIndented = true };

    /// <summary>The server's version as a semantic version (the bundle's version), from its file.</summary>
    private static string Version(string executablePath)
    {
        var product = ReadVersion(executablePath) ?? string.Empty;
        return SemanticVersion().Match(product) is { Success: true } match ? match.Value : "1.0.0";
    }

    /// <summary>The version a server's program carries; null when it has none.</summary>
    internal static string? ReadVersion(string executablePath) => FileVersionInfo.GetVersionInfo(executablePath).ProductVersion;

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
