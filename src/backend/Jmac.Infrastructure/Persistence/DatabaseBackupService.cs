using System.Globalization;
using System.Text;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Jmac.Infrastructure.Persistence;

/// <summary>Category of a SQLite database backup.</summary>
public enum DatabaseBackupKind
{
    Daily = 0,
    PreMigration = 1,
}

/// <summary>Metadata describing one SQLite database backup file.</summary>
public sealed record DatabaseBackupInfo(
    string FileName,
    DatabaseBackupKind Kind,
    DateTimeOffset CreatedAt,
    long SizeBytes);

/// <summary>Raised when a required database backup (such as before a migration) cannot be completed.</summary>
public sealed class DatabaseBackupException(string message, Exception? innerException = null)
    : InvalidOperationException(message, innerException);

/// <summary>
/// Creates consistent SQLite backups with <c>VACUUM INTO</c> (before pending migrations, daily at startup, or on
/// demand) and enforces retention: keep the newest 7 daily backups and remove pre-migration backups older than 30 days.
/// </summary>
public sealed partial class DatabaseBackupService(
    IConfiguration configuration,
    TimeProvider time,
    ILogger<DatabaseBackupService> logger) : IDisposable
{
    public const int MaxDailyBackups = 7;
    public static readonly TimeSpan DailyBackupInterval = TimeSpan.FromHours(24);
    public static readonly TimeSpan PreMigrationRetention = TimeSpan.FromDays(30);
    public const string BackupsDirectoryKey = "Database:BackupsDirectory";
    public const string BackupsFolderName = "backups";

    private const string DailyPrefix = "jmac-";
    private const string PreMigrationPrefix = "jmac-pre-";
    private const string FileExtension = ".db";
    private const int MaxMigrationSegmentLength = 80;
    private const string TimestampFormat = "yyyyMMdd-HHmmss";

    private readonly SemaphoreSlim _gate = new(1, 1);

    public string? GetDatabasePath()
    {
        var connectionString = configuration.GetConnectionString(PersistenceExtensions.ConnectionName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return null;
        }

        var dataSource = new SqliteConnectionStringBuilder(connectionString).DataSource;
        if (string.IsNullOrWhiteSpace(dataSource)
            || string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        return Path.GetFullPath(dataSource);
    }

    public string GetBackupsDirectory()
    {
        var configured = configuration[BackupsDirectoryKey];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var dbPath = GetDatabasePath()
            ?? throw new InvalidOperationException($"Connection string '{PersistenceExtensions.ConnectionName}' does not point to a SQLite file.");
        var parent = Path.GetDirectoryName(dbPath)
            ?? throw new InvalidOperationException($"Cannot determine the directory of database '{dbPath}'.");
        return Path.Combine(parent, BackupsFolderName);
    }

    public IReadOnlyList<DatabaseBackupInfo> ListBackups()
    {
        var backupsDir = TryGetBackupsDirectory();
        if (backupsDir is null || !Directory.Exists(backupsDir))
        {
            return [];
        }

        return ReadBackups(backupsDir);
    }

    public async Task<DatabaseBackupInfo> CreateDailyBackupAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            var (connectionString, backupsDir) = ResolveTargets();
            var fileName = BuildUniqueFileName(backupsDir, $"{DailyPrefix}{now.ToString(TimestampFormat, CultureInfo.InvariantCulture)}");
            var finalPath = Path.Combine(backupsDir, fileName);

            var info = await RunVacuumBackupAsync(connectionString, backupsDir, finalPath, DatabaseBackupKind.Daily, now, migrationName: null, cancellationToken);
            ApplyRetention(backupsDir, now);
            return info;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DatabaseBackupInfo?> EnsureDailyBackupAsync(CancellationToken cancellationToken)
    {
        var dbPath = GetDatabasePath();
        if (dbPath is null || !File.Exists(dbPath) || new FileInfo(dbPath).Length == 0)
        {
            return null;
        }

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            var (connectionString, backupsDir) = ResolveTargets();

            if (Directory.Exists(backupsDir))
            {
                var existing = ReadBackups(backupsDir);
                var newestDaily = existing.FirstOrDefault(b => b.Kind == DatabaseBackupKind.Daily);
                if (newestDaily is not null && now - newestDaily.CreatedAt < DailyBackupInterval)
                {
                    ApplyRetention(backupsDir, now);
                    return null;
                }
            }

            var fileName = BuildUniqueFileName(backupsDir, $"{DailyPrefix}{now.ToString(TimestampFormat, CultureInfo.InvariantCulture)}");
            var finalPath = Path.Combine(backupsDir, fileName);

            var info = await RunVacuumBackupAsync(connectionString, backupsDir, finalPath, DatabaseBackupKind.Daily, now, migrationName: null, cancellationToken);
            ApplyRetention(backupsDir, now);
            return info;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DatabaseBackupInfo> CreatePreMigrationBackupAsync(string migrationName, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(migrationName);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            var now = time.GetUtcNow();
            var (connectionString, backupsDir) = ResolveTargets();
            var safeMigration = SanitizeMigrationName(migrationName);
            var stem = $"{PreMigrationPrefix}{safeMigration}-{now.ToString(TimestampFormat, CultureInfo.InvariantCulture)}Z";
            var fileName = BuildUniqueFileName(backupsDir, stem);
            var finalPath = Path.Combine(backupsDir, fileName);

            var info = await RunVacuumBackupAsync(connectionString, backupsDir, finalPath, DatabaseBackupKind.PreMigration, now, migrationName, cancellationToken);
            ApplyRetention(backupsDir, now);
            return info;
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose() => _gate.Dispose();

    private (string ConnectionString, string BackupsDir) ResolveTargets()
    {
        var connectionString = configuration.GetConnectionString(PersistenceExtensions.ConnectionName)
            ?? throw new DatabaseBackupException($"Connection string '{PersistenceExtensions.ConnectionName}' is not configured.");
        var backupsDir = GetBackupsDirectory();
        return (connectionString, backupsDir);
    }

    private string? TryGetBackupsDirectory()
    {
        var configured = configuration[BackupsDirectoryKey];
        if (!string.IsNullOrWhiteSpace(configured))
        {
            return Path.GetFullPath(configured);
        }

        var dbPath = GetDatabasePath();
        var parent = dbPath is null ? null : Path.GetDirectoryName(dbPath);
        return parent is null ? null : Path.Combine(parent, BackupsFolderName);
    }

    private async Task<DatabaseBackupInfo> RunVacuumBackupAsync(
        string connectionString,
        string backupsDir,
        string finalPath,
        DatabaseBackupKind kind,
        DateTimeOffset now,
        string? migrationName,
        CancellationToken cancellationToken)
    {
        string? tempPath = null;
        try
        {
            Directory.CreateDirectory(backupsDir);
            tempPath = Path.Combine(backupsDir, $".{Path.GetFileName(finalPath)}.{Guid.NewGuid():N}.tmp");

            var builder = new SqliteConnectionStringBuilder(connectionString)
            {
                Pooling = false,
            };

            await using (var connection = new SqliteConnection(builder.ToString()))
            {
                await connection.OpenAsync(cancellationToken);
                await using var command = connection.CreateCommand();
                command.CommandText = "VACUUM INTO @target;";
                command.Parameters.AddWithValue("@target", tempPath);
                await command.ExecuteNonQueryAsync(cancellationToken);
            }

            File.Move(tempPath, finalPath, overwrite: false);
            tempPath = null;
            File.SetLastWriteTimeUtc(finalPath, now.UtcDateTime);

            var fileName = Path.GetFileName(finalPath);
            var size = new FileInfo(finalPath).Length;
            LogBackupCreated(fileName, kind, size);
            return new DatabaseBackupInfo(fileName, kind, now, size);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (tempPath is not null)
            {
                TryDeleteFile(tempPath);
            }

            var context = migrationName is null
                ? $"Failed to create SQLite database backup at '{finalPath}'."
                : $"Failed to back up the SQLite database to '{finalPath}' before applying migration '{migrationName}'. The migration was aborted to protect existing data.";
            LogBackupFailed(ex, finalPath);
            throw new DatabaseBackupException(context, ex);
        }
    }

    private void ApplyRetention(string backupsDir, DateTimeOffset now)
    {
        if (!Directory.Exists(backupsDir))
        {
            return;
        }

        var backups = ReadBackups(backupsDir);

        foreach (var staleDaily in backups.Where(b => b.Kind == DatabaseBackupKind.Daily).Skip(MaxDailyBackups))
        {
            DeleteExpiredBackup(backupsDir, staleDaily.FileName);
        }

        foreach (var stalePreMigration in backups.Where(b => b.Kind == DatabaseBackupKind.PreMigration && now - b.CreatedAt > PreMigrationRetention))
        {
            DeleteExpiredBackup(backupsDir, stalePreMigration.FileName);
        }
    }

    private void DeleteExpiredBackup(string backupsDir, string fileName)
    {
        var path = Path.Combine(backupsDir, fileName);
        try
        {
            File.Delete(path);
            LogBackupPruned(fileName);
        }
        catch (IOException ex)
        {
            LogBackupPruneFailed(ex, fileName);
        }
        catch (UnauthorizedAccessException ex)
        {
            LogBackupPruneFailed(ex, fileName);
        }
    }

    private static List<DatabaseBackupInfo> ReadBackups(string backupsDir)
    {
        var results = new List<DatabaseBackupInfo>();
        foreach (var filePath in Directory.EnumerateFiles(backupsDir, $"*{FileExtension}", SearchOption.TopDirectoryOnly))
        {
            var fileName = Path.GetFileName(filePath);
            if (!TryClassifyBackup(fileName, out var kind, out var parsedUtc))
            {
                continue;
            }

            var info = new FileInfo(filePath);
            var createdAt = parsedUtc ?? new DateTimeOffset(info.LastWriteTimeUtc, TimeSpan.Zero);
            results.Add(new DatabaseBackupInfo(fileName, kind, createdAt, info.Length));
        }

        return results
            .OrderByDescending(b => b.CreatedAt)
            .ThenByDescending(b => b.FileName, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool TryClassifyBackup(string fileName, out DatabaseBackupKind kind, out DateTimeOffset? parsedUtc)
    {
        parsedUtc = null;
        if (fileName.StartsWith(PreMigrationPrefix, StringComparison.OrdinalIgnoreCase))
        {
            kind = DatabaseBackupKind.PreMigration;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            parsedUtc = TryParsePreMigrationTimestamp(stem);
            return true;
        }

        if (fileName.StartsWith(DailyPrefix, StringComparison.OrdinalIgnoreCase)
            && fileName.Length > DailyPrefix.Length
            && char.IsAsciiDigit(fileName[DailyPrefix.Length]))
        {
            kind = DatabaseBackupKind.Daily;
            var stem = Path.GetFileNameWithoutExtension(fileName);
            parsedUtc = TryParseDailyTimestamp(stem[DailyPrefix.Length..]);
            return true;
        }

        kind = default;
        return false;
    }

    private static DateTimeOffset? TryParseDailyTimestamp(string segment)
    {
        if (segment.Length >= TimestampFormat.Length
            && DateTimeOffset.TryParseExact(
                segment[..TimestampFormat.Length],
                TimestampFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var exact))
        {
            return exact;
        }

        const string shortFormat = "yyyyMMdd-HHmm";
        if (segment.Length >= shortFormat.Length
            && DateTimeOffset.TryParseExact(
                segment[..shortFormat.Length],
                shortFormat,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out var minutePrecision))
        {
            return minutePrecision;
        }

        return null;
    }

    private static DateTimeOffset? TryParsePreMigrationTimestamp(string stem)
    {
        // Format: jmac-pre-<migration>-<yyyyMMdd-HHmmss>Z (optional -<n> collision suffix).
        var zIndex = stem.LastIndexOf('Z');
        if (zIndex < TimestampFormat.Length)
        {
            return null;
        }

        var candidate = stem.Substring(zIndex - TimestampFormat.Length, TimestampFormat.Length);
        return DateTimeOffset.TryParseExact(
            candidate,
            TimestampFormat,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
            out var exact)
            ? exact
            : null;
    }

    private static string BuildUniqueFileName(string backupsDir, string stem)
    {
        var candidate = stem + FileExtension;
        if (!File.Exists(Path.Combine(backupsDir, candidate)))
        {
            return candidate;
        }

        for (var suffix = 2; suffix < 10_000; suffix++)
        {
            var next = $"{stem}-{suffix}{FileExtension}";
            if (!File.Exists(Path.Combine(backupsDir, next)))
            {
                return next;
            }
        }

        return $"{stem}-{Guid.NewGuid():N}{FileExtension}";
    }

    private static string SanitizeMigrationName(string migrationName)
    {
        var sb = new StringBuilder(Math.Min(migrationName.Length, MaxMigrationSegmentLength));
        foreach (var ch in migrationName.Trim())
        {
            if (sb.Length >= MaxMigrationSegmentLength)
            {
                break;
            }

            sb.Append(char.IsAsciiLetterOrDigit(ch) || ch is '_' or '-' ? ch : '_');
        }

        return sb.Length > 0 ? sb.ToString() : "migration";
    }

    private static void TryDeleteFile(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (IOException)
        {
            // Best-effort cleanup of incomplete temp file.
        }
        catch (UnauthorizedAccessException)
        {
            // Best-effort cleanup of incomplete temp file.
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Created SQLite {Kind} backup {FileName} ({SizeBytes} bytes).")]
    private partial void LogBackupCreated(string fileName, DatabaseBackupKind kind, long sizeBytes);

    [LoggerMessage(Level = LogLevel.Error, Message = "SQLite database backup failed for target {TargetPath}.")]
    private partial void LogBackupFailed(Exception exception, string targetPath);

    [LoggerMessage(Level = LogLevel.Information, Message = "Removed expired SQLite backup {FileName}.")]
    private partial void LogBackupPruned(string fileName);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not remove expired SQLite backup {FileName}.")]
    private partial void LogBackupPruneFailed(Exception exception, string fileName);
}
