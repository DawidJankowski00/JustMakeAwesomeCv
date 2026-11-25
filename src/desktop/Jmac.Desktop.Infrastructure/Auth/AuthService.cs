using System.Net;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Refit;

namespace Jmac.Desktop.Infrastructure.Auth;

/// <summary>
/// Signs in with the local edition's computer key (<c>server/local-client.key</c>) or with the local API's
/// development sign-in (in-memory token for Development builds).
/// </summary>
internal sealed class AuthService(DesktopOptions options, IHttpClientFactory http, TimeProvider time) : IAuthService, IDisposable
{
    public const string AnonymousClient = "jmac-api-anonymous";

    private readonly LocalTokenProvider _localTokens = new(options, http, time);
    private DevTokenDto? _developmentToken;

    public SignInMethods Methods => new(false, options.DevelopmentSignIn, _localTokens.HasClientKey);

    public Account? Current { get; private set; }

    public async Task<bool> RestoreAsync(CancellationToken cancellationToken)
    {
        if (!_localTokens.HasClientKey)
        {
            return false;
        }

        try
        {
            if (await _localTokens.AcquireTokenAsync(cancellationToken) is not null)
            {
                Current = LocalTokenProvider.LocalAccount;
                return true;
            }

            return false;
        }
        catch (ApiUnavailableException)
        {
            // Local API is not up yet: the local owner is still known so offline work and retries continue.
            Current = LocalTokenProvider.LocalAccount;
            return true;
        }
    }

    public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) =>
        throw new SignInException(SignInFailure.Rejected, "External sign-in is not available in the local edition.");

    public async Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken)
    {
        if (!Methods.Development)
        {
            throw new SignInException(SignInFailure.Rejected, "The development sign-in is off in this build.");
        }

        var api = RestService.ForGenerated<IDevelopmentSignInApi>(http.CreateClient(AnonymousClient), JmacApiSettings.Refit);
        try
        {
            _developmentToken = await api.GetTokenAsync(new DevTokenRequestDto(email, null), cancellationToken);
            Current = new Account(email, null, SignInMethod.Development);
            return Current;
        }
        catch (ApiException refused) when (refused.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.NotFound)
        {
            // 404: the API does not run in the Development environment.
            throw new SignInException(SignInFailure.Rejected, "The API refused the development sign-in.", refused);
        }
        catch (Exception unavailable) when (unavailable is ApiException or ApiRequestException or HttpRequestException or TimeoutRejectedException or BrokenCircuitException
            || (unavailable is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new SignInException(SignInFailure.Unavailable, "The API could not be reached.", unavailable);
        }
    }

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        _developmentToken = null;
        _localTokens.Clear();
        Current = null;
        return Task.CompletedTask;
    }

    internal void InvalidateLocalToken(string rejectedToken) => _localTokens.Invalidate(rejectedToken);

    public async Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken)
    {
        switch (Current?.Method)
        {
            case SignInMethod.Local:
                return await _localTokens.AcquireTokenAsync(cancellationToken);
            case SignInMethod.Development:
                // A minute of margin, so a request does not leave with a token that expires on the way.
                return _developmentToken is { } token && token.ExpiresAt > time.GetUtcNow().AddMinutes(1) ? token.AccessToken : null;
            default:
                return null;
        }
    }

    public void Dispose() => _localTokens.Dispose();
}
