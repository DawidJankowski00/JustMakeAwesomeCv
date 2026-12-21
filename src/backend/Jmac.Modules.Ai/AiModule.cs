using System.Threading.RateLimiting;
using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Ai.Documents;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.GitHub;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Providers;
using Jmac.Modules.Ai.Quotas;
using Jmac.Modules.Ai.Translation;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai;

/// <summary>AI features: offer extraction, CV tailoring and projects from public repositories; quotas, cache and providers.</summary>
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
            .ValidateOnStart();
        builder.Services.AddSingleton<IValidateOptions<AiOptions>, AiOptionsValidator>();

        builder.Services.TryAddSingleton<IGeminiApiKeyProvider, OptionsGeminiApiKeyProvider>();
        builder.Services.AddSingleton<AiChatClients>();
        builder.Services.AddSingleton<IGeminiKeyTester>(services => services.GetRequiredService<AiChatClients>());
        builder.Services.AddSingleton<IGeminiModels>(services => services.GetRequiredService<AiChatClients>());
        builder.Services.AddSingleton<AiQuotaGate>();
        builder.Services.AddSingleton<AiUserLocks>();
        builder.Services.AddSingleton<AiQuotaClock>();
        builder.Services.AddScoped<AiRunner>();
        builder.Services.AddScoped<OfferExtractor>();
        builder.Services.AddScoped<ProfileTechnologies>();
        builder.Services.AddScoped<IProfileTechnologies>(services => services.GetRequiredService<ProfileTechnologies>());
        builder.Services.AddScoped<CvTailor>();
        builder.Services.AddOptions<GitHubOptions>().Bind(builder.Configuration.GetSection(GitHubOptions.SectionName));
        builder.Services.AddSingleton<GitHubClient>();
        builder.Services.AddScoped<ProjectDescriber>();
        builder.Services.AddScoped<IGitHubProfileSource, GitHubProfileSource>();
        builder.Services.AddScoped<EntryTranslator>();
        builder.Services.AddScoped<IProfileDocumentReader, ProfileDocumentReader>();
        builder.Services.AddValidatorsFromAssemblyContaining<ExtractOfferRequestValidator>(includeInternalTypes: true);

        builder.Services.AddRateLimiter(limiter =>
        {
            // Per internal user (resolved by the current-user middleware), like every other user-scoped limit.
            limiter.AddPolicy(AiEndpoints.RateLimitPolicy, context =>
                RateLimitPartition.GetFixedWindowLimiter(
                    context.RequestServices.GetRequiredService<ICurrentUser>().UserId?.ToString()
                        ?? context.Connection.RemoteIpAddress?.ToString() ?? "anonymous",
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
                // The same shape as the other limits: the header and the retryAfter detail (clients read the latter).
                var seconds = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                    ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                    : 60;
                response.Headers.RetryAfter = seconds.ToString(System.Globalization.CultureInfo.InvariantCulture);

                await TypedResults.Problem(
                    detail: "Too many AI requests; try again in a minute.",
                    statusCode: StatusCodes.Status429TooManyRequests,
                    extensions: new Dictionary<string, object?> { ["code"] = "rate_limited", [Error.RetryAfterDetail] = seconds })
                    .ExecuteAsync(rejected.HttpContext);
            };
        });

        return builder;
    }

    public static RouteGroupBuilder MapAiEndpoints(this RouteGroupBuilder api) => Features.AiEndpoints.MapAiEndpoints(api).MapGitHubEndpoints().MapTranslationEndpoints();
}
