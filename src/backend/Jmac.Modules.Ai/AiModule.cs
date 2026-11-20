using System.Security.Claims;
using System.Threading.RateLimiting;
using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Providers;
using Jmac.Modules.Ai.Quotas;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Jmac.Modules.Ai;

/// <summary>AI features: offer extraction (later match score and CV tailoring), quotas, cache and providers.</summary>
public static class AiModule
{
    /// <summary>Requests per minute one user may send to the AI endpoints.</summary>
    public const int RequestsPerMinutePerUser = 10;

    public static IHostApplicationBuilder AddAiModule(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.AddModuleDbContext<AiDbContext>(AiDbContext.SchemaName);
        builder.Services.AddOptions<AiOptions>()
            .Bind(builder.Configuration.GetSection(AiOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();

        builder.Services.AddSingleton<AiChatClients>();
        builder.Services.AddSingleton<AiQuotaGate>();
        builder.Services.AddSingleton<AiQuotaClock>();
        builder.Services.AddScoped<AiRunner>();
        builder.Services.AddScoped<OfferExtractor>();
        builder.Services.AddValidatorsFromAssemblyContaining<ExtractOfferRequestValidator>(includeInternalTypes: true);

        builder.Services.AddRateLimiter(limiter =>
        {
            limiter.AddPolicy(AiEndpoints.RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.User.FindFirstValue("sub") ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = RequestsPerMinutePerUser,
                        Window = TimeSpan.FromMinutes(1),
                        QueueLimit = 0,
                    }));
            limiter.OnRejected = async (rejected, cancellationToken) =>
            {
                var response = rejected.HttpContext.Response;
                response.StatusCode = StatusCodes.Status429TooManyRequests;
                if (rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                {
                    response.Headers.RetryAfter = ((int)Math.Ceiling(retryAfter.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
                }

                await TypedResults.Problem(
                    detail: "Too many AI requests; try again in a minute.",
                    statusCode: StatusCodes.Status429TooManyRequests,
                    extensions: new Dictionary<string, object?> { ["code"] = "rate_limited" })
                    .ExecuteAsync(rejected.HttpContext);
            };
        });

        return builder;
    }

    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder api) => Features.AiEndpoints.MapAiEndpoints(api);
}
