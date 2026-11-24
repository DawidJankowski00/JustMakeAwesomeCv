namespace Jmac.Api;

/// <summary>
/// Security headers on every answer of the API (OWASP ASVS V14.4): its answers are JSON with the user's data, so nothing
/// may sniff them as another type, frame them, cache them on the way or send the address on as a referrer. The web app's
/// own content security policy comes from Static Web Apps, or, in the local edition, from the API serving it
/// (<see cref="WebApp.WebAppHosting"/>), which sets it on its answers before this policy would.
/// </summary>
public static class SecurityHeaders
{
    public static IApplicationBuilder UseSecurityHeaders(this IApplicationBuilder app) =>
        app.Use(async (context, next) =>
        {
            context.Response.OnStarting(() =>
            {
                var headers = context.Response.Headers;
                headers.XContentTypeOptions = "nosniff";
                headers.XFrameOptions = "DENY";
                headers["Referrer-Policy"] = "no-referrer";

                // The development API reference (Scalar) runs scripts and the web app sets its own policy; every other
                // answer is data.
                if (!context.Request.Path.StartsWithSegments("/scalar", StringComparison.OrdinalIgnoreCase)
                    && string.IsNullOrEmpty(headers.ContentSecurityPolicy))
                {
                    headers.ContentSecurityPolicy = "default-src 'none'; frame-ancestors 'none'";
                }

                // The user's data never stays in a shared cache or the browser's (an answer that set its own policy keeps it).
                if (context.Request.Path.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase) && string.IsNullOrEmpty(headers.CacheControl))
                {
                    headers.CacheControl = "no-store";
                }

                return Task.CompletedTask;
            });
            await next(context);
        });
}
