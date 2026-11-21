using Google.GenAI.Types;
using Microsoft.Extensions.AI;

namespace Jmac.Modules.Ai.Providers;

/// <summary>Gemini options that have no provider-neutral equivalent in <see cref="ChatOptions"/>.</summary>
internal static class GeminiSettings
{
    /// <summary>
    /// Sets the thinking budget (0 turns thinking off where the model allows it). The adapter starts from
    /// this raw configuration and adds the neutral options on top; other providers ignore it.
    /// </summary>
    public static void Apply(ChatOptions chatOptions, AiFeatureOptions feature)
    {
        ArgumentNullException.ThrowIfNull(chatOptions);
        ArgumentNullException.ThrowIfNull(feature);
        if (feature.ThinkingBudget is { } budget)
        {
            chatOptions.RawRepresentationFactory = _ => new GenerateContentConfig
            {
                ThinkingConfig = new ThinkingConfig { ThinkingBudget = budget },
            };
        }
    }
}
