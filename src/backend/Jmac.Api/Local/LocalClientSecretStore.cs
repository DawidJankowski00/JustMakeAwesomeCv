using System.Globalization;
using System.Security.Cryptography;
using Microsoft.Extensions.Options;

namespace Jmac.Api.Local;

/// <summary>
/// Manages the 32-byte local client secret stored in <c>server/local-client.key</c> (DPAPI CurrentUser on Windows)
/// that the desktop app and MCP server exchange for local access tokens.
/// </summary>
internal sealed partial class LocalClientSecretStore(
    IOptions<LocalOptions> options,
    TimeProvider time,
    ILogger<LocalClientSecretStore> logger)
{
    public const int SecretByteLength = 32;

    private readonly LocalOptions _options = options.Value;
    private readonly Lock _gate = new();
    private byte[]? _cachedSecret;

    /// <summary>Ensures <c>server/local-client.key</c> exists on disk and loads it into memory.</summary>
    public void EnsureCreated() => _ = GetOrCreateSecret();

    /// <summary>Compares <paramref name="candidateBase64"/> against the local secret in constant time.</summary>
    public bool VerifySecret(string? candidateBase64)
    {
        if (string.IsNullOrWhiteSpace(candidateBase64))
        {
            return false;
        }

        Span<byte> decoded = stackalloc byte[SecretByteLength];
        if (!Convert.TryFromBase64String(candidateBase64, decoded, out var bytesWritten)
            || bytesWritten != SecretByteLength)
        {
            return false;
        }

        var expected = GetOrCreateSecret();
        return CryptographicOperations.FixedTimeEquals(expected, decoded);
    }

    internal static byte[] UnprotectBytes(byte[] stored)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectedData.Unprotect(stored, optionalEntropy: null, DataProtectionScope.CurrentUser);
        }

        return stored;
    }

    internal static byte[] ProtectBytes(byte[] raw)
    {
        if (OperatingSystem.IsWindows())
        {
            return ProtectedData.Protect(raw, optionalEntropy: null, DataProtectionScope.CurrentUser);
        }

        return raw;
    }

    internal static string MoveUnreadableAside(string filePath, DateTimeOffset utcNow)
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

    private byte[] GetOrCreateSecret()
    {
        if (_cachedSecret is { } cached)
        {
            return cached;
        }

        lock (_gate)
        {
            if (_cachedSecret is { } existing)
            {
                return existing;
            }

            Directory.CreateDirectory(_options.ServerDirectory);
            using var fileLock = LocalFileLock.Acquire(_options.KeyInitLockPath);

            byte[]? secret = null;
            if (File.Exists(_options.ClientKeyPath))
            {
                secret = TryLoadExistingSecret(_options.ClientKeyPath);
                if (secret is null)
                {
                    var backupFile = MoveUnreadableAside(_options.ClientKeyPath, time.GetUtcNow());
                    LogUnreadableClientKey(logger, backupFile);
                }
            }

            if (secret is null)
            {
                secret = RandomNumberGenerator.GetBytes(SecretByteLength);
                var protectedBytes = ProtectBytes(secret);
                WriteAtomically(_options.ClientKeyPath, protectedBytes);
            }

            _cachedSecret = secret;
            return secret;
        }
    }

    private static byte[]? TryLoadExistingSecret(string path)
    {
        try
        {
            var raw = UnprotectBytes(File.ReadAllBytes(path));
            return raw.Length == SecretByteLength ? raw : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    internal static void WriteAtomically(string targetPath, byte[] content)
    {
        var directory = Path.GetDirectoryName(targetPath)!;
        Directory.CreateDirectory(directory);
        var tempPath = Path.Combine(directory, $".{Path.GetFileName(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllBytes(tempPath, content);
            if (!OperatingSystem.IsWindows())
            {
                File.SetUnixFileMode(tempPath, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            }

            File.Move(tempPath, targetPath, overwrite: false);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                File.Delete(tempPath);
            }

            throw;
        }
    }

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Local client key file could not be decrypted or had an invalid length; moved aside to {BackupFile} and generated a new key.")]
    private static partial void LogUnreadableClientKey(ILogger logger, string backupFile);
}

/// <summary>Short-lived cross-process file lock used to serialize first-start key generation.</summary>
internal sealed class LocalFileLock : IDisposable
{
    private readonly FileStream _stream;

    private LocalFileLock(FileStream stream) => _stream = stream;

    public static LocalFileLock Acquire(string lockPath)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(lockPath)!);
        var deadline = Environment.TickCount64 + 10_000;
        while (true)
        {
            try
            {
                var stream = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                return new LocalFileLock(stream);
            }
            catch (IOException) when (Environment.TickCount64 < deadline)
            {
                Thread.Sleep(25);
            }
        }
    }

    public void Dispose() => _stream.Dispose();
}
