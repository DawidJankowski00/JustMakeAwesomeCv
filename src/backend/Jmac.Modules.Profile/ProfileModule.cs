using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Profile.Features;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Profile;

/// <summary>Technology catalogue and the user's profile library (the facts CV tailoring may select).</summary>
public static class ProfileModule
{
    public static IHostApplicationBuilder AddProfileModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<ProfileDbContext>(ProfileDbContext.SchemaName);
        builder.Services.AddScoped<ProfileLibrary>();
        builder.Services.AddScoped<CvMakerImporter>();
        builder.Services.AddScoped<ISkillCatalog, SkillCatalog>();
        builder.Services.AddScoped<IProfileLibraryReader, ProfileLibraryReader>();
        builder.Services.AddValidatorsFromAssemblyContaining<ExperienceRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    public static RouteGroupBuilder MapProfileEndpoints(this RouteGroupBuilder api) => Features.ProfileEndpoints.MapProfileEndpoints(api);
}
