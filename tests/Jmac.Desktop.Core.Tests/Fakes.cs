using System.Globalization;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;

namespace Jmac.Desktop.Core.Tests;

internal sealed class FakeAuth : IAuthService
{
    public SignInMethods Methods { get; set; } = new(Microsoft: true, Development: true);

    public Account? Current { get; set; }

    /// <summary>What the next sign-in does: null signs in, otherwise it throws this.</summary>
    public Exception? Failure { get; set; }

    /// <summary>Completes the next sign-in when set (to observe the busy state).</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<string> Calls { get; } = [];

    public Task<bool> RestoreAsync(CancellationToken cancellationToken) => Task.FromResult(Current is not null);

    public Task<Account> SignInWithMicrosoftAsync(CancellationToken cancellationToken) =>
        SignInAsync("microsoft", new Account("ada@example.com", "Ada", SignInMethod.Microsoft));

    public Task<Account> SignInForDevelopmentAsync(string email, CancellationToken cancellationToken) =>
        SignInAsync($"development:{email}", new Account(email, null, SignInMethod.Development));

    public Task SignOutAsync(CancellationToken cancellationToken)
    {
        Calls.Add("sign-out");
        Current = null;
        return Task.CompletedTask;
    }

    public Task<string?> GetAccessTokenAsync(CancellationToken cancellationToken) => Task.FromResult<string?>(Current is null ? null : "token");

    private async Task<Account> SignInAsync(string call, Account account)
    {
        Calls.Add(call);
        if (Gate is { } gate)
        {
            await gate.Task;
        }

        if (Failure is { } failure)
        {
            throw failure;
        }

        Current = account;
        return account;
    }
}

internal sealed class FakeNavigator : INavigator
{
    public List<string> Visits { get; } = [];

    public Task ShowSignInAsync()
    {
        Visits.Add("sign-in");
        return Task.CompletedTask;
    }

    public Task ShowMainAsync()
    {
        Visits.Add("main");
        return Task.CompletedTask;
    }
}

internal sealed class FakeUsers : IUserClient
{
    public CurrentUser User { get; set; } = new(Guid.NewGuid(), "ada@example.com", "Ada Lovelace", "pl", 60);

    public Exception? Failure { get; set; }

    public Task<CurrentUser> GetCurrentUserAsync(CancellationToken cancellationToken) =>
        Failure is { } failure ? Task.FromException<CurrentUser>(failure) : Task.FromResult(User);
}

internal sealed class FakeNetwork : INetworkStatus
{
    public bool IsOnline { get; set; } = true;
}

internal sealed class FakeThemes : IThemeApplier
{
    public List<AppTheme> Applied { get; } = [];

    public void Apply(AppTheme theme) => Applied.Add(theme);
}

internal sealed class MemorySettingsStore : ISettingsStore
{
    public Dictionary<string, string> Values { get; } = [];

    public Task<string?> GetAsync(string key, CancellationToken cancellationToken) =>
        Task.FromResult(Values.TryGetValue(key, out var value) ? value : null);

    public Task SetAsync(string key, string? value, CancellationToken cancellationToken)
    {
        if (value is null)
        {
            Values.Remove(key);
        }
        else
        {
            Values[key] = value;
        }

        return Task.CompletedTask;
    }
}

/// <summary>Runs a test body in a UI culture and restores the previous one.</summary>
internal sealed class UiCulture : IDisposable
{
    private readonly CultureInfo _previous = CultureInfo.CurrentUICulture;

    public UiCulture(string name) => CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);

    public void Dispose() => CultureInfo.CurrentUICulture = _previous;
}
