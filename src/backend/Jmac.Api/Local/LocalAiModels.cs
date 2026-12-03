using System.Text.Json;
using Jmac.Endpoints;
using Jmac.Modules.Ai;
using Jmac.Modules.Ai.Providers;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Primitives;

namespace Jmac.Api.Local;

/// <summary>A model Gemini offers to the stored key.</summary>
public sealed record LocalAiModelResponse(string Id, string DisplayName, bool Thinking);

/// <summary>The model of one AI feature: the shipped default and the user's choice (null: the default is used).</summary>
public sealed record LocalAiFeatureModelResponse(string Feature, string DefaultModel, string? ChosenModel);

/// <summary>
/// The models the stored key may use (<c>Status</c> says why the list is empty: <c>not_configured</c>,
/// <c>invalid_key</c>, <c>unavailable</c>…) and the model of each feature.
/// </summary>
public sealed record LocalAiModelsResponse(string Status, IReadOnlyList<LocalAiModelResponse> Available, IReadOnlyList<LocalAiFeatureModelResponse> Features);

/// <summary>Chooses the model of a feature; a null or empty model (or the default one) goes back to the default.</summary>
public sealed record ChooseLocalAiModelRequest(string? Feature, string? Model);

/// <summary>
/// The user's choice of a Gemini model per AI feature, in <c>server/ai-models.json</c> (not a secret). A feature
/// without a choice uses the model of the shipped configuration, so a release with a new default moves it too.
/// Saving a choice reloads <see cref="AiOptions"/> at once (<see cref="IOptionsChangeTokenSource{TOptions}"/>).
/// </summary>
internal sealed partial class LocalAiModelChoices(IOptions<LocalOptions> localOptions, ILogger<LocalAiModelChoices> logger)
    : IOptionsChangeTokenSource<AiOptions>, IDisposable
{
    public const string FileName = "ai-models.json";

    /// <summary>The features a model can be chosen for, with their configuration section.</summary>
    public static readonly IReadOnlyList<(string Feature, string Section)> Features =
    [
        (AiFeatures.Extraction, nameof(AiOptions.Extraction)),
        (AiFeatures.Tailoring, nameof(AiOptions.Tailoring)),
        (AiFeatures.Projects, nameof(AiOptions.Projects)),
        (AiFeatures.Translation, nameof(AiOptions.Translation)),
        (AiFeatures.Documents, nameof(AiOptions.Documents)),
    ];

    private readonly string _path = Path.Combine(localOptions.Value.ServerDirectory, FileName);
    private readonly Lock _gate = new();
    private Dictionary<string, string>? _choices;
    private CancellationTokenSource _changed = new();

    public string? Name => Options.DefaultName;

    public IChangeToken GetChangeToken()
    {
        lock (_gate)
        {
            return new CancellationChangeToken(_changed.Token);
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _changed.Dispose();
        }
    }

    public string? Get(string feature)
    {
        lock (_gate)
        {
            return Load().GetValueOrDefault(feature);
        }
    }

    /// <summary>Saves the choice (null: back to the default) and reloads the AI options.</summary>
    public void Set(string feature, string? model)
    {
        CancellationTokenSource previous;
        lock (_gate)
        {
            var choices = new Dictionary<string, string>(Load(), StringComparer.Ordinal);
            if (model is null)
            {
                choices.Remove(feature);
            }
            else
            {
                choices[feature] = model;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            var temp = $"{_path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(choices));
            File.Move(temp, _path, overwrite: true);
            _choices = choices;
            LogChosen(logger, feature, model ?? "(default)");

            previous = _changed;
            _changed = new CancellationTokenSource();
        }

        // Outside the lock: the options monitor reads the choices again while the token fires.
        previous.Cancel();
        previous.Dispose();
    }

    private Dictionary<string, string> Load()
    {
        if (_choices is not null)
        {
            return _choices;
        }

        try
        {
            _choices = File.Exists(_path)
                ? (JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_path)) ?? [])
                    .Where(choice => Features.Any(known => known.Feature == choice.Key) && !string.IsNullOrWhiteSpace(choice.Value))
                    .ToDictionary(StringComparer.Ordinal)
                : new Dictionary<string, string>(StringComparer.Ordinal);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            // A broken file means "no choice": the defaults keep the AI working.
            LogUnreadable(logger, _path, exception.Message);
            _choices = new Dictionary<string, string>(StringComparer.Ordinal);
        }

        return _choices;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "The AI model of {Feature} is now {Model}.")]
    private static partial void LogChosen(ILogger logger, string feature, string model);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The AI model choices in {Path} could not be read ({Reason}); the default models are used.")]
    private static partial void LogUnreadable(ILogger logger, string path, string reason);
}

/// <summary>
/// Puts the user's model choice into the AI options. A chosen model keeps the feature's prompt, schema and limits,
/// but its own thinking setting (some models refuse a thinking budget of 0) and at least 8,192 output tokens
/// (the thinking of such a model counts against them).
/// </summary>
internal sealed class LocalAiModelsPostConfigure(LocalAiModelChoices choices) : IPostConfigureOptions<AiOptions>
{
    public const int MinOutputTokensOfAChosenModel = 8_192;

