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
    Local.ILocalApi? localApi = null,
    Local.ILocalAdminClient? localAdmin = null,
    Local.ILocalDataManager? localData = null,
    Local.IWindowsAutoStart? autoStart = null,
    Local.IUserConfirmation? confirmation = null,
    Local.LocalPortSettings? portSettings = null,
    Local.IExtensionSetup? extensionSetup = null,
    TimeProvider? time = null,
    GeminiModelsViewModel? geminiModels = null,
    Profile.IProfileProposalsClient? proposals = null)
    : ObservableObject, IDisposable
{
    /// <summary>The Gemini model of each AI feature; null where the app has none (tests, the cloud edition).</summary>
    public GeminiModelsViewModel? GeminiModels => geminiModels;

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private AppSettings? _saved;
    private int _savedPort = Local.LocalPortSettings.DefaultPort;
    private CancellationTokenSource? _pairingTimerCts;

    /// <summary>The local edition talks only to its own API: no server address to change.</summary>
    public bool CanChangeServer => localApi is not { Enabled: true };

    /// <summary>Whether this app runs in the local edition (embedded API, web app, pairing, backups).</summary>
    public bool IsLocalEdition => localApi is { Enabled: true };

    public bool HasLocalAdmin => IsLocalEdition && localAdmin is not null;

    public bool HasLocalData => IsLocalEdition && localData is not null;

    public bool HasAutoStart => autoStart is { Supported: true };

    public string DataFolderPath => localData?.DataDirectory ?? string.Empty;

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
            await RefreshModelsAsync(cancellationToken);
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

    private Task RefreshModelsAsync(CancellationToken cancellationToken) =>
        geminiModels is null ? Task.CompletedTask : geminiModels.RefreshAsync(cancellationToken);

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
            await RefreshModelsAsync(cancellationToken);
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
                await RefreshModelsAsync(cancellationToken);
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

    /// <summary>New profile proposals from Claude are saved automatically without waiting for approval (off by default).</summary>
    [ObservableProperty]
    public partial bool AutoSaveProposals { get; set; }

    /// <summary>The user's own GitHub login; automatic saving applies only when scanning this account.</summary>
    [ObservableProperty]
    public partial string ProposalGitHubAccount { get; set; } = string.Empty;

    public bool HasProposalAutoSave => proposals is not null;

    /// <summary>Whether this app has the MCP server's settings (not in tests that leave them out).</summary>
    public bool HasClaude => mcpSettings is not null;

    /// <summary>What Claude did through the MCP server, the newest first.</summary>
    public ObservableCollection<McpCallRow> ClaudeCalls { get; } = [];

    [ObservableProperty]
    public partial bool HasNoClaudeCalls { get; set; } = true;

    private string? _claudeDataDirectory;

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

        await shell.CopyAsync(ClaudeConnection.CodeCommand(ClaudeServerPath, _claudeDataDirectory));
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
            _claudeDataDirectory = install?.DataDirectory;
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

    /// <summary>Start the desktop app minimized to the tray when signing in to Windows.</summary>
    [ObservableProperty]
    public partial bool StartWithWindows { get; set; }

    /// <summary>Loopback port of the local API (1024–65535; changing restarts the local API).</summary>
    [ObservableProperty]
    public partial string LocalPort { get; set; } = Local.LocalPortSettings.DefaultPort.ToString(CultureInfo.InvariantCulture);

    [ObservableProperty]
    public partial string? WebAppStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasPairingCode))]
    [NotifyCanExecuteChangedFor(nameof(CopyPairingCodeCommand))]
    public partial string? PairingCode { get; set; }

    public bool HasPairingCode => !string.IsNullOrEmpty(PairingCode);

    [ObservableProperty]
    public partial string? PairingCodeCountdown { get; set; }

    public ObservableCollection<LocalClientRow> ConnectedClients { get; } = [];

    [ObservableProperty]
    public partial bool HasNoConnectedClients { get; set; } = true;

    [ObservableProperty]
    public partial string? ClientsStatus { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasExtensionFolder), nameof(HasNoExtensionFolder))]
    [NotifyCanExecuteChangedFor(nameof(OpenExtensionFolderCommand), nameof(CopyExtensionFolderCommand))]
    public partial string? ExtensionFolderPath { get; set; }

    public bool HasExtensionFolder => !string.IsNullOrEmpty(ExtensionFolderPath);

    public bool HasNoExtensionFolder => ShowExtensionInstructions && string.IsNullOrEmpty(ExtensionFolderPath);

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasNoExtensionFolder))]
    public partial bool ShowExtensionInstructions { get; set; }

    [ObservableProperty]
    public partial bool ExtensionPaired { get; set; }

    [ObservableProperty]
    public partial string? ExtensionPairStatus { get; set; }

    [ObservableProperty]
    public partial string? ExtensionStatus { get; set; }

    public ObservableCollection<LocalBackupRow> Backups { get; } = [];

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RestoreBackupCommand))]
    public partial LocalBackupRow? SelectedBackup { get; set; }

    [ObservableProperty]
    public partial bool HasNoBackups { get; set; } = true;

    [ObservableProperty]
    public partial string? DataStatus { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(CreateBackupCommand), nameof(RestoreBackupCommand))]
    public partial bool IsDataBusy { get; set; }

    [RelayCommand]
    private async Task OpenWebAppAsync(CancellationToken cancellationToken)
    {
        if (localApi is not { Enabled: true } || localAdmin is null || shell is null)
        {
            return;
        }

        try
        {
            var ticket = await localAdmin.CreateBrowserTicketAsync(cancellationToken);
            var url = Local.LocalWebAppUrl.ForTicket(localApi.BaseAddress, ticket.Ticket);
            await shell.OpenAsync(url);
            WebAppStatus = Texts.Get("local.webApp.opened");
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            WebAppStatus = Texts.Get("local.webApp.failed");
        }
    }

    [RelayCommand]
    private async Task GeneratePairingCodeAsync(CancellationToken cancellationToken)
    {
        if (localAdmin is null)
        {
            return;
        }

        try
        {
            var pairing = await localAdmin.CreatePairingCodeAsync(cancellationToken);
            PairingCode = Local.LocalWebAppUrl.FormatPairingCode(pairing.Code);
            WebAppStatus = null;
            StartPairingCountdown(pairing.ExpiresAt);
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            WebAppStatus = Texts.Get("local.pairing.failed");
        }
    }

    [RelayCommand(CanExecute = nameof(HasPairingCode))]
    private async Task CopyPairingCodeAsync()
    {
        if (string.IsNullOrEmpty(PairingCode) || shell is null)
        {
            return;
        }

        await shell.CopyAsync(PairingCode);
        WebAppStatus = Texts.Get("local.pairing.copied");
    }

    [RelayCommand]
    private async Task ToggleExtensionInstructionsAsync(CancellationToken cancellationToken)
    {
        ShowExtensionInstructions = !ShowExtensionInstructions;
        if (ShowExtensionInstructions)
        {
            await LoadExtensionFolderAsync(cancellationToken);
            await CheckExtensionPairedAsync(cancellationToken);
        }
    }

    [RelayCommand(CanExecute = nameof(HasExtensionFolder))]
    private async Task OpenExtensionFolderAsync()
    {
        if (string.IsNullOrEmpty(ExtensionFolderPath) || shell is null)
        {
            return;
        }

        await shell.OpenPathAsync(ExtensionFolderPath);
    }

    [RelayCommand(CanExecute = nameof(HasExtensionFolder))]
    private async Task CopyExtensionFolderAsync()
    {
        if (string.IsNullOrEmpty(ExtensionFolderPath) || shell is null)
        {
            return;
        }

        await shell.CopyAsync(ExtensionFolderPath);
        ExtensionStatus = Texts.Get("local.extension.folderCopied");
    }

    [RelayCommand]
    private async Task CopyChromeExtensionsUrlAsync()
    {
        if (shell is null)
        {
            return;
        }

        await shell.CopyAsync("chrome://extensions");
        ExtensionStatus = Texts.Get("local.extension.urlCopied");
    }

    [RelayCommand]
    private async Task CheckExtensionPairedAsync(CancellationToken cancellationToken)
    {
        await RefreshClientsAsync(cancellationToken);
        UpdateExtensionPairStatus();
    }

    private async Task LoadExtensionFolderAsync(CancellationToken cancellationToken)
    {
        if (extensionSetup is null)
        {
            ExtensionFolderPath = null;
            return;
        }

        try
        {
            var installed = await extensionSetup.InstallAsync(cancellationToken);
            ExtensionFolderPath = installed?.DirectoryPath;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            ExtensionFolderPath = null;
            ExtensionStatus = exception.Message;
        }
    }

    private void UpdateExtensionPairStatus()
    {
        var count = ConnectedClients.Count(c => c.ClientKind == Local.LocalClientKind.Extension);
        ExtensionPaired = count > 0;
        ExtensionPairStatus = count > 0
            ? Texts.Format("local.extension.paired", count)
            : Texts.Get("local.extension.notPaired");
    }

    [RelayCommand]
    private async Task RefreshClientsAsync(CancellationToken cancellationToken)
    {
        ConnectedClients.Clear();
        if (localAdmin is not null)
        {
            try
            {
                var clients = await localAdmin.ListClientsAsync(cancellationToken);
                foreach (var client in clients.Where(c => c.RevokedAt is null))
                {
                    ConnectedClients.Add(LocalClientRow.From(client));
                }
            }
            catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
            {
                ClientsStatus = Texts.Get("local.clients.failed");
            }
        }

        HasNoConnectedClients = ConnectedClients.Count == 0;
        UpdateExtensionPairStatus();
    }

    [RelayCommand]
    private async Task DisconnectClientAsync(LocalClientRow? row, CancellationToken cancellationToken)
    {
        if (row is null || localAdmin is null)
        {
            return;
        }

        try
        {
            await localAdmin.RevokeClientAsync(row.Id, cancellationToken);
            ConnectedClients.Remove(row);
            HasNoConnectedClients = ConnectedClients.Count == 0;
            UpdateExtensionPairStatus();
            ClientsStatus = Texts.Get("local.clients.disconnected");
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            ClientsStatus = Texts.Get("local.clients.failed");
        }
    }

    [RelayCommand]
    private async Task SignOutEverywhereAsync(CancellationToken cancellationToken)
    {
        if (localAdmin is null)
        {
            return;
        }

        try
        {
            var revoked = await localAdmin.SignOutEverywhereAsync(cancellationToken);
            ConnectedClients.Clear();
            HasNoConnectedClients = true;
            UpdateExtensionPairStatus();
            ClientsStatus = Texts.Format("local.clients.signedOutEverywhere", revoked);
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            ClientsStatus = Texts.Get("local.clients.failed");
        }
    }

    [RelayCommand]
    private async Task OpenDataFolderAsync()
    {
        if (localData is null || shell is null)
        {
            return;
        }

        await shell.OpenPathAsync(localData.DataDirectory);
    }

    [RelayCommand]
    private async Task RefreshBackupsAsync(CancellationToken cancellationToken)
    {
        var previousSelection = SelectedBackup?.FileName;
        Backups.Clear();
        if (localAdmin is not null)
        {
            try
            {
                var backups = await localAdmin.ListBackupsAsync(cancellationToken);
                foreach (var backup in backups)
                {
                    Backups.Add(LocalBackupRow.From(backup));
                }
            }
            catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
            {
                DataStatus = Texts.Get("local.data.backupFailed");
            }
        }

        HasNoBackups = Backups.Count == 0;
        SelectedBackup = Backups.FirstOrDefault(b => b.FileName == previousSelection) ?? Backups.FirstOrDefault();
    }

    [RelayCommand(CanExecute = nameof(CanRunDataAction))]
    private async Task CreateBackupAsync(CancellationToken cancellationToken)
    {
        if (localAdmin is null)
        {
            return;
        }

        IsDataBusy = true;
        try
        {
            var created = await localAdmin.CreateBackupAsync(cancellationToken);
            await RefreshBackupsAsync(cancellationToken);
            DataStatus = Texts.Format("local.data.backupCreated", created.FileName);
        }
        catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException)
        {
            DataStatus = Texts.Get("local.data.backupFailed");
        }
        finally
        {
            IsDataBusy = false;
        }
    }

    [RelayCommand(CanExecute = nameof(CanRestoreBackup))]
    private async Task RestoreBackupAsync(CancellationToken cancellationToken)
    {
        if (localData is null || SelectedBackup is null || confirmation is null)
        {
            return;
        }

        var fileName = SelectedBackup.FileName;
        var confirmed = await confirmation.ConfirmAsync(
            Texts.Get("local.data.restoreTitle"),
            Texts.Format("local.data.restoreConfirm", fileName),
            Texts.Get("local.data.restoreAccept"),
            Texts.Get("local.data.restoreCancel"));
        if (!confirmed)
        {
            return;
        }

        IsDataBusy = true;
        try
        {
            var result = await localData.RestoreBackupAsync(fileName, cancellationToken);
            DataStatus = result.Ready
                ? Texts.Format("local.data.restored", fileName)
                : Texts.Format("local.data.restoreFailed", result.Message ?? string.Empty);
            if (result.Ready)
            {
                await RefreshBackupsAsync(cancellationToken);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            DataStatus = Texts.Format("local.data.restoreFailed", exception.Message);
        }
        finally
        {
            IsDataBusy = false;
        }
    }

    private bool CanRunDataAction() => !IsDataBusy;

    private bool CanRestoreBackup() => !IsDataBusy && SelectedBackup is not null;

    public void Dispose()
    {
        StopPairingCountdown();
    }

    internal void UpdatePairingCountdown(DateTimeOffset expiresAt)
    {
        var remaining = expiresAt - _time.GetUtcNow();
        if (remaining <= TimeSpan.Zero)
        {
            PairingCode = null;
            PairingCodeCountdown = Texts.Get("local.pairing.expired");
            StopPairingCountdown();
            return;
        }

        var rounded = TimeSpan.FromSeconds(Math.Ceiling(remaining.TotalSeconds));
        PairingCodeCountdown = Texts.Format("local.pairing.countdown", $"{(int)rounded.TotalMinutes}:{rounded.Seconds:D2}");
    }

    private void StartPairingCountdown(DateTimeOffset expiresAt)
    {
        StopPairingCountdown();
        UpdatePairingCountdown(expiresAt);
        if (PairingCode is null)
        {
            return;
        }

        var cts = new CancellationTokenSource();
        _pairingTimerCts = cts;
        _ = RunPairingCountdownAsync(expiresAt, cts.Token);
    }

    private async Task RunPairingCountdownAsync(DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        try
        {
            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), _time);
            while (await timer.WaitForNextTickAsync(cancellationToken))
            {
                UpdatePairingCountdown(expiresAt);
                if (PairingCode is null)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Replaced by a newer code or the page closed.
        }
    }

    private void StopPairingCountdown()
    {
        var cts = Interlocked.Exchange(ref _pairingTimerCts, null);
        if (cts is not null)
        {
            cts.Cancel();
            cts.Dispose();
        }
    }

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

        if (proposals is not null)
        {
            try
            {
                var proposalSettings = await proposals.GetSettingsAsync(cancellationToken);
                AutoSaveProposals = proposalSettings.AutoSaveNew;
                ProposalGitHubAccount = proposalSettings.GitHubAccount ?? string.Empty;
            }
            catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
            {
                AutoSaveProposals = false;
                ProposalGitHubAccount = string.Empty;
            }
        }

        if (reminderNotices is not null)
        {
            ReminderNotices = await reminderNotices.GetEnabledAsync(cancellationToken);
        }

        if (autoStart is { Supported: true })
        {
            StartWithWindows = autoStart.IsEnabled();
        }

        if (localApi is { Enabled: true })
        {
            _savedPort = localApi.Port;
            LocalPort = _savedPort.ToString(CultureInfo.InvariantCulture);
            await RefreshClientsAsync(cancellationToken);
            await RefreshBackupsAsync(cancellationToken);
            await LoadExtensionFolderAsync(cancellationToken);
        }

        await RefreshClaudeCallsAsync(cancellationToken);
        await LoadClaudeServerAsync(cancellationToken);
        await LoadGeminiKeyAsync(cancellationToken);

        AiStatus = null;
        WebAppStatus = null;
        ClientsStatus = null;
        ExtensionStatus = null;
        DataStatus = null;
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

        var nextPort = _savedPort;
        if (localApi is { Enabled: true } && !Local.LocalPortSettings.TryParsePort(LocalPort, out nextPort))
        {
            Error = Texts.Get("error.localPort");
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

        if (proposals is not null)
        {
            try
            {
                var account = string.IsNullOrWhiteSpace(ProposalGitHubAccount) ? null : ProposalGitHubAccount.Trim();
                await proposals.UpdateSettingsAsync(AutoSaveProposals, account, cancellationToken);
            }
            catch (Exception exception) when (exception is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
            {
                // API unavailable while saving settings; local settings still saved.
            }
        }

        if (reminderNotices is not null)
        {
            await reminderNotices.SetEnabledAsync(ReminderNotices, cancellationToken);
        }

        if (autoStart is { Supported: true })
        {
            autoStart.SetEnabled(StartWithWindows);
        }

        var portChanged = false;
        if (localApi is { Enabled: true } && nextPort != _savedPort)
        {
            var switched = await localApi.ChangePortAsync(nextPort, cancellationToken);
            if (!switched.Ready)
            {
                Error = Texts.Format("settings.portFailed", nextPort, switched.Message ?? string.Empty);
                LocalPort = _savedPort.ToString(CultureInfo.InvariantCulture);
                return;
            }

            if (portSettings is not null)
            {
                await portSettings.SetPortAsync(nextPort, cancellationToken);
            }

            _savedPort = nextPort;
            ApiAddress = localApi.BaseAddress.AbsoluteUri;
            WebAddress = localApi.BaseAddress.AbsoluteUri;
            portChanged = true;
        }

        var restart = _saved is not null && (_saved.Language != updated.Language || (CanChangeServer && _saved.ApiBaseUrl != updated.ApiBaseUrl));
        if (portChanged)
        {
            Message = Texts.Format("settings.portChanged", _savedPort);
        }
        else
        {
            Message = Texts.Get(restart ? "settings.restart" : "settings.saved");
        }

        _saved = updated;
    }
}

