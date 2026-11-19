using System.ComponentModel.DataAnnotations;
using System.Security.Claims;
using System.Security.Cryptography;
using Jmac.Endpoints;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Error = Jmac.SharedKernel.Results.Error;

namespace Jmac.Api.Auth;

public sealed record DevTokenRequest(string Email, string? Name);

public sealed record DevTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>
/// Issues access tokens for local development, so the signed-in app runs without an Entra External ID
/// tenant. The signing key is random per process (tokens stop working when the API restarts) and the
/// endpoint exists only in the Development environment.
/// </summary>
internal sealed class DevelopmentTokenIssuer(IOptions<AuthOptions> auth, TimeProvider time)
{
    public const string Issuer = "https://jmac.localhost/development";
    private static readonly TimeSpan Lifetime = TimeSpan.FromHours(8);

    public SymmetricSecurityKey SigningKey { get; } = new(RandomNumberGenerator.GetBytes(32));

    public DevTokenResponse Issue(string email, string? name)
    {
        var normalized = email.Trim().ToLowerInvariant();
        var subject = $"dev|{normalized}";
        var expiresAt = time.GetUtcNow().Add(Lifetime);
        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = auth.Value.Audience,
            Subject = new ClaimsIdentity(
            [
                new Claim("sub", subject),
                new Claim("oid", subject),
                new Claim("email", normalized),
                new Claim("name", string.IsNullOrWhiteSpace(name) ? normalized : name.Trim()),
            ]),
            IssuedAt = time.GetUtcNow().UtcDateTime,
            NotBefore = time.GetUtcNow().UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        };

        return new DevTokenResponse(new JsonWebTokenHandler().CreateToken(descriptor), expiresAt);
    }
}

internal static class DevelopmentSignIn
{
    /// <summary>Whether the development sign-in is on: Development environment and not switched off.</summary>
    public static bool IsEnabled(IHostApplicationBuilder builder) =>
        builder.Environment.IsDevelopment() && builder.Configuration.GetValue("Auth:DevelopmentSignIn", defaultValue: true);

    public static IServiceCollection AddDevelopmentSignIn(this IServiceCollection services)
    {
        services.AddSingleton<DevelopmentTokenIssuer>();

        // Development tokens are accepted next to the configured issuer (if any).
        services.AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
            .Configure<DevelopmentTokenIssuer>((options, issuer) =>
            {
                var parameters = options.TokenValidationParameters;
                parameters.ValidIssuers = [.. parameters.ValidIssuers ?? [], DevelopmentTokenIssuer.Issuer];
                parameters.IssuerSigningKeys = [.. parameters.IssuerSigningKeys ?? [], issuer.SigningKey];
            });
        return services;
    }

    public static void MapDevelopmentSignIn(this RouteGroupBuilder api) =>
        api.MapPost("/dev/token", (DevTokenRequest request, DevelopmentTokenIssuer issuer) =>
            // EmailAddressAttribute accepts null (that is [Required]'s job), so null and blanks are checked first.
            !string.IsNullOrWhiteSpace(request.Email) && request.Email.Length <= 254
                && new EmailAddressAttribute().IsValid(request.Email) && (request.Name?.Length ?? 0) <= 200
                ? Results.Ok(issuer.Issue(request.Email, request.Name))
                : Error.Validation("validation_failed", "A valid e-mail address is required.").ToProblem())
            .AllowAnonymous()
            .ExcludeFromDescription();
}