    public void PostConfigure(string? name, AiOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        foreach (var (feature, _) in LocalAiModelChoices.Features)
        {
            var settings = LocalAiModels.Of(options, feature);
            if (settings.Provider == AiProviders.Gemini && choices.Get(feature) is { } model
                && !string.Equals(model, settings.Model, StringComparison.Ordinal))
            {
                settings.Model = model;
                settings.ThinkingBudget = null;
                settings.MaxOutputTokens = Math.Max(settings.MaxOutputTokens, MinOutputTokensOfAChosenModel);
            }
        }
    }
}

internal static class LocalAiModels
{
    public static AiFeatureOptions Of(AiOptions options, string feature) => feature switch
    {
        AiFeatures.Extraction => options.Extraction,
        AiFeatures.Tailoring => options.Tailoring,
        AiFeatures.Projects => options.Projects,
        AiFeatures.Translation => options.Translation,
        AiFeatures.Documents => options.Documents,
        _ => throw new ArgumentOutOfRangeException(nameof(feature), feature, "Unknown AI feature."),
    };

    public static IHostApplicationBuilder AddLocalAiModels(this IHostApplicationBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<LocalAiModelChoices>();
        builder.Services.AddSingleton<IOptionsChangeTokenSource<AiOptions>>(services => services.GetRequiredService<LocalAiModelChoices>());
        builder.Services.AddSingleton<IPostConfigureOptions<AiOptions>, LocalAiModelsPostConfigure>();
        return builder;
    }

    public static void MapLocalAiModelsEndpoints(this RouteGroupBuilder api)
    {
        ArgumentNullException.ThrowIfNull(api);
        var models = api.MapGroup("/local/settings/ai/models")
            .WithTags("Local")
            .RequireAuthorization();

        models.MapGet("/", GetAsync)
            .WithName("GetLocalAiModels")
            .WithSummary("Lists the Gemini models of the stored key and the model of each AI feature.");

        models.MapPut("/", ChooseAsync)
            .WithName("ChooseLocalAiModel")
            .WithSummary("Chooses the Gemini model of an AI feature, or goes back to the default one.");
    }

    private static async Task<Ok<LocalAiModelsResponse>> GetAsync(
        IGeminiModels geminiModels, LocalAiModelChoices choices, IConfiguration configuration, CancellationToken cancellationToken)
    {
        var list = await geminiModels.ListAsync(cancellationToken);
        return TypedResults.Ok(Response(list, choices, configuration));
    }

    private static async Task<Results<Ok<LocalAiModelsResponse>, ProblemHttpResult>> ChooseAsync(
        ChooseLocalAiModelRequest? request,
        IGeminiModels geminiModels,
        LocalAiModelChoices choices,
        IConfiguration configuration,
        CancellationToken cancellationToken)
    {
        var feature = LocalAiModelChoices.Features.FirstOrDefault(known => known.Feature == request?.Feature).Feature;
        if (feature is null)
        {
            return Problem(StatusCodes.Status400BadRequest, "unknown_ai_feature", "The AI feature is unknown.");
        }

        var model = string.IsNullOrWhiteSpace(request!.Model) ? null : request.Model.Trim();
        var list = await geminiModels.ListAsync(cancellationToken);
        if (model is null || string.Equals(model, DefaultModel(configuration, feature), StringComparison.Ordinal))
        {
            choices.Set(feature, null);
            return TypedResults.Ok(Response(list, choices, configuration));
        }

        if (list.Status != "ok")
        {
            return Problem(StatusCodes.Status503ServiceUnavailable, "ai_models_unavailable", "The models of the key could not be listed.", list.Status);
        }

        if (!list.Models.Any(known => string.Equals(known.Id, model, StringComparison.Ordinal)))
        {
            return Problem(StatusCodes.Status400BadRequest, "unknown_ai_model", "Gemini does not offer this model to the key.");
        }

        choices.Set(feature, model);
        return TypedResults.Ok(Response(list, choices, configuration));
    }

    /// <summary>The model of the shipped configuration (the options hold the chosen one).</summary>
    private static string DefaultModel(IConfiguration configuration, string feature) =>
        configuration[$"{AiOptions.SectionName}:{LocalAiModelChoices.Features.First(known => known.Feature == feature).Section}:{nameof(AiFeatureOptions.Model)}"]
            ?? string.Empty;

    private static LocalAiModelsResponse Response(GeminiModelList list, LocalAiModelChoices choices, IConfiguration configuration) => new(
        list.Status,
        [.. list.Models.Select(model => new LocalAiModelResponse(model.Id, model.DisplayName, model.Thinking))],
        [.. LocalAiModelChoices.Features.Select(known => new LocalAiFeatureModelResponse(known.Feature, DefaultModel(configuration, known.Feature), choices.Get(known.Feature)))]);

    private static ProblemHttpResult Problem(int status, string code, string detail, string? reason = null)
    {
        var extensions = new Dictionary<string, object?> { [ErrorResults.CodeExtension] = code };
        if (reason is not null)
        {
            extensions["reason"] = reason;
        }

        return TypedResults.Problem(detail: detail, statusCode: status, extensions: extensions);
    }
}
