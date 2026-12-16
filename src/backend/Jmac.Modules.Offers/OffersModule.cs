using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Offers.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Offers;

/// <summary>Job offers, recruitment stages, duplicate detection and offer folders.</summary>
public static class OffersModule
{
    public static IHostApplicationBuilder AddOffersModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<OffersDbContext>(OffersDbContext.SchemaName);
        builder.Services.AddScoped<DuplicateFinder>();
        builder.Services.AddScoped<ISyncSource, OffersSyncSource>();
        builder.Services.AddScoped<IOfferReader, OfferReader>();
        builder.Services.AddScoped<IOfferCvs, OfferCvs>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateOfferRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static RouteGroupBuilder MapOffersEndpoints(this RouteGroupBuilder api) =>
        api.MapOfferEndpoints().MapOfferCvEndpoints().MapFolderEndpoints().MapFileEndpoints().MapReminderEndpoints().MapStatsEndpoints();
}
