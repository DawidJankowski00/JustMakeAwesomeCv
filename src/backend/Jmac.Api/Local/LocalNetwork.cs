using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Reflection;
using System.Threading.RateLimiting;
using Jmac.Api.Auth;
using Jmac.Endpoints;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Cors.Infrastructure;
using Microsoft.AspNetCore.HostFiltering;
using Microsoft.AspNetCore.RateLimiting;

namespace Jmac.Api.Local;

/// <summary>
/// Origins (besides the API's own) whose requests the local API accepts: the browser extensions paired with this
/// computer. Empty until pairing exists; every other origin is refused before routing.
/// </summary>
public interface ILocalOriginRegistry
{
    bool IsAllowed(string origin);
}

/// <summary>In-memory registry of allowed origins (pairing adds and persists them).</summary>
internal sealed class LocalOriginRegistry : ILocalOriginRegistry
{
    private const string ChromeExtensionPrefix = "chrome-extension://";
    private const int ChromeExtensionIdLength = 32;

    private readonly ConcurrentDictionary<string, byte> _origins = new(StringComparer.OrdinalIgnoreCase);

    public void Allow(string origin) => _origins[origin.Trim().TrimEnd('/')] = 0;

    public void Remove(string origin) => _origins.TryRemove(origin.Trim().TrimEnd('/'), out _);

    public void Clear() => _origins.Clear();

    public void ReplaceAll(IEnumerable<string> origins)
    {
        _origins.Clear();
        foreach (var origin in origins.Where(o => !string.IsNullOrWhiteSpace(o)))
        {
            Allow(origin);
        }
    }

    public bool IsAllowed(string origin) => _origins.ContainsKey(origin.Trim().TrimEnd('/'));

    public static bool IsValidExtensionOrigin(string? origin) => TryNormalizeExtensionOrigin(origin, out _);

    public static bool TryNormalizeExtensionOrigin(string? origin, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(origin))
        {
            return false;
        }

        var trimmed = origin.Trim().TrimEnd('/');
        if (!trimmed.StartsWith(ChromeExtensionPrefix, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        var id = trimmed[ChromeExtensionPrefix.Length..];
        if (id.Length != ChromeExtensionIdLength || id.Any(ch => ch is < 'a' or > 'p'))
        {
            return false;
        }

        normalized = ChromeExtensionPrefix + id;
        return true;
    }
}

/// <summary>
/// The local edition's network surface: Kestrel on 127.0.0.1 only, requests only
/// for the host names 127.0.0.1 and localhost (DNS rebinding), cross-origin requests only from registered origins,
/// a limit on the anonymous sign-in endpoints, a shutdown endpoint for the desktop app and the version in the
/// liveness answer.
/// </summary>
internal static partial class LocalNetwork
{
    public const int DefaultPort = 47820;
    public const string PortKey = "Local:Port";

    /// <summary>Exit code when the configured port is used by another program (the desktop app tells the user).</summary>
    public const int PortInUseExitCode = 3;

    /// <summary>Rate limit of the anonymous local endpoints (token exchange, later pairing).</summary>
    public const string AttemptsPolicy = "local-attempts";
    public const int AttemptsPerWindow = 5;
    public static readonly TimeSpan AttemptsWindow = TimeSpan.FromMinutes(5);

    public const string VersionHeader = "X-Jmac-Version";
    public const string OwnerOnlyPolicy = "local-owner";
    public const string PairingCorsPolicy = "local-pairing";
    public const string PairingPath = "/api/v1/local/pair";

    public static readonly string[] AllowedHosts = ["127.0.0.1", "localhost"];

    public static int GetPort(IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var port = configuration.GetValue(PortKey, DefaultPort);
        return port is > 0 and <= IPEndPoint.MaxPort
            ? port
            : throw new InvalidOperationException($"{PortKey} must be a TCP port between 1 and {IPEndPoint.MaxPort}, not {port}.");
    }

