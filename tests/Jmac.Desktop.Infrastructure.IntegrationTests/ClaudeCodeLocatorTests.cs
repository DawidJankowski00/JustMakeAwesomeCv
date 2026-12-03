using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Infrastructure.Ai;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>Where the app finds Claude Code, with real folders and files in a temp folder.</summary>
public sealed class ClaudeCodeLocatorTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jmac-claude-find-").FullName;

    private string Home => Path.Combine(_root, "home");

    private string LocalAppData => Path.Combine(_root, "local");

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private ClaudeCodePlaces Places(string? path = null, bool windows = true) => new(path, Home, LocalAppData, windows, MacOs: false);

    private string Program(params string[] parts)
    {
        var file = Path.Combine([_root, .. parts]);
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        File.WriteAllText(file, "fake");
        return file;
    }

    private string Desktop(string version, string build = "1e0f0968ccce", string app = "claude_pzs8sxrjxfjjc") =>
        Program("local", "Claude-Data", app, "claude-code", version, build, "claude.exe");

    [Fact]
    public void Finds_the_copy_that_comes_with_claude_desktop()
    {
        var program = Desktop("2.1.334");

        Assert.Equal(program, ClaudeCodeLocator.Find(null, Places()));
    }

    [Fact]
    public void Takes_the_newest_version_by_number_and_skips_other_folders()
    {
        Desktop("2.1.99");
        var newest = Desktop("2.1.334");
        Program("local", "Claude-Data", "claude_pzs8sxrjxfjjc", "claude-code", "3.0.0-beta", "x", "claude.exe");
        Program("local", "Claude-Data", "claude_pzs8sxrjxfjjc", "claude-code", "spare", "x", "claude.exe");
        Directory.CreateDirectory(Path.Combine(LocalAppData, "Claude-Data", "claude_pzs8sxrjxfjjc", "claude-code", "2.2.0", "empty"));

        Assert.Equal(newest, ClaudeCodeLocator.Find(null, Places()));
    }

    [Fact]
    public void A_separate_install_comes_before_claude_desktops_copy()
    {
        Desktop("2.1.334");
        var onPath = Program("tools", "claude.exe");
        var native = Program("home", ".local", "bin", "claude.exe");

        Assert.Equal(onPath, ClaudeCodeLocator.Find(null, Places(Path.Combine(_root, "tools"))));
        Assert.Equal(native, ClaudeCodeLocator.Find(null, Places()));
    }

    [Fact]
    public void The_chosen_program_comes_first()
    {
        Desktop("2.1.334");
        var chosen = Program("chosen", "claude.exe");

        Assert.Equal(chosen, ClaudeCodeLocator.Find($" \"{chosen}\" ", Places()));
        Assert.Equal(
            LocalAiException.NotInstalled,
            Assert.Throws<LocalAiException>(() => ClaudeCodeLocator.Find(Path.Combine(_root, "missing.exe"), Places())).Code);
    }

    [Fact]
    public void Claude_desktops_folder_is_looked_in_only_on_windows()
    {
        Desktop("2.1.334");

        Assert.Equal(LocalAiException.NotInstalled, Assert.Throws<LocalAiException>(() => ClaudeCodeLocator.Find(null, Places(windows: false))).Code);
    }

    [Fact]
    public void Nothing_found_is_not_installed()
    {
        Directory.CreateDirectory(Path.Combine(LocalAppData, "Claude-Data", "claude_pzs8sxrjxfjjc", "claude-code"));

        Assert.Null(ClaudeCodeLocator.FromClaudeDesktop(LocalAppData));
        Assert.Null(ClaudeCodeLocator.FromClaudeDesktop(Path.Combine(_root, "nowhere")));
        Assert.Equal(LocalAiException.NotInstalled, Assert.Throws<LocalAiException>(() => ClaudeCodeLocator.Find(null, Places())).Code);
    }
}
