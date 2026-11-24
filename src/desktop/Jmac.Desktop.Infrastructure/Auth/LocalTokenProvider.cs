using System.Net;
using System.Security.Cryptography;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Refit;

namespace Jmac.Desktop.Infrastructure.Auth;

/// <summary>
/// Exchanges the protected local client secret (<c>server/local-client.key</c>, DPAPI <c>CurrentUser</c> on Windows)
/// for a 12-hour access token from <c>POST /api/v1/local/token</c> and caches it until shortly before expiry.
/// Shared by the desktop app and the local MCP server.
/// </summary>
internal sealed class LocalTokenProvider(DesktopOptions options, IHttpClientFactory http, TimeProvider time) : IDisposable
{
    public const string OwnerSubject = "local|owner";
    public const int SecretByteLength = 32;

    public static readonly Account LocalAccount = new(null, OwnerSubject, SignInMethod.Local);

    private readonly SemaphoreSlim _lock = new(1, 1);
    private LocalTokenDto? _token;

    public string ClientKeyPath => Path.Combine(options.DataDirectory, "server", "local-client.key");

    public bool HasClientKey => File.Exists(ClientKeyPath);

    public void Clear() => Volatile.Write(ref _token, null);

    /// <summary>
    /// Drops the cached token if it still matches <paramref name="rejectedToken"/> (e.g. after the local API
    /// rotated its signing key and answered 401), without wiping a newer token already refreshed by another caller.
    /// </summary>
    public void Invalidate(string rejectedToken)
    {
        var current = Volatile.Read(ref _token);
        if (current is not null && string.Equals(current.AccessToken, rejectedToken, StringComparison.Ordinal))
        {
            Interlocked.CompareExchange(ref _token, null, current);
        }
    }

    public void Dispose() => _lock.Dispose();

    /// <summary>
    /// Returns a cached or newly exchanged local access token, or null when the local secret is missing,
    /// unreadable or refused by the API.
    /// </summary>
    /// <exception cref="ApiUnavailableException">The local API could not be reached.</exception>
    public async Task<string?> AcquireTokenAsync(CancellationToken cancellationToken)
    {
        var cached = Volatile.Read(ref _token);
        if (IsFresh(cached))
        {
            return cached!.AccessToken;
        }

        await _lock.WaitAsync(cancellationToken);
        try
        {
            cached = Volatile.Read(ref _token);
            if (IsFresh(cached))
            {
                return cached!.AccessToken;
            }

            var secretBase64 = TryReadSecretBase64(ClientKeyPath);
            if (secretBase64 is null)
            {
                Volatile.Write(ref _token, null);
                return null;
            }

            var api = RestService.ForGenerated<ILocalSignInApi>(http.CreateClient(AuthService.AnonymousClient), JmacApiSettings.Refit);
            try
            {
                var acquired = await api.GetTokenAsync(new LocalTokenRequestDto(secretBase64), cancellationToken);
                Volatile.Write(ref _token, acquired);
                return acquired.AccessToken;
            }
            catch (ApiException refused) when (refused.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.NotFound)
            {
                Volatile.Write(ref _token, null);
                return null;
            }
            catch (Exception unavailable) when (unavailable is ApiException or ApiRequestException or HttpRequestException or TimeoutRejectedException or BrokenCircuitException
                || (unavailable is TaskCanceledException && !cancellationToken.IsCancellationRequested))
            {
                throw new ApiUnavailableException("The local API could not be reached.", unavailable);
            }
        }
        finally
        {
            _lock.Release();
        }
    }

    private bool IsFresh(LocalTokenDto? token) =>
        token is not null && token.ExpiresAt > time.GetUtcNow().AddMinutes(1);

    private static string? TryReadSecretBase64(string path)
    {
        try
        {
            if (!File.Exists(path))
            {
                return null;
            }

            var stored = File.ReadAllBytes(path);
            var raw = OperatingSystem.IsWindows()
                ? ProtectedData.Unprotect(stored, optionalEntropy: null, DataProtectionScope.CurrentUser)
                : stored;
            return raw.Length == SecretByteLength ? Convert.ToBase64String(raw) : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
    }
}
