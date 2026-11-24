using System.Globalization;
using System.Security.Cryptography;
using Jmac.Infrastructure.Files;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Storage;

/// <summary>
/// Persists a 32-byte HMAC signing key for <see cref="LocalStorageSigner"/> protected by ASP.NET Core
/// Data Protection, so signed URLs are derived from a host-protected secret rather than hard-coded config.
/// Unreadable keys (e.g. after restoring a backup on another Windows profile) are moved aside and regenerated.
/// </summary>
internal sealed partial class DataProtectionStorageSigningKey(
    IDataProtectionProvider dataProtection,
    IOptions<LocalStorageOptions> options,
    TimeProvider time,
    ILogger<DataProtectionStorageSigningKey> logger) : IStorageSigningKey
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
                var loaded = TryLoadExistingKey(protector, keyPath);
                if (loaded is not null)
                {
                    _key = loaded;
                    return _key;
                }

                var backupFile = MoveUnreadableAside(keyPath, time.GetUtcNow());
                LogUnreadableSigningKey(logger, backupFile);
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

                _key = TryLoadExistingKey(protector, keyPath) ?? raw;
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

    private static byte[]? TryLoadExistingKey(IDataProtector protector, string path)
    {
        try
        {
            var raw = protector.Unprotect(File.ReadAllBytes(path));
            return raw.Length == KeyLength ? raw : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    private static string MoveUnreadableAside(string filePath, DateTimeOffset utcNow)
    {
        var stamp = utcNow.UtcDateTime.ToString("yyyyMMddHHmmss", CultureInfo.InvariantCulture);
        var backupPath = $"{filePath}.unreadable-{stamp}Z";
        if (File.Exists(backupPath))
        {
            backupPath = $"{filePath}.unreadable-{stamp}Z-{Guid.NewGuid():N}";
        }

        File.Move(filePath, backupPath, overwrite: false);
        return Path.GetFileName(backupPath);
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Local storage signing key file could not be decrypted or had an invalid length; moved aside to {BackupFile} and generated a new key.")]
    private static partial void LogUnreadableSigningKey(ILogger logger, string backupFile);
}

/// <summary>
/// Resolves the base URI for signed local storage URLs from <c>Storage:BaseUrl</c> when configured,
/// then <c>Local:Port</c> (<c>http://127.0.0.1:&lt;port&gt;/</c>), then the current HTTP request (for test hosts),
/// falling back to <c>http://127.0.0.1:47820/</c>.
/// </summary>
internal sealed class HttpContextStorageBaseUrl(
    IHttpContextAccessor httpContextAccessor,
    IOptions<LocalStorageOptions> options,
    IConfiguration configuration) : IStorageBaseUrl
{
    private static readonly Uri DefaultBaseUri = new("http://127.0.0.1:47820/", UriKind.Absolute);

    public Uri GetBaseUri()
    {
        if (!string.IsNullOrWhiteSpace(options.Value.BaseUrl))
        {
            var configured = options.Value.BaseUrl.TrimEnd('/') + "/";
            return new Uri(configured, UriKind.Absolute);
        }

        if (int.TryParse(configuration["Local:Port"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port)
            && port is > 0 and <= 65535)
        {
            return new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{port}/"), UriKind.Absolute);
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
