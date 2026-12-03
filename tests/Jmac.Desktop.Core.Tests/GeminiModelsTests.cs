using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Core.ViewModels;

namespace Jmac.Desktop.Core.Tests;

public sealed class GeminiModelsTests : IDisposable
{
    private readonly UiCulture _culture = new("en-US");
    private readonly FakeModels _client = new();
    private readonly GeminiModelsViewModel _model;

    public GeminiModelsTests() => _model = new GeminiModelsViewModel(_client);

    public void Dispose() => _culture.Dispose();

    /// <summary>Waits for the saves the pickers started (they run without being awaited).</summary>
    private Task Pending() => Task.WhenAll(_model.Rows.Select(row => row.Pending));

    [Fact]
    public async Task Each_feature_offers_its_default_first_then_the_models_of_the_key()
    {
        _client.Chosen["tailoring"] = "gemini-b";

        await _model.RefreshCommand.ExecuteAsync(null);

        Assert.Equal(["extraction", "tailoring", "projects"], _model.Rows.Select(row => row.Feature));
        Assert.Equal("Reading offers", _model.Rows[0].Label);
        Assert.Equal(
            ["Default (gemini-flash-lite-latest)", "Gemini A (gemini-a)", "gemini-b"],
            _model.Rows[0].Choices.Select(choice => choice.Label));
        Assert.Null(_model.Rows[0].Selected?.Value);
        Assert.Equal("gemini-b", _model.Rows[1].Selected?.Value);
        Assert.True(_model.HasChosenModel);
        Assert.Null(_model.Status);
        Assert.Empty(_client.Choices);
    }

    [Fact]
    public async Task Choosing_a_model_saves_it_and_the_default_goes_back()
    {
        await _model.RefreshCommand.ExecuteAsync(null);

        _model.Rows[0].Selected = _model.Rows[0].Choices.Single(choice => choice.Value == "gemini-a");
        await Pending();
        Assert.Equal([("extraction", "gemini-a")], _client.Choices);
        Assert.Equal("Reading offers: Gemini A (gemini-a).", _model.Status);
        Assert.True(_model.HasChosenModel);

        _model.Rows[0].Selected = _model.Rows[0].Choices[0];
        await Pending();
        Assert.Equal([("extraction", "gemini-a"), ("extraction", (string?)null)], _client.Choices);
        Assert.False(_model.HasChosenModel);
    }

    [Fact]
    public async Task A_refused_choice_shows_why_and_the_saved_model_again()
    {
        await _model.RefreshCommand.ExecuteAsync(null);
        _client.Refusal = new ApiRejectedException("unknown_ai_model", "400");

        _model.Rows[2].Selected = _model.Rows[2].Choices.Single(choice => choice.Value == "gemini-b");
        await Pending();

        Assert.Null(_model.Rows[2].Selected?.Value);
        Assert.Equal("Gemini no longer offers this model to your key; the previous choice stays.", _model.Status);
    }

    [Fact]
    public async Task Without_a_key_or_a_list_only_the_default_and_a_saved_choice_are_shown()
    {
        _client.Status = GeminiKeyTestState.NotConfigured;
        await _model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("Save a Gemini API key to choose other models.", _model.Status);
        Assert.Single(_model.Rows[0].Choices);

        _client.Status = GeminiKeyTestState.InvalidKey;
        _client.Chosen["projects"] = "gemini-gone";
        await _model.RefreshCommand.ExecuteAsync(null);
        Assert.Equal("The list of models could not be read: Gemini rejected this API key.", _model.Status);
        Assert.Equal(["Default (gemini-flash-latest)", "gemini-gone"], _model.Rows[2].Choices.Select(choice => choice.Label));
        Assert.Equal("gemini-gone", _model.Rows[2].Selected?.Value);
    }

    [Theory]
    [InlineData("en-US")]
    [InlineData("pl-PL")]
    public void Every_text_exists_in_both_languages(string culture)
    {
        using var ui = new UiCulture(culture);
        string[] keys =
        [
            "ai.models.title", "ai.models.hint", "ai.models.feature.extraction", "ai.models.feature.tailoring", "ai.models.feature.projects",
            "ai.models.default", "ai.models.refresh", "ai.models.saved", "ai.models.needKey", "ai.models.listFailed", "ai.models.unknown",
            "ai.models.notListed", "ai.models.note",
        ];

        Assert.All(keys, key => Assert.NotEqual(key, Resources.Texts.Get(key)));
    }

    private sealed class FakeModels : IGeminiModelClient
    {
        public GeminiKeyTestState Status { get; set; } = GeminiKeyTestState.Ok;

        public Dictionary<string, string> Chosen { get; } = [];

        public List<(string Feature, string? Model)> Choices { get; } = [];

        public Exception? Refusal { get; set; }

        public Task<GeminiModelsState> GetModelsAsync(CancellationToken cancellationToken) => Task.FromResult(State());

        public Task<GeminiModelsState> ChooseModelAsync(string feature, string? model, CancellationToken cancellationToken)
        {
            if (Refusal is { } refusal)
            {
                return Task.FromException<GeminiModelsState>(refusal);
            }

            Choices.Add((feature, model));
            if (model is null)
            {
                Chosen.Remove(feature);
            }
            else
            {
                Chosen[feature] = model;
            }

            return Task.FromResult(State());
        }

        private GeminiModelsState State() => new(
            Status,
            Status == GeminiKeyTestState.Ok ? [new GeminiModelOption("gemini-a", "Gemini A", false), new GeminiModelOption("gemini-b", "gemini-b", true)] : [],
            [
                new GeminiFeatureModel("extraction", "gemini-flash-lite-latest", Chosen.GetValueOrDefault("extraction")),
                new GeminiFeatureModel("tailoring", "gemini-flash-latest", Chosen.GetValueOrDefault("tailoring")),
                new GeminiFeatureModel("projects", "gemini-flash-latest", Chosen.GetValueOrDefault("projects")),
            ]);
    }
}
