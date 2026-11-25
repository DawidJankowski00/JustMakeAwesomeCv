using System.Security.Cryptography;

namespace Jmac.SharedKernel.Local;

/// <summary>
/// The 32-byte local client secret in <c>server/local-client.key</c>, protected for the current OS user (DPAPI
/// <c>CurrentUser</c> on Windows). The API creates it; the desktop app and the MCP server read it with the same rule.
/// </summary>
public static class LocalClientSecret
{
    public const int ByteLength = 32;

    /// <summary>Protects the raw secret for the current OS user before it is written.</summary>
    public static byte[] Protect(byte[] raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        return OperatingSystem.IsWindows() ? ProtectedData.Protect(raw, optionalEntropy: null, DataProtectionScope.CurrentUser) : raw;
    }

    /// <summary>Unprotects the stored bytes (throws <see cref="CryptographicException"/> for another user's or damaged data).</summary>
    public static byte[] Unprotect(byte[] stored)
    {
        ArgumentNullException.ThrowIfNull(stored);
        return OperatingSystem.IsWindows() ? ProtectedData.Unprotect(stored, optionalEntropy: null, DataProtectionScope.CurrentUser) : stored;
    }

    /// <summary>The secret as Base64 for <c>POST /local/token</c>, or null when the file is missing, unreadable or not a secret.</summary>
    public static string? TryReadBase64(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var raw = Unprotect(File.ReadAllBytes(path));
            return raw.Length == ByteLength ? Convert.ToBase64String(raw) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }
}
