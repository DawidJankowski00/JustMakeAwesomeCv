using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class ClaudeSettingsTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _store = new();
    private readonly FakeCallLog _calls = new();
    private readonly FakeServerSetup _server = new();
    private readonly FakeShell _shell = new();

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SettingsViewModel Model() =>
        new(new SettingsService(_store, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(), mcpSettings: new McpSettings(_store), mcpCalls: _calls, mcpServer: _server, shell: _shell);

    [Fact]
    public async Task Changes_by_claude_are_off_until_allowed_and_saved_with_the_other_settings()
    {
        var model = Model();
        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.HasClaude);
        Assert.False(model.AllowClaudeChanges);
        Assert.False(await new McpSettings(_store).GetWritesAllowedAsync(Ct));

        model.AllowClaudeChanges = true;
        Assert.False(await new McpSettings(_store).GetWritesAllowedAsync(Ct));
        await model.SaveCommand.ExecuteAsync(null);
        Assert.True(await new McpSettings(_store).GetWritesAllowedAsync(Ct));

        var reopened = Model();
        await reopened.LoadCommand.ExecuteAsync(null);
        Assert.True(reopened.AllowClaudeChanges);

        reopened.AllowClaudeChanges = false;
        await reopened.SaveCommand.ExecuteAsync(null);
        Assert.Null(await _store.GetAsync("mcp.writes", Ct));
    }

    [Fact]
    public async Task Shows_what_claude_did_and_reads_it_again_on_refresh()
    {
        var model = Model();
        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.HasNoClaudeCalls);
        Assert.Empty(model.ClaudeCalls);

        _calls.Calls.Add(new McpCall(new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero), "search_offers", "{\"query\":\"contoso\"}", Succeeded: true, Error: null));
        _calls.Calls.Add(new McpCall(new DateTimeOffset(2026, 11, 23, 10, 1, 0, TimeSpan.Zero), "create_offer", "{\"title\":\"Tester\"}", Succeeded: false, "Changes by Claude are turned off."));
        await model.RefreshClaudeCallsCommand.ExecuteAsync(null);

        Assert.False(model.HasNoClaudeCalls);
        Assert.Equal(["create_offer", "search_offers"], model.ClaudeCalls.Select(c => c.Tool));
        Assert.Equal("Not done: Changes by Claude are turned off.", model.ClaudeCalls[0].Outcome);
        Assert.Equal("Done", model.ClaudeCalls[1].Outcome);
        Assert.Equal("{\"query\":\"contoso\"}", model.ClaudeCalls[1].Arguments);
        Assert.Equal(SettingsViewModel.ShownCalls, _calls.LastCount);

        // A screen reader hears when, which tool and how it ended, not the tool's name alone.
        var row = model.ClaudeCalls[0];
        Assert.Equal($"{row.When}, create_offer, Not done: Changes by Claude are turned off.", row.AccessibleName);
    }

    [Fact]
    public async Task Without_the_mcp_server_the_section_is_hidden()
    {
        var model = new SettingsViewModel(new SettingsService(_store, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes());
        await model.LoadCommand.ExecuteAsync(null);

        Assert.False(model.HasClaude);
        Assert.True(model.HasNoClaudeCalls);
    }

    [Fact]
    public async Task Shows_the_installed_server_and_connects_claude_code_and_claude_desktop_to_it()
    {
        _server.Install = new McpServerInstall(@"C:\Users\Ada\AppData\Local\data\mcp\Jmac.Mcp.exe", UpdateWaiting: false);
        var model = Model();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.True(model.HasClaudeServer);
        Assert.False(model.HasNoClaudeServer);
        Assert.Equal(_server.Install.ExecutablePath, model.ClaudeServerPath);
        Assert.Null(model.ClaudeStatus);

        await model.CopyClaudeCodeCommandCommand.ExecuteAsync(null);
        // Quoted for this system's shells (the quoting itself is tested on its own, for both systems).
        Assert.Equal(
            $"copy:claude mcp add --scope user jmac -- {ClaudeConnection.Quote(_server.Install.ExecutablePath, OperatingSystem.IsWindows())}",
            _shell.Calls[^1]);
        Assert.Contains("Run it once in a terminal", model.ClaudeStatus, StringComparison.Ordinal);

        await model.ConnectClaudeDesktopCommand.ExecuteAsync(null);
        Assert.Equal("path:" + FakeServerSetup.Bundle, _shell.Calls[^1]);
        Assert.Contains("confirm the installation", model.ClaudeStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_command_passes_the_data_folder_the_server_would_not_find_by_itself()
    {
        _server.Install = new McpServerInstall("D:/jmac/mcp/Jmac.Mcp.exe", UpdateWaiting: false, DataDirectory: "D:/my data");
        var model = Model();
        await model.LoadCommand.ExecuteAsync(null);

        await model.CopyClaudeCodeCommandCommand.ExecuteAsync(null);

        Assert.EndsWith($" --data-dir {ClaudeConnection.Quote("D:/my data", OperatingSystem.IsWindows())}", _shell.Calls[^1], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Says_when_this_build_has_no_server_or_a_newer_one_waits()
    {
        var model = Model();
        await model.LoadCommand.ExecuteAsync(null);
        Assert.False(model.HasClaudeServer);
        Assert.True(model.HasNoClaudeServer);
        await model.CopyClaudeCodeCommandCommand.ExecuteAsync(null);
        Assert.Empty(_shell.Calls);

        _server.Install = new McpServerInstall("Jmac.Mcp.exe", UpdateWaiting: true);
        await model.LoadCommand.ExecuteAsync(null);
        Assert.Contains("newer server", model.ClaudeStatus, StringComparison.Ordinal);

        _server.Failure = new IOException("The disk is full.");
        await model.ConnectClaudeDesktopCommand.ExecuteAsync(null);
        Assert.Equal("Could not prepare the connection: The disk is full.", model.ClaudeStatus);
    }

    [Theory]
    [InlineData(@"C:\Users\Ada Lovelace\AppData\Local\data\mcp\Jmac.Mcp.exe", true, "\"C:\\Users\\Ada Lovelace\\AppData\\Local\\data\\mcp\\Jmac.Mcp.exe\"")]
    [InlineData(@"C:\Users\$env\mcp\Jmac.Mcp.exe", true, @"'C:\Users\$env\mcp\Jmac.Mcp.exe'")]
    [InlineData(@"C:\Users\O'Brien\mcp\Jmac.Mcp.exe", true, @"'C:\Users\O''Brien\mcp\Jmac.Mcp.exe'")]
    [InlineData("/Users/ada/Library/data/mcp/Jmac.Mcp", false, "\"/Users/ada/Library/data/mcp/Jmac.Mcp\"")]
    [InlineData("/Users/ada/$(rm -rf ~)/Jmac.Mcp", false, "'/Users/ada/$(rm -rf ~)/Jmac.Mcp'")]
    [InlineData("/Users/o'brien/`id`/Jmac.Mcp", false, @"'/Users/o'\''brien/`id`/Jmac.Mcp'")]
    public void The_command_quotes_the_path_so_no_shell_expands_anything_in_it(string path, bool windows, string quoted)
    {
        Assert.Equal(quoted, ClaudeConnection.Quote(path, windows));
    }

    [Fact]
    public async Task Says_to_install_claude_desktop_when_no_app_opens_the_extension()
    {
        _server.Install = new McpServerInstall("Jmac.Mcp.exe", UpdateWaiting: false);
        var model = new SettingsViewModel(
            new SettingsService(_store, new Uri("https://api.example.com/"), Path.GetTempPath()), new FakeThemes(),
            mcpSettings: new McpSettings(_store), mcpCalls: _calls, mcpServer: _server, shell: new NoAppForBundles());
        await model.LoadCommand.ExecuteAsync(null);

        await model.ConnectClaudeDesktopCommand.ExecuteAsync(null);

        Assert.Equal("No app opened the extension: install Claude Desktop first, then try again.", model.ClaudeStatus);
    }

    /// <summary>Windows without Claude Desktop: nothing is registered for .mcpb files.</summary>
    private sealed class NoAppForBundles : Jmac.Desktop.Core.Platform.IDesktopShell
    {
        public Task OpenAsync(Uri url) => Task.CompletedTask;

        public Task OpenPathAsync(string path) => Task.FromException(new System.ComponentModel.Win32Exception(1155));

        public Task CopyAsync(string text) => Task.CompletedTask;
    }

    private sealed class FakeServerSetup : IMcpServerSetup
    {
        public const string Bundle = "jmac.mcpb";

        public McpServerInstall? Install { get; set; }

        public Exception? Failure { get; set; }

        public Task<McpServerInstall?> InstallAsync(CancellationToken cancellationToken) => Task.FromResult(Install);

        public Task<string?> CreateBundleAsync(CancellationToken cancellationToken)
        {
            if (Failure is { } failure)
            {
                return Task.FromException<string?>(failure);
            }

            return Task.FromResult<string?>(Install is null ? null : Bundle);
        }
    }

    private sealed class FakeCallLog : IMcpCallLog
    {
        public List<McpCall> Calls { get; } = [];

        public int LastCount { get; private set; }

        public Task AddAsync(McpCall call, CancellationToken cancellationToken)
        {
            Calls.Add(call);
            return Task.CompletedTask;
        }

        public Task<IReadOnlyList<McpCall>> GetRecentAsync(int count, CancellationToken cancellationToken)
        {
            LastCount = count;
            return Task.FromResult<IReadOnlyList<McpCall>>([.. Enumerable.Reverse(Calls).Take(count)]);
        }
    }
}
