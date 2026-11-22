using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Infrastructure.Files;

/// <summary>
/// Raises <see cref="Changed"/> a moment after files in the offer folders stop changing (a file saved in several
/// writes, a burst of copied files: one event). The sync compares the folders with the server itself, so a
/// missed event only waits for the next timed sync.
/// </summary>
public sealed class WorkingFolderWatcher(SettingsService settings, TimeProvider time) : IDisposable
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(3);

    private readonly Lock _lock = new();
    private FileSystemWatcher? _watcher;
    private ITimer? _timer;
    private string? _watching;

    public event EventHandler? Changed;

    /// <summary>Watches the working folder from the settings (again after it changed).</summary>
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var folder = Path.Combine(await settings.GetWorkingFolderAsync(cancellationToken), WorkingFolderSync.OffersDirectory);
        lock (_lock)
        {
            if (_watching == folder)
            {
                return;
            }

            _watcher?.Dispose();
            Directory.CreateDirectory(folder);
            _watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size,
            };
            _watcher.Created += OnChange;
            _watcher.Changed += OnChange;
            _watcher.Deleted += OnChange;
            _watcher.Renamed += OnChange;
            _watcher.EnableRaisingEvents = true;
            _watching = folder;
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            _watcher?.Dispose();
            _timer?.Dispose();
            _watcher = null;
            _timer = null;
        }
    }

    private void OnChange(object sender, FileSystemEventArgs e)
    {
        if (OfferFolderNames.IsIgnored(Path.GetFileName(e.FullPath)))
        {
            return;
        }

        lock (_lock)
        {
            // Every change starts the quiet time again.
            _timer ??= time.CreateTimer(_ => Changed?.Invoke(this, EventArgs.Empty), null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
            _timer.Change(Quiet, Timeout.InfiniteTimeSpan);
        }
    }
}

/// <summary>
/// Moves deleted files to a folder of the app (the desktop app uses the system recycle bin / Trash instead;
/// this one is for tests and systems without one).
/// </summary>
public sealed class TrashFolderRecycleBin(string folder) : IRecycleBin
{
    public void RecycleFile(string path) => Move(path, File.Move);

    public void RecycleDirectory(string path) => Move(path, Directory.Move);

    private void Move(string path, Action<string, string> move)
    {
        var target = Path.Combine(folder, $"{DateTime.UtcNow:yyyyMMddHHmmss}-{Guid.NewGuid():N}", Path.GetFileName(path));
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        move(path, target);
    }
}
