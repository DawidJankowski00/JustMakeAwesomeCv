using Microsoft.Extensions.FileProviders;
using Microsoft.Net.Http.Headers;

namespace Jmac.Api.WebApp;

/// <summary>
/// Serves the built web app (React SPA) from the API's own origin in the local edition: its files from a folder
/// (<c>WebApp:RootPath</c>, default <c>wwwroot</c> next to the API) and <c>index.html</c> for every other page address.
/// Off when the folder has no <c>index.html</c>, so the cloud API (whose web app is hosted elsewhere) is unchanged.
/// </summary>
public static class WebAppHosting
{
    public const string RootPathKey = "WebApp:RootPath";

    /// <summary>
    /// The web app's content security policy: everything from its own origin (the API included), inline styles for
    /// the CV templates, data and blob images and frames for the CV preview and PDF/image previews, and fonts the build
    /// inlines as data addresses.
    /// </summary>
    public const string ContentSecurityPolicy =
        "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data: blob:; font-src 'self' data:; " +
        "frame-src 'self' blob:; connect-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";

    /// <summary>Hashed build output (Vite's <c>assets</c> folder) never changes under its name.</summary>
    public const string ImmutableCacheControl = "public, max-age=31536000, immutable";

    /// <summary>Everything else (index.html, the service worker, the manifest, icons) is checked again every time.</summary>
    public const string RevalidateCacheControl = "no-cache";

    /// <summary>Address prefixes that belong to the API and never fall back to the web app.</summary>
    private static readonly string[] ReservedPrefixes = ["/api", "/health", "/storage", "/local", "/openapi", "/scalar"];

    /// <summary>Adds the web app's static files when the configured folder holds a built web app.</summary>
    public static WebApplication UseWebApp(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (FindRoot(app) is not { } root)
        {
            return app;
        }

        app.UseStaticFiles(new StaticFileOptions
        {
            FileProvider = new PhysicalFileProvider(root),
            OnPrepareResponse = context => ApplyHeaders(context.Context.Response, context.Context.Request.Path),
        });
        return app;
    }

    /// <summary>
    /// Answers page addresses (deep links) with the web app's <c>index.html</c>. Not an endpoint: a fallback endpoint takes
    /// part in the matching, and won over an endpoint with an optional body when the request had none.
    /// </summary>
    public static WebApplication UseWebAppPages(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        if (FindRoot(app) is not { } root)
        {
            return app;
        }

        var index = Path.Combine(root, "index.html");
        app.Use((context, next) =>
        {
            // What the API knows is the API's, and so is everything under its prefixes; a missing file is not a page.
            var page = context.GetEndpoint() is null
                && (HttpMethods.IsGet(context.Request.Method) || HttpMethods.IsHead(context.Request.Method))
                && !IsReserved(context.Request.Path)
                && !Path.HasExtension(context.Request.Path.Value);
            if (!page)
            {
                return next(context);
            }

            ApplyHeaders(context.Response, "/index.html");
            return Results.File(index, "text/html; charset=utf-8").ExecuteAsync(context);
        });
        return app;
    }

    private static string? FindRoot(WebApplication app)
    {
        var configured = app.Configuration[RootPathKey];
        var root = Path.GetFullPath(string.IsNullOrWhiteSpace(configured) ? "wwwroot" : configured, app.Environment.ContentRootPath);
        return File.Exists(Path.Combine(root, "index.html")) ? root : null;
    }

    private static bool IsReserved(PathString path) =>
        ReservedPrefixes.Any(prefix => path.StartsWithSegments(prefix, StringComparison.OrdinalIgnoreCase));

    private static void ApplyHeaders(HttpResponse response, PathString path)
    {
        response.Headers[HeaderNames.ContentSecurityPolicy] = ContentSecurityPolicy;
        response.Headers.CacheControl = path.StartsWithSegments("/assets", StringComparison.OrdinalIgnoreCase)
            ? ImmutableCacheControl
            : RevalidateCacheControl;
    }
}