    public static WebApplicationBuilder AddLocalNetwork(this WebApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var port = GetPort(builder.Configuration);

        // The port in use is the configured one or the default: write it back, so everything that builds links to the
        // API (signed file links) uses the address the API listens on, never the caller's Host header.
        builder.Configuration[PortKey] = port.ToString(CultureInfo.InvariantCulture);

        // Loopback only: nothing on the network can reach the API, whatever ASPNETCORE_URLS says.
        builder.WebHost.ConfigureKestrel(kestrel => kestrel.Listen(IPAddress.Loopback, port));

        // Host header allowlist (the framework's host filtering, applied first in the pipeline): a web page that
        // points its own domain at 127.0.0.1 (DNS rebinding) is refused with 400.
        builder.Services.PostConfigure<HostFilteringOptions>(options =>
        {
            options.AllowedHosts = AllowedHosts;
            options.AllowEmptyHosts = false;
            options.IncludeFailureMessage = false;
        });

        builder.Services.AddSingleton<LocalOriginRegistry>();
        builder.Services.AddSingleton<ILocalOriginRegistry>(services => services.GetRequiredService<LocalOriginRegistry>());

        // CORS only for registered origins (the API's own pages are same-origin and need none). After every other
        // configuration, so the cloud API's origin list can never apply here.
        builder.Services.AddOptions<CorsOptions>().PostConfigure<ILocalOriginRegistry>((options, registry) =>
        {
            options.AddDefaultPolicy(policy => policy
                .SetIsOriginAllowed(registry.IsAllowed)
                .AllowAnyMethod()
                .WithHeaders("Authorization", "Content-Type", "If-Match", "Idempotency-Key")
                .WithExposedHeaders("ETag", "Location", "Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromHours(1)));

            // An unpaired browser extension needs to reach only the pairing endpoint before its origin is registered.
            options.AddPolicy(PairingCorsPolicy, policy => policy
                .SetIsOriginAllowed(LocalOriginRegistry.IsValidExtensionOrigin)
                .WithMethods("POST")
                .WithHeaders("Content-Type")
                .WithExposedHeaders("Retry-After")
                .SetPreflightMaxAge(TimeSpan.FromMinutes(10)));
        });

        builder.Services.AddRateLimiter(limiter => limiter.AddPolicy<string, LocalAttemptsPolicy>(AttemptsPolicy));

        builder.Services.AddAuthorizationBuilder().AddPolicy(OwnerOnlyPolicy, policy => policy
            .RequireAuthenticatedUser()
            .RequireClaim("sub", LocalTokenIssuer.OwnerSubject)
            .RequireAssertion(context => !context.User.HasClaim(c => c.Type == LocalTokenIssuer.ClientIdClaim)));

        return builder;
    }

    /// <summary>Refuses requests from foreign origins (before routing) and adds the version to the liveness answer.</summary>
    public static WebApplication UseLocalNetwork(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var version = Version;
        app.Use(async (context, next) =>
        {
            if (context.Request.Headers.Origin is { Count: > 0 } origins)
            {
                var origin = origins.ToString();
                var self = $"{context.Request.Scheme}://{context.Request.Host}";
                var registry = context.RequestServices.GetRequiredService<ILocalOriginRegistry>();
                var pairingExtensionOrigin = context.Request.Path.Equals(PairingPath, StringComparison.OrdinalIgnoreCase)
                    && LocalOriginRegistry.IsValidExtensionOrigin(origin);
                if (!string.Equals(origin, self, StringComparison.OrdinalIgnoreCase)
                    && !registry.IsAllowed(origin)
                    && !pairingExtensionOrigin)
                {
                    await TypedResults.Problem(
                        detail: "Requests from this origin are not accepted.",
                        statusCode: StatusCodes.Status403Forbidden,
                        extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "origin_not_allowed" })
                        .ExecuteAsync(context);
                    return;
                }
            }

            if (context.Request.Path.StartsWithSegments("/health", StringComparison.OrdinalIgnoreCase))
            {
                context.Response.Headers[VersionHeader] = version;
            }

            await next(context);
        });
        return app;
    }

    public static void MapLocalNetworkEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        api.MapPost("/local/shutdown", (IHostApplicationLifetime lifetime, HttpContext context) =>
            {
                // Stop after the answer has been sent, so the desktop app sees it.
                context.Response.OnCompleted(() =>
                {
                    lifetime.StopApplication();
                    return Task.CompletedTask;
                });
                return TypedResults.Accepted((string?)null);
            })
            .RequireAuthorization(OwnerOnlyPolicy)
            .WithTags("Local")
            .WithName("ShutDownLocalApi")
            .ExcludeFromDescription();
    }

    /// <summary>Starts the host; a taken port ends the process with <see cref="PortInUseExitCode"/> and one clear line.</summary>
    public static async Task RunLocalAsync(this WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        // Like RunAsync: the host (and every disposable singleton) is disposed on every way out.
        try
        {
            try
            {
                await app.StartAsync();
            }
            catch (IOException exception) when (exception.InnerException is AddressInUseException)
            {
                var port = GetPort(app.Configuration);
                LogPortInUse(app.Logger, port, PortKey);
                Environment.ExitCode = PortInUseExitCode;
                return;
            }

            await app.WaitForShutdownAsync();
        }
        finally
        {
            await app.DisposeAsync();
        }
    }

    private static string Version =>
        typeof(LocalNetwork).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
        ?? typeof(LocalNetwork).Assembly.GetName().Version?.ToString()
        ?? "unknown";

    [LoggerMessage(
        Level = LogLevel.Critical,
        Message = "Port {Port} on 127.0.0.1 is already used by another program. Close that program or choose another port ({PortKey}).")]
    private static partial void LogPortInUse(ILogger logger, int port, string portKey);

    /// <summary>
    /// At most <see cref="AttemptsPerWindow"/> requests per <see cref="AttemptsWindow"/> per endpoint and caller address
    /// (secrets and codes cannot be guessed by trying).
    /// </summary>
    private sealed class LocalAttemptsPolicy : IRateLimiterPolicy<string>
    {
        public Func<OnRejectedContext, CancellationToken, ValueTask>? OnRejected { get; } = async (rejected, cancellationToken) =>
        {
            var response = rejected.HttpContext.Response;
            var seconds = rejected.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter)
                ? Math.Max(1, (int)Math.Ceiling(retryAfter.TotalSeconds))
                : (int)AttemptsWindow.TotalSeconds;
            response.Headers.RetryAfter = seconds.ToString(CultureInfo.InvariantCulture);
            await TypedResults.Problem(
                detail: "Too many attempts; try again later.",
                statusCode: StatusCodes.Status429TooManyRequests,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "too_many_attempts", ["retryAfter"] = seconds })
                .ExecuteAsync(rejected.HttpContext);
        };

        public RateLimitPartition<string> GetPartition(HttpContext httpContext)
        {
            var endpoint = httpContext.GetEndpoint()?.DisplayName ?? httpContext.Request.Path.Value ?? string.Empty;
            var caller = httpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
            return RateLimitPartition.GetFixedWindowLimiter(
                $"{endpoint}|{caller}",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = AttemptsPerWindow,
                    Window = AttemptsWindow,
                    QueueLimit = 0,
                });
        }
    }
}
