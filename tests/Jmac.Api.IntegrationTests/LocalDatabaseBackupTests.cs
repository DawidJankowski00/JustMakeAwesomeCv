using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;
using Jmac.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Jmac.Api.IntegrationTests;

/// <summary>SQLite backups before migrations, daily at startup, retention and owner-only backup endpoints.</summary>
public sealed class LocalDatabaseBackupTests(ApiFactory factory) : IDisposable
{
    private const string TokenUri = "/api/v1/local/token";
    private const string BackupsUri = "/api/v1/local/backups";

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-backups-").FullName;
    private readonly List<LocalApiFactory> _hosts = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string ServerDirectory => Directory.CreateDirectory(Path.Combine(_dataDirectory, "server")).FullName;

    private string DatabasePath => Path.Combine(ServerDirectory, "jmac.db");

    private string BackupsDirectory => Path.Combine(ServerDirectory, DatabaseBackupService.BackupsFolderName);

    public void Dispose()
    {
        foreach (var host in _hosts)
        {
            host.Dispose();
        }

        SqliteConnection.ClearAllPools();

        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: the key ring or database file may still be releasing handles.
        }
    }

    private LocalApiFactory Host(
        bool migrateOnStartup = true,
        TimeProvider? timeProvider = null,
        IReadOnlyDictionary<string, string>? extraSettings = null,
        ILoggerProvider? loggerProvider = null)
    {
        var settings = new Dictionary<string, string>
        {
            ["Database:MigrateOnStartup"] = migrateOnStartup ? "true" : "false",
            ["ConnectionStrings:jmacdb"] = $"Data Source={DatabasePath}",
        };
        if (extraSettings is not null)
        {
            foreach (var (key, value) in extraSettings)
            {
                settings[key] = value;
            }
        }

        var host = new LocalApiFactory(factory, _dataDirectory, settings, timeProvider, loggerProvider);
        _hosts.Add(host);
        return host;
    }

    private string Secret() => Convert.ToBase64String(
        LocalClientSecretStore.UnprotectBytes(File.ReadAllBytes(Path.Combine(ServerDirectory, "local-client.key"))));

    private async Task<string> OwnerTokenAsync(HttpClient client)
    {
        var response = await client.PostJsonAsync(TokenUri, new LocalTokenRequest(Secret()));
        response.EnsureSuccessStatusCode();
        return (await response.ReadJsonAsync<LocalTokenResponse>()).AccessToken;
    }

    private static async Task SeedPreMigrationDatabaseAsync(string databasePath, string noteText)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(databasePath)!);
        var builder = new SqliteConnectionStringBuilder { DataSource = databasePath, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(Ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE "legacy_Notes" ("Id" INTEGER PRIMARY KEY, "Body" TEXT NOT NULL);
            INSERT INTO "legacy_Notes" ("Id", "Body") VALUES (1, @body);
            """;
        cmd.Parameters.AddWithValue("@body", noteText);
        await cmd.ExecuteNonQueryAsync(Ct);
    }

    private static async Task<bool> TableExistsAsync(string databasePath, string tableName)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(Ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = @name;";
        cmd.Parameters.AddWithValue("@name", tableName);
        return Convert.ToInt64(await cmd.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture) > 0;
    }

    private static async Task<string?> ReadLegacyNoteAsync(string databasePath)
    {
        var builder = new SqliteConnectionStringBuilder { DataSource = databasePath, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(Ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """SELECT "Body" FROM "legacy_Notes" WHERE "Id" = 1;""";
        return await cmd.ExecuteScalarAsync(Ct) as string;
    }

    [Fact]
    public async Task Pending_migration_creates_a_pre_migration_backup_that_opens_and_holds_existing_data()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 11, 24, 12, 0, 0, TimeSpan.Zero));
        await SeedPreMigrationDatabaseAsync(DatabasePath, "keep-before-migration");

        var host = Host(migrateOnStartup: true, timeProvider: clock);
        using var client = host.CreateClient();

        var backupService = host.Services.GetRequiredService<DatabaseBackupService>();
        var preMigration = Assert.Single(backupService.ListBackups(), b => b.Kind == DatabaseBackupKind.PreMigration);
        Assert.StartsWith("jmac-pre-", preMigration.FileName, StringComparison.Ordinal);
        Assert.EndsWith(".db", preMigration.FileName, StringComparison.Ordinal);
        Assert.True(preMigration.SizeBytes > 0);

        // The backup file opens as a standalone SQLite database holding the pre-migration data, without the new tables.
        var backupFile = Path.Combine(BackupsDirectory, preMigration.FileName);
        Assert.Equal("keep-before-migration", await ReadLegacyNoteAsync(backupFile));
        Assert.False(await TableExistsAsync(backupFile, "users_Users"));

        // The live database was migrated afterwards.
        Assert.True(await TableExistsAsync(DatabasePath, "users_Users"));
        Assert.True(await TableExistsAsync(DatabasePath, "offers_Offers"));
    }

    [Fact]
    public async Task Failed_backup_stops_pending_migration_with_a_clear_error()
    {
        await SeedPreMigrationDatabaseAsync(DatabasePath, "must-not-migrate-without-backup");

        // Block the backups folder path with a regular file so creating the backups directory fails deterministically.
        await File.WriteAllTextAsync(BackupsDirectory, "not-a-directory", Ct);

        var host = Host(migrateOnStartup: true);

        var exception = Assert.Throws<DatabaseBackupException>(() => host.CreateClient());
        Assert.Contains("migration", exception.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("aborted", exception.Message, StringComparison.OrdinalIgnoreCase);

        // Pending migrations were NOT applied when the backup failed.
        Assert.False(await TableExistsAsync(DatabasePath, "users_Users"));
        Assert.False(await TableExistsAsync(DatabasePath, "offers_Offers"));
    }

    [Fact]
    public async Task Daily_backup_runs_when_older_than_24h_and_retention_keeps_7_daily_and_30_days_of_pre_migration()
    {
        var clock = new AdjustableTimeProvider(new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));
        var host = Host(migrateOnStartup: true, timeProvider: clock);
        using var client = host.CreateClient();
        var backupService = host.Services.GetRequiredService<DatabaseBackupService>();

        // Startup already created the first daily backup.
        var initialDaily = Assert.Single(backupService.ListBackups(), b => b.Kind == DatabaseBackupKind.Daily);

        // Within 24 hours, EnsureDailyBackupAsync does not create another backup.
        clock.Advance(TimeSpan.FromHours(12));
        Assert.Null(await backupService.EnsureDailyBackupAsync(Ct));
        Assert.Single(backupService.ListBackups(), b => b.Kind == DatabaseBackupKind.Daily);

        // After 24 hours, EnsureDailyBackupAsync creates a new daily backup.
        clock.Advance(TimeSpan.FromHours(13));
        var secondDaily = await backupService.EnsureDailyBackupAsync(Ct);
        Assert.NotNull(secondDaily);
        Assert.NotEqual(initialDaily.FileName, secondDaily.FileName);
        Assert.Equal(2, backupService.ListBackups().Count(b => b.Kind == DatabaseBackupKind.Daily));

        // Create a pre-migration backup on day 2, then 8 more daily backups over the next days: retention keeps exactly 7 daily.
        var oldPreMigration = await backupService.CreatePreMigrationBackupAsync("20261102_OldMigration", Ct);
        for (var i = 0; i < 8; i++)
        {
            clock.Advance(TimeSpan.FromHours(1));
            await backupService.CreateDailyBackupAsync(Ct);
        }

        var dailyBackups = backupService.ListBackups().Where(b => b.Kind == DatabaseBackupKind.Daily).ToList();
        Assert.Equal(DatabaseBackupService.MaxDailyBackups, dailyBackups.Count);
        Assert.DoesNotContain(dailyBackups, b => b.FileName == initialDaily.FileName);
        Assert.Contains(backupService.ListBackups(), b => b.FileName == oldPreMigration.FileName);

        // After 31 days, the old pre-migration backup is pruned while a recent one is kept.
        clock.Advance(TimeSpan.FromDays(31));
        var freshPreMigration = await backupService.CreatePreMigrationBackupAsync("20261203_NewMigration", Ct);

        var preMigrationBackups = backupService.ListBackups().Where(b => b.Kind == DatabaseBackupKind.PreMigration).ToList();
        Assert.DoesNotContain(preMigrationBackups, b => b.FileName == oldPreMigration.FileName);
        Assert.Contains(preMigrationBackups, b => b.FileName == freshPreMigration.FileName);
    }

    [Fact]
    public async Task Local_backup_endpoints_require_owner_token_and_list_or_create_backups()
    {
        var clock = new AdjustableTimeProvider(DateTimeOffset.UtcNow);
        var host = Host(migrateOnStartup: true, timeProvider: clock);
        using var client = host.CreateClient();

        // Anonymous callers are rejected.
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(new Uri(BackupsUri, UriKind.Relative), Ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(new Uri(BackupsUri, UriKind.Relative), content: null, Ct)).StatusCode);

        // Non-owner tokens are rejected.
        var issuer = host.Services.GetRequiredService<LocalTokenIssuer>();
        var stranger = new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
        {
            Issuer = LocalTokenIssuer.Issuer,
            Audience = issuer.Audience,
            Subject = new ClaimsIdentity([new Claim("sub", "someone-else"), new Claim("oid", "someone-else")]),
            Expires = clock.GetUtcNow().AddHours(1).UtcDateTime,
            SigningCredentials = new SigningCredentials(issuer.SigningKey, SecurityAlgorithms.HmacSha256),
        });
        using var strangerRequest = new HttpRequestMessage(HttpMethod.Get, new Uri(BackupsUri, UriKind.Relative));
        strangerRequest.Headers.Authorization = new AuthenticationHeaderValue("Bearer", stranger);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.SendAsync(strangerRequest, Ct)).StatusCode);

        // Owner token lists the startup backup and creates a new on-demand backup.
        var ownerToken = await OwnerTokenAsync(client);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", ownerToken);

        var before = await client.GetJsonAsync<List<DatabaseBackupInfo>>(BackupsUri);
        Assert.Single(before, b => b.Kind == DatabaseBackupKind.Daily);

        clock.Advance(TimeSpan.FromMinutes(5));
        var createResponse = await client.PostAsync(new Uri(BackupsUri, UriKind.Relative), content: null, Ct);
        Assert.Equal(HttpStatusCode.Created, createResponse.StatusCode);
        var created = await createResponse.ReadJsonAsync<DatabaseBackupInfo>();
        Assert.Equal(DatabaseBackupKind.Daily, created.Kind);
        Assert.True(created.SizeBytes > 0);

        var after = await client.GetJsonAsync<List<DatabaseBackupInfo>>(BackupsUri);
        Assert.Equal(2, after.Count(b => b.Kind == DatabaseBackupKind.Daily));
        Assert.Equal(created.FileName, after[0].FileName);

        // The created backup opens cleanly and contains the local owner account.
        var backupFile = Path.Combine(BackupsDirectory, created.FileName);
        var builder = new SqliteConnectionStringBuilder { DataSource = backupFile, Mode = SqliteOpenMode.ReadOnly, Pooling = false };
        await using var connection = new SqliteConnection(builder.ToString());
        await connection.OpenAsync(Ct);
        await using var cmd = connection.CreateCommand();
        cmd.CommandText = """SELECT COUNT(*) FROM "users_Users" WHERE "ExternalSubjectId" = @sub;""";
        cmd.Parameters.AddWithValue("@sub", LocalTokenIssuer.OwnerSubject);
        Assert.Equal(1L, Convert.ToInt64(await cmd.ExecuteScalarAsync(Ct), CultureInfo.InvariantCulture));
    }

    [Fact]
    public async Task Failed_daily_backup_at_startup_logs_warning_and_still_starts_the_api()
    {
        // First start migrates the database normally.
        using (var firstHost = Host(migrateOnStartup: true))
        {
            using var firstClient = firstHost.CreateClient();
            Assert.Equal(HttpStatusCode.OK, (await firstClient.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct)).StatusCode);
        }

        // Point Database:BackupsDirectory at a regular file so the optional daily backup fails at the next startup.
        var blockedPath = Path.Combine(ServerDirectory, "blocked-backups-target");
        await File.WriteAllTextAsync(blockedPath, "not-a-directory", Ct);

        using var logs = new CapturingLoggerProvider();
        var secondHost = Host(
            migrateOnStartup: true,
            extraSettings: new Dictionary<string, string> { [DatabaseBackupService.BackupsDirectoryKey] = blockedPath },
            loggerProvider: logs);
        using var client = secondHost.CreateClient();

        var ready = await client.GetAsync(new Uri("/health/ready", UriKind.Relative), Ct);
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
        Assert.Contains(
            logs.Entries,
            entry => entry.Level == LogLevel.Warning && entry.Message.Contains("Daily SQLite database backup failed at startup", StringComparison.Ordinal));
    }

    private sealed class CapturingLoggerProvider : ILoggerProvider
    {
        public ConcurrentQueue<(LogLevel Level, string Message)> Entries { get; } = new();

        public ILogger CreateLogger(string categoryName) => new CapturingLogger(Entries);

        public void Dispose()
        {
        }

        private sealed class CapturingLogger(ConcurrentQueue<(LogLevel Level, string Message)> entries) : ILogger
        {
            public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

            public bool IsEnabled(LogLevel logLevel) => true;

            public void Log<TState>(
                LogLevel logLevel,
                EventId eventId,
                TState state,
                Exception? exception,
                Func<TState, Exception?, string> formatter) =>
                entries.Enqueue((logLevel, formatter(state, exception)));
        }
    }

    private sealed class AdjustableTimeProvider(DateTimeOffset initialUtc) : TimeProvider
    {
        private DateTimeOffset _utcNow = initialUtc;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow = _utcNow.Add(delta);
    }
}
