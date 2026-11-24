using Jmac.Infrastructure.Persistence.Interceptors;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jmac.Infrastructure.Persistence;

/// <summary>Marks a registered module context so the initializer can migrate it.</summary>
public sealed record ModuleDbContextRegistration(Type ContextType);

/// <summary>
/// Prepares the one SQLite database file: creates its folder and the shared row version counter, then applies the
/// migrations of every module (each module keeps its own history table, <see cref="HistoryTable"/>).
/// </summary>
public sealed partial class DatabaseInitializer(
    IServiceProvider services,
    IEnumerable<ModuleDbContextRegistration> registrations,
    ILogger<DatabaseInitializer> logger)
{
    /// <summary>The migrations history table of a module (the tables of all modules share one file).</summary>
    public static string HistoryTable(string schema) => $"__EFMigrationsHistory_{schema}";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        var contexts = registrations.Select(r => r.ContextType).Distinct()
            .Select(type => (DbContext)scope.ServiceProvider.GetRequiredService(type))
            .ToList();
        if (contexts.Count == 0)
        {
            return;
        }

        var first = contexts[0];
        if (new SqliteConnectionStringBuilder(first.Database.GetConnectionString()).DataSource is { Length: > 0 } file
            && Path.GetDirectoryName(Path.GetFullPath(file)) is { Length: > 0 } folder)
        {
            Directory.CreateDirectory(folder);
        }

        // The counter belongs to no module: every module's saves raise it (see RowVersionInterceptor).
        await first.Database.ExecuteSqlRawAsync(
            $"""
            CREATE TABLE IF NOT EXISTS "{RowVersionInterceptor.CounterTable}" ("Id" INTEGER NOT NULL PRIMARY KEY CHECK ("Id" = 1), "Value" INTEGER NOT NULL);
            INSERT OR IGNORE INTO "{RowVersionInterceptor.CounterTable}" ("Id", "Value") VALUES (1, 0);
            """,
            cancellationToken);

        foreach (var context in contexts)
        {
            LogMigrating(context.GetType().Name);
            await context.Database.MigrateAsync(cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying migrations for {Context}")]
    private partial void LogMigrating(string context);
}
