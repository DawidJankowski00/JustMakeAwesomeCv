using System.ComponentModel;
using System.Data.Common;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.ViewModels;

/// <summary>The sections of the settings and the saving of each setting on its own.</summary>
public sealed partial class SettingsViewModel
{
    private IReadOnlyList<SettingsSectionItem>? _sections;

    /// <summary>The sections this app has (a build without the local server has no web app or data section).</summary>
    public IReadOnlyList<SettingsSectionItem> Sections => _sections ??= CreateSections();

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsGeneral), nameof(IsAi), nameof(IsWebApp), nameof(IsClaude), nameof(IsData), nameof(IsUpdates))]
    public partial SettingsSection Section { get; set; } = SettingsSection.General;

    public bool IsGeneral => Section == SettingsSection.General;

    public bool IsAi => Section == SettingsSection.Ai;

    public bool IsWebApp => Section == SettingsSection.WebApp;

    public bool IsClaude => Section == SettingsSection.Claude;

    public bool IsData => Section == SettingsSection.Data;

    public bool IsUpdates => Section == SettingsSection.Updates;

    /// <summary>The technical choices of the section shown; closed again in the next section.</summary>
    [ObservableProperty]
    public partial bool IsAdvancedOpen { get; set; }

    public bool IsClaudeCodeChosen => AiProvider?.Value == Ai.AiProvider.ClaudeCode;

    [RelayCommand]
    private void ShowSection(SettingsSection section)
    {
        if (Sections.Any(item => item.Section == section))
        {
            Section = section;
        }
    }

    [RelayCommand]
    private void ToggleAdvanced() => IsAdvancedOpen = !IsAdvancedOpen;

    partial void OnSectionChanged(SettingsSection value) => IsAdvancedOpen = false;

    private List<SettingsSectionItem> CreateSections()
    {
        var sections = Enum.GetValues<SettingsSection>()
            .Where(section => section switch
            {
                SettingsSection.WebApp => HasLocalAdmin,
                SettingsSection.Claude => HasClaude,
                SettingsSection.Data => HasLocalData,
                SettingsSection.Updates => updater is not null || updateSettings is not null,
                _ => true,
            })
            .Select(section => new SettingsSectionItem(section))
            .ToList();
        Describe(sections);
        return sections;
    }

    private void DescribeSections() => Describe(Sections);

    private void Describe(IReadOnlyList<SettingsSectionItem> sections)
    {
        foreach (var item in sections)
        {
            item.IsSelected = item.Section == Section;
            item.State = item.Section switch
            {
                SettingsSection.Ai => AiState(),
                SettingsSection.WebApp => Texts.Get(ExtensionPaired ? "settings.state.extension" : "settings.state.noExtension"),
                SettingsSection.Claude => ClaudeState(),
                SettingsSection.Data => Backups.Count > 0 ? Texts.Format("settings.state.backup", Backups[0].CreatedAt) : Texts.Get("settings.state.noBackup"),
                SettingsSection.Updates => UpdatesState(),
                _ => Texts.Format("settings.state.general", Theme?.Label ?? string.Empty, Language?.Label ?? string.Empty),
            };
        }
    }

    private string AiState()
    {
        if (IsClaudeCodeChosen)
        {
            return Texts.Get(GeminiKeyConfigured ? "settings.state.claudeCodeAndKey" : "settings.state.claudeCode");
        }

        if (!HasGeminiKeySettings)
        {
            return Texts.Get("settings.state.aiServer");
        }

        return Texts.Get(GeminiKeyConfigured ? "settings.state.key" : "settings.state.noKey");
    }

    private string ClaudeState()
    {
        if (ClaudeServerPath is null)
        {
            return Texts.Get("settings.state.noClaude");
        }

        var changes = Texts.Get(AllowClaudeChanges ? "settings.state.claudeChanges" : "settings.state.claudeReads");
        return ClaudeCalls.Count > 0 ? Texts.Format("settings.state.claudeUsed", ClaudeCalls[0].When, changes) : Texts.Format("settings.state.claudeNotUsed", changes);
    }

    private string UpdatesState()
    {
        if (updater is { IsReady: true })
        {
            return updater.Status;
        }

        return Texts.Get(AutomaticUpdates ? "settings.state.updatesAutomatic" : "settings.state.updatesManual");
    }

    /// <summary>The lines of the sections follow the values they name.</summary>
    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (e.PropertyName is nameof(Section) or nameof(Theme) or nameof(Language) or nameof(AiProvider) or nameof(GeminiKeyConfigured)
            or nameof(HasGeminiKeySettings) or nameof(AllowClaudeChanges) or nameof(ClaudeServerPath) or nameof(AutomaticUpdates))
        {
            DescribeSections();
        }
    }

    private bool _following;

    /// <summary>While the page is shown: an update that becomes ready, and a section asked for from another page.</summary>
    private void StartFollowing()
    {
        if (_following)
        {
            return;
        }

        _following = true;
        updater?.PropertyChanged += OnUpdaterChanged;
        link?.Asked += OnSectionAsked;
    }

    private void StopFollowing()
    {
        _following = false;
        updater?.PropertyChanged -= OnUpdaterChanged;
        link?.Asked -= OnSectionAsked;
    }

    private void OnUpdaterChanged(object? sender, PropertyChangedEventArgs e) => DescribeSections();

    private void OnSectionAsked(object? sender, EventArgs e) => ShowAskedSection();

    private void ShowAskedSection()
    {
        if (link?.Take() is { } asked)
        {
            ShowSection(asked);
        }
    }

    // --- Saving one setting at a time ---

    /// <summary>One save at a time, in the order they were made: two quick changes never overwrite each other.</summary>
    private readonly SemaphoreSlim _saving = new(1, 1);

    /// <summary>The page shows a saved value now: nothing to save.</summary>
    private bool _showing;

    private AppLanguage? _languageAtStart;

    /// <summary>The save running in the background (tests wait for it).</summary>
    internal Task SaveTask { get; private set; } = Task.CompletedTask;

    public SettingNote ThemeNote { get; } = new();

    public SettingNote LanguageNote { get; } = new();

    public SettingNote StartWithWindowsNote { get; } = new();

    public SettingNote ReminderNoticesNote { get; } = new();

    public SettingNote AiProviderNote { get; } = new();

    public SettingNote AllowClaudeChangesNote { get; } = new();

    public SettingNote AutoSaveProposalsNote { get; } = new();

    public SettingNote AutomaticUpdatesNote { get; } = new();

    /// <summary>The working folder in use (the typed one may differ until it is saved).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWorkingFolderChanged))]
    private partial string SavedWorkingFolder { get; set; } = string.Empty;

    public bool IsWorkingFolderChanged => WorkingFolder != SavedWorkingFolder;

    public SettingNote WorkingFolderNote { get; } = new();

    /// <summary>The Claude Code program in use.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsClaudePathChanged))]
    private partial string SavedClaudePath { get; set; } = string.Empty;

    public bool IsClaudePathChanged => ClaudePath != SavedClaudePath;

    public SettingNote ClaudePathNote { get; } = new();

    /// <summary>The port the local API listens on.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsLocalPortChanged))]
    private partial string SavedLocalPort { get; set; } = Local.LocalPortSettings.DefaultPort.ToString(CultureInfo.InvariantCulture);

    public bool IsLocalPortChanged => LocalPort != SavedLocalPort;

    public SettingNote LocalPortNote { get; } = new();

    /// <summary>The server address in use.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsApiAddressChanged))]
    private partial string SavedApiAddress { get; set; } = string.Empty;

    public bool IsApiAddressChanged => ApiAddress != SavedApiAddress;

    public SettingNote ApiAddressNote { get; } = new();

    /// <summary>The web app address in use.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWebAddressChanged))]
    private partial string SavedWebAddress { get; set; } = string.Empty;

    public bool IsWebAddressChanged => WebAddress != SavedWebAddress;

    public SettingNote WebAddressNote { get; } = new();

    /// <summary>The GitHub login automatic saving applies to.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsProposalGitHubAccountChanged))]
    private partial string SavedProposalGitHubAccount { get; set; } = string.Empty;

    public bool IsProposalGitHubAccountChanged => ProposalGitHubAccount != SavedProposalGitHubAccount;

    public SettingNote ProposalGitHubAccountNote { get; } = new();

    partial void OnThemeChanged(Choice<AppTheme>? oldValue, Choice<AppTheme>? newValue)
    {
        if (newValue is null)
        {
            return;
        }

        SaveNow(ThemeNote, () => Theme = oldValue, async () =>
        {
            await SaveAppSettingsAsync(saved => saved with { Theme = newValue.Value });
            themes.Apply(newValue.Value);
        });
    }

    partial void OnLanguageChanged(Choice<AppLanguage>? oldValue, Choice<AppLanguage>? newValue)
    {
        if (newValue is null)
        {
            return;
        }

        SaveNow(
            LanguageNote,
            () => Language = oldValue,
            () => SaveAppSettingsAsync(saved => saved with { Language = newValue.Value }),
            newValue.Value == _languageAtStart ? "settings.saved" : "settings.restart");
    }

    partial void OnStartWithWindowsChanged(bool value) => SaveNow(StartWithWindowsNote, () => StartWithWindows = !value, () =>
    {
        autoStart?.SetEnabled(value);
        return Task.CompletedTask;
    });

    partial void OnReminderNoticesChanged(bool value) => SaveNow(
        ReminderNoticesNote, () => ReminderNotices = !value, () => reminderNotices?.SetEnabledAsync(value, CancellationToken.None) ?? Task.CompletedTask);

    partial void OnAutomaticUpdatesChanged(bool value) => SaveNow(
        AutomaticUpdatesNote, () => AutomaticUpdates = !value, () => updateSettings?.SetAutomaticAsync(value, CancellationToken.None) ?? Task.CompletedTask);

    partial void OnAllowClaudeChangesChanged(bool value) => SaveNow(
        AllowClaudeChangesNote, () => AllowClaudeChanges = !value, () => mcpSettings?.SetWritesAllowedAsync(value, CancellationToken.None) ?? Task.CompletedTask);

    partial void OnAutoSaveProposalsChanged(bool value) => SaveNow(
        AutoSaveProposalsNote, () => AutoSaveProposals = !value, () => SaveProposalSettingsAsync(saved => saved with { AutoSaveNew = value }));

    partial void OnAiProviderChanged(Choice<Ai.AiProvider>? oldValue, Choice<Ai.AiProvider>? newValue)
    {
        if (newValue is null)
        {
            return;
        }

        SaveNow(AiProviderNote, () => AiProvider = oldValue, () => aiSettings?.SetProviderAsync(newValue.Value, CancellationToken.None) ?? Task.CompletedTask);
    }

    /// <summary>Saves a choice as soon as it is made; one that could not be saved goes back to what it was, and says so.</summary>
    private void SaveNow(SettingNote note, Action back, Func<Task> save, string done = "settings.saved")
    {
        if (!_showing)
        {
            SaveTask = SaveFieldAsync(note, save, Texts.Get(done), back);
        }
    }

    private async Task SaveFieldAsync(SettingNote note, Func<Task> save, string done, Action? back = null)
    {
        note.Say(null);
        await _saving.WaitAsync(CancellationToken.None);
        try
        {
            await save();
            note.Say(done);
        }
        catch (Exception failure) when (failure is Users.ApiUnavailableException or Users.ApiRejectedException or Users.SessionExpiredException
            or IOException or UnauthorizedAccessException or System.Security.SecurityException or DbException)
        {
            note.Fail(Texts.Get("settings.notSaved"));
            if (back is not null)
            {
                Show(back);
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    /// <summary>Puts a saved value on the page without saving it again.</summary>
    private void Show(Action values)
    {
        _showing = true;
        try
        {
            values();
        }
        finally
        {
            _showing = false;
        }
    }

    /// <summary>Changes one of the app's settings on top of what is saved now: what is typed in the other fields stays out.</summary>
    private async Task SaveAppSettingsAsync(Func<AppSettings, AppSettings> change) =>
        await settings.SaveAsync(change(await settings.LoadAsync(CancellationToken.None)), CancellationToken.None);

    private async Task SaveProposalSettingsAsync(Func<Profile.ProposalSettingsModel, Profile.ProposalSettingsModel> change)
    {
        if (proposals is null)
        {
            return;
        }

        var changed = change(await proposals.GetSettingsAsync(CancellationToken.None));
        await proposals.UpdateSettingsAsync(changed.AutoSaveNew, changed.GitHubAccount, CancellationToken.None);
    }

    [RelayCommand]
    private async Task SaveWorkingFolderAsync()
    {
        if (!SettingsService.IsWorkingFolder(WorkingFolder, out var folder))
        {
            WorkingFolderNote.Fail(Texts.Get("error.workingFolder"));
            return;
        }

        await SaveFieldAsync(WorkingFolderNote, async () =>
        {
            await SaveAppSettingsAsync(saved => saved with { WorkingFolder = folder });
            SavedWorkingFolder = WorkingFolder = folder;
        }, Texts.Get("settings.saved"));
    }

    [RelayCommand]
    private async Task SaveApiAddressAsync()
    {
        if (!SettingsService.IsApiAddress(ApiAddress, out var address))
        {
            ApiAddressNote.Fail(Texts.Get("error.apiAddress"));
            return;
        }

        await SaveFieldAsync(ApiAddressNote, async () =>
        {
            await SaveAppSettingsAsync(saved => saved with { ApiBaseUrl = address });
            SavedApiAddress = ApiAddress = address.AbsoluteUri;
        }, Texts.Get("settings.restart"));
    }

    [RelayCommand]
    private async Task SaveWebAddressAsync()
    {
        if (!SettingsService.IsApiAddress(WebAddress, out var address))
        {
            WebAddressNote.Fail(Texts.Get("error.webAddress"));
            return;
        }

        await SaveFieldAsync(WebAddressNote, async () =>
        {
            await SaveAppSettingsAsync(saved => saved with { WebBaseUrl = address });
            SavedWebAddress = WebAddress = address.AbsoluteUri;
        }, Texts.Get("settings.saved"));
    }

    [RelayCommand]
    private Task SaveClaudePathAsync() => SaveFieldAsync(ClaudePathNote, async () =>
    {
        var path = ClaudePath.Trim();
        if (aiSettings is not null)
        {
            await aiSettings.SetClaudePathAsync(path, CancellationToken.None);
        }

        SavedClaudePath = ClaudePath = path;
    }, Texts.Get("settings.saved"));

    [RelayCommand]
    private Task SaveProposalGitHubAccountAsync() => SaveFieldAsync(ProposalGitHubAccountNote, async () =>
    {
        var account = ProposalGitHubAccount.Trim();
        await SaveProposalSettingsAsync(saved => saved with { GitHubAccount = account.Length == 0 ? null : account });
        SavedProposalGitHubAccount = ProposalGitHubAccount = account;
    }, Texts.Get("settings.saved"));

    /// <summary>Restarts the local API on the typed port; when it cannot start there, it stays on the old one.</summary>
    [RelayCommand]
    private async Task SaveLocalPortAsync()
    {
        if (localApi is not { Enabled: true })
        {
            return;
        }

        if (!Local.LocalPortSettings.TryParsePort(LocalPort, out var port))
        {
            LocalPortNote.Fail(Texts.Get("error.localPort"));
            return;
        }

        string? refused = null;
        await SaveFieldAsync(LocalPortNote, async () =>
        {
            if (port != localApi.Port)
            {
                var switched = await localApi.ChangePortAsync(port, CancellationToken.None);
                if (!switched.Ready)
                {
                    refused = Texts.Format("settings.portFailed", port, switched.Message ?? string.Empty);
                    LocalPort = SavedLocalPort;
                    return;
                }
            }

            if (portSettings is not null)
            {
                await portSettings.SetPortAsync(port, CancellationToken.None);
            }

            SavedLocalPort = LocalPort = port.ToString(CultureInfo.InvariantCulture);
        }, Texts.Format("settings.portChanged", port));
        if (refused is not null)
        {
            LocalPortNote.Fail(refused);
        }
    }

    [RelayCommand]
    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        StartFollowing();
        ShowAskedSection();
        await LoadLocalAsync(cancellationToken);
        if (proposals is not null)
        {
            await LoadProposalSettingsAsync(cancellationToken);
        }

        if (localApi is { Enabled: true })
        {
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
    }

    /// <summary>The settings of this computer. A value typed and not saved yet stays in its field, with its Save button.</summary>
    private async Task LoadLocalAsync(CancellationToken cancellationToken)
    {
        await _saving.WaitAsync(cancellationToken);
        try
        {
            var saved = await settings.LoadAsync(cancellationToken);
            var provider = aiSettings is null ? Ai.AiProvider.Server : await aiSettings.GetProviderAsync(cancellationToken);
            var claudePath = aiSettings is null ? null : await aiSettings.GetClaudePathAsync(cancellationToken);
            var automatic = updateSettings is null || await updateSettings.GetAutomaticAsync(cancellationToken);
            var writes = mcpSettings is not null && await mcpSettings.GetWritesAllowedAsync(cancellationToken);
            var notices = reminderNotices is null || await reminderNotices.GetEnabledAsync(cancellationToken);
            _languageAtStart ??= saved.Language;
            Show(() =>
            {
                Theme = Themes.First(choice => choice.Value == saved.Theme);
                Language = Languages.First(choice => choice.Value == saved.Language);
                AiProvider = aiSettings is null ? null : AiProviders.First(choice => choice.Value == provider);
                AutomaticUpdates = automatic;
                AllowClaudeChanges = writes;
                ReminderNotices = notices;
                StartWithWindows = autoStart is { Supported: true } && autoStart.IsEnabled();
            });
            WorkingFolder = IsWorkingFolderChanged && SavedWorkingFolder.Length > 0 ? WorkingFolder : saved.WorkingFolder;
            SavedWorkingFolder = saved.WorkingFolder;
            ApiAddress = IsApiAddressChanged && SavedApiAddress.Length > 0 ? ApiAddress : saved.ApiBaseUrl.AbsoluteUri;
            SavedApiAddress = saved.ApiBaseUrl.AbsoluteUri;
            WebAddress = IsWebAddressChanged && SavedWebAddress.Length > 0 ? WebAddress : saved.WebBaseUrl.AbsoluteUri;
            SavedWebAddress = saved.WebBaseUrl.AbsoluteUri;
            ClaudePath = IsClaudePathChanged ? ClaudePath : claudePath ?? string.Empty;
            SavedClaudePath = claudePath ?? string.Empty;
            if (localApi is { Enabled: true })
            {
                var port = localApi.Port.ToString(CultureInfo.InvariantCulture);
                LocalPort = IsLocalPortChanged ? LocalPort : port;
                SavedLocalPort = port;
            }
        }
        finally
        {
            _saving.Release();
        }
    }

    private async Task LoadProposalSettingsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var saved = await proposals!.GetSettingsAsync(cancellationToken);
            Show(() => AutoSaveProposals = saved.AutoSaveNew);
            ProposalGitHubAccount = IsProposalGitHubAccountChanged ? ProposalGitHubAccount : saved.GitHubAccount ?? string.Empty;
            SavedProposalGitHubAccount = saved.GitHubAccount ?? string.Empty;
        }
        catch (Exception failure) when (failure is Users.ApiUnavailableException or Users.SessionExpiredException or Users.ApiRejectedException)
        {
            // Read again before the next save, so an unknown value is never written over the saved one.
            Show(() => AutoSaveProposals = false);
        }
    }
}
