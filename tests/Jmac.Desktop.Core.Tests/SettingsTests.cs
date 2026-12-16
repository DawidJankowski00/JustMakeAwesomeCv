using System.Collections;
using System.Globalization;
using System.Resources;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class SettingsTests
{
    private static readonly Uri DefaultApi = new("https://api.example.com/");

    private static readonly string DefaultFolder = Path.Combine(Path.GetTempPath(), "jmac-work");

    private readonly MemorySettingsStore _store = new();
    private readonly FakeThemes _themes = new();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private SettingsService Service() => new(_store, DefaultApi, DefaultFolder);

    [Fact]
    public async Task Falls_back_to_the_defaults_for_missing_or_unknown_values()
    {
        _store.Values["app.theme"] = "Neon";
        _store.Values["app.language"] = "42";
        _store.Values["api.baseUrl"] = "ftp://example.com/";

        var settings = await Service().LoadAsync(Ct);

        Assert.Equal(new AppSettings(AppTheme.System, AppLanguage.System, DefaultApi, DefaultFolder, DefaultApi), settings);
    }

    [Fact]
    public async Task Saves_the_choices_and_applies_the_theme_at_once()
    {
        using var culture = new UiCulture("en-US");
        var model = new SettingsViewModel(Service(), _themes);
        await model.LoadCommand.ExecuteAsync(null);

        model.Theme = model.Themes.Single(t => t.Value == AppTheme.Dark);
        await model.SaveTask;

        Assert.Equal([AppTheme.Dark], _themes.Applied);
        Assert.Equal("Saved.", model.ThemeNote.Text);
        Assert.Equal(new AppSettings(AppTheme.Dark, AppLanguage.System, DefaultApi, DefaultFolder, DefaultApi), await Service().LoadAsync(Ct));
        // The default server is not stored, so a new build's default reaches the user.
        Assert.False(_store.Values.ContainsKey("api.baseUrl"));
    }

    [Fact]
    public async Task Asks_for_a_restart_after_changing_the_language_or_the_server()
    {
        using var culture = new UiCulture("en-US");
        var model = new SettingsViewModel(Service(), _themes);
        await model.LoadCommand.ExecuteAsync(null);

        model.Language = model.Languages.Single(l => l.Value == AppLanguage.Polish);
        await model.SaveTask;
        model.ApiAddress = "http://localhost:5180/";
        await model.SaveApiAddressCommand.ExecuteAsync(null);

        Assert.StartsWith("Saved. Restart", model.LanguageNote.Text, StringComparison.Ordinal);
        Assert.StartsWith("Saved. Restart", model.ApiAddressNote.Text, StringComparison.Ordinal);
        Assert.Equal("http://localhost:5180/", _store.Values["api.baseUrl"]);
        Assert.Equal("Polish", _store.Values["app.language"]);
    }

    [Theory]
    [InlineData("localhost:5180")]
    [InlineData("ftp://example.com")]
    [InlineData("https://example.com/?x=1")]
    [InlineData("")]
    public async Task Refuses_a_server_address_that_is_not_an_absolute_http_address(string address)
    {
        using var culture = new UiCulture("en-US");
        var model = new SettingsViewModel(Service(), _themes);
        await model.LoadCommand.ExecuteAsync(null);

        model.ApiAddress = address;
        await model.SaveApiAddressCommand.ExecuteAsync(null);

        Assert.Equal(("Enter an absolute http or https address without a query.", true), (model.ApiAddressNote.Text, model.ApiAddressNote.IsError));
        Assert.Empty(_themes.Applied);
        Assert.Empty(_store.Values);
    }

    [Theory]
    [InlineData(AppLanguage.System, "pl-PL", "pl-PL")]
    [InlineData(AppLanguage.System, "de-DE", "en-US")]
    [InlineData(AppLanguage.Polish, "en-GB", "pl-PL")]
    [InlineData(AppLanguage.English, "pl-PL", "en-US")]
    public void Picks_the_interface_culture(AppLanguage language, string system, string expected)
    {
        var settings = new AppSettings(AppTheme.System, language, DefaultApi, DefaultFolder, DefaultApi);

        Assert.Equal(expected, settings.Culture(CultureInfo.GetCultureInfo(system)).Name);
    }

    [Fact]
    public void Every_text_has_a_polish_translation()
    {
        static HashSet<string> Keys(ResourceSet set) =>
            [.. set.Cast<DictionaryEntry>().Select(entry => (string)entry.Key)];

        var english = Keys(Texts.Manager.GetResourceSet(CultureInfo.InvariantCulture, createIfNotExists: true, tryParents: true)!);
        var polish = Keys(Texts.Manager.GetResourceSet(CultureInfo.GetCultureInfo("pl"), createIfNotExists: true, tryParents: false)!);

        Assert.NotEmpty(english);
        Assert.Equal(english.Order(StringComparer.Ordinal), polish.Order(StringComparer.Ordinal));
    }
}
