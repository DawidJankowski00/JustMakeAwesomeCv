using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class StartupViewModelTests
{
    private static readonly Account Owner = new(null, "local|owner", SignInMethod.Local);

    private readonly FakeLocalApi _api = new();
    private readonly FakeAuth _auth = new() { Current = Owner };
    private readonly FakeNavigator _navigator = new();
    private readonly FakeShell _shell = new();
    private readonly MemorySettingsStore _store = new();
    private readonly SettingsService _settings;

    public StartupViewModelTests() => _settings = new SettingsService(_store, new Uri("http://127.0.0.1:47820/"), Path.GetTempPath());

    private StartupViewModel Create() =>
        new(_api, _auth, TestSync.Accounts(new MemoryOfferStore(), new MemoryPendingChanges(), _store), _settings, _navigator, _shell);

    [Fact]
    public async Task The_first_start_of_the_local_edition_opens_the_first_run_page()
    {
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(1, _api.Starts);
        Assert.Equal(["first-run"], _navigator.Visits);
        Assert.False(model.HasError);
        Assert.False(model.IsStarting);
    }

    [Fact]
    public async Task Later_starts_open_the_offers()
    {
        await _settings.MarkFirstRunDoneAsync(CancellationToken.None);
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(["main"], _navigator.Visits);
    }

    [Fact]
    public async Task A_failed_start_shows_the_error_and_starts_again_on_request()
    {
        using var culture = new UiCulture("en-US");
        _api.Results.Enqueue(new LocalApiStart(false, "Port 47820 is already used by another program."));
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.True(model.HasError);
        Assert.Contains("Port 47820 is already used", model.Error, StringComparison.Ordinal);
        Assert.Empty(_navigator.Visits);
        Assert.True(model.CanOpenLog);

        await model.OpenLogCommand.ExecuteAsync(null);
        Assert.Equal(["path:C:/data/server/logs/api.log"], _shell.Calls);

        await model.StartCommand.ExecuteAsync(null);
        Assert.Equal(2, _api.Starts);
        Assert.False(model.HasError);
        Assert.Equal(["first-run"], _navigator.Visits);
    }

    [Fact]
    public async Task A_refused_key_is_an_error_not_a_sign_in_form()
    {
        using var culture = new UiCulture("en-US");
        _auth.Current = null;
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.StartsWith("The local server refused", model.Error, StringComparison.Ordinal);
        Assert.Empty(_navigator.Visits);
    }

    [Fact]
    public async Task A_server_build_without_an_account_goes_to_the_sign_in_page()
    {
        _api.Enabled = false;
        _auth.Current = null;
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(0, _api.Starts);
        Assert.Equal(["sign-in"], _navigator.Visits);
        Assert.False(model.CanOpenLog);
    }

    [Fact]
    public async Task A_server_build_with_an_account_never_shows_the_first_run_page()
    {
        _api.Enabled = false;
        _auth.Current = new Account("ada@example.com", "Ada", SignInMethod.Microsoft);
        var model = Create();

        await model.StartCommand.ExecuteAsync(null);

        Assert.Equal(["main"], _navigator.Visits);
    }
}
