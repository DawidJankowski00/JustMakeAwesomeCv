using FluentValidation;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Cv.Features;
using Jmac.Modules.Cv.Persistence;
using Jmac.SharedKernel.Contracts;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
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
        builder.Services.AddValidatorsFromAssemblyContaining<CreateCvRequestValidator>(includeInternalTypes: true);

        builder.Services.AddOptions<PdfRendererOptions>()
            .Bind(builder.Configuration.GetSection(PdfRendererOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        var renderer = builder.Configuration.GetSection(PdfRendererOptions.SectionName).Get<PdfRendererOptions>() ?? new PdfRendererOptions();
        var timeout = TimeSpan.FromSeconds(renderer.TimeoutSeconds);
        // The renderer scales to zero: one long attempt (a cold start) instead of the default short
        // attempts, and one retry for a renderer that restarts. Replacing the default handler needs
        // RemoveAllResilienceHandlers, still marked experimental (EXTEXP0001).
#pragma warning disable EXTEXP0001
        builder.Services.AddHttpClient<IPdfRenderer, HttpPdfRenderer>(http => http.BaseAddress = new Uri(renderer.BaseUrl))
            .RemoveAllResilienceHandlers()
#pragma warning restore EXTEXP0001
            .AddStandardResilienceHandler(resilience =>
            {
                resilience.AttemptTimeout.Timeout = timeout;
                resilience.TotalRequestTimeout.Timeout = timeout * 2 + TimeSpan.FromSeconds(5);
                resilience.CircuitBreaker.SamplingDuration = timeout * 2;
                resilience.Retry.MaxRetryAttempts = 1;
            });
        return builder;
    }

    public static RouteGroupBuilder MapCvEndpoints(this RouteGroupBuilder api) => Features.CvEndpoints.MapCvEndpoints(api);
}
