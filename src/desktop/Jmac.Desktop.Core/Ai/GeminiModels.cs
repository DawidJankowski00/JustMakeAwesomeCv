namespace Jmac.Desktop.Core.Ai;

/// <summary>A Gemini model the user's key may use.</summary>
public sealed record GeminiModelOption(string Id, string DisplayName, bool Thinking);

/// <summary>The model of one AI feature: the default of the app and the user's choice (null: the default).</summary>
public sealed record GeminiFeatureModel(string Feature, string DefaultModel, string? ChosenModel);

/// <summary>
/// The models of the key (<see cref="Status"/> says why there are none) and the model of each AI feature.
/// </summary>
public sealed record GeminiModelsState(GeminiKeyTestState Status, IReadOnlyList<GeminiModelOption> Available, IReadOnlyList<GeminiFeatureModel> Features);

/// <summary>Lists the Gemini models of the key in the local API and chooses the model of a feature.</summary>
public interface IGeminiModelClient
{
    Task<GeminiModelsState> GetModelsAsync(CancellationToken cancellationToken);

    /// <summary>Chooses <paramref name="model"/> for <paramref name="feature"/>; null goes back to the default.</summary>
    Task<GeminiModelsState> ChooseModelAsync(string feature, string? model, CancellationToken cancellationToken);
}