/// <summary>A paired browser or extension shown in local edition settings.</summary>
public sealed record LocalClientRow(Guid Id, Local.LocalClientKind ClientKind, string Kind, string Label, string LastSeen)
{
    public string AccessibleName => $"{Kind}, {Label}, {LastSeen}";

    public static LocalClientRow From(Local.LocalClientItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = Texts.Get($"local.client.{item.Kind}");
        var label = kind;
        if (!string.IsNullOrWhiteSpace(item.Name))
        {
            label = item.Name;
        }
        else if (!string.IsNullOrWhiteSpace(item.Origin))
        {
            label = item.Origin;
        }

        var lastSeen = item.LastSeenAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        return new LocalClientRow(item.Id, item.Kind, kind, label, lastSeen);
    }
}

/// <summary>One SQLite backup selectable in local edition settings.</summary>
public sealed record LocalBackupRow(string FileName, string Kind, string CreatedAt, string Size)
{
    public string Display => $"{CreatedAt} · {Kind} · {Size} ({FileName})";

    public string AccessibleName => $"{Kind}, {CreatedAt}, {Size}, {FileName}";

    public override string ToString() => Display;

    public static LocalBackupRow From(Local.LocalBackupItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        var kind = Texts.Get($"local.backup.{item.Kind}");
        var created = item.CreatedAt.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);
        var size = item.SizeBytes >= 1024 * 1024
            ? $"{item.SizeBytes / (1024.0 * 1024.0):0.0} MB"
            : $"{Math.Max(1, item.SizeBytes / 1024.0):0} KB";
        return new LocalBackupRow(item.FileName, kind, created, size);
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
