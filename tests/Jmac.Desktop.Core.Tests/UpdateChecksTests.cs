using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Updates;

namespace Jmac.Desktop.Core.Tests;

/// <summary>The update checks of a running app, with a clock the test moves.</summary>
public sealed class UpdateChecksTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly MemorySettingsStore _store = new();
    private readonly CountingUpdates _updates = new();
    private readonly FakeNotifications _notifications = new();
    private readonly FakeWindow _window = new();
    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 1, 8, 0, 0, TimeSpan.Zero));
    private readonly CancellationTokenSource _closing = new();
    private readonly AppUpdater _updater;
    private readonly UpdateChecks _checks;

    public UpdateChecksTests()
    {
        _updater = new AppUpdater(_updates, new UpdateSettings(_store));
        _checks = new UpdateChecks(_updater, UpdateSchedule.Default, _time, _notifications, _window);
    }

    public void Dispose()
    {
        _closing.Dispose();
        _culture.Dispose();
    }

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    /// <summary>Minute by minute, as a computer that is awake.</summary>
    private async Task AwakeAsync(TimeSpan duration)
    {
        for (var passed = TimeSpan.Zero; passed < duration; passed += UpdateChecks.Tick)
        {
            await TickAsync(UpdateChecks.Tick);
        }
    }

    /// <summary>Moves the clock once the loop waits for it, and lets the loop run until it waits again.</summary>
    private async Task TickAsync(TimeSpan by)
    {
        var waits = _time.Waits;
        _time.Advance(by);
        await _time.WaitAgainAsync(waits, Ct);
    }

    private async Task<Task> StartAsync()
    {
        var run = _checks.RunAsync(_closing.Token);
        await _time.WaitAgainAsync(0, Ct);
        return run;
    }

    private async Task CloseAsync(Task run)
    {
        await _closing.CancelAsync();
        await run;
    }

    [Fact]
    public async Task A_running_app_checks_again_every_few_hours_and_finds_a_version_released_meanwhile()
    {
        var run = await StartAsync();
        Assert.Equal(1, _updates.Checks);

        await AwakeAsync(TimeSpan.FromHours(6) - UpdateChecks.Tick);
        Assert.Equal(1, _updates.Checks);

        _updates.Found = new AvailableUpdate("1.2.0");
        await AwakeAsync(UpdateChecks.Tick);
        Assert.Equal(2, _updates.Checks);
        Assert.Equal(UpdateState.Ready, _updater.State);
        Assert.Equal(["1.2.0"], _updates.Downloads);
        Assert.Null(_updates.Applied);

        // Downloaded: nothing more to ask.
        await AwakeAsync(TimeSpan.FromHours(7));
        Assert.Equal(2, _updates.Checks);
        await CloseAsync(run);
    }

    [Fact]
    public async Task Turned_off_nothing_is_asked_until_it_is_turned_on_again()
    {
        var settings = new UpdateSettings(_store);
        await settings.SetAutomaticAsync(false, Ct);
        var run = await StartAsync();

        await AwakeAsync(TimeSpan.FromHours(13));
        Assert.Equal(0, _updates.Checks);

        await settings.SetAutomaticAsync(true, Ct);
        await AwakeAsync(TimeSpan.FromHours(6));
        Assert.Equal(1, _updates.Checks);
        await CloseAsync(run);
    }

    [Fact]
    public async Task A_failed_check_is_tried_again_at_the_next_turn()
    {
        _updates.Error = new HttpRequestException("No network.");
        var run = await StartAsync();
        Assert.Equal(UpdateState.Failed, _updater.State);

        _updates.Error = null;
        _updates.Found = new AvailableUpdate("1.2.0");
        await AwakeAsync(TimeSpan.FromHours(6));

        Assert.Equal(2, _updates.Checks);
        Assert.Equal(UpdateState.Ready, _updater.State);
        await CloseAsync(run);
    }

    [Fact]
    public async Task Checks_soon_after_the_computer_wakes_up_but_not_at_every_short_nap()
    {
        var run = await StartAsync();

        // The first tick after a sleep: the network may not be there yet.
        await TickAsync(TimeSpan.FromHours(2));
        Assert.Equal(1, _updates.Checks);
        await TickAsync(UpdateChecks.Tick);
        Assert.Equal(2, _updates.Checks);

        await TickAsync(TimeSpan.FromMinutes(20));
        await TickAsync(UpdateChecks.Tick);
        Assert.Equal(2, _updates.Checks);
        await CloseAsync(run);
    }

    [Fact]
    public async Task A_turn_that_comes_while_check_now_downloads_starts_no_second_check()
    {
        var run = await StartAsync();
        _updates.Found = new AvailableUpdate("1.2.0");
        _updates.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var byHand = _updater.CheckCommand.ExecuteAsync(null);
        Assert.Equal(2, _updates.Checks);

        await AwakeAsync(TimeSpan.FromHours(6));
        Assert.Equal(2, _updates.Checks);

        _updates.Gate.SetResult();
        await byHand;
        Assert.Equal(["1.2.0"], _updates.Downloads);
        await CloseAsync(run);
    }

    [Fact]
    public async Task A_hidden_window_gets_one_notification_for_the_version()
    {
        _window.IsHidden = true;
        _updates.Found = new AvailableUpdate("1.2.0");
        var run = await StartAsync();

        await AwakeAsync(TimeSpan.FromMinutes(5));

        var notice = Assert.Single(_notifications.Shown);
        Assert.Equal("Version 1.2.0 is ready", notice.Title);
        Assert.Null(notice.OfferId);
        await CloseAsync(run);
    }

    [Fact]
    public async Task With_the_window_open_the_banner_is_enough()
    {
        _updates.Found = new AvailableUpdate("1.2.0");
        var run = await StartAsync();
        _window.IsHidden = true;
        await AwakeAsync(TimeSpan.FromMinutes(5));

        Assert.True(_updater.IsReady);
        Assert.Empty(_notifications.Shown);
        await CloseAsync(run);
    }

    [Theory]
    [InlineData(null, 6)]
    [InlineData(0d, 6)]
    [InlineData(-3d, 6)]
    [InlineData(double.NaN, 6)]
    [InlineData(0.01, 1)]
    [InlineData(12d, 12)]
    public void The_build_says_how_often_within_reason(double? hours, int expected) =>
        Assert.Equal(TimeSpan.FromHours(expected), UpdateSchedule.FromHours(hours).Every);

    private sealed class FakeWindow : IAppWindow
    {
        public bool IsHidden { get; set; }
    }

    /// <summary>A clock that says when the loop waits for its next tick.</summary>
    private sealed class FakeTimeProvider(DateTimeOffset start) : TimeProvider
    {
        private readonly Microsoft.Extensions.Time.Testing.FakeTimeProvider _inner = new(start);
        private int _waits;

        public int Waits => Volatile.Read(ref _waits);

        public override DateTimeOffset GetUtcNow() => _inner.GetUtcNow();

        public override long GetTimestamp() => _inner.GetTimestamp();

        public override long TimestampFrequency => _inner.TimestampFrequency;

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = _inner.CreateTimer(callback, state, dueTime, period);
            Interlocked.Increment(ref _waits);
            return timer;
        }

        public void Advance(TimeSpan by) => _inner.Advance(by);

        public async Task WaitAgainAsync(int before, CancellationToken cancellationToken)
        {
            for (var attempt = 0; attempt < 2000 && Waits == before; attempt++)
            {
                await Task.Delay(1, cancellationToken);
            }

            Assert.True(Waits > before, "The update checks stopped waiting for the clock.");
        }
    }

    private sealed class CountingUpdates : IAppUpdates
    {
        public bool IsInstalled => true;

        public bool HasSource => true;

        public string? CurrentVersion => "1.0.0";

        public AvailableUpdate? Downloaded => null;

        public AvailableUpdate? Found { get; set; }

        public Exception? Error { get; set; }

        public TaskCompletionSource? Gate { get; set; }

        public int Checks { get; private set; }

        public List<string> Downloads { get; } = [];

        public string? Applied { get; private set; }

        public Task<AvailableUpdate?> CheckAsync(CancellationToken cancellationToken)
        {
            Checks++;
            return Error is null ? Task.FromResult(Found) : Task.FromException<AvailableUpdate?>(Error);
        }

        public async Task DownloadAsync(AvailableUpdate update, IProgress<int>? progress, CancellationToken cancellationToken)
        {
            if (Gate is not null)
            {
                await Gate.Task.WaitAsync(cancellationToken);
            }

            Downloads.Add(update.Version);
        }

        public Task ApplyAndRestartAsync(AvailableUpdate update, CancellationToken cancellationToken)
        {
            Applied = update.Version;
            return Task.CompletedTask;
        }
    }
}
