using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Jmac.Infrastructure.Files;

/// <summary>Provides the persistent HMAC-SHA256 key used to sign local storage URLs.</summary>
public interface IStorageSigningKey
{
    byte[] GetKey();
}

/// <summary>Provides the base URL (scheme + host + path base) for signed local storage URLs.</summary>
public interface IStorageBaseUrl
{
    Uri GetBaseUri();
}

/// <summary>
/// Signs and verifies short-lived HMAC-SHA256 signatures for <c>/api/v1/storage/&lt;key&gt;</c> URLs.
/// Every signature binds the HTTP method, object key, content type (or download file name) and expiry.
/// </summary>
public sealed class LocalStorageSigner(IStorageSigningKey signingKey, TimeProvider time)
{
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private const int SignatureBytes = 32;

    public (long ExpiresUnix, string Signature) SignUpload(string key, string contentType)
    {
        var exp = time.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var sig = ComputeSignature("PUT", key, contentType, exp);
        return (exp, sig);
    }

    public (long ExpiresUnix, string Signature) SignDownload(string key, string fileName)
    {
        var exp = time.GetUtcNow().Add(Lifetime).ToUnixTimeSeconds();
        var sig = ComputeSignature("GET", key, fileName, exp);
        return (exp, sig);
    }

    public bool VerifyUpload(string key, string? contentType, long expiresUnix, string? signature)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return false;
        }

        return Verify("PUT", key, contentType, expiresUnix, signature);
    }

    public bool VerifyDownload(string key, string? fileName, long expiresUnix, string? signature)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            return false;
        }

        return Verify("GET", key, fileName, expiresUnix, signature);
    }

    private bool Verify(string method, string key, string bindingValue, long expiresUnix, string? signature)
    {
        if (string.IsNullOrWhiteSpace(signature))
        {
            return false;
        }

        var nowUnix = time.GetUtcNow().ToUnixTimeSeconds();
        if (expiresUnix < nowUnix)
        {
            return false;
        }

        Span<byte> provided = stackalloc byte[SignatureBytes];
        if (!Base64Url.TryDecodeFromChars(signature, provided, out var decodedLength)
            || decodedLength != SignatureBytes)
        {
            return false;
        }

        Span<byte> expected = stackalloc byte[SignatureBytes];
        ComputeHash(method, key, bindingValue, expiresUnix, expected);
        return CryptographicOperations.FixedTimeEquals(expected, provided);
    }

    private string ComputeSignature(string method, string key, string bindingValue, long expiresUnix)
    {
        Span<byte> hash = stackalloc byte[SignatureBytes];
        ComputeHash(method, key, bindingValue, expiresUnix, hash);
        return Base64Url.EncodeToString(hash);
    }

    private void ComputeHash(string method, string key, string bindingValue, long expiresUnix, Span<byte> destination)
    {
        var payload = string.Create(
            CultureInfo.InvariantCulture,
            $"{method}\n{key}\n{bindingValue}\n{expiresUnix}");
        var payloadBytes = Encoding.UTF8.GetBytes(payload);
        HMACSHA256.HashData(signingKey.GetKey(), payloadBytes, destination);
    }
}
