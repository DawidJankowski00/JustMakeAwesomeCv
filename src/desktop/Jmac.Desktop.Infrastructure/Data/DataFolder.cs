using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace Jmac.Desktop.Infrastructure.Data;

public enum DataFolderState
{
    /// <summary>The data is where it belongs.</summary>
    Current,

    /// <summary>The data was moved from the earlier folder at this start.</summary>
    Moved,

    /// <summary>The earlier folder is still used: the data could not be moved now (tried again at the next start).</summary>
    Waiting,
}

/// <param name="Directory">The data folder to use.</param>
/// <param name="State">Where the data is.</param>
/// <param name="Problem">Why the data was not moved (for the log), or null.</param>
public sealed record DataFolderResult(string Directory, DataFolderState State, string? Problem = null)
{
    /// <summary>False for a folder chosen for a development or test run.</summary>
    public bool IsUsual { get; init; } = true;
}

/// <summary>
/// The user's data folder, and the one-time move from where earlier versions kept it (<c>AppData</c>, where programs
/// started by packaged apps see a private copy). The data is copied, checked and put in place at once, so an interrupted
/// move leaves the earlier folder in use. The earlier folder is kept under another name as a backup.
/// </summary>
/// <param name="current">Where the data belongs.</param>
/// <param name="legacy">Where earlier versions kept it, or null.</param>
public sealed class DataFolder(string current, string? legacy)
{
    /// <summary>Written by the move: the data in the folder came from the earlier one.</summary>
    public const string MarkerFileName = "moved-from-earlier-folder.txt";

    public const string BackupSuffix = ".moved";

    private static readonly TimeSpan LockTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The databases, copied with everything their write-ahead logs still hold.</summary>
    private static readonly string[] Databases = [DesktopInfrastructure.DatabaseFileName, Path.Combine("server", "jmac.db")];

    /// <summary>The programs the app installs again by itself.</summary>
    private static readonly string[] Reinstalled = ["mcp", "extension"];

    private static readonly string[] LockFiles = ["write.lock", "sync.lock", "keys.lock"];

    private readonly string _staging = current + ".moving";

    public static DataFolder Default { get; } =
        new(SharedKernel.Local.LocalDataPaths.DefaultDataDirectory(), SharedKernel.Local.LocalDataPaths.LegacyDataDirectory());

    /// <summary>Called before each file is copied (a seam for a move that is interrupted).</summary>
    internal Action<string>? Copying { get; init; }

    internal Func<string, bool> IsRedirected { get; init; } = RedirectedFiles.IsRedirected;

    /// <summary>The folder the data is in now; nothing is moved.</summary>
    public string Resolve()
    {
        if (legacy is null || !HasData(legacy))
        {
            return current;
        }

        // Data in both folders without the marker: not from the move, so the earlier folder still holds the user's data
        // (a program started by a packaged app may see only its own private copy there).
        return HasData(current) && (HasMarker() || IsRedirected(legacy)) ? current : legacy;
    }

    /// <summary>At the desktop app's start, before anything opens the data: moves the earlier folder's data once.</summary>
    public DataFolderResult Prepare()
    {
        if (legacy is null || !HasData(legacy))
        {
            return new DataFolderResult(current, DataFolderState.Current);
        }

        if (IsRedirected(legacy))
        {
            return HasData(current)
                ? new DataFolderResult(current, DataFolderState.Current)
                : new DataFolderResult(legacy, DataFolderState.Waiting, "The app was started by a packaged app, which sees a private copy of the data.");
        }

        try
        {
            using (TakeLock())
            {
                // Another start of the app may have moved it while this one waited.
                if (!HasData(legacy))
                {
                    return new DataFolderResult(current, DataFolderState.Current);
                }

                if (HasMarker() && HasData(current))
                {
                    Retire();
                    return new DataFolderResult(current, DataFolderState.Current);
                }

                if (Directory.Exists(current) && Directory.EnumerateFileSystemEntries(current).Any())
                {
                    return new DataFolderResult(legacy, DataFolderState.Waiting, $"\"{current}\" is not empty.");
                }

                Move();
                Retire();
                return new DataFolderResult(current, DataFolderState.Moved);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or SqliteException or InvalidDataException)
        {
            TryDeleteStaging();
            return new DataFolderResult(legacy, DataFolderState.Waiting, $"{exception.GetType().Name}: {exception.Message}");
        }
    }

    private static bool HasData(string directory) => Databases.Any(database => File.Exists(Path.Combine(directory, database)));

    private bool HasMarker() => File.Exists(Path.Combine(current, MarkerFileName));

    /// <summary>One start of the app at a time; the others wait, then find the data moved.</summary>
    private FileStream TakeLock()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(current)!);
        var deadline = DateTime.UtcNow + LockTimeout;
        while (true)
        {
            try
            {
                return new FileStream(current + ".moving.lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, bufferSize: 1, FileOptions.DeleteOnClose);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException && DateTime.UtcNow < deadline)
            {
                Thread.Sleep(100);
            }
        }
    }

    private void Move()
    {
        TryDeleteStaging();
        Directory.CreateDirectory(_staging);
        var databases = Databases.Where(database => File.Exists(Path.Combine(legacy!, database))).ToList();
        var locks = new List<SqliteConnection>();
        try
        {
            foreach (var database in databases)
            {
                RequireUnused(Path.Combine(legacy!, database));
            }

            foreach (var database in databases)
            {
                locks.Add(HoldWrites(Path.Combine(legacy!, database)));
            }

            foreach (var database in databases)
            {
                Copying?.Invoke(database);
                CopyDatabase(Path.Combine(legacy!, database), Path.Combine(_staging, database));
            }

            foreach (var file in PlainFiles())
            {
                Copying?.Invoke(file);
                CopyFile(Path.Combine(legacy!, file), Path.Combine(_staging, file));
            }

            File.WriteAllText(Path.Combine(_staging, MarkerFileName), legacy);

            // The last step, at once: until here the earlier folder is the one in use.
            if (Directory.Exists(current))
            {
                Directory.Delete(current);
            }

            Directory.Move(_staging, current);
        }
        finally
        {
            foreach (var held in locks)
            {
                held.Dispose();
            }
        }
    }

    /// <summary>Everything but the databases, the lock files and the programs the app installs again.</summary>
    private IEnumerable<string> PlainFiles()
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
        foreach (var path in Directory.EnumerateFiles(legacy!, "*", options))
        {
            var relative = Path.GetRelativePath(legacy!, path);
            var top = relative.Split(Path.DirectorySeparatorChar)[0];
            if (Reinstalled.Contains(top, StringComparer.OrdinalIgnoreCase)
                || LockFiles.Contains(Path.GetFileName(relative), StringComparer.OrdinalIgnoreCase)
                || Databases.Any(database => IsDatabaseFile(relative, database)))
            {
                continue;
            }

            yield return relative;
        }
    }

