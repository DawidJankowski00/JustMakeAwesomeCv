using Jmac.Infrastructure.Persistence.Interceptors;
using Jmac.Infrastructure.Users;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;

namespace Jmac.Infrastructure.Persistence;

public static class PersistenceExtensions
{
    /// <summary>Name of the connection string shared by all module contexts.</summary>
    public const string ConnectionName = "jmacdb";

    /// <summary>Registers the services shared by all modules: time, IDs, current user and interceptors.</summary>
    public static IHostApplicationBuilder AddPersistenceCore(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<IIdGenerator, UuidV7IdGenerator>();
        builder.Services.TryAddScoped<CurrentUser>();
        builder.Services.TryAddScoped<ICurrentUser>(sp => sp.GetRequiredService<CurrentUser>());
        builder.Services.TryAddSingleton<AuditInterceptor>();
        builder.Services.TryAddSingleton<RowVersionInterceptor>();
        builder.Services.TryAddSingleton<SqlitePragmaInterceptor>();
        builder.Services.TryAddSingleton<SqliteFunctionsInterceptor>();
        builder.Services.TryAddSingleton<DatabaseBackupService>();
        builder.Services.TryAddSingleton<DatabaseInitializer>();
        return builder;
    }

    /// <summary>
    /// Registers a module context (not pooled, because it depends on the scoped current user) on the shared SQLite
    /// database file, with the shared interceptors and the module's own migrations history table.
    /// </summary>
    public static IHostApplicationBuilder AddModuleDbContext<TContext>(this IHostApplicationBuilder builder, string schema)
        where TContext : ModuleDbContext
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.AddPersistenceCore();
        builder.Services.AddSingleton(new ModuleDbContextRegistration(typeof(TContext)));

        builder.Services.AddDbContext<TContext>((services, options) =>
        {
            var connectionString = builder.Configuration.GetConnectionString(ConnectionName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionName}' is not configured.");

            options.UseSqlite(connectionString, sqlite =>
            {
                sqlite.MigrationsHistoryTable(DatabaseInitializer.HistoryTable(schema));
                sqlite.CommandTimeout(60);
            });
            options.AddInterceptors(
                services.GetRequiredService<AuditInterceptor>(),
                services.GetRequiredService<RowVersionInterceptor>(),
                services.GetRequiredService<SqlitePragmaInterceptor>(),
                services.GetRequiredService<SqliteFunctionsInterceptor>());
        });

        return builder;
    }
}
