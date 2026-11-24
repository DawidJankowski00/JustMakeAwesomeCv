using System.Net;
using System.Net.Http.Headers;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Auth;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

/// <summary>The API's <c>GET /me</c> answer (the fields the app uses).</summary>
public sealed record MeDto(Guid Id, string? Email, string? DisplayName, string PreferredLanguage, int AiDailyRequestQuota);

public sealed record DevTokenRequestDto(string Email, string? Name);

public sealed record DevTokenDto(string AccessToken, DateTimeOffset ExpiresAt);

public sealed record LocalTokenRequestDto(string Secret);

public sealed record UpdateOwnerDto(string DisplayName, string? Email, string PreferredLanguage);

public sealed record LocalTokenDto(string AccessToken, DateTimeOffset ExpiresAt);

/// <summary>The API for a signed-in user (the access token is added by <see cref="AccessTokenHandler"/>).</summary>
public interface IJmacApi
{
    [Get("/api/v1/me")]
    Task<MeDto> GetMeAsync(CancellationToken cancellationToken);

    [Put("/api/v1/local/owner")]
    Task UpdateOwnerAsync([Body] UpdateOwnerDto request, CancellationToken cancellationToken);
}

/// <summary>The local API's development sign-in (Development environment only), called without a token.</summary>
public interface IDevelopmentSignInApi
{
    [Post("/api/v1/dev/token")]
    Task<DevTokenDto> GetTokenAsync([Body] DevTokenRequestDto request, CancellationToken cancellationToken);
}

/// <summary>The local edition's token exchange (<c>Local</c> environment), called with the local client secret.</summary>
public interface ILocalSignInApi
{
    [Post("/api/v1/local/token")]
    Task<LocalTokenDto> GetTokenAsync([Body] LocalTokenRequestDto request, CancellationToken cancellationToken);
}

/// <summary>The API address in use; set at start-up from the user's settings, before the first call.</summary>
public sealed class ApiEndpoint(Uri baseUrl)
{
    public Uri BaseUrl { get; set; } = baseUrl;
}

/// <summary>Adds the signed-in user's access token to API requests.</summary>
internal sealed class AccessTokenHandler(IAuthService auth) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        var token = await auth.GetAccessTokenAsync(cancellationToken);
        if (token is not null)
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        }

        var canRetryLocal = token is not null
            && auth.Current?.Method == SignInMethod.Local
            && auth is AuthService;
        if (canRetryLocal && request.Content is not null)
        {
            await request.Content.LoadIntoBufferAsync(cancellationToken);
        }

        var response = await base.SendAsync(request, cancellationToken);

        // When the local API rotates its signing key, a cached local token gets 401 even though the
        // client secret on disk is still valid: invalidate the rejected token and retry once.
        if (canRetryLocal && response.StatusCode == HttpStatusCode.Unauthorized)
        {
            ((AuthService)auth).InvalidateLocalToken(token!);
            var refreshed = await auth.GetAccessTokenAsync(cancellationToken);
            if (refreshed is not null && !string.Equals(refreshed, token, StringComparison.Ordinal))
            {
                response.Dispose();
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", refreshed);
                return await base.SendAsync(request, cancellationToken);
            }
        }

        return response;
    }
}

/// <summary>Reads the user from the API and turns transport failures into the app's two cases.</summary>
internal sealed class UserClient(IJmacApi api) : IUserClient
{
    public async Task<CurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken)
    {
        try
        {
            var me = await api.GetMeAsync(cancellationToken);
            return new CurrentUser(me.Id, me.Email, me.DisplayName, me.PreferredLanguage, me.AiDailyRequestQuota);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task UpdateOwnerAsync(OwnerProfile profile, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(profile);
        try
        {
            await api.UpdateOwnerAsync(new UpdateOwnerDto(profile.DisplayName, profile.Email, profile.PreferredLanguage), cancellationToken);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}

/// <summary>How API call failures map to what the user sees.</summary>
internal static class ApiFailures
{
    /// <summary>The API's problem code for a retry that arrived while the first attempt was still running.</summary>
    public const string RequestInProgress = "idempotency_request_in_progress";

    /// <summary>
    /// Unauthorized → session expired; a server error (5xx), a timeout or rate limit (408, 429: try again
    /// later), no network (Refit wraps transport errors in ApiRequestException) or an open circuit →
    /// unavailable, and so is an earlier attempt with the same idempotency key still being processed (409
    /// <c>idempotency_request_in_progress</c>); any other refusal (4xx) → rejected, with the API's problem code.
    /// Every answer of the API becomes one of the app's cases, and nothing that may succeed later counts as
    /// refused.
    /// </summary>
    public static Exception? Classify(Exception failure, CancellationToken cancellationToken) => failure switch
    {
        ApiException { StatusCode: HttpStatusCode.Unauthorized } api => new SessionExpiredException("The API refused the access token.", api),
        ApiException { StatusCode: >= HttpStatusCode.InternalServerError or HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests } api =>
            new ApiUnavailableException($"The API answered {(int)api.StatusCode}.", api),
        ApiException { StatusCode: HttpStatusCode.Conflict } api when ProblemCode(api.Content) == RequestInProgress =>
            new ApiUnavailableException("The API is still processing an earlier attempt of this request.", api),
        ApiException api => new ApiRejectedException(ProblemCode(api.Content), $"The API refused the request ({(int)api.StatusCode}).", api),
        ApiRequestException or HttpRequestException or TimeoutRejectedException or BrokenCircuitException =>
            new ApiUnavailableException("The API could not be reached.", failure),

        // Getting the access token: the sign-in must be done again, or the identity provider could not be reached (offline).
        Microsoft.Identity.Client.MsalUiRequiredException => new SessionExpiredException("The sign-in must be done again.", failure),
        Microsoft.Identity.Client.MsalException => new ApiUnavailableException("The sign-in service could not be reached.", failure),
        TaskCanceledException when !cancellationToken.IsCancellationRequested =>
            new ApiUnavailableException("The API did not answer in time.", failure),
        _ => null,
    };

    /// <summary>The <c>code</c> of a Problem Details answer, or null.</summary>
    public static string? ProblemCode(string? problem)
    {
        if (string.IsNullOrEmpty(problem))
        {
            return null;
        }

        try
        {
            using var json = System.Text.Json.JsonDocument.Parse(problem);
            return json.RootElement.ValueKind == System.Text.Json.JsonValueKind.Object
                && json.RootElement.TryGetProperty("code", out var code) && code.ValueKind == System.Text.Json.JsonValueKind.String
                ? code.GetString()
                : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }
}
