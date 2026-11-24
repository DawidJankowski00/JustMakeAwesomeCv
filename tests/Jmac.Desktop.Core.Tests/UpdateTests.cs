using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class UpdateTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _store = new();
    private readonly FakeUpdates _updates = new();

    public void Dispose() => _culture.Dispose();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private AppUpdater Updater() => new(_updates, new UpdateSettings(_store));

    [Fact]
    public async Task An_installed_app_downloads_a_newer_version_at_start_and_restarts_into_it()
    {
        _updates.Found = new AvailableUpdate("1.2.0");
        var updater = Updater();

        await updater.StartAsync(Ct);

        Assert.Equal(UpdateState.Ready, updater.State);
        Assert.Equal("1.2.0", updater.Version);
        Assert.Equal("Version 1.2.0 is ready: it is installed the next time the app starts.", updater.Status);
        Assert.Equal(["1.2.0"], _updates.DownloadedVersions);
        Assert.True(updater.RestartCommand.CanExecute(null));

        await updater.RestartCommand.ExecuteAsync(null);

        Assert.Equal("1.2.0", _updates.Applied);
    }

    [Fact]
    public async Task Shows_the_download_progress_and_runs_one_check_at_a_time()
    {
        _updates.Found = new AvailableUpdate("1.2.0");
        _updates.Gate = new TaskCompletionSource();
        var updater = Updater();

        // The start-up check runs outside the command: "Check now" must still wait for it.
        var check = updater.StartAsync(Ct);
        await Eventually(() => updater.Progress == 40);

        Assert.Equal(UpdateState.Downloading, updater.State);
        Assert.Equal("Downloading version 1.2.0… 40%", updater.Status);
        Assert.True(updater.IsBusy);
        Assert.False(updater.CheckCommand.CanExecute(null));
        Assert.False(updater.RestartCommand.CanExecute(null));

        _updates.Gate.SetResult();
        await check;

        Assert.Equal(UpdateState.Ready, updater.State);
        Assert.Equal(1, _updates.Checks);
    }

    [Fact]
    public async Task Check_now_while_the_start_reads_its_setting_does_not_start_a_second_check()
    {
        var store = new GatedSettingsStore();
        _updates.Found = new AvailableUpdate("1.2.0");
        var updater = new AppUpdater(_updates, new UpdateSettings(store));

        // The start waits for the setting (State is still Idle) while the user presses "Check now".
        var start = updater.StartAsync(Ct);
        await updater.CheckCommand.ExecuteAsync(null);
        store.Gate.SetResult();
        await start;

        Assert.Equal(UpdateState.Ready, updater.State);
        Assert.Equal(1, _updates.Checks);
        Assert.Equal(["1.2.0"], _updates.DownloadedVersions);
    }

    [Fact]
    public async Task A_start_that_cannot_read_its_setting_or_the_downloaded_update_is_shown_not_thrown()
    {
        var updater = new AppUpdater(_updates, new UpdateSettings(new FailingSettingsStore()));

        await updater.StartAsync(Ct);

        Assert.Equal(UpdateState.Failed, updater.State);
        Assert.Equal(0, _updates.Checks);

        _updates.DownloadedError = new IOException("Packages folder unreadable.");
        var second = Updater();

        await second.StartAsync(Ct);

        Assert.Equal(UpdateState.Failed, second.State);
        Assert.True(second.CheckCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_restart_that_fails_is_shown_and_the_update_can_be_downloaded_again()
    {
        _updates.Found = new AvailableUpdate("1.2.0");
        _updates.ApplyError = new InvalidOperationException("The downloaded update is gone.");
        var updater = Updater();
        await updater.StartAsync(Ct);

        await updater.RestartCommand.ExecuteAsync(null);

        Assert.Equal(UpdateState.Failed, updater.State);
        Assert.False(updater.RestartCommand.CanExecute(null));
        Assert.True(updater.CheckCommand.CanExecute(null));

        _updates.ApplyError = null;
        await updater.CheckCommand.ExecuteAsync(null);
        await updater.RestartCommand.ExecuteAsync(null);

        Assert.Equal("1.2.0", _updates.Applied);
    }

    [Fact]
    public async Task Says_when_this_is_the_latest_version_and_can_check_again()
    {
        var updater = Updater();

        await updater.CheckCommand.ExecuteAsync(null);

        Assert.Equal(UpdateState.UpToDate, updater.State);
        Assert.Equal("You have the latest version.", updater.Status);
        Assert.Empty(_updates.DownloadedVersions);
        Assert.True(updater.CheckCommand.CanExecute(null));
        Assert.False(updater.RestartCommand.CanExecute(null));
    }

    [Fact]
    public async Task A_failed_check_or_download_is_shown_not_thrown_and_can_be_tried_again()
    {
        var updater = Updater();

        _updates.CheckError = new HttpRequestException("No network.");
        await updater.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Failed, updater.State);
        Assert.Equal("The update did not work. Check the connection and try again with Check now.", updater.Status);

        // A timeout is a cancellation the user did not ask for: a failure too.
        _updates.CheckError = new TaskCanceledException("Timed out.");
        await updater.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Failed, updater.State);

        _updates.CheckError = null;
        _updates.Found = new AvailableUpdate("1.2.0");
        _updates.DownloadError = new IOException("Broken package.");
        await updater.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Failed, updater.State);
        Assert.False(updater.RestartCommand.CanExecute(null));

        _updates.DownloadError = null;
        await updater.CheckCommand.ExecuteAsync(null);
        Assert.Equal(UpdateState.Ready, updater.State);
    }

    [Fact]
    public async Task A_check_the_user_cancels_leaves_nothing_shown()
    {
        _updates.Found = new AvailableUpdate("1.2.0");
        _updates.Gate = new TaskCompletionSource();
        var updater = Updater();

        var check = updater.CheckCommand.ExecuteAsync(null);
        await Eventually(() => updater.State == UpdateState.Downloading);
        updater.CheckCommand.Cancel();
        await check;

        Assert.Equal(UpdateState.Idle, updater.State);
        Assert.True(updater.CheckCommand.CanExecute(null));
    }

    [Fact]
    public async Task With_automatic_checks_turned_off_the_start_waits_for_check_now()
    {
        await new UpdateSettings(_store).SetAutomaticAsync(false, Ct);
        _updates.Found = new AvailableUpdate("1.2.0");
        var updater = Updater();

        await updater.StartAsync(Ct);

        Assert.Equal(UpdateState.Idle, updater.State);
        Assert.Equal(0, _updates.Checks);

        await updater.CheckCommand.ExecuteAsync(null);

        Assert.Equal(UpdateState.Ready, updater.State);
    }

    [Fact]
    public async Task An_update_downloaded_earlier_is_offered_without_checking_again()
    {
        _updates.Downloaded = new AvailableUpdate("1.1.0");
        var updater = Updater();

        await updater.StartAsync(Ct);

        Assert.Equal(UpdateState.Ready, updater.State);
        Assert.Equal("1.1.0", updater.Version);
        Assert.Equal(0, _updates.Checks);

        await updater.RestartCommand.ExecuteAsync(null);

        Assert.Equal("1.1.0", _updates.Applied);
    }

    [Fact]
    public async Task A_development_build_and_a_build_without_an_update_address_never_check()
    {
        _updates.IsInstalled = false;
        _updates.CurrentVersion = null;
        var development = Updater();

        await development.StartAsync(Ct);

        Assert.Equal(UpdateState.NotInstalled, development.State);
        Assert.Equal("Development build", development.CurrentVersion);
        Assert.False(development.CheckCommand.CanExecute(null));

        _updates.IsInstalled = true;
        _updates.CurrentVersion = "1.0.0";
        _updates.HasSource = false;
        var noSource = Updater();

        await noSource.StartAsync(Ct);

        Assert.Equal(UpdateState.NoSource, noSource.State);
        Assert.Equal("Version 1.0.0", noSource.CurrentVersion);
        Assert.False(noSource.CheckCommand.CanExecute(null));
        Assert.Equal(0, _updates.Checks);
    }

    [Fact]
    public async Task The_settings_page_saves_the_automatic_check_with_the_other_settings()
    {
        var service = new SettingsService(_store, new Uri("https://api.example.com/"), Path.GetTempPath());
        var updates = new UpdateSettings(_store);
        var updater = Updater();
        var model = new SettingsViewModel(service, new FakeThemes(), updateSettings: updates, updater: updater);

        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.AutomaticUpdates);
        Assert.Same(updater, model.Updates);

        model.AutomaticUpdates = false;
        Assert.True(await updates.GetAutomaticAsync(Ct));
        await model.SaveCommand.ExecuteAsync(null);
        Assert.False(await updates.GetAutomaticAsync(Ct));

        var reopened = new SettingsViewModel(service, new FakeThemes(), updateSettings: updates);
        await reopened.LoadCommand.ExecuteAsync(null);
        Assert.False(reopened.AutomaticUpdates);

        reopened.AutomaticUpdates = true;
        await reopened.SaveCommand.ExecuteAsync(null);
        Assert.Null(await _store.GetAsync("updates.automatic", Ct));
    }

    private static async Task Eventually(Func<bool> condition)
    {
        // Progress comes back through Progress<T>, on the thread pool here (no page thread in tests).
        for (var attempt = 0; attempt < 200 && !condition(); attempt++)
        {
            await Task.Delay(10, Ct);
        }

        Assert.True(condition());
    }

    /// <summary>Holds every read until the gate is set (a slow database at start-up).</summary>
    private sealed class GatedSettingsStore : ISettingsStore
    {
        private readonly MemorySettingsStore _inner = new();

        public TaskCompletionSource Gate { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public async Task<string?> GetAsync(string key, CancellationToken cancellationToken)
        {
            await Gate.Task.WaitAsync(cancellationToken);
            return await _inner.GetAsync(key, cancellationToken);
        }

        public Task SetAsync(string key, string? value, CancellationToken cancellationToken) => _inner.SetAsync(key, value, cancellationToken);
    }

    private sealed class FailingSettingsStore : ISettingsStore
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken) => throw new IOException("The local database is locked.");

        public Task SetAsync(string key, string? value, CancellationToken cancellationToken) => throw new IOException("The local database is locked.");
    }

    private sealed class FakeUpdates : IAppUpdates
    {
        public bool IsInstalled { get; set; } = true;

        public bool HasSource { get; set; } = true;

        public string? CurrentVersion { get; set; } = "1.0.0";

        public AvailableUpdate? Downloaded
        {
            get => DownloadedError is null ? field : throw DownloadedError;
            set;
        }

        public Exception? DownloadedError { get; set; }

        public Exception? ApplyError { get; set; }

        public AvailableUpdate? Found { get; set; }

        public Exception? CheckError { get; set; }

        public Exception? DownloadError { get; set; }

        /// <summary>Holds the download after 40% until it is set.</summary>
        public TaskCompletionSource? Gate { get; set; }

        public int Checks { get; private set; }

        public List<string> DownloadedVersions { get; } = [];

        public string? Applied { get; private set; }

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
        {
            Checks++;
            return CheckError is null ? Task.FromResult(Found) : Task.FromException<AvailableUpdate?>(CheckError);
        }

        public async Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
        {
            progress?.Report(40);
            if (Gate is not null)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            if (DownloadError is not null)
            {
                throw DownloadError;
            }

            DownloadedVersions.Add(update.Version);
        }

        public Task ApplyAndRestartAsync(AvailableUpdate update, CancellationToken cancellationToken)
        {
            if (ApplyError is not null)
            {
                return Task.FromException(ApplyError);
            }

            Applied = update.Version;
            return Task.CompletedTask;
        }
    }
}
