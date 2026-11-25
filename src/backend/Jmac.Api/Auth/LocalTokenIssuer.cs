using System.Security.Claims;
using System.Security.Cryptography;
using Jmac.Api.Local;
using Jmac.Modules.Identity.Domain;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace Jmac.Api.Auth;

public sealed record LocalTokenRequest(string Secret);

public sealed record LocalTokenResponse(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record LocalClientTokenResponse(string AccessToken, DateTimeOffset ExpiresAt, Guid ClientId);

/// <summary>
/// Issues access tokens for the local edition signed with a persistent HMAC-SHA256 key stored under
/// <c>server/token-signing.key</c> and protected by the Data Protection key ring in <c>server/keys</c>.
/// Tokens remain valid across API restarts.
/// </summary>
internal sealed partial class LocalTokenIssuer
{
    public const string Issuer = "http://127.0.0.1/local";
    public const string DefaultAudience = "api://jmac-local";
    public const string OwnerSubject = "local|owner";
    public const string ClientIdClaim = "cid";
    public const string ClientKindClaim = "client_kind";
    public static readonly TimeSpan OwnerTokenLifetime = TimeSpan.FromHours(12);
    public static readonly TimeSpan BrowserTokenLifetime = TimeSpan.FromDays(30);
    public static readonly TimeSpan ExtensionTokenLifetime = TimeSpan.FromDays(365);

    private const string KeyProtectorPurpose = "Jmac.Local.TokenSigningKey.v1";
    private const int SigningKeyByteLength = 32;

    private readonly TimeProvider _time;

    public LocalTokenIssuer(
        IDataProtectionProvider dataProtection,
        IOptions<LocalOptions> localOptions,
        IOptions<AuthOptions> authOptions,
        TimeProvider time,
        ILogger<LocalTokenIssuer> logger)
    {
        _time = time;
        var configuredAudience = authOptions.Value.Audience;
        Audience = string.IsNullOrWhiteSpace(configuredAudience) ? DefaultAudience : configuredAudience;
        SigningKey = new SymmetricSecurityKey(LoadOrCreateSigningKey(dataProtection, localOptions.Value, time, logger));
    }

    public string Audience { get; }

    public SymmetricSecurityKey SigningKey { get; }

    public LocalTokenResponse IssueOwnerToken(string displayName, string? email)
    {
        var (accessToken, expiresAt) = IssueToken(displayName, email, OwnerTokenLifetime, clientClaims: null);
        return new LocalTokenResponse(accessToken, expiresAt);
    }

    public LocalClientTokenResponse IssueClientToken(Guid clientId, LocalClientKind kind, string displayName, string? email)
    {
        var lifetime = kind switch
        {
            LocalClientKind.Browser => BrowserTokenLifetime,
            LocalClientKind.Extension => ExtensionTokenLifetime,
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, "Unsupported local client kind."),
        };

        var extraClaims = new Claim[]
        {
            new(ClientIdClaim, clientId.ToString("D")),
            new(ClientKindClaim, kind.ToString().ToLowerInvariant()),
        };

        var (accessToken, expiresAt) = IssueToken(displayName, email, lifetime, extraClaims);
        return new LocalClientTokenResponse(accessToken, expiresAt, clientId);
    }

    private (string AccessToken, DateTimeOffset ExpiresAt) IssueToken(
        string displayName,
        string? email,
        TimeSpan lifetime,
        IReadOnlyList<Claim>? clientClaims)
    {
        var now = _time.GetUtcNow();
        var expiresAt = now.Add(lifetime);
        var claims = new List<Claim>
        {
            new("sub", OwnerSubject),
            new("oid", OwnerSubject),
            new("name", displayName),
        };
        if (!string.IsNullOrWhiteSpace(email))
        {
            claims.Add(new Claim("email", email.Trim()));
        }

        if (clientClaims is not null)
        {
            claims.AddRange(clientClaims);
        }

        var descriptor = new SecurityTokenDescriptor
        {
            Issuer = Issuer,
            Audience = Audience,
            Subject = new ClaimsIdentity(claims),
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = expiresAt.UtcDateTime,
            SigningCredentials = new SigningCredentials(SigningKey, SecurityAlgorithms.HmacSha256),
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expiresAt);
    }

    private static byte[] LoadOrCreateSigningKey(
        IDataProtectionProvider dataProtection,
        LocalOptions options,
        TimeProvider time,
        ILogger<LocalTokenIssuer> logger)
    {
        Directory.CreateDirectory(options.KeysDirectory);
        var protector = dataProtection.CreateProtector(KeyProtectorPurpose);

        using var fileLock = LocalFileLock.Acquire(options.KeyInitLockPath);
        if (File.Exists(options.TokenSigningKeyPath))
        {
            var existing = TryLoadExistingKey(protector, options.TokenSigningKeyPath);
            if (existing is not null)
            {
                return existing;
            }

            var backupFile = LocalClientSecretStore.MoveUnreadableAside(options.TokenSigningKeyPath, time.GetUtcNow());
            LogUnreadableSigningKey(logger, backupFile);
        }

        var rawKey = RandomNumberGenerator.GetBytes(SigningKeyByteLength);
        var protectedKey = protector.Protect(rawKey);
        LocalClientSecretStore.WriteAtomically(options.TokenSigningKeyPath, protectedKey);
        return rawKey;
    }

    private static byte[]? TryLoadExistingKey(IDataProtector protector, string path)
    {
        try
        {
            var raw = protector.Unprotect(File.ReadAllBytes(path));
            return raw.Length == SigningKeyByteLength ? raw : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Local token signing key file could not be decrypted or had an invalid length; moved aside to {BackupFile} and generated a new key.")]
    private static partial void LogUnreadableSigningKey(ILogger logger, string backupFile);
}
