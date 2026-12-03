using Jmac.Desktop.Core.Ai;

namespace Jmac.Desktop.Infrastructure.Ai;

/// <summary>The places the app looks for Claude Code in: the PATH and the folders of this user.</summary>
internal sealed record ClaudeCodePlaces(string? PathVariable, string Home, string LocalAppData, bool Windows, bool MacOs)
{
    public static ClaudeCodePlaces Current => new(
        Environment.GetEnvironmentVariable("PATH"),
        Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        OperatingSystem.IsWindows(),
        OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst());
}

/// <summary>Finds the Claude Code program.</summary>
internal static class ClaudeCodeLocator
{
    /// <summary>
    /// The chosen program, or "claude" on the PATH, then where its installers put it: <c>~/.local/bin</c> (the native
    /// installer) and, on macOS, Homebrew's and npm's folders (an app opened from the Dock or Finder does not get the
    /// terminal's PATH). On Windows only <c>claude.exe</c>: npm's <c>claude.cmd</c> would run through cmd.exe, whose
    /// parsing of the arguments (the schema's quotes) cannot be trusted. Last, on Windows, the copy that comes with
    /// Claude Desktop (<see cref="FromClaudeDesktop"/>).
    /// </summary>
    public static string Find(string? chosen, ClaudeCodePlaces places)
    {
        ArgumentNullException.ThrowIfNull(places);
        if (!string.IsNullOrWhiteSpace(chosen))
        {
            var path = chosen.Trim().Trim('"');
            return File.Exists(path) ? path : throw new LocalAiException(LocalAiException.NotInstalled, $"{path} does not exist.");
        }

        var name = places.Windows ? "claude.exe" : "claude";
        string[] installed = places.MacOs
            ? [Path.Combine(places.Home, ".local", "bin"), "/opt/homebrew/bin", "/usr/local/bin"]
            : [Path.Combine(places.Home, ".local", "bin")];
        var folders = (places.PathVariable ?? string.Empty)
            .Split(Path.PathSeparator)
            .Select(folder => folder.Trim().Trim('"'))
            .Where(folder => folder.Length > 0 && folder.IndexOfAny(Path.GetInvalidPathChars()) < 0)
            .Concat(installed);
        return folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists)
            ?? (places.Windows ? FromClaudeDesktop(places.LocalAppData) : null)
            ?? throw new LocalAiException(LocalAiException.NotInstalled, "Claude Code was not found.");
    }

    /// <summary>
    /// The newest copy of Claude Code that Claude Desktop keeps for itself:
    /// <c>%LocalAppData%\Claude-Data\claude_&lt;id&gt;\claude-code\&lt;version&gt;\&lt;build&gt;\claude.exe</c>. The folder is
    /// Claude Desktop's own and changes with its updates, so it is looked up each time and only folders named by a
    /// version count. It is the same program as the separate install and runs with the same safety flags.
    /// </summary>
    public static string? FromClaudeDesktop(string localAppData)
    {
        var data = Path.Combine(localAppData, "Claude-Data");
        if (string.IsNullOrEmpty(localAppData) || !Directory.Exists(data))
        {
            return null;
        }

        try
        {
            return Directory.EnumerateDirectories(data, "claude_*")
                .Select(app => Path.Combine(app, "claude-code"))
                .Where(Directory.Exists)
                .SelectMany(Directory.EnumerateDirectories)
                .Select(folder => (Folder: folder, Version: Version.TryParse(Path.GetFileName(folder), out var version) ? version : null))
                .Where(entry => entry.Version is not null)
                .OrderByDescending(entry => entry.Version)
                .Select(entry => Directory.EnumerateDirectories(entry.Folder)
                    .Select(build => Path.Combine(build, "claude.exe"))
                    .Where(File.Exists)
                    .OrderByDescending(File.GetLastWriteTimeUtc)
                    .FirstOrDefault())
                .FirstOrDefault(program => program is not null);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            // Claude Desktop is updating, or the folder cannot be read: as if it were not there.
            return null;
        }
    }
}
