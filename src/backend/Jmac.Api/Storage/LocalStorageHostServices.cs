using System.Security.Cryptography;
using Jmac.Infrastructure.Files;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Storage;

/// <summary>
/// Persists a 32-byte HMAC signing key for <see cref="LocalStorageSigner"/> protected by ASP.NET Core
/// Data Protection, so signed URLs are derived from a host-protected secret rather than hard-coded config.
/// </summary>
internal sealed class DataProtectionStorageSigningKey(
    IDataProtectionProvider dataProtection,
    IOptions<LocalStorageOptions> options) : IStorageSigningKey
{
    private const string ProtectorPurpose = "Jmac.LocalStorage.HmacKey.v1";
    private const int KeyLength = 32;

    private readonly Lock _gate = new();
    private byte[]? _key;

    public byte[] GetKey()
    {
        if (_key is { } cached)
        {
            return cached;
        }

        lock (_gate)
        {
            if (_key is { } existing)
            {
                return existing;
            }

            var keyPath = options.Value.ResolveSigningKeyPath();
            var directory = Path.GetDirectoryName(keyPath)!;
            Directory.CreateDirectory(directory);
            var protector = dataProtection.CreateProtector(ProtectorPurpose);

            if (File.Exists(keyPath))
            {
                _key = protector.Unprotect(File.ReadAllBytes(keyPath));
                return _key;
            }

            var raw = RandomNumberGenerator.GetBytes(KeyLength);
            var protectedBytes = protector.Protect(raw);
            var tempPath = Path.Combine(directory, $".{Path.GetFileName(keyPath)}.{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(tempPath, protectedBytes);
                File.Move(tempPath, keyPath, overwrite: false);
                _key = raw;
            }
            catch (IOException) when (File.Exists(keyPath))
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                _key = protector.Unprotect(File.ReadAllBytes(keyPath));
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    File.Delete(tempPath);
                }

                throw;
            }

            return _key;
        }
    }
}

/// <summary>
/// Resolves the base URI for signed local storage URLs from <c>Storage:BaseUrl</c> when configured,
/// otherwise from the current HTTP request (falling back to <c>http://127.0.0.1:47820/</c>).
/// </summary>
internal sealed class HttpContextStorageBaseUrl(
    IHttpContextAccessor httpContextAccessor,
    IOptions<LocalStorageOptions> options) : IStorageBaseUrl
{
    private static readonly Uri DefaultBaseUri = new("http://127.0.0.1:47820/", UriKind.Absolute);

    public Uri GetBaseUri()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.BaseUrl))
        {
            var configured = options.Value.BaseUrl.TrimEnd('/') + "/";
            return new Uri(configured, UriKind.Absolute);
        }

        var request = httpContextAccessor.HttpContext?.Request;
        if (request is not null && request.Host.HasValue)
        {
            var pathBase = request.PathBase.HasValue ? $"{request.PathBase.Value.TrimEnd('/')}/" : string.Empty;
            var uri = new Uri($"{request.Scheme}://{request.Host}{pathBase}", UriKind.Absolute);
            return uri.AbsoluteUri.EndsWith('/') ? uri : new Uri($"{uri.AbsoluteUri}/", UriKind.Absolute);
        }

        return DefaultBaseUri;
    }
}
