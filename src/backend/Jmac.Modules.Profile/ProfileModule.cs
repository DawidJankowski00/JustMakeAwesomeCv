using System.Threading.RateLimiting;
using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Profile.Features;
using Jmac.Modules.Profile.Persistence;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Profile;

/// <summary>Technology catalogue and the user's profile library (the facts CV tailoring may select).</summary>
public static class ProfileModule
{
    public const int ProposalScansPerMinutePerUser = 10;

    public static IHostApplicationBuilder AddProfileModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<ProfileDbContext>(ProfileDbContext.SchemaName);
        builder.Services.AddScoped<ProfileLibrary>();
        builder.Services.AddScoped<CvMakerImporter>();
        builder.Services.AddScoped<ProposalService>();
        builder.Services.AddScoped<ISkillCatalog, SkillCatalog>();
        builder.Services.AddScoped<IProfileLibraryReader, ProfileLibraryReader>();
        builder.Services.AddValidatorsFromAssemblyContaining<ExperienceRequestValidator>(includeInternalTypes: true);
        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(ProposalEndpoints.RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.RequestServices.GetRequiredService<ICurrentUser>().UserId?.ToString()
                        ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = ProposalScansPerMinutePerUser,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
        });
        return builder;
    }

    public static RouteGroupBuilder MapProfileEndpoints(this RouteGroupBuilder api) =>
        Features.ProfileEndpoints.MapProfileEndpoints(api).MapProposalEndpoints();
}
