using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Sync.Features;
using Jmac.Modules.Sync.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Sync;

/// <summary>Incremental sync for offline clients and idempotent retries.</summary>
public static class SyncModule
{
    public static IHostApplicationBuilder AddSyncModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<SyncDbContext>(SyncDbContext.SchemaName);
        builder.Services.AddScoped<IIdempotencyStore, IdempotencyStore>();
        return builder;
    }

    public static RouteGroupBuilder MapSyncEndpoints(this RouteGroupBuilder api) => Features.SyncEndpoints.MapSyncEndpoints(api);
}
