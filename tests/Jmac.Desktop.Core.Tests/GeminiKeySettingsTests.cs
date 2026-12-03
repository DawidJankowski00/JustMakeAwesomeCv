using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class GeminiKeySettingsTests
{
    [Fact]
    public async Task Loads_saves_tests_and_removes_gemini_key()
    {
        var fakeClient = new FakeGeminiKeyClient(available: true, configured: false);
        var model = CreateModel(fakeClient);

        await model.LoadCommand.ExecuteAsync(null);
        Assert.True(model.HasGeminiKeySettings);
        Assert.False(model.GeminiKeyConfigured);
        Assert.False(model.RemoveGeminiKeyCommand.CanExecute(null));

        model.GeminiKeyInput = "  my-gemini-key  ";
        Assert.True(model.SaveGeminiKeyCommand.CanExecute(null));
        await model.SaveGeminiKeyCommand.ExecuteAsync(null);

        Assert.Equal("my-gemini-key", fakeClient.SavedKey);
        Assert.Equal(string.Empty, model.GeminiKeyInput);
        Assert.True(model.GeminiKeyConfigured);
        Assert.True(model.RemoveGeminiKeyCommand.CanExecute(null));

        fakeClient.NextTestResult = new GeminiKeyTestResult(true, GeminiKeyTestState.Ok);
        await model.TestGeminiKeyCommand.ExecuteAsync(null);
        Assert.Null(fakeClient.LastTestedKey);
        Assert.NotNull(model.GeminiKeyStatus);

        await model.RemoveGeminiKeyCommand.ExecuteAsync(null);
        Assert.Null(fakeClient.SavedKey);
        Assert.False(model.GeminiKeyConfigured);
    }

    [Fact]
    public async Task Every_test_result_has_its_own_text_in_both_languages()
    {
        var english = await ShownTextsAsync("en-US");
        var polish = await ShownTextsAsync("pl-PL");

        // A text missing in Polish would fall back to the English one.
        Assert.All(english, pair => Assert.NotEqual(pair.Value, polish[pair.Key]));
    }

    private static async Task<Dictionary<GeminiKeyTestState, string?>> ShownTextsAsync(string culture)
    {
        using var ui = new UiCulture(culture);
        var fakeClient = new FakeGeminiKeyClient(available: true, configured: true);
        var model = CreateModel(fakeClient);
        await model.LoadCommand.ExecuteAsync(null);
        var shown = new Dictionary<GeminiKeyTestState, string?>();

        foreach (var state in Enum.GetValues<GeminiKeyTestState>())
        {
            fakeClient.NextTestResult = new GeminiKeyTestResult(state == GeminiKeyTestState.Ok, state);
            await model.TestGeminiKeyCommand.ExecuteAsync(null);
            shown[state] = model.GeminiKeyStatus;
        }

        Assert.All(shown, pair => Assert.NotEqual($"ai.gemini.test.{pair.Key}", pair.Value));
        Assert.Equal(shown.Count, shown.Values.Distinct(StringComparer.Ordinal).Count());
        return shown;
    }

    [Fact]
    public async Task Hides_gemini_key_section_when_api_is_not_local()
    {
        var fakeClient = new FakeGeminiKeyClient(available: false, configured: false);
        var model = CreateModel(fakeClient);

        await model.LoadCommand.ExecuteAsync(null);

        Assert.False(model.HasGeminiKeySettings);
        Assert.Null(model.GeminiKeyStatus);
    }

    private static SettingsViewModel CreateModel(IGeminiKeyClient geminiKey)
    {
        var store = new InMemorySettingsStore();
        var settings = new SettingsService(store, new Uri("http://127.0.0.1:47820/"), Path.GetTempPath(), new Uri("http://127.0.0.1:47820/"));
        return new SettingsViewModel(settings, new NoOpThemeApplier(), geminiKey: geminiKey);
    }

    private sealed class FakeGeminiKeyClient(bool available, bool configured) : IGeminiKeyClient
    {
        public string? SavedKey { get; private set; }

        public string? LastTestedKey { get; private set; }

        public GeminiKeyTestResult NextTestResult { get; set; } = new(true, GeminiKeyTestState.Ok);

        public Task<GeminiKeyStatus> GetAsync(CancellationToken cancellationToken) =>
            Task.FromResult(new GeminiKeyStatus(available, configured, 1000));

        public Task<GeminiKeyStatus> SaveAsync(string? apiKey, CancellationToken cancellationToken)
        {
            SavedKey = apiKey;
            configured = !string.IsNullOrWhiteSpace(apiKey);
            return Task.FromResult(new GeminiKeyStatus(available, configured, 1000));
        }

        public Task<GeminiKeyTestResult> TestAsync(string? apiKey, CancellationToken cancellationToken)
        {
            LastTestedKey = apiKey;
            return Task.FromResult(NextTestResult);
        }
    }

    private sealed class InMemorySettingsStore : ISettingsStore
    {
        private readonly Dictionary<string, string> _values = new(StringComparer.Ordinal);

        public Task<string?> GetAsync(string key, CancellationToken cancellationToken) =>
            Task.FromResult(_values.TryGetValue(key, out var value) ? value : null);

        public Task SetAsync(string key, string? value, CancellationToken cancellationToken)
        {
            if (value is null)
            {
                _values.Remove(key);
            }
            else
            {
                _values[key] = value;
            }

            return Task.CompletedTask;
        }
    }

    private sealed class NoOpThemeApplier : IThemeApplier
    {
        public void Apply(AppTheme theme)
        {
        }
    }
}
