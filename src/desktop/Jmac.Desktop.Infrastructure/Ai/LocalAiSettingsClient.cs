using System.Net;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.Ai;

public sealed record LocalAiSettingsDto(bool Configured, int DailyRequestQuota);

public sealed record UpdateLocalAiSettingsDto(string? ApiKey);

public sealed record TestLocalAiKeyDto(string? ApiKey);

public sealed record TestLocalAiKeyResultDto(bool Ok, string Status);

public sealed record LocalAiModelDto(string Id, string DisplayName, bool Thinking);

public sealed record LocalAiFeatureModelDto(string Feature, string DefaultModel, string? ChosenModel);

public sealed record LocalAiModelsDto(string Status, IReadOnlyList<LocalAiModelDto> Available, IReadOnlyList<LocalAiFeatureModelDto> Features);

public sealed record ChooseLocalAiModelDto(string Feature, string? Model);

/// <summary>Local API endpoints for managing the user's Gemini API key.</summary>
public interface ILocalAiSettingsApi
{
    [Get("/api/v1/local/settings/ai")]
    Task<LocalAiSettingsDto> GetAsync(CancellationToken cancellationToken);

    [Put("/api/v1/local/settings/ai")]
    Task<LocalAiSettingsDto> UpdateAsync([Body] UpdateLocalAiSettingsDto request, CancellationToken cancellationToken);

    [Post("/api/v1/local/settings/ai/test")]
    Task<TestLocalAiKeyResultDto> TestAsync([Body] TestLocalAiKeyDto request, CancellationToken cancellationToken);

    [Get("/api/v1/local/settings/ai/models")]
    Task<LocalAiModelsDto> GetModelsAsync(CancellationToken cancellationToken);

    [Put("/api/v1/local/settings/ai/models")]
    Task<LocalAiModelsDto> ChooseModelAsync([Body] ChooseLocalAiModelDto request, CancellationToken cancellationToken);
}

internal sealed class LocalAiSettingsClient(ILocalAiSettingsApi api) : IGeminiKeyClient, IGeminiModelClient
{
    public async Task<GeminiModelsState> GetModelsAsync(CancellationToken cancellationToken) =>
        Read(await CallAsync(() => api.GetModelsAsync(cancellationToken), cancellationToken));

    public async Task<GeminiModelsState> ChooseModelAsync(string feature, string? model, CancellationToken cancellationToken) =>
        Read(await CallAsync(() => api.ChooseModelAsync(new ChooseLocalAiModelDto(feature, model), cancellationToken), cancellationToken));

    private static GeminiModelsState Read(LocalAiModelsDto models) => new(
        State(models.Status),
        [.. models.Available.Select(model => new GeminiModelOption(model.Id, model.DisplayName, model.Thinking))],
        [.. models.Features.Select(feature => new GeminiFeatureModel(feature.Feature, feature.DefaultModel, feature.ChosenModel))]);

    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    /// <summary>The local API's status of a Gemini call (the key test, the model list).</summary>
    private static GeminiKeyTestState State(string status) => status switch
    {
        "ok" => GeminiKeyTestState.Ok,
        "not_configured" => GeminiKeyTestState.NotConfigured,
        "invalid_key" => GeminiKeyTestState.InvalidKey,
        "rate_limited" => GeminiKeyTestState.RateLimited,
        "model_unavailable" => GeminiKeyTestState.ModelUnavailable,
        "region_unsupported" => GeminiKeyTestState.RegionUnsupported,
        "request_rejected" => GeminiKeyTestState.RequestRejected,
        "provider_error" => GeminiKeyTestState.ProviderError,
        _ => GeminiKeyTestState.Unavailable,
    };

    public async Task<GeminiKeyStatus> GetAsync(CancellationToken cancellationToken)
    {
        try
        {
            var result = await api.GetAsync(cancellationToken);
            return new GeminiKeyStatus(Available: true, result.Configured, result.DailyRequestQuota);
        }
        catch (ApiException notLocal) when (notLocal.StatusCode == HttpStatusCode.NotFound)
        {
            return new GeminiKeyStatus(Available: false, Configured: false, DailyRequestQuota: 0);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<GeminiKeyStatus> SaveAsync(string? apiKey, CancellationToken cancellationToken)
    {
        try
        {
            var result = await api.UpdateAsync(new UpdateLocalAiSettingsDto(apiKey), cancellationToken);
            return new GeminiKeyStatus(Available: true, result.Configured, result.DailyRequestQuota);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<GeminiKeyTestResult> TestAsync(string? apiKey, CancellationToken cancellationToken)
    {
        try
        {
            var result = await api.TestAsync(new TestLocalAiKeyDto(apiKey), cancellationToken);
            return new GeminiKeyTestResult(result.Ok, State(result.Status));
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}
