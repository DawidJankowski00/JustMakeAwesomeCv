using Jmac.Desktop.Core.Sync;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>
/// <see cref="ILocalLocks"/> as files in the data folder, opened without sharing: the system gives each to one opener at a
/// time (a sharing lock on Windows, <c>flock</c> on macOS) and frees it when the process ends, even when it crashes.
/// </summary>
public sealed class FileLocks(string dataDirectory) : ILocalLocks
{
    public const string SyncFileName = "sync.lock";
    public const string WriteFileName = "write.lock";

    /// <summary>How often a lock held by another process is tried again.</summary>
    private static readonly TimeSpan Retry = TimeSpan.FromMilliseconds(25);

    public Task<IAsyncDisposable> SyncAsync(CancellationToken cancellationToken) =>
        TakeAsync(Path.Combine(dataDirectory, SyncFileName), cancellationToken);

    public Task<IAsyncDisposable> WriteAsync(CancellationToken cancellationToken) =>
        TakeAsync(Path.Combine(dataDirectory, WriteFileName), cancellationToken);

    private static async Task<IAsyncDisposable> TakeAsync(string path, CancellationToken cancellationToken)
    {
        while (true)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // The file stays (removing it could let two openers hold two different files).
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1);
            }
            catch (IOException held) when (held is not (DirectoryNotFoundException or FileNotFoundException or PathTooLongException or DriveNotFoundException))
            {
                // Held by another process: tried again shortly.
                await Task.Delay(Retry, cancellationToken);
            }
        }
    }
}