    private static bool IsDatabaseFile(string relative, string database) =>
        relative.Equals(database, StringComparison.OrdinalIgnoreCase)
        || relative.Equals(database + "-wal", StringComparison.OrdinalIgnoreCase)
        || relative.Equals(database + "-shm", StringComparison.OrdinalIgnoreCase)
        || relative.Equals(database + "-journal", StringComparison.OrdinalIgnoreCase);

    /// <summary>A program that has the database open (an earlier app, its API, an MCP server) would go on writing there.</summary>
    private static void RequireUnused(string database)
    {
        using var exclusive = new FileStream(database, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }

    private static SqliteConnection HoldWrites(string database)
    {
        var connection = Open(database, SqliteOpenMode.ReadWrite);
        try
        {
            using var begin = connection.CreateCommand();
            begin.CommandText = "BEGIN IMMEDIATE;";
            begin.ExecuteNonQuery();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void CopyDatabase(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using var from = Open(source, SqliteOpenMode.ReadWrite);
        using var to = Open(target, SqliteOpenMode.ReadWriteCreate);
        from.BackupDatabase(to);
        using var check = to.CreateCommand();
        check.CommandText = "PRAGMA integrity_check;";
        if (check.ExecuteScalar() is not "ok")
        {
            throw new InvalidDataException($"The copy of {Path.GetFileName(source)} is damaged.");
        }
    }

    // Without the pool: no handle stays open on a folder that is renamed next.
    private static SqliteConnection Open(string database, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = database, Mode = mode, Pooling = false, DefaultTimeout = 5 }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }

    private static void CopyFile(string source, string target)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
        using (var from = OpenShared(source))
        using (var to = File.Create(target))
        {
            from.CopyTo(to);
        }

        File.SetLastWriteTimeUtc(target, File.GetLastWriteTimeUtc(source));
        if (!Hash(source).AsSpan().SequenceEqual(Hash(target)))
        {
            throw new InvalidDataException($"The copy of {Path.GetFileName(source)} differs.");
        }
    }

    private static byte[] Hash(string path)
    {
        using var stream = OpenShared(path);
        return SHA256.HashData(stream);
    }

    /// <summary>Also a log another program still has open.</summary>
    private static FileStream OpenShared(string path) => new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

    /// <summary>Keeps the earlier folder as a backup under another name, so nothing goes on using it (tried again at the next start).</summary>
    private void Retire()
    {
        try
        {
            var backup = legacy + BackupSuffix;
            var number = 1;
            while (Directory.Exists(backup))
            {
                number++;
                backup = $"{legacy}{BackupSuffix}-{number}";
            }

            Directory.Move(legacy!, backup);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Something is still open there; at least a connection made to the server in it must not answer with old data.
            TryMoveAside(Path.Combine(legacy!, "mcp", Mcp.McpServerSetup.ExecutableName));
        }
    }

    private static void TryMoveAside(string path)
    {
        try
        {
            if (File.Exists(path))
            {
                File.Move(path, path + BackupSuffix, overwrite: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Tried again at the next start.
        }
    }

    private void TryDeleteStaging()
    {
        try
        {
            if (Directory.Exists(_staging))
            {
                Directory.Delete(_staging, recursive: true);
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Removed before the next try.
        }
    }
}
