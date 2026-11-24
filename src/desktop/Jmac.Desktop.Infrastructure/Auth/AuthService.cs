using System.Net;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Microsoft.Identity.Client;
using Microsoft.Identity.Client.Extensions.Msal;
using Polly.CircuitBreaker;
using Polly.Timeout;
using Refit;

namespace Jmac.Desktop.Infrastructure.Auth;

/// <summary>
/// Signs in with Microsoft Entra External ID (MSAL, system browser, the token cache encrypted by the
/// system: DPAPI on Windows, Keychain on macOS) or with the local API's development sign-in (the token
/// stays in memory). Entra External ID does not work with the Windows account broker (WAM), so both
/// systems use the browser.
/// </summary>
internal sealed class AuthService(DesktopOptions options, IHttpClientFactory http, TimeProvider time) : IAuthService, IDisposable
{
    public const string AnonymousClient = "jmac-api-anonymous";

    private readonly SemaphoreSlim _msalLock = new(1, 1);
    private readonly LocalTokenProvider _localTokens = new(options, http, time);
    // The local edition signs in with this computer's key only.
    private readonly bool _microsoftConfigured = !options.LocalEdition && options.MicrosoftSignIn.IsConfigured && HasEncryptedCache;
    private IPublicClientApplication? _msal;
    private IAccount? _msalAccount;
    private DevTokenDto? _developmentToken;

    public SignInMethods Methods => new(_microsoftConfigured, options.DevelopmentSignIn, _localTokens.HasClientKey);

    /// <summary>
    /// Whether the system encrypts the sign-in cache here: DPAPI on Windows, the Keychain on macOS. Elsewhere (Linux, where
    /// the local MCP server may run without the desktop app) the Microsoft sign-in is off rather than keeping tokens
    /// unencrypted.
    /// </summary>
    internal static bool HasEncryptedCache => OperatingSystem.IsWindows() || OperatingSystem.IsMacOS() || OperatingSystem.IsMacCatalyst();

    public Account? Current { get; private set; }

    public async Task<bool> RestoreAsync(CancellationToken cancellationToken)
    {
        // In the local edition, the presence of server/local-client.key takes precedence over Microsoft sign-in.
        if (_localTokens.HasClientKey)
        {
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

        if (!Methods.Microsoft)
        {
            return false;
        }

        var app = await MsalAsync();
        var account = (await app.GetAccountsAsync()).FirstOrDefault();
        if (account is null)
        {
            return false;
        }

        try
        {
            var result = await app.AcquireTokenSilent(options.MicrosoftSignIn.Scopes, account).ExecuteAsync(cancellationToken);
            Remember(result);
            return true;
        }
        catch (MsalUiRequiredException)
        {
            return false;
        }
        catch (Exception failure) when (failure is MsalServiceException or HttpRequestException)
        {
            // Offline at start-up: the account is known, so the app opens and works with local data.
            _msalAccount = account;
            Current = new Account(account.Username, null, SignInMethod.Microsoft);
            return true;
        }
    }

    public async Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken)
    {
        if (!Methods.Microsoft)
        {
            throw new SignInException(SignInFailure.Rejected, "Microsoft sign-in is not configured in this build.");
        }

        var app = await MsalAsync();
        try
        {
            var result = await app.AcquireTokenInteractive(options.MicrosoftSignIn.Scopes)
                .WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(cancellationToken);
            return Remember(result);
        }
        catch (MsalClientException cancelled) when (cancelled.ErrorCode == MsalError.AuthenticationCanceledError)
        {
            throw new SignInException(SignInFailure.Cancelled, "The sign-in was cancelled.", cancelled);
        }
        catch (OperationCanceledException cancelled) when (cancellationToken.IsCancellationRequested)
        {
            throw new SignInException(SignInFailure.Cancelled, "The sign-in was cancelled.", cancelled);
        }
        catch (HttpRequestException unavailable)
        {
            throw new SignInException(SignInFailure.Unavailable, "The identity provider could not be reached.", unavailable);
        }
        catch (MsalException refused)
        {
            throw new SignInException(SignInFailure.Rejected, "The identity provider refused the sign-in.", refused);
        }
    }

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

    public async Task SignOutAsync(CancellationToken cancellationToken)
    {
        _developmentToken = null;
        _localTokens.Clear();
        if (Methods.Microsoft && _msalAccount is { } account)
        {
            await (await MsalAsync()).RemoveAsync(account);
        }

        _msalAccount = null;
        Current = null;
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
            case SignInMethod.Microsoft when _msalAccount is { } account:
                try
                {
                    var result = await (await MsalAsync()).AcquireTokenSilent(options.MicrosoftSignIn.Scopes, account).ExecuteAsync(cancellationToken);
                    return result.AccessToken;
                }
                catch (MsalUiRequiredException)
                {
                    return null;
                }

            default:
                return null;
        }
    }

    public void Dispose()
    {
        _msalLock.Dispose();
        _localTokens.Dispose();
    }

    private Account Remember(AuthenticationResult result)
    {
        _msalAccount = result.Account;
        var name = result.ClaimsPrincipal?.FindFirst("name")?.Value;
        Current = new Account(result.Account.Username, name, SignInMethod.Microsoft);
        return Current;
    }

    /// <summary>The MSAL client with its persistent, system-encrypted token cache (created once).</summary>
    private async Task<IPublicClientApplication> MsalAsync()
    {
        if (_msal is not null)
        {
            return _msal;
        }

        await _msalLock.WaitAsync();
        try
        {
            if (_msal is null)
            {
                var signIn = options.MicrosoftSignIn;
                var app = PublicClientApplicationBuilder.Create(signIn.ClientId)
                    .WithAuthority(Authority(signIn.Authority!))
                    .WithRedirectUri(signIn.RedirectUri)
                    .Build();
                var storage = new StorageCreationPropertiesBuilder("jmac-msal.cache", options.DataDirectory)
                    .WithMacKeyChain("JustMakeAwsomeCv", "MsalCache")
                    .Build();
                (await MsalCacheHelper.CreateAsync(storage)).RegisterCache(app.UserTokenCache);
                _msal = app;
            }

            return _msal;
        }
        finally
        {
            _msalLock.Release();
        }
    }

    /// <summary>MSAL takes the authority without the "/v2.0" the API's issuer setting ends with.</summary>
    internal static string Authority(string configured)
    {
        var trimmed = configured.Trim().TrimEnd('/');
        return trimmed.EndsWith("/v2.0", StringComparison.OrdinalIgnoreCase) ? trimmed[..^"/v2.0".Length] : trimmed;
    }
}
