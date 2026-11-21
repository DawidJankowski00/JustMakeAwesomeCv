using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace Jmac.PdfRenderer;

/// <summary>Ready only when the built render page is there (it is copied into the image).</summary>
internal sealed class RenderPageCheck(PdfBrowser browser) : IHealthCheck
{
    public Task<HealthCheckResult> CheckHealthAsync(HealthCheckContext context, CancellationToken cancellationToken = default) =>
        Task.FromResult(browser.PagesAvailable
            ? HealthCheckResult.Healthy()
            : HealthCheckResult.Unhealthy("render.html is missing: build the web app (apps/web/dist)."));
}

internal static partial class RendererLog
{
    [LoggerMessage(Level = LogLevel.Warning, Message = "Rendering a CV took longer than {Seconds} s.")]
    public static partial void TimedOut(ILogger logger, int seconds);
}
