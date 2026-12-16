using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The settings in sections: what each says, and every setting saved alone.</summary>
public sealed class SettingsSectionTests : IDisposable
{
    private static readonly Uri Api = new("https://api.example.com/");

    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _memory = new();
    private readonly FailingStore _store;
    private readonly SettingsLink _link = new();
    private readonly InMemoryProposalsClient _proposals = new();
    private readonly string _folder = Path.TrimEndingDirectorySeparator(Path.GetTempPath());

    public SettingsSectionTests() => _store = new FailingStore(_memory);

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SettingsService Service() => new(_store, Api, _folder);

    private async Task<SettingsViewModel> OpenAsync()
    {
        var model = new SettingsViewModel(
            Service(), new FakeThemes(), new AiSettings(_store), updateSettings: new UpdateSettings(_store),
            mcpSettings: new McpSettings(_store), proposals: _proposals, link: _link);
        await model.LoadCommand.ExecuteAsync(null);
        return model;
    }

    private static string State(SettingsViewModel model, SettingsSection section) => model.Sections.Single(s => s.Section == section).State;

    [Fact]
    public async Task The_settings_open_on_the_general_section_and_one_section_shows_at_a_time()
    {
        var model = await OpenAsync();

        // No local server here: no web app and no data section.
        Assert.Equal([SettingsSection.General, SettingsSection.Ai, SettingsSection.Claude, SettingsSection.Updates], model.Sections.Select(s => s.Section));
        Assert.True(model.IsGeneral);
        model.ToggleAdvancedCommand.Execute(null);
        Assert.True(model.IsAdvancedOpen);

        var claude = model.Sections[2];
        model.ShowSectionCommand.Execute(SettingsSection.Claude);

        Assert.Equal((false, true), (model.IsGeneral, model.IsClaude));
        Assert.False(model.IsAdvancedOpen);
        Assert.Same(claude, Assert.Single(model.Sections, s => s.IsSelected));
        Assert.Equal("Claude, selected section, Not in this build", claude.AccessibleName);

        model.ShowSectionCommand.Execute(SettingsSection.Data);
        Assert.True(model.IsClaude);
    }

    [Fact]
    public async Task The_line_of_a_section_follows_its_settings()
    {
        var model = await OpenAsync();
        Assert.Equal("Runs on the server", State(model, SettingsSection.Ai));
        Assert.Equal("Checked automatically", State(model, SettingsSection.Updates));

        model.AiProvider = model.AiProviders.Single(p => p.Value == AiProvider.ClaudeCode);
        model.AutomaticUpdates = false;
        await model.SaveTask;

        Assert.Equal("Claude Code; no Gemini key", State(model, SettingsSection.Ai));
        Assert.Equal("Only when you check", State(model, SettingsSection.Updates));
        Assert.True(model.IsClaudeCodeChosen);
    }

    [Fact]
    public async Task Showing_the_saved_settings_saves_nothing()
    {
        await new McpSettings(_store).SetWritesAllowedAsync(true, Ct);
        await new UpdateSettings(_store).SetAutomaticAsync(false, Ct);
        _store.Writes.Clear();

        var model = await OpenAsync();
        await model.SaveTask;

        Assert.True(model.AllowClaudeChanges);
        Assert.Empty(_store.Writes);
        Assert.False(model.AllowClaudeChangesNote.HasText);
    }

    [Fact]
    public async Task A_choice_is_saved_without_what_is_typed_in_the_other_fields()
    {
        var model = await OpenAsync();
        model.WorkingFolder = "half typ";
        model.ClaudePath = "C:/tools/claude.exe";

        model.Theme = model.Themes.Single(t => t.Value == AppTheme.Dark);
        await model.SaveTask;

        Assert.Equal(new AppSettings(AppTheme.Dark, AppLanguage.System, Api, _folder, Api), await Service().LoadAsync(Ct));
        Assert.Null(await new AiSettings(_store).GetClaudePathAsync(Ct));
        Assert.Equal((true, true), (model.IsWorkingFolderChanged, model.IsClaudePathChanged));
        Assert.Equal(("Saved.", false), (model.ThemeNote.Text, model.WorkingFolderNote.HasText));
    }

