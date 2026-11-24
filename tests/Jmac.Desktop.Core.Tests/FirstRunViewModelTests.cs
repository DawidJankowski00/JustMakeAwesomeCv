using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class FirstRunViewModelTests
{
    private readonly FakeUsers _users = new() { User = new(Guid.NewGuid(), null, "suda3", "pl", 60) };
    private readonly FakeNavigator _navigator = new();
    private readonly MemorySettingsStore _store = new();
    private readonly SettingsService _settings;

    public FirstRunViewModelTests() => _settings = new SettingsService(_store, new Uri("http://127.0.0.1:47820/"), Path.GetTempPath());

    private FirstRunViewModel Create() => new(_users, _settings, _navigator);

    [Fact]
    public async Task Starts_with_what_the_server_knows_and_the_interface_language()
    {
        using var culture = new UiCulture("pl-PL");
        var model = Create();

        await model.LoadCommand.ExecuteAsync(null);

        Assert.Equal("suda3", model.Name);
        Assert.Equal(string.Empty, model.Email);
        Assert.Equal(AppLanguage.Polish, model.Language?.Value);
    }

    [Fact]
    public async Task Saving_stores_the_profile_and_the_language_and_is_not_asked_again()
    {
        var model = Create();
        await model.LoadCommand.ExecuteAsync(null);
        model.Name = "  Ada Lovelace ";
        model.Email = "ada@example.com";
        model.Language = model.Languages.Single(l => l.Value == AppLanguage.English);

        await model.SaveCommand.ExecuteAsync(null);

        Assert.Equal([new OwnerProfile("Ada Lovelace", "ada@example.com", "en")], _users.SavedOwners);
        Assert.Equal(AppLanguage.English, (await _settings.LoadAsync(CancellationToken.None)).Language);
        Assert.True(await _settings.IsFirstRunDoneAsync(CancellationToken.None));
        Assert.Equal(["main"], _navigator.Visits);
        Assert.Null(model.Error);
    }

    [Theory]
    [InlineData("", "ada@example.com")]
    [InlineData("Ada", "not an e-mail")]
    public async Task Invalid_values_are_explained_and_nothing_is_saved(string name, string email)
    {
        using var culture = new UiCulture("en-US");
        var model = Create();
        model.Name = name;
        model.Email = email;

        await model.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(model.Error);
        Assert.Empty(_users.SavedOwners);
        Assert.False(await _settings.IsFirstRunDoneAsync(CancellationToken.None));
        Assert.Empty(_navigator.Visits);
    }

    [Fact]
    public async Task When_the_server_cannot_be_reached_the_page_stays_with_an_error()
    {
        using var culture = new UiCulture("en-US");
        _users.SaveFailure = new ApiUnavailableException("down");
        var model = Create();
        model.Name = "Ada";

        await model.SaveCommand.ExecuteAsync(null);

        Assert.NotNull(model.Error);
        Assert.False(await _settings.IsFirstRunDoneAsync(CancellationToken.None));
        Assert.Empty(_navigator.Visits);
        Assert.False(model.IsBusy);
    }
}
