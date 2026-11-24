using System.Collections.ObjectModel;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Mcp;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Updates;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>A value with its label, for pickers.</summary>
public sealed record Choice<T>(T Value, string Label)
{
    public override string ToString() => Label;
}

/// <summary>
/// Settings of this computer: theme (applied at once), working folder (used by the next sync), language and
/// server address (used after a restart, because the texts and the API client are set up at start-up).
/// </summary>
public sealed partial class SettingsViewModel(
    SettingsService settings,
    IThemeApplier themes,
    Ai.AiSettings? aiSettings = null,
    Ai.ILocalAi? localAi = null,
    UpdateSettings? updateSettings = null,
    AppUpdater? updater = null,
    McpSettings? mcpSettings = null,
    IMcpCallLog? mcpCalls = null,
    IMcpServerSetup? mcpServer = null,
    IDesktopShell? shell = null,
    Offers.FollowUpNotifier? reminderNotices = null,
    Ai.IGeminiKeyClient? geminiKey = null,
    Local.ILocalApi? localApi = null)
    : ObservableObject
{
    private AppSettings? _saved;

    /// <summary>The local edition talks only to its own API: no server address to change.</summary>
    public bool CanChangeServer => localApi is not { Enabled: true };

    public IReadOnlyList<Choice<AppTheme>> Themes { get; } =
        [.. Enum.GetValues<AppTheme>().Select(theme => new Choice<AppTheme>(theme, Texts.Get($"theme.{theme}")))];

    public IReadOnlyList<Choice<AppLanguage>> Languages { get; } =
        [.. Enum.GetValues<AppLanguage>().Select(language => new Choice<AppLanguage>(language, Texts.Get($"language.{language}")))];

    [ObservableProperty]
    public partial Choice<AppTheme>? Theme { get; set; }

    [ObservableProperty]
    public partial Choice<AppLanguage>? Language { get; set; }

    [ObservableProperty]
    public partial string ApiAddress { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WorkingFolder { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string WebAddress { get; set; } = string.Empty;

    public IReadOnlyList<Choice<Ai.AiProvider>> AiProviders { get; } =
        [.. Enum.GetValues<Ai.AiProvider>().Select(provider => new Choice<Ai.AiProvider>(provider, Texts.Get($"ai.provider.{provider}")))];

    [ObservableProperty]
    public partial Choice<Ai.AiProvider>? AiProvider { get; set; }

    /// <summary>The Claude Code program; empty: found on the PATH.</summary>
    [ObservableProperty]
    public partial string ClaudePath { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? AiStatus { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(TestLocalAiCommand))]
    public partial bool IsTesting { get; set; }

    /// <summary>Checks Claude Code: installed, its version tested, signed in (one short call).</summary>
    [RelayCommand(CanExecute = nameof(CanTest))]
    private async Task TestLocalAiAsync(CancellationToken cancellationToken)
    {
        if (localAi is null)
        {
            return;
        }

        IsTesting = true;
        AiStatus = Texts.Get("ai.testing");
        try
        {
            // The typed program is checked, not saved: only Save changes the settings.
            var status = await localAi.CheckAsync(string.IsNullOrWhiteSpace(ClaudePath) ? null : ClaudePath.Trim(), cancellationToken);
            AiStatus = Texts.Format($"ai.status.{status.State}", status.Version ?? string.Empty, status.Path ?? string.Empty);
        }
        finally
        {
            IsTesting = false;
        }
    }

    private bool CanTest() => !IsTesting && localAi is not null;

    /// <summary>Whether the connected API supports local Gemini key management.</summary>
    [ObservableProperty]
    public partial bool HasGeminiKeySettings { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveGeminiKeyCommand))]
    public partial bool GeminiKeyConfigured { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveGeminiKeyCommand))]
    public partial string GeminiKeyInput { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string? GeminiKeyStatus { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveGeminiKeyCommand), nameof(TestGeminiKeyCommand), nameof(RemoveGeminiKeyCommand))]
    public partial bool IsGeminiKeyBusy { get; set; }

    [RelayCommand(CanExecute = nameof(CanSaveGeminiKey))]
    private async Task SaveGeminiKeyAsync(CancellationToken cancellationToken)
    {
        if (geminiKey is null || string.IsNullOrWhiteSpace(GeminiKeyInput))
        {
            return;
        }

        IsGeminiKeyBusy = true;
        try
        {
            var status = await geminiKey.SaveAsync(GeminiKeyInput.Trim(), cancellationToken);
            GeminiKeyInput = string.Empty;
            GeminiKeyConfigured = status.Configured;
            GeminiKeyStatus = Texts.Get(status.Configured ? "ai.gemini.saved" : "ai.gemini.notSet");
        }
        catch (Users.ApiRejectedException)
        {
            GeminiKeyStatus = Texts.Get("ai.gemini.invalid");
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException)
        {
            GeminiKeyStatus = Texts.Get("ai.gemini.unavailable");
        }
        finally
        {
            IsGeminiKeyBusy = false;
        }
    }

    private bool CanSaveGeminiKey() => !IsGeminiKeyBusy && geminiKey is not null && !string.IsNullOrWhiteSpace(GeminiKeyInput);

    [RelayCommand(CanExecute = nameof(CanTestGeminiKey))]
    private async Task TestGeminiKeyAsync(CancellationToken cancellationToken)
    {
        if (geminiKey is null)
        {
            return;
        }

        IsGeminiKeyBusy = true;
        GeminiKeyStatus = Texts.Get("ai.gemini.testing");
        try
        {
            var candidate = string.IsNullOrWhiteSpace(GeminiKeyInput) ? null : GeminiKeyInput.Trim();
            var result = await geminiKey.TestAsync(candidate, cancellationToken);
            GeminiKeyStatus = Texts.Get($"ai.gemini.test.{result.State}");
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
        {
            GeminiKeyStatus = Texts.Get("ai.gemini.unavailable");
        }
        finally
        {
            IsGeminiKeyBusy = false;
        }
    }

    private bool CanTestGeminiKey() => !IsGeminiKeyBusy && geminiKey is not null;

    [RelayCommand(CanExecute = nameof(CanRemoveGeminiKey))]
    private async Task RemoveGeminiKeyAsync(CancellationToken cancellationToken)
    {
        if (geminiKey is null)
        {
            return;
        }

        IsGeminiKeyBusy = true;
        try
        {
            var status = await geminiKey.SaveAsync(null, cancellationToken);
            GeminiKeyInput = string.Empty;
            GeminiKeyConfigured = status.Configured;
            GeminiKeyStatus = Texts.Get("ai.gemini.removed");
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
        {
            GeminiKeyStatus = Texts.Get("ai.gemini.unavailable");
        }
        finally
        {
            IsGeminiKeyBusy = false;
        }
    }

    private bool CanRemoveGeminiKey() => !IsGeminiKeyBusy && geminiKey is not null && GeminiKeyConfigured;

    private async Task LoadGeminiKeyAsync(CancellationToken cancellationToken)
    {
        if (geminiKey is null)
        {
            HasGeminiKeySettings = false;
            return;
        }

        try
        {
            var status = await geminiKey.GetAsync(cancellationToken);
            HasGeminiKeySettings = status.Available;
            GeminiKeyConfigured = status.Configured;
            GeminiKeyInput = string.Empty;
            if (!status.Available)
            {
                GeminiKeyStatus = null;
            }
            else
            {
                GeminiKeyStatus = Texts.Get(status.Configured ? "ai.gemini.set" : "ai.gemini.notSet");
            }
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
        {
            HasGeminiKeySettings = false;
            GeminiKeyStatus = null;
        }
    }

    /// <summary>The app's updates (version, check, restart); null where the app has none (tests).</summary>
    public AppUpdater? Updates => updater;

    /// <summary>The calls shown in the settings.</summary>
    public const int ShownCalls = 30;

    /// <summary>Claude may make changes through the MCP server (saved with the other settings).</summary>
    [ObservableProperty]
    public partial bool AllowClaudeChanges { get; set; }

    /// <summary>Whether this app has the MCP server's settings (not in tests that leave them out).</summary>
    public bool HasClaude => mcpSettings is not null;

    /// <summary>What Claude did through the MCP server, the newest first.</summary>
    public ObservableCollection<McpCallRow> ClaudeCalls { get; } = [];

    [ObservableProperty]
    public partial bool HasNoClaudeCalls { get; set; } = true;

    /// <summary>The installed server Claude starts, or null when this build has none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasClaudeServer), nameof(HasNoClaudeServer))]
    public partial string? ClaudeServerPath { get; set; }

    public bool HasClaudeServer => ClaudeServerPath is not null;

    public bool HasNoClaudeServer => HasClaude && ClaudeServerPath is null;

    /// <summary>What the last connection step did (or why it did not).</summary>
    [ObservableProperty]
    public partial string? ClaudeStatus { get; set; }

    /// <summary>Copies the command that adds the server to Claude Code, for every folder.</summary>
    [RelayCommand]
    private async Task CopyClaudeCodeCommandAsync()
    {
        if (ClaudeServerPath is null || shell is null)
        {
            return;
        }

        await shell.CopyAsync(ClaudeConnection.CodeCommand(ClaudeServerPath));
        ClaudeStatus = Texts.Get("mcp.connect.codeDone");
    }

    /// <summary>Prepares the Claude Desktop extension with the installed server and opens it (Claude Desktop installs it).</summary>
    [RelayCommand]
    private async Task ConnectClaudeDesktopAsync(CancellationToken cancellationToken)
    {
        if (mcpServer is null || shell is null)
        {
            return;
        }

        try
        {
            if (await mcpServer.CreateBundleAsync(cancellationToken) is not { } bundle)
            {
                ClaudeStatus = Texts.Get("mcp.server.none");
                return;
            }

            await shell.OpenPathAsync(bundle);
            ClaudeStatus = Texts.Get("mcp.connect.desktopDone");
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No app opens .mcpb files on this computer.
            ClaudeStatus = Texts.Get("mcp.connect.noDesktop");
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ClaudeStatus = Texts.Format("mcp.connect.failed", exception.Message);
        }
    }

    /// <summary>Installs the server that came with the app (when it changed) and shows where it is.</summary>
    private async Task LoadClaudeServerAsync(CancellationToken cancellationToken)
    {
        ClaudeStatus = null;
        if (mcpServer is null)
        {
            ClaudeServerPath = null;
            return;
        }

        try
        {
            var install = await mcpServer.InstallAsync(cancellationToken);
            ClaudeServerPath = install?.ExecutablePath;
            ClaudeStatus = install is { UpdateWaiting: true } ? Texts.Get("mcp.server.waiting") : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ClaudeServerPath = null;
            ClaudeStatus = Texts.Format("mcp.connect.failed", exception.Message);
        }
    }

    /// <summary>Reads the call log again (the server writes it while the page is open).</summary>
    [RelayCommand]
    private async Task RefreshClaudeCallsAsync(CancellationToken cancellationToken)
    {
        ClaudeCalls.Clear();
        if (mcpCalls is not null)
        {
            foreach (var call in await mcpCalls.GetRecentAsync(ShownCalls, cancellationToken))
            {
                ClaudeCalls.Add(McpCallRow.From(call));
            }
        }

        HasNoClaudeCalls = ClaudeCalls.Count == 0;
    }

    /// <summary>A system notification when an application waits for a follow-up (saved with the other settings).</summary>
    [ObservableProperty]
    public partial bool ReminderNotices { get; set; } = true;

    public bool HasReminderNotices => reminderNotices is not null;

    /// <summary>Check for updates when the app starts.</summary>
    [ObservableProperty]
    public partial bool AutomaticUpdates { get; set; } = true;

    [ObservableProperty]
    public partial string? Error { get; set; }

    [ObservableProperty]
    public partial string? Message { get; set; }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        _saved = await settings.LoadAsync(cancellationToken);
        Theme = Themes.First(choice => choice.Value == _saved.Theme);
        Language = Languages.First(choice => choice.Value == _saved.Language);
        ApiAddress = _saved.ApiBaseUrl.AbsoluteUri;
        WorkingFolder = _saved.WorkingFolder;
        WebAddress = _saved.WebBaseUrl.AbsoluteUri;
        if (aiSettings is not null)
        {
            var provider = await aiSettings.GetProviderAsync(cancellationToken);
            AiProvider = AiProviders.First(choice => choice.Value == provider);
            ClaudePath = await aiSettings.GetClaudePathAsync(cancellationToken) ?? string.Empty;
        }

        if (updateSettings is not null)
        {
            AutomaticUpdates = await updateSettings.GetAutomaticAsync(cancellationToken);
        }

        if (mcpSettings is not null)
        {
            AllowClaudeChanges = await mcpSettings.GetWritesAllowedAsync(cancellationToken);
        }

        if (reminderNotices is not null)
        {
            ReminderNotices = await reminderNotices.GetEnabledAsync(cancellationToken);
        }

        await RefreshClaudeCallsAsync(cancellationToken);
        await LoadClaudeServerAsync(cancellationToken);
        await LoadGeminiKeyAsync(cancellationToken);

        AiStatus = null;
        Error = null;
        Message = null;
    }

    [RelayCommand]
    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        Message = null;
        if (!SettingsService.IsApiAddress(ApiAddress, out var api))
        {
            Error = Texts.Get("error.apiAddress");
            return;
        }

        if (!SettingsService.IsWorkingFolder(WorkingFolder, out var folder))
        {
            Error = Texts.Get("error.workingFolder");
            return;
        }

        if (!SettingsService.IsApiAddress(WebAddress, out var web))
        {
            Error = Texts.Get("error.webAddress");
            return;
        }

        Error = null;
        var updated = new AppSettings(Theme?.Value ?? AppTheme.System, Language?.Value ?? AppLanguage.System, api, folder, web);
        await settings.SaveAsync(updated, cancellationToken);
        themes.Apply(updated.Theme);
        if (aiSettings is not null)
        {
            await aiSettings.SetProviderAsync(AiProvider?.Value ?? Ai.AiProvider.Server, cancellationToken);
            await aiSettings.SetClaudePathAsync(ClaudePath, cancellationToken);
        }

        if (updateSettings is not null)
        {
            await updateSettings.SetAutomaticAsync(AutomaticUpdates, cancellationToken);
        }

        if (mcpSettings is not null)
        {
            await mcpSettings.SetWritesAllowedAsync(AllowClaudeChanges, cancellationToken);
        }

        if (reminderNotices is not null)
        {
            await reminderNotices.SetEnabledAsync(ReminderNotices, cancellationToken);
        }

        var restart = _saved is not null && (_saved.Language != updated.Language || _saved.ApiBaseUrl != updated.ApiBaseUrl);
        Message = Texts.Get(restart ? "settings.restart" : "settings.saved");
        _saved = updated;
    }
}

/// <summary>A call of the MCP server as the settings list it.</summary>
public sealed record McpCallRow(string When, string Tool, string Arguments, string Outcome, bool Succeeded)
{
    /// <summary>What a screen reader says for the row: when, which tool and how it ended.</summary>
    public string AccessibleName => $"{When}, {Tool}, {Outcome}";

    public static McpCallRow From(McpCall call)
    {
        ArgumentNullException.ThrowIfNull(call);
        return new McpCallRow(
            call.At.ToLocalTime().ToString("g", CultureInfo.CurrentCulture),
            call.Tool,
            call.Arguments,
            call.Succeeded ? Texts.Get("mcp.call.ok") : Texts.Format("mcp.call.failed", call.Error ?? string.Empty),
            call.Succeeded);
    }
}
