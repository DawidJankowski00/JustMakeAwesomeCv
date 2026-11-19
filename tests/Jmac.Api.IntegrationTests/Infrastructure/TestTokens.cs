using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>Issues signed JWTs for tests; the signing key is generated once per test run.</summary>
internal static class TestTokens
{
    public const string Issuer = "https://login.jmac.test/tenant/v2.0";
    public const string Audience = "api://jmac-tests";

    public static SymmetricSecurityKey SigningKey { get; } = new(RandomNumberGenerator.GetBytes(32));

    public static string For(string subject, string? name = null, string? email = null, string audience = Audience, params string[] scopes)
    {
        var claims = new List<Claim> { new("oid", subject), new("sub", subject) };
        if (name is not null)
        {
            claims.Add(new Claim("name", name));
        }

        if (email is not null)
        {
            claims.Add(new Claim("email", email));
        }

        if (scopes.Length > 0)
        {
            claims.Add(new Claim("scp", string.Join(' ', scopes)));
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = audience,
            Subject = new ClaimsIdentity(claims),
            Expires = DateTime.UtcNow.AddMinutes(10),
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        };

        return new JsonWebTokenHandler().CreateToken(descriptor);
    }
}
