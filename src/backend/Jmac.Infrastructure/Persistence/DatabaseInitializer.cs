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
        var contexts = registrations.Select(r => r.ContextType).Distinct()
            .Select(type => (DbContext)scope.ServiceProvider.GetRequiredService(type))
            .ToList();
        if (contexts.Count == 0)
        {
            return;
        }

        foreach (var context in contexts)
        {
            if (configuration.GetConnectionString(MigrationConnectionName) is { Length: > 0 } migrationConnection)
            {
                context.Database.SetConnectionString(migrationConnection);
            }
        }

        var first = contexts[0];
        var pending = false;
        foreach (var context in contexts)
        {
            pending |= (await context.Database.GetPendingMigrationsAsync(cancellationToken)).Any();
        }

        if (pending)
        {
            try
            {
                // The policy is schema-bound to the tables it protects, so it must be removed before migrations
                // can alter or drop them. It is recreated in the finally block even when a migration fails.
                if (await first.Database.CanConnectAsync(cancellationToken))
                {
                    await first.Database.ExecuteSqlRawAsync(RowLevelSecurity.DropPolicySql, cancellationToken);
                }

                foreach (var context in contexts)
                {
                    LogMigrating(context.GetType().Name);
                    await context.Database.MigrateAsync(cancellationToken);
                }

                await first.Database.ExecuteSqlRawAsync(RowLevelSecurity.EnableReadCommittedSnapshotSql, cancellationToken);
            }
            finally
            {
                await ApplyPolicyAsync(first, CancellationToken.None);
            }
        }
        else
        {
            await first.Database.ExecuteSqlRawAsync(RowLevelSecurity.EnableReadCommittedSnapshotSql, cancellationToken);
            await ApplyPolicyAsync(first, cancellationToken);
        }
    }

    /// <summary>Rebuilds the policy atomically: either the new policy is active or the previous one stays.</summary>
    private async Task ApplyPolicyAsync(DbContext context, CancellationToken cancellationToken)
    {
        LogApplyingRls();
        await context.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreateSchemaSql, cancellationToken);

        var strategy = context.Database.CreateExecutionStrategy();
        await strategy.ExecuteAsync(async () =>
        {
            await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);
            await context.Database.ExecuteSqlRawAsync(RowLevelSecurity.DropPolicySql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreateFunctionSql, cancellationToken);
            await context.Database.ExecuteSqlRawAsync(RowLevelSecurity.CreatePolicySql, cancellationToken);
            await transaction.CommitAsync(cancellationToken);
        });
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying migrations for {Context}")]
    private partial void LogMigrating(string context);

    [LoggerMessage(Level = LogLevel.Information, Message = "Applying the row-level security policy")]
    private partial void LogApplyingRls();
}
