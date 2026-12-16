using System.Text.Json.Nodes;
using Jmac.Desktop.Core.Local;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Copies the bundled unpacked browser extension (local-edition flavour) from the app's <c>extension/</c> folder
/// into <c>&lt;data&gt;/extension</c> outside the Velopack version folder, so Chrome's "Load unpacked" path stays
/// stable across desktop updates and files stay up to date.
/// </summary>
public sealed class ExtensionSetup(DesktopOptions options) : IExtensionSetup, IDisposable
{
    public const string ManifestFileName = "manifest.json";

    private readonly SemaphoreSlim _working = new(1, 1);

    public string InstallDirectory => Path.Combine(options.DataDirectory, "extension");

    /// <summary>The manifest of the extension installed in a data folder.</summary>
    internal static string InstalledManifest(string dataDirectory) => Path.Combine(dataDirectory, "extension", ManifestFileName);

    public void Dispose() => _working.Dispose();

    public async Task<ExtensionInstall?> InstallAsync(CancellationToken cancellationToken)
    {
        await _working.WaitAsync(cancellationToken);
        try
        {
            return await Task.Run(Install, cancellationToken);
        }
        finally
        {
            _working.Release();
        }
    }

    private ExtensionInstall? Install()
    {
        var sourceDir = options.ExtensionDirectory;
        if (string.IsNullOrWhiteSpace(sourceDir))
        {
            return null;
        }

        var sourceManifest = Path.Combine(sourceDir, ManifestFileName);
        if (!File.Exists(sourceManifest))
        {
            return null;
        }

        var sourceRoot = Path.GetFullPath(sourceDir);
        var targetRoot = Path.GetFullPath(InstallDirectory);
        var version = ReadVersion(sourceManifest);

        var sourceFiles = Directory.GetFiles(sourceRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(sourceRoot, path),
                path => new FileInfo(path),
                StringComparer.OrdinalIgnoreCase);

        Directory.CreateDirectory(targetRoot);
        var existingFiles = Directory.GetFiles(targetRoot, "*", SearchOption.AllDirectories)
            .ToDictionary(
                path => Path.GetRelativePath(targetRoot, path),
                path => new FileInfo(path),
                StringComparer.OrdinalIgnoreCase);

        if (IsUpToDate(sourceFiles, existingFiles))
        {
            return new ExtensionInstall(targetRoot, version, Updated: false);
        }

        // The manifest last: a running extension reloads itself as soon as the folder says it has a newer version, so by then
        // every other file must be there.
        foreach (var (relative, sourceFile) in sourceFiles.OrderBy(file => file.Key.Equals(ManifestFileName, StringComparison.OrdinalIgnoreCase)))
        {
            var destination = Path.Combine(targetRoot, relative);
            var destinationDir = Path.GetDirectoryName(destination);
            if (!string.IsNullOrEmpty(destinationDir))
            {
                Directory.CreateDirectory(destinationDir);
            }

            if (existingFiles.TryGetValue(relative, out var existing)
                && existing.Length == sourceFile.Length
                && existing.LastWriteTimeUtc == sourceFile.LastWriteTimeUtc)
            {
                continue;
            }

            sourceFile.CopyTo(destination, overwrite: true);
            File.SetLastWriteTimeUtc(destination, sourceFile.LastWriteTimeUtc);
        }

        // Remove files left over from an earlier version of the extension.
        foreach (var (relative, staleFile) in existingFiles)
        {
            if (!sourceFiles.ContainsKey(relative))
            {
                staleFile.Delete();
            }
        }

        PruneEmptyDirectories(targetRoot);
        return new ExtensionInstall(targetRoot, version, Updated: true);
    }

    private static bool IsUpToDate(
        Dictionary<string, FileInfo> sourceFiles,
        Dictionary<string, FileInfo> existingFiles)
    {
        if (sourceFiles.Count != existingFiles.Count)
        {
            return false;
        }

        foreach (var (relative, sourceFile) in sourceFiles)
        {
            if (!existingFiles.TryGetValue(relative, out var existing)
                || existing.Length != sourceFile.Length
                || existing.LastWriteTimeUtc != sourceFile.LastWriteTimeUtc)
            {
                return false;
            }
        }

        return true;
    }

    private static void PruneEmptyDirectories(string root)
    {
        foreach (var directory in Directory.GetDirectories(root, "*", SearchOption.AllDirectories)
            .OrderByDescending(path => path.Length))
        {
            if (Directory.Exists(directory)
                && Directory.GetFiles(directory).Length == 0
                && Directory.GetDirectories(directory).Length == 0)
            {
                Directory.Delete(directory);
            }
        }
    }

    /// <summary>The version in a manifest; null when there is none or it cannot be read.</summary>
    internal static string? ReadVersion(string manifestPath)
    {
        try
        {
            var node = JsonNode.Parse(File.ReadAllText(manifestPath));
            return node?["version"]?.GetValue<string>();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException)
        {
            return null;
        }
    }
}
