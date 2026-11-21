using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Identity.Features;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Identity;

/// <summary>Users, settings and the mapping from external identities to internal user IDs.</summary>
public static class IdentityModule
{
    public static IHostApplicationBuilder AddIdentityModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<IdentityDbContext>(IdentityDbContext.SchemaName);
        builder.Services.AddMemoryCache();
        builder.Services.AddScoped<UserProvisioning>();
        builder.Services.AddScoped<IFolderTemplateProvider, FolderTemplateProvider>();
        builder.Services.AddScoped<IAiUserQuota, AiUserQuota>();
        builder.Services.AddValidatorsFromAssemblyContaining<UpdateSettingsRequestValidator>(includeInternalTypes: true);
        return builder;
    }

    /// <summary>Resolves the internal user for authenticated requests. Call after authentication.</summary>
    public static IApplicationBuilder UseCurrentUser(this IApplicationBuilder app) =>
        app.UseMiddleware<CurrentUserMiddleware>();

    public static RouteGroupBuilder MapIdentityEndpoints(this RouteGroupBuilder api) => api.MapMeEndpoints();
}
