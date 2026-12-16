using Jmac.Api.Auth;
using Jmac.Endpoints;
using Jmac.Infrastructure.Persistence;
using Jmac.Modules.Identity.Persistence;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Api.Local;

internal static class LocalIdentityExtensions
{
    private const string DataProtectionApplicationName = "JustMakeAwsomeCv.Local";

    public static IHostApplicationBuilder AddLocalIdentity(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);

        builder.Services.AddOptions<LocalOptions>()
            .Bind(builder.Configuration.GetSection(LocalOptions.SectionName));

        var localOptions = builder.Configuration.GetSection(LocalOptions.SectionName).Get<LocalOptions>() ?? new LocalOptions();

        // The database lives in the data folder unless configured otherwise.
        if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString(Jmac.Infrastructure.Persistence.PersistenceExtensions.ConnectionName)))
        {
            builder.Configuration[$"ConnectionStrings:{Jmac.Infrastructure.Persistence.PersistenceExtensions.ConnectionName}"] =
                $"Data Source={Path.Combine(localOptions.ServerDirectory, "jmac.db")}";
        }
        var keysDirectory = new DirectoryInfo(localOptions.KeysDirectory);
        keysDirectory.Create();

        var dataProtection = builder.Services.AddDataProtection()
            .SetApplicationName(DataProtectionApplicationName)
            .PersistKeysToFileSystem(keysDirectory);

        if (OperatingSystem.IsWindows())
        {
            dataProtection.ProtectKeysWithDpapi(protectToLocalMachine: false);
        }

        builder.Services.AddSingleton<LocalClientSecretStore>();
        builder.Services.AddSingleton<LocalTokenIssuer>();
        builder.Services.AddSingleton<LocalOneTimeStore>();
        builder.Services.AddSingleton<LocalClientStateStore>();
        builder.Services.AddSingleton<LocalIdentityInitializer>();

        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<LocalTokenIssuer, LocalClientStateStore, TimeProvider>((options, issuer, clientState, time) =>
            {
                options.Authority = null;
                var parameters = options.TokenValidationParameters;
                parameters.ValidateIssuer = true;
                parameters.ValidIssuer = LocalTokenIssuer.Issuer;
                parameters.ValidateAudience = true;
                parameters.ValidAudience = issuer.Audience;
                parameters.ValidateIssuerSigningKey = true;
                parameters.IssuerSigningKey = issuer.SigningKey;
                parameters.ValidateLifetime = true;
                parameters.NameClaimType = "name";
                parameters.LifetimeValidator = (notBefore, expires, _, validationParameters) =>
                {
                    var now = time.GetUtcNow().UtcDateTime;
                    var skew = validationParameters.ClockSkew;
                    if (notBefore.HasValue && notBefore.Value > now.Add(skew))
                    {
                        return false;
                    }

                    return expires.HasValue && expires.Value.Add(skew) >= now;
                };

                var previousOnTokenValidated = options.Events?.OnTokenValidated;
                options.Events ??= new JwtBearerEvents();
                options.Events.OnTokenValidated = async context =>
                {
                    if (previousOnTokenValidated is not null)
                    {
                        await previousOnTokenValidated(context);
                    }

                    var cid = context.Principal?.FindFirst(LocalTokenIssuer.ClientIdClaim)?.Value;
                    if (cid is null)
                    {
                        return;
                    }

                    if (!Guid.TryParse(cid, out var clientId) || !clientState.IsActive(clientId))
                    {
                        context.Fail("Local client token has been revoked or is unknown.");
                        return;
                    }

                    var now = time.GetUtcNow();
                    if (clientState.ShouldUpdateLastSeen(clientId, now))
                    {
                        var db = context.HttpContext.RequestServices.GetRequiredService<IdentityDbContext>();
                        await db.LocalClients
                            .Where(c => c.Id == clientId && c.RevokedAt == null)
                            .ExecuteUpdateWithNewVersionAsync(db, s => s.SetProperty(c => c.LastSeenAt, now), context.HttpContext.RequestAborted);
                    }
                };
            });

        return builder;
    }

    public static void MapLocalIdentityEndpoints(this RouteGroupBuilder api)
    {
        var local = api.MapGroup("/local").WithTags("Local");

        local.MapPost("/token", ExchangeTokenAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LocalNetwork.AttemptsPolicy)
            .WithName("ExchangeLocalToken")
            .WithSummary("Exchanges the local client secret for an owner access token.");

        local.MapLocalClientPairingEndpoints();
        local.MapLocalOwnerEndpoints();
        local.MapLocalExtensionEndpoints();
    }

    private static async Task<Results<Ok<LocalTokenResponse>, ProblemHttpResult>> ExchangeTokenAsync(
        LocalTokenRequest request,
        LocalClientSecretStore secretStore,
        LocalTokenIssuer issuer,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        if (request is null || !secretStore.VerifySecret(request.Secret))
        {
            return TypedResults.Problem(
                detail: "The local client secret is invalid.",
                statusCode: StatusCodes.Status401Unauthorized,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_local_secret" });
        }

        var owner = await db.Users
            .AsNoTracking()
            .Where(u => u.ExternalSubjectId == LocalTokenIssuer.OwnerSubject)
            .Select(u => new { u.DisplayName, u.Email })
            .FirstOrDefaultAsync(cancellationToken);

        var displayName = owner?.DisplayName ?? LocalIdentityInitializer.DefaultOwnerName();
        return TypedResults.Ok(issuer.IssueOwnerToken(displayName, owner?.Email));
    }
}