    [Fact]
    public async Task Two_quick_choices_are_both_saved()
    {
        var model = await OpenAsync();
        _store.Gate = new TaskCompletionSource();

        model.Theme = model.Themes.Single(t => t.Value == AppTheme.Dark);
        model.Language = model.Languages.Single(l => l.Value == AppLanguage.Polish);
        _store.Gate.SetResult();
        await model.SaveTask;

        var saved = await Service().LoadAsync(Ct);
        Assert.Equal((AppTheme.Dark, AppLanguage.Polish), (saved.Theme, saved.Language));
    }

    [Fact]
    public async Task The_saved_folder_is_the_typed_one_and_its_button_goes()
    {
        var model = await OpenAsync();
        Assert.False(model.IsWorkingFolderChanged);
        model.WorkingFolder = $"  {Path.Combine(_folder, "offers")}  ";
        Assert.True(model.IsWorkingFolderChanged);

        await model.SaveWorkingFolderCommand.ExecuteAsync(null);

        Assert.Equal(Path.Combine(_folder, "offers"), await Service().GetWorkingFolderAsync(Ct));
        Assert.Equal(Path.Combine(_folder, "offers"), model.WorkingFolder);
        Assert.False(model.IsWorkingFolderChanged);
        Assert.Equal("Saved.", model.WorkingFolderNote.Text);
    }

    [Fact]
    public async Task A_typed_value_waits_in_its_field_when_the_page_is_shown_again()
    {
        var model = await OpenAsync();
        model.WorkingFolder = "D:/half";

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("D:/half", model.WorkingFolder);
        Assert.True(model.IsWorkingFolderChanged);
    }

    [Fact]
    public async Task A_choice_that_cannot_be_saved_goes_back_and_says_so_next_to_it()
    {
        var model = await OpenAsync();
        _store.Failure = new IOException("disk full");

        model.AllowClaudeChanges = true;
        await model.SaveTask;

        Assert.False(model.AllowClaudeChanges);
        Assert.True(model.AllowClaudeChangesNote.IsError);
        Assert.StartsWith("Not saved", model.AllowClaudeChangesNote.Text, StringComparison.Ordinal);
        Assert.False(model.ThemeNote.HasText);
        Assert.Equal("Not in this build", State(model, SettingsSection.Claude));

        _store.Failure = null;
        model.AllowClaudeChanges = true;
        await model.SaveTask;
        Assert.True(await new McpSettings(_store).GetWritesAllowedAsync(Ct));
        Assert.False(model.AllowClaudeChangesNote.IsError);
    }

    [Fact]
    public async Task Turning_automatic_saving_on_keeps_the_saved_login()
    {
        _proposals.GitHubAccount = "octocat";
        var model = await OpenAsync();
        model.ProposalGitHubAccount = "someone-el";

        model.AutoSaveProposals = true;
        await model.SaveTask;

        Assert.Equal((true, "octocat"), (_proposals.AutoSaveNew, _proposals.GitHubAccount));
    }

    [Fact]
    public async Task Another_page_opens_the_settings_on_a_section_before_and_after_they_are_shown()
    {
        _link.Ask(SettingsSection.Claude);
        var model = await OpenAsync();
        Assert.True(model.IsClaude);

        _link.Ask(SettingsSection.Ai);
        Assert.True(model.IsAi);

        // Once: the user's own choice stays when the page is shown again.
        model.ShowSectionCommand.Execute(SettingsSection.Updates);
        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.IsUpdates);
    }

    /// <summary>The settings store with failures and a slow write, and the keys it was asked to write.</summary>
    private sealed class FailingStore(ISettingsStore inner) : ISettingsStore
    {
        public Exception? Failure { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public List<string> Writes { get; } = [];

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken) => inner.GetAsync(key, cancellationToken);

        public async Task SetAsync(string key, string? value, CancellationToken cancellationToken)
        {
            if (Failure is not null)
            {
                throw Failure;
            }

            if (Gate is not null)
            {
                await Gate.Task;
            }

            Writes.Add(key);
            await inner.SetAsync(key, value, cancellationToken);
        }
    }
}
