using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class LocalSettingsViewModelTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _store = new();
    private readonly FakeThemes _themes = new();
    private readonly FakeShell _shell = new();
    private readonly FakeLocalApi _localApi = new();
    private readonly FakeLocalAdminClient _admin = new();
    private readonly FakeLocalDataManager _data = new();
    private readonly FakeWindowsAutoStart _autoStart = new();
    private readonly FakeConfirmation _confirm = new();
    private readonly FakeExtensionSetup _extension = new();
    private readonly ManualTimeProvider _time = new(new DateTimeOffset(2026, 11, 24, 22, 0, 0, TimeSpan.Zero));

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SettingsViewModel CreateModel() => new(
        new SettingsService(_store, new Uri("http://127.0.0.1:47820/"), Path.GetTempPath()),
        _themes,
        shell: _shell,
        localApi: _localApi,
        localAdmin: _admin,
        localData: _data,
        autoStart: _autoStart,
        confirmation: _confirm,
        portSettings: new LocalPortSettings(_store),
        extensionSetup: _extension,
        time: _time);

    [Fact]
    public async Task Open_web_app_creates_a_ticket_and_opens_the_signin_url_in_the_browser()
    {
        _admin.NextTicket = new LocalBrowserTicket("abc_123", _time.GetUtcNow().AddSeconds(60));
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        await model.OpenWebAppCommand.ExecuteAsync(null);

        Assert.Contains("open:http://127.0.0.1:47820/signin#ticket=abc_123", _shell.Calls);
        Assert.Equal("Opened in your browser.", model.WebAppStatus);
    }

    [Fact]
    public async Task Pairing_code_formats_copies_counts_down_and_expires()
    {
        var expiresAt = _time.GetUtcNow().AddMinutes(5);
        _admin.NextPairing = new LocalPairingCode("ABCD2345", expiresAt);
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        await model.GeneratePairingCodeCommand.ExecuteAsync(null);

        Assert.True(model.HasPairingCode);
        Assert.Equal("ABCD-2345", model.PairingCode);
        Assert.Equal("Valid for 5:00", model.PairingCodeCountdown);

        await model.CopyPairingCodeCommand.ExecuteAsync(null);
        Assert.Contains("copy:ABCD-2345", _shell.Calls);

        _time.Advance(TimeSpan.FromMinutes(2));
        model.UpdatePairingCountdown(expiresAt);
        Assert.Equal("Valid for 3:00", model.PairingCodeCountdown);

        _time.Advance(TimeSpan.FromMinutes(3));
        model.UpdatePairingCountdown(expiresAt);
        Assert.False(model.HasPairingCode);
        Assert.Null(model.PairingCode);
        Assert.Contains("expired", model.PairingCodeCountdown, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Lists_active_clients_disconnects_one_and_signs_out_everywhere()
    {
        var browserId = Guid.CreateVersion7();
        var extId = Guid.CreateVersion7();
        var revokedId = Guid.CreateVersion7();
        var now = _time.GetUtcNow();
        _admin.Clients.AddRange([
            new LocalClientItem(browserId, LocalClientKind.Browser, "Edge", null, now, now, null),
            new LocalClientItem(extId, LocalClientKind.Extension, "Chrome Extension", "chrome-extension://abcdefghijklmnopabcdefghijklmnop", now, now, null),
            new LocalClientItem(revokedId, LocalClientKind.Browser, "Old", null, now, now, now),
        ]);

        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal(2, model.ConnectedClients.Count);
        Assert.False(model.HasNoConnectedClients);

        var extensionRow = model.ConnectedClients.Single(c => c.Id == extId);
        await model.DisconnectClientCommand.ExecuteAsync(extensionRow);

        Assert.Equal([extId], _admin.RevokedIds);
        Assert.Single(model.ConnectedClients);

        await model.SignOutEverywhereCommand.ExecuteAsync(null);

        Assert.Equal(1, _admin.SignOutEverywhereCalls);
        Assert.Empty(model.ConnectedClients);
        Assert.True(model.HasNoConnectedClients);
        Assert.Contains("1", model.ClientsStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Backup_and_restore_require_confirmation_before_touching_the_database()
    {
        var now = _time.GetUtcNow();
        _admin.Backups.Add(new LocalBackupItem("jmac-20261124-210000.db", LocalBackupKind.Daily, now, 512 * 1024));
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        await model.OpenDataFolderCommand.ExecuteAsync(null);
        Assert.Contains($"path:{_data.DataDirectory}", _shell.Calls);

        await model.CreateBackupCommand.ExecuteAsync(null);
        Assert.Equal(1, _admin.CreateBackupCalls);
        Assert.Equal(2, model.Backups.Count);

        // User cancels confirmation -> restore must NOT run.
        _confirm.Answer = false;
        await model.RestoreBackupCommand.ExecuteAsync(null);
        Assert.Equal(1, _confirm.Calls);
        Assert.Empty(_data.RestoredFiles);

        // User confirms -> restore runs with the selected backup.
        _confirm.Answer = true;
        model.SelectedBackup = model.Backups[0];
        await model.RestoreBackupCommand.ExecuteAsync(null);
        Assert.Equal(2, _confirm.Calls);
        Assert.Equal([model.SelectedBackup.FileName], _data.RestoredFiles);
        Assert.Contains(model.SelectedBackup.FileName, model.DataStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Saves_start_with_windows_and_restarts_api_on_port_change()
    {
        _autoStart.Enabled = false;
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.True(model.HasAutoStart);
        Assert.False(model.StartWithWindows);
        Assert.Equal("47820", model.LocalPort);

        // Ticked: saved at once, without the port typed in another section.
        model.LocalPort = "80";
        model.StartWithWindows = true;
        await model.SaveTask;
        Assert.True(_autoStart.Enabled);
        Assert.Empty(_localApi.PortChanges);

        // Invalid port rejected before saving.
        await model.SaveLocalPortCommand.ExecuteAsync(null);
        Assert.True(model.LocalPortNote.IsError);
        Assert.Empty(_localApi.PortChanges);

        // Valid port restarts API and persists.
        model.LocalPort = "47855";
        await model.SaveLocalPortCommand.ExecuteAsync(null);

        Assert.False(model.LocalPortNote.IsError);
        Assert.Equal([47855], _localApi.PortChanges);
        Assert.Equal(47855, await new LocalPortSettings(_store).GetPortAsync(47820, Ct));
        Assert.Contains("47855", model.LocalPortNote.Text, StringComparison.Ordinal);
        Assert.False(model.IsLocalPortChanged);

        // Failed port switch rolls back the input and shows the error.
        _localApi.NextPortChangeResult = new LocalApiStart(false, "Port 47899 is in use.");
        model.LocalPort = "47899";
        await model.SaveLocalPortCommand.ExecuteAsync(null);

        Assert.True(model.LocalPortNote.IsError);
        Assert.Contains("47899", model.LocalPortNote.Text, StringComparison.Ordinal);
        Assert.Equal("47855", model.LocalPort);
        Assert.Equal(47855, await new LocalPortSettings(_store).GetPortAsync(47820, Ct));
    }

    [Fact]
    public async Task Install_extension_exposes_folder_instructions_and_pairing_check()
    {
        var now = _time.GetUtcNow();
        // Only a browser client is connected at first: extension must still report not paired.
        _admin.Clients.Add(new LocalClientItem(Guid.CreateVersion7(), LocalClientKind.Browser, "Edge", null, now, now, null));
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);

        Assert.False(model.ShowExtensionInstructions);
        Assert.True(model.HasExtensionFolder);
        Assert.Equal("C:/data/extension", model.ExtensionFolderPath);
        Assert.False(model.ExtensionPaired);

        await model.ToggleExtensionInstructionsCommand.ExecuteAsync(null);
        Assert.True(model.ShowExtensionInstructions);
        Assert.False(model.ExtensionPaired);
        Assert.Contains("Not paired", model.ExtensionPairStatus, StringComparison.OrdinalIgnoreCase);

        await model.OpenExtensionFolderCommand.ExecuteAsync(null);
        await model.CopyExtensionFolderCommand.ExecuteAsync(null);
        await model.CopyChromeExtensionsUrlCommand.ExecuteAsync(null);
        Assert.Contains("path:C:/data/extension", _shell.Calls);
        Assert.Contains("copy:C:/data/extension", _shell.Calls);
        Assert.Contains("copy:chrome://extensions", _shell.Calls);

        // Now an extension pairs and the user clicks "Check connection".
        _admin.Clients.Add(new LocalClientItem(Guid.CreateVersion7(), LocalClientKind.Extension, "Chrome", "chrome-extension://abcdefghijklmnopabcdefghijklmnop", now, now, null));
        await model.CheckExtensionPairedCommand.ExecuteAsync(null);

        Assert.True(model.ExtensionPaired);
        Assert.Contains("1", model.ExtensionPairStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_sections_say_whether_the_extension_is_connected_and_when_the_last_backup_was_made()
    {
        var now = _time.GetUtcNow();
        using var model = CreateModel();
        await model.LoadCommand.ExecuteAsync(null);
        string State(SettingsSection section) => model.Sections.Single(s => s.Section == section).State;

        Assert.Equal([SettingsSection.General, SettingsSection.Ai, SettingsSection.WebApp, SettingsSection.Data], model.Sections.Select(s => s.Section));
        Assert.Equal("Extension not connected", State(SettingsSection.WebApp));
        Assert.Equal("No backup yet", State(SettingsSection.Data));

        _admin.Clients.Add(new LocalClientItem(Guid.CreateVersion7(), LocalClientKind.Extension, "Chrome", null, now, now, null));
        await model.CheckExtensionPairedCommand.ExecuteAsync(null);
        await model.CreateBackupCommand.ExecuteAsync(null);

        Assert.Equal("Extension connected", State(SettingsSection.WebApp));
        Assert.Equal($"Last backup: {model.Backups[0].CreatedAt}", State(SettingsSection.Data));
    }

    private sealed class FakeExtensionSetup : IExtensionSetup
    {
        public ExtensionInstall? NextInstall { get; set; } = new("C:/data/extension", "0.1.0", Updated: true);

        public Task<ExtensionInstall?> InstallAsync(CancellationToken cancellationToken) => Task.FromResult(NextInstall);
    }

    private sealed class FakeLocalAdminClient : ILocalAdminClient
    {
        public LocalBrowserTicket NextTicket { get; set; } = new("t", DateTimeOffset.UtcNow.AddMinutes(1));

        public LocalPairingCode NextPairing { get; set; } = new("ABCD2345", DateTimeOffset.UtcNow.AddMinutes(5));

        public List<LocalClientItem> Clients { get; } = [];

        public List<Guid> RevokedIds { get; } = [];

        public int SignOutEverywhereCalls { get; private set; }

        public List<LocalBackupItem> Backups { get; } = [];

        public int CreateBackupCalls { get; private set; }

        public Task<LocalBrowserTicket> CreateBrowserTicketAsync(CancellationToken cancellationToken) => Task.FromResult(NextTicket);

        public Task<LocalPairingCode> CreatePairingCodeAsync(CancellationToken cancellationToken) => Task.FromResult(NextPairing);

        public Task<IReadOnlyList<LocalClientItem>> ListClientsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<LocalClientItem>>([.. Clients]);

        public Task RevokeClientAsync(Guid clientId, CancellationToken cancellationToken)
        {
            RevokedIds.Add(clientId);
            Clients.RemoveAll(c => c.Id == clientId);
            return Task.CompletedTask;
        }

        public Task<int> SignOutEverywhereAsync(CancellationToken cancellationToken)
        {
            SignOutEverywhereCalls++;
            var active = Clients.Count(c => c.RevokedAt is null);
            Clients.Clear();
            return Task.FromResult(active);
        }

        public Task<IReadOnlyList<LocalBackupItem>> ListBackupsAsync(CancellationToken cancellationToken) => Task.FromResult<IReadOnlyList<LocalBackupItem>>([.. Backups]);

        public Task<LocalBackupItem> CreateBackupAsync(CancellationToken cancellationToken)
        {
            CreateBackupCalls++;
            var created = new LocalBackupItem($"jmac-20261124-22000{CreateBackupCalls}.db", LocalBackupKind.Daily, DateTimeOffset.UtcNow, 1024 * 1024);
            Backups.Insert(0, created);
            return Task.FromResult(created);
        }
    }

    private sealed class FakeLocalDataManager : ILocalDataManager
    {
        public string DataDirectory => "C:/data";

        public List<string> RestoredFiles { get; } = [];

        public Task<LocalApiStart> RestoreBackupAsync(string backupFileName, CancellationToken cancellationToken)
        {
            RestoredFiles.Add(backupFileName);
            return Task.FromResult(new LocalApiStart(true));
        }
    }

    private sealed class FakeWindowsAutoStart : IWindowsAutoStart
    {
        public bool Supported => true;

        public bool Enabled { get; set; }

        public bool IsEnabled() => Enabled;

        public void SetEnabled(bool enabled) => Enabled = enabled;
    }

    private sealed class FakeConfirmation : IUserConfirmation
    {
        public bool Answer { get; set; }

        public int Calls { get; private set; }

        public Task<bool> ConfirmAsync(string title, string message, string accept, string cancel)
        {
            Calls++;
            return Task.FromResult(Answer);
        }
    }

    private sealed class ManualTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private DateTimeOffset _now = start;

        public void Advance(TimeSpan delta) => _now += delta;

        public override DateTimeOffset GetUtcNow() => _now;
    }
}
