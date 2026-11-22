using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Infrastructure.Files;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The working folder watcher's timing, driven by a fake clock (the file system events are simulated).</summary>
public sealed class WatcherTests : IDisposable
{
    private readonly FakeTimeProvider _time = new();
    private readonly WorkingFolderWatcher _watcher;
    private int _changes;

    public WatcherTests()
    {
        var settings = new SettingsService(new MemorySettings(), new Uri("https://api.example.com/"), Path.GetTempPath());
        _watcher = new WorkingFolderWatcher(settings, _time);
        _watcher.Changed += (_, _) => _changes++;
    }

    public void Dispose() => _watcher.Dispose();

    [Fact]
    public void Raises_one_change_a_moment_after_a_burst_of_changes()
    {
        _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        _time.Advance(TimeSpan.FromSeconds(2));
        _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        _time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal(0, _changes);

        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(1, _changes);
    }

    [Fact]
    public void Ignores_the_syncs_own_writes_and_temporary_files()
    {
        using (_watcher.Suppress())
        {
            _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        }

        // Events of the sync's writes arrive a little late.
        _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        _watcher.Notify("C:/work/Offers/A/01 CV/~$CV.docx");
        _time.Advance(TimeSpan.FromSeconds(10));
        Assert.Equal(0, _changes);

        _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        _time.Advance(WorkingFolderWatcher.Quiet);
        Assert.Equal(1, _changes);
    }

    [Fact]
    public void Raises_nothing_after_it_is_disposed()
    {
        _watcher.Dispose();

        _watcher.Notify("C:/work/Offers/A/01 CV/CV.pdf");
        _time.Advance(TimeSpan.FromSeconds(10));

        Assert.Equal(0, _changes);
    }

    private sealed class MemorySettings : ISettingsStore
    {
        public Task<string?> GetAsync(string key, CancellationToken cancellationToken) => Task.FromResult<string?>(null);

        public Task SetAsync(string key, string? value, CancellationToken cancellationToken) => Task.CompletedTask;
    }
}
