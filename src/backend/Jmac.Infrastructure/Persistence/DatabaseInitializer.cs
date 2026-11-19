using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Jmac.Infrastructure.Persistence;

/// <summary>Marks a registered module context so the initializer can migrate it.</summary>
public sealed record ModuleDbContextRegistration(Type ContextType);

/// <summary>
/// Applies the migrations of every module and then (re)creates the row-level security policy, which
/// covers every table with a <c>UserId</c> column. Must run with a principal that can alter the schema
/// (the migration identity), never with the API's runtime identity.
/// </summary>
public sealed partial class DatabaseInitializer(
    IServiceProvider services,
    IEnumerable<ModuleDbContextRegistration> registrations,
    IConfiguration configuration,
    ILogger<DatabaseInitializer> logger)
{
    /// <summary>
    /// Optional connection string with schema-change rights. When absent, the regular connection is used
    /// (local development, where the developer is the database owner).
    /// </summary>
    public const string MigrationConnectionName = "jmacdb-migrations";

    public async Task InitializeAsync(CancellationToken cancellationToken)
    {
        using var scope = services.CreateScope();
        DbContext? last = null;

        foreach (var contextType in registrations.Select(r => r.ContextType).Distinct())
        {
            var context = (DbContext)scope.ServiceProvider.GetRequiredService(contextType);
            if (configuration.GetConnectionString(MigrationConnectionName) is { Length: > 0 } migrationConnection)
            {
                context.Database.SetConnectionString(migrationConnection);
            }

            LogMigrating(contextType.Name);
            await context.Database.MigrateAsync(cancellationToken);
            last = context;
        }

        if (last is not null)
        {
            LogApplyingRls();
            await last.Database.ExecuteSqlRawAsync(RowLevelSecurity.DropPolicySql, cancellationToken);
            await last.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreateSchemaSql, cancellationToken);
            await last.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreateFunctionSql, cancellationToken);
            await last.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreatePolicySql, cancellationToken);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying migrations for {Context}")]
    private partial void LogMigrating(string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying the row-level security policy")]
    private partial void LogApplyingRls();
}
