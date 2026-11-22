using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class SignInViewModelTests : IDisposable
{
    private readonly FakeAuth _auth = new();
    private readonly FakeNavigator _navigator = new();
    private readonly UiCulture _culture = new("en-US");

    public void Dispose() => _culture.Dispose();

    private readonly MemoryOfferStore _offers = new();
    private readonly MemorySettingsStore _settings = new();

    private SignInViewModel Create() => new(_auth, _navigator, new LocalAccountData(_offers, new MemoryPendingChanges(), _settings));

    [Fact]
    public async Task Signs_in_for_development_and_opens_the_app()
    {
        var model = Create();
        model.Email = "  ada@example.com ";

        await model.SignInForDevelopmentCommand.ExecuteAsync(null);

        Assert.Equal(["development:ada@example.com"], _auth.Calls);
        Assert.Equal(["main"], _navigator.Visits);
        Assert.Null(model.Error);
        Assert.False(model.IsBusy);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not-an-address")]
    [InlineData("Ada <ada@example.com>")]
    public async Task Asks_for_a_valid_address_before_calling_the_server(string email)
    {
        var model = Create();
        model.Email = email;

        await model.SignInForDevelopmentCommand.ExecuteAsync(null);

        Assert.Empty(_auth.Calls);
        Assert.Equal("Enter a valid e-mail address.", model.Error);
    }

    [Fact]
    public async Task Is_busy_and_blocks_another_sign_in_while_one_runs()
    {
        _auth.Gate = new TaskCompletionSource();
        var model = Create();

        var running = model.SignInWithMicrosoftCommand.ExecuteAsync(null);

        Assert.True(model.IsBusy);
        Assert.False(model.SignInWithMicrosoftCommand.CanExecute(null));
        Assert.False(model.SignInForDevelopmentCommand.CanExecute(null));
        _auth.Gate.SetResult();
        await running;
        Assert.False(model.IsBusy);
        Assert.True(model.SignInWithMicrosoftCommand.CanExecute(null));
    }

    [Theory]
    [InlineData(SignInFailure.Unavailable, "The server could not be reached. Check the connection and try again.")]
    [InlineData(SignInFailure.Rejected, "The sign-in was refused.")]
    [InlineData(SignInFailure.Cancelled, null)]
    public async Task Says_why_a_sign_in_did_not_complete(SignInFailure failure, string? error)
    {
        _auth.Failure = new SignInException(failure, "x");
        var model = Create();

        await model.SignInWithMicrosoftCommand.ExecuteAsync(null);

        Assert.Equal(error, model.Error);
        Assert.Empty(_navigator.Visits);
    }

    [Fact]
    public void Shows_only_the_sign_in_methods_of_the_build()
    {
        var data = new LocalAccountData(_offers, new MemoryPendingChanges(), _settings);
        var development = new SignInViewModel(new FakeAuth { Methods = new SignInMethods(Microsoft: false, Development: true) }, _navigator, data);
        var none = new SignInViewModel(new FakeAuth { Methods = new SignInMethods(Microsoft: false, Development: false) }, _navigator, data);

        Assert.False(development.CanUseMicrosoft);
        Assert.True(development.CanUseDevelopment);
        Assert.False(development.HasNoMethod);
        Assert.True(none.HasNoMethod);
    }

    [Fact]
    public async Task Speaks_polish_in_a_polish_interface()
    {
        using var culture = new UiCulture("pl-PL");
        var model = Create();

        await model.SignInForDevelopmentCommand.ExecuteAsync(null);

        Assert.Equal("Podaj poprawny adres e-mail.", model.Error);
    }
}
