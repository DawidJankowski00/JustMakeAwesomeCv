using System.Net;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.Ai;

public sealed record LocalAiSettingsDto(bool Configured, int DailyRequestQuota);

public sealed record UpdateLocalAiSettingsDto(string? ApiKey);

public sealed record TestLocalAiKeyDto(string? ApiKey);

public sealed record TestLocalAiKeyResultDto(bool Ok, string Status);

/// <summary>Local API endpoints for managing the user's Gemini API key.</summary>
public interface ILocalAiSettingsApi
{
    [Get("/api/v1/local/settings/ai")]
    Task<LocalAiSettingsDto> GetAsync(CancellationToken cancellationToken);

    [Put("/api/v1/local/settings/ai")]
    Task<LocalAiSettingsDto> UpdateAsync([Body] UpdateLocalAiSettingsDto request, CancellationToken cancellationToken);

    [Post("/api/v1/local/settings/ai/test")]
    Task<TestLocalAiKeyResultDto> TestAsync([Body] TestLocalAiKeyDto request, CancellationToken cancellationToken);
}

internal sealed class LocalAiSettingsClient(ILocalAiSettingsApi api) : IGeminiKeyClient
{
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
            var state = result.Status switch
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
            return new GeminiKeyTestResult(result.Ok, state);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}
