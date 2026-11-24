using System.Text;
using Jmac.Desktop.Core.Local;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Manages the local data folder and performs offline SQLite backup restore:
/// stops the local API, validates the backup file, atomically replaces <c>server/jmac.db</c> (removing stale
/// WAL/SHM sidecars), and restarts the local API.
/// </summary>
public sealed class LocalDataManager(DesktopOptions options, ILocalApi localApi) : ILocalDataManager
{
    private static readonly byte[] SqliteHeader = Encoding.ASCII.GetBytes("SQLite format 3\0");

    public string DataDirectory => options.DataDirectory;

    public async Task<LocalApiStart> RestoreBackupAsync(string backupFileName, CancellationToken cancellationToken)
    {
        var backupPath = ResolveBackupPath(backupFileName);
        ValidateSqliteHeader(backupPath);

        var serverDir = Path.Combine(options.DataDirectory, "server");
        var dbPath = Path.Combine(serverDir, "jmac.db");
        var tempPath = Path.Combine(serverDir, $"jmac.restore.{Guid.NewGuid():N}.tmp");

        await localApi.StopAsync(cancellationToken);
        try
        {
            Directory.CreateDirectory(serverDir);
            File.Copy(backupPath, tempPath, overwrite: true);

            DeleteIfExists(dbPath + "-wal");
            DeleteIfExists(dbPath + "-shm");
            File.Move(tempPath, dbPath, overwrite: true);
        }
        catch
        {
            DeleteIfExists(tempPath);
            // Always try to bring the API back even when the copy/replace failed.
            _ = await localApi.StartAsync(CancellationToken.None);
            throw;
        }

        return await localApi.StartAsync(cancellationToken);
    }

    private string ResolveBackupPath(string backupFileName)
    {
        if (string.IsNullOrWhiteSpace(backupFileName)
            || !string.Equals(Path.GetFileName(backupFileName), backupFileName, StringComparison.Ordinal)
            || backupFileName.Contains("..", StringComparison.Ordinal)
            || !backupFileName.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Invalid backup file name.", nameof(backupFileName));
        }

        var backupsDir = Path.GetFullPath(Path.Combine(options.DataDirectory, "server", "backups"));
        var fullPath = Path.GetFullPath(Path.Combine(backupsDir, backupFileName));
        var prefix = backupsDir.EndsWith(Path.DirectorySeparatorChar) ? backupsDir : backupsDir + Path.DirectorySeparatorChar;
        if (!fullPath.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
        {
            throw new ArgumentException("Backup path escapes the backups directory.", nameof(backupFileName));
        }

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Backup file was not found.", fullPath);
        }

        return fullPath;
    }

    private static void ValidateSqliteHeader(string path)
    {
        Span<byte> header = stackalloc byte[16];
        using var stream = File.OpenRead(path);
        var read = stream.ReadAtLeast(header, header.Length, throwOnEndOfStream: false);
        if (read < header.Length || !header.SequenceEqual(SqliteHeader))
        {
            throw new InvalidOperationException("The selected file is not a valid SQLite database.");
        }
    }

    private static void DeleteIfExists(string path)
    {
        if (File.Exists(path))
        {
            File.Delete(path);
        }
    }
}
