using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Cv;

/// <summary>CV documents in the CVMaker JSON schema with an immutable version history and main CVs.</summary>
public static class CvModule
{
    public static IHostApplicationBuilder AddCvModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<CvDbContext>(CvDbContext.SchemaName);
        builder.Services.AddScoped<ICvReader, CvReader>();
        builder.Services.AddScoped<IGeneratedCvs, GeneratedCvs>();
        builder.Services.AddScoped<CvPdfs>();
        builder.Services.AddScoped<CvWarnings>();
        builder.Services.AddScoped<ICvVersions, CvVersions>();
        builder.Services.AddValidatorsFromAssemblyContaining<CreateCvRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static RouteGroupBuilder MapCvEndpoints(this RouteGroupBuilder api) => Features.CvEndpoints.MapCvEndpoints(api);
}
