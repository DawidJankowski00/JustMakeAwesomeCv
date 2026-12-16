using System.Collections.Concurrent;
using System.IO.Pipes;
using Jmac.Desktop.Infrastructure.LocalApi;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>One app for a data folder, over real named pipes: what a second start of the app does.</summary>
public sealed class SingleInstanceTests : IDisposable
{
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    private readonly string _folder = Path.Combine(Path.GetTempPath(), "jmac-single-" + Guid.NewGuid().ToString("N"));
    private readonly ConcurrentBag<SingleInstance> _apps = [];
    private int _shown;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public SingleInstanceTests() => Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows starts a second app; macOS does not.");

    public void Dispose()
    {
        foreach (var app in _apps)
        {
            app.Dispose();
        }
    }

    private async Task<SingleInstance?> StartAsync(bool minimized = false, string? folder = null, TimeSpan? patience = null, Action<int>? allowForeground = null)
    {
        var app = await SingleInstance.StartAsync(folder ?? _folder, minimized, patience ?? Long, allowForeground ?? (_ => { }), Ct);
        if (app is not null)
        {
            _apps.Add(app);
        }

        return app;
    }

    private async Task<SingleInstance> RunningAsync()
    {
        var app = await StartAsync();
        Assert.NotNull(app);
        Assert.True(app.IsListening);
        app.ShowWith(ShowAsync);
        return app;
    }

    private Task<bool> ShowAsync()
    {
        Interlocked.Increment(ref _shown);
        return Task.FromResult(true);
    }

    [Fact]
    public async Task A_second_start_shows_the_running_app_and_ends()
    {
        await RunningAsync();
        var allowed = 0;

        Assert.Null(await StartAsync(allowForeground: processId => allowed = processId));
        Assert.Equal(1, _shown);
        Assert.Equal(Environment.ProcessId, allowed);

        // And the next one too.
        Assert.Null(await StartAsync());
        Assert.Equal(2, _shown);
    }

    [Fact]
    public async Task A_second_start_minimized_ends_and_shows_nothing()
    {
        await RunningAsync();

        Assert.Null(await StartAsync(minimized: true));
        Assert.Equal(0, _shown);
    }

    [Fact]
    public async Task Another_data_folder_is_another_app_but_the_same_one_written_differently_is_not()
    {
        await RunningAsync();

        Assert.True((await StartAsync(folder: _folder + "-other"))?.IsListening);
        Assert.Equal(0, _shown);
        Assert.Null(await StartAsync(folder: _folder.ToUpperInvariant() + Path.DirectorySeparatorChar));
        Assert.Equal(1, _shown);
    }

    [Fact]
    public async Task A_start_that_comes_while_the_app_is_opening_is_answered_when_the_window_is_there()
    {
        var opening = await StartAsync();
        Assert.NotNull(opening);

        var second = StartAsync();
        await Task.Delay(TimeSpan.FromSeconds(1), Ct);
        Assert.False(second.IsCompleted);

        opening.ShowWith(ShowAsync);
        Assert.Null(await second);
        Assert.Equal(1, _shown);
    }

    [Fact]
    public async Task A_start_that_waits_for_an_app_that_ends_opens_itself()
    {
        var ending = await StartAsync();
        Assert.NotNull(ending);
        var second = StartAsync();
        await Task.Delay(TimeSpan.FromMilliseconds(300), Ct);

        ending.Dispose();

        var app = await second;
        Assert.NotNull(app);
        Assert.True(app.IsListening);
    }

    [Fact]
    public async Task An_app_without_a_window_any_more_is_ending_so_the_start_waits_for_its_end()
    {
        var ending = await StartAsync();
        Assert.NotNull(ending);
        var asked = new TaskCompletionSource();
        ending.ShowWith(() =>
        {
            asked.TrySetResult();
            return Task.FromResult(false);
        });

        var second = StartAsync();
        await asked.Task.WaitAsync(Long, Ct);
        Assert.False(second.IsCompleted);
        ending.Dispose();

        Assert.True((await second)?.IsListening);
    }

    [Fact]
    public async Task An_app_that_hangs_does_not_block_a_new_start()
    {
        var hanging = await StartAsync();
        Assert.NotNull(hanging);
        hanging.ShowWith(() => new TaskCompletionSource<bool>().Task);

        // One that asks it and one that cannot even connect.
        var first = await StartAsync(patience: TimeSpan.FromSeconds(1));
        var second = await StartAsync(patience: TimeSpan.FromSeconds(1));

        Assert.False(first?.IsListening ?? true);
        Assert.False(second?.IsListening ?? true);
    }

    [Fact]
    public async Task A_program_that_connects_and_says_nothing_does_not_stop_the_answers()
    {
        await RunningAsync();
        await using var silent = new NamedPipeClientStream(".", SingleInstance.PipeName(_folder), PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        await silent.ConnectAsync(Long, Ct);

        Assert.Null(await StartAsync());
        Assert.Equal(1, _shown);
    }

    [Fact]
    public async Task Of_many_starts_at_the_same_moment_one_opens()
    {
        using var together = new Barrier(8);
        var starts = await Task.WhenAll(Enumerable.Range(0, 8).Select(_ => Task.Factory.StartNew(
            async () =>
            {
                together.SignalAndWait(Ct);
                var app = await StartAsync();
                app?.ShowWith(ShowAsync);
                return app;
            },
            Ct,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default).Unwrap()));

        Assert.True(Assert.Single(starts, app => app is not null)!.IsListening);
        Assert.Equal(7, _shown);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(true, "--minimized")]
    [InlineData(true, "justmakeawsomecv://open-web?return=/cvs")]
    [InlineData(true, "justmakeawsomecv://open-web", "--veloapp-uninstall")]
    [InlineData(false, "--veloapp-install", "1.0.0")]
    [InlineData(false, "--VELOAPP-updated", "1.0.0")]
    public void Only_the_installer_and_the_updater_start_the_program_without_a_window(bool expected, params string[] arguments)
    {
        Assert.Equal(expected, SingleInstance.Applies(arguments));
    }
}
