using Jmac.Api.Auth;
using Jmac.Endpoints;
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
        builder.Services.AddSingleton<LocalIdentityInitializer>();

        builder.Services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<LocalTokenIssuer>((options, issuer) =>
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
