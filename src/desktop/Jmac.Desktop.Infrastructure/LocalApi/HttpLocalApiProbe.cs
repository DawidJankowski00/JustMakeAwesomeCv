using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Jmac.Desktop.Infrastructure.Api;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>HTTP health and graceful-shutdown client for <see cref="LocalApiHost"/>.</summary>
internal sealed class HttpLocalApiProbe : ILocalApiProbe, IDisposable
{
    public const string VersionHeader = "X-Jmac-Version";
    private const int SecretByteLength = 32;

    private readonly HttpClient _http = new() { Timeout = TimeSpan.FromSeconds(3) };

    public async Task<LocalApiProbeResult> CheckLiveAsync(Uri baseAddress, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(new Uri(baseAddress, "/health/live"), cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                return new LocalApiProbeResult(false, null);
            }

            var version = response.Headers.TryGetValues(VersionHeader, out var values)
                ? values.FirstOrDefault()
                : null;
            return new LocalApiProbeResult(true, version);
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return new LocalApiProbeResult(false, null);
        }
    }

    public async Task<bool> IsReadyAsync(Uri baseAddress, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await _http.GetAsync(new Uri(baseAddress, "/health/ready"), cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }

    public async Task<bool> RequestShutdownAsync(Uri baseAddress, string dataDirectory, CancellationToken cancellationToken)
    {
        var secretBase64 = TryReadSecretBase64(Path.Combine(dataDirectory, "server", "local-client.key"));
        if (secretBase64 is null)
        {
            return false;
        }

        try
        {
            using var tokenResponse = await _http.PostAsJsonAsync(
                new Uri(baseAddress, "/api/v1/local/token"),
                new LocalTokenRequestDto(secretBase64),
                JmacApiJsonContext.Default.LocalTokenRequestDto,
                cancellationToken);
            if (!tokenResponse.IsSuccessStatusCode)
            {
                return false;
            }

            var token = await tokenResponse.Content.ReadFromJsonAsync(
                JmacApiJsonContext.Default.LocalTokenDto,
                cancellationToken);
            if (token is null || string.IsNullOrWhiteSpace(token.AccessToken))
            {
                return false;
            }

            using var shutdown = new HttpRequestMessage(HttpMethod.Post, new Uri(baseAddress, "/api/v1/local/shutdown"));
            shutdown.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token.AccessToken);
            using var response = await _http.SendAsync(shutdown, cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }

    public void Dispose() => _http.Dispose();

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
