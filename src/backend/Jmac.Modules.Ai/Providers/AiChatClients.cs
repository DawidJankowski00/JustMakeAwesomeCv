using System.Collections.Concurrent;
using Google.GenAI;
using Google.GenAI.Types;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// Gives each AI feature the <see cref="IChatClient"/> of its configured provider and model. Features
/// depend only on <see cref="IChatClient"/>, so switching a provider is a configuration change.
/// Rebuilds the Gemini client automatically when <see cref="IGeminiApiKeyProvider"/> returns a new key.
/// </summary>
internal sealed partial class AiChatClients(
    IOptionsMonitor<AiOptions> options,
    IGeminiApiKeyProvider keyProvider,
    IHostEnvironment environment,
    ILogger<AiChatClients> logger) : IGeminiKeyTester, IGeminiModels, IDisposable
{
    /// <summary>How long a listing of the models is reused (the list changes when Google adds or retires a model).</summary>
    private static readonly TimeSpan ModelListLifetime = TimeSpan.FromMinutes(10);

    /// <summary>More models than this are not offered (Gemini lists a few dozen).</summary>
    private const int MaxModels = 200;

    private readonly ConcurrentDictionary<string, IChatClient> _clients = new(StringComparer.Ordinal);
    private readonly Lock _modelGate = new();

    private (string Key, long At, GeminiModelList List)? _models;

    private Client? _gemini;
    private HttpClient? _geminiHttp;
    private string? _geminiKey;
    private bool _geminiCreated;

    /// <summary>The client for the feature, or <c>ai_not_configured</c> when its provider cannot be used.</summary>
    public Result<IChatClient> Get(AiFeatureOptions feature)
    {
        ArgumentNullException.ThrowIfNull(feature);

        switch (feature.Provider)
        {
            case AiProviders.Gemini when Gemini() is { } gemini && !string.IsNullOrWhiteSpace(feature.Model):
                return Result<IChatClient>.Success(_clients.GetOrAdd($"gemini:{feature.Model}", _ => gemini.AsIChatClient(feature.Model)));

            // Never in production: the stand-in answers without a model.
            case AiProviders.Development when environment.IsDevelopment() || environment.IsEnvironment("Testing"):
                return Result<IChatClient>.Success(_clients.GetOrAdd("development", _ => new DevelopmentChatClient()));

            default:
                return Error.Unavailable(
                    "ai_not_configured", $"The AI provider '{feature.Provider}' is not configured for model '{feature.Model}'.");
        }
    }

    public async Task<GeminiKeyTestResult> TestAsync(string apiKey, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return new GeminiKeyTestResult(false, "not_configured");
        }

        var current = options.CurrentValue;
        var model = !string.IsNullOrWhiteSpace(current.Extraction.Model)
            ? current.Extraction.Model
            : current.Tailoring.Model;
        if (string.IsNullOrWhiteSpace(model))
        {
            return new GeminiKeyTestResult(false, "not_configured");
        }

        using var testHttp = CreateHttpClient(current.Gemini.TimeoutSeconds);
        using var client = CreateGemini(current.Gemini, apiKey.Trim(), testHttp);
        if (client is null)
        {
            return new GeminiKeyTestResult(false, "not_configured");
        }

        try
        {
            var chatClient = client.AsIChatClient(model);
            var chatOptions = new ChatOptions { MaxOutputTokens = 8, Temperature = 0 };
            GeminiSettings.Apply(chatOptions, current.Extraction);
            await chatClient.GetResponseAsync([new ChatMessage(ChatRole.User, "Reply with OK.")], chatOptions, cancellationToken);
            return new GeminiKeyTestResult(true, "ok");
        }
        catch (ApiException exception)
        {
            var failure = GeminiFailure.Read(exception.StatusCode, exception.Status, exception.Message, apiKey);
            LogTestRejected(logger, model, exception.StatusCode, exception.Status, failure.Message);
            return new GeminiKeyTestResult(false, failure.TestStatus);
        }
        catch (System.Text.Json.JsonException exception)
        {
            // An answer that is not Gemini's JSON (e.g. an empty body, or a page of a proxy in between).
            LogTestUnreadable(logger, model, GeminiFailure.Redact(exception.Message, apiKey));
            return new GeminiKeyTestResult(false, "provider_error");
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogTestUnreachable(logger, model, exception.GetType().Name, GeminiFailure.Redact(exception.Message, apiKey));
            return new GeminiKeyTestResult(false, "unavailable");
        }
    }

    public async Task<GeminiModelList> ListAsync(CancellationToken cancellationToken)
    {
        var key = NormalizeKey(keyProvider.GetApiKey());
        if (key is null || Gemini() is not { } client)
        {
            return new GeminiModelList("not_configured", []);
        }

        lock (_modelGate)
        {
            if (_models is { } cached && string.Equals(cached.Key, key, StringComparison.Ordinal)
                && System.Environment.TickCount64 - cached.At < (long)ModelListLifetime.TotalMilliseconds)
            {
                return cached.List;
            }
        }

        GeminiModelList list;
        try
        {
            var models = new List<GeminiModel>();
            var pager = await client.Models.ListAsync(new ListModelsConfig { PageSize = 100, QueryBase = true }, cancellationToken);
            await foreach (var model in pager.WithCancellation(cancellationToken))
            {
                if (GeminiModelFilter.TextModelId(model.Name, model.SupportedActions) is { } id)
                {
                    models.Add(new GeminiModel(id, string.IsNullOrWhiteSpace(model.DisplayName) ? id : model.DisplayName, model.InputTokenLimit, model.OutputTokenLimit, model.Thinking == true));
                }

                if (models.Count >= MaxModels)
                {
                    break;
                }
            }

            list = new GeminiModelList("ok", [.. models.DistinctBy(model => model.Id, StringComparer.Ordinal).OrderBy(model => model.Id, StringComparer.Ordinal)]);
        }
        catch (ApiException exception)
        {
            var failure = GeminiFailure.Read(exception.StatusCode, exception.Status, exception.Message, key);
            LogListRejected(logger, exception.StatusCode, exception.Status, failure.Message);

            // A model listing has no model: a 404 means the listing itself is not there.
            return new GeminiModelList(failure.TestStatus == "model_unavailable" ? "provider_error" : failure.TestStatus, []);
        }
        catch (System.Text.Json.JsonException exception)
        {
            LogListUnreachable(logger, nameof(System.Text.Json.JsonException), GeminiFailure.Redact(exception.Message, key));
            return new GeminiModelList("provider_error", []);
        }
        catch (Exception exception) when (exception is HttpRequestException
            || (exception is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            LogListUnreachable(logger, exception.GetType().Name, GeminiFailure.Redact(exception.Message, key));
            return new GeminiModelList("unavailable", []);
        }

        lock (_modelGate)
        {
            _models = (key, System.Environment.TickCount64, list);
        }

        return list;
    }

    public void Dispose()
    {
        _gemini?.Dispose();
        _geminiHttp?.Dispose();
    }

    private Client? Gemini()
    {
        var currentKey = NormalizeKey(keyProvider.GetApiKey());
        lock (_clients)
        {
            if (_geminiCreated && string.Equals(_geminiKey, currentKey, StringComparison.Ordinal))
            {
                return _gemini;
            }

            foreach (var key in _clients.Keys.Where(k => k.StartsWith("gemini:", StringComparison.Ordinal)).ToList())
            {
                _clients.TryRemove(key, out _);
            }

            var previousClient = _gemini;
            var previousHttp = _geminiHttp;
            var currentGemini = options.CurrentValue.Gemini;

            if (currentKey is null)
            {
                _gemini = null;
                _geminiHttp = null;
            }
            else
            {
                _geminiHttp = CreateHttpClient(currentGemini.TimeoutSeconds);
                _gemini = CreateGemini(currentGemini, currentKey, _geminiHttp);
            }

            _geminiKey = currentKey;
            _geminiCreated = true;
            previousClient?.Dispose();
            previousHttp?.Dispose();

            return _gemini;
        }
    }

    /// <summary>
    /// Dedicated HTTP client outside the HTTP client factory on purpose: the factory's default resilience handler
    /// would retry a 429 at once, ignoring the provider's retry delay and the daily limit.
    /// </summary>
    private static HttpClient CreateHttpClient(int timeoutSeconds) =>
        new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
        {
            Timeout = TimeSpan.FromSeconds(timeoutSeconds + 5),
        };

    private static string? NormalizeKey(string? key) => string.IsNullOrWhiteSpace(key) ? null : key.Trim();

    [LoggerMessage(
        Level = LogLevel.Warning,
        Message = "Testing the Gemini key failed for model {Model}: HTTP {StatusCode} {GoogleStatus}: {GoogleMessage}")]
    private static partial void LogTestRejected(ILogger logger, string model, int statusCode, string? googleStatus, string googleMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Testing the Gemini key got an answer that is not Gemini's for model {Model}: {Detail}")]
    private static partial void LogTestUnreadable(ILogger logger, string model, string detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Testing the Gemini key could not reach Gemini for model {Model}: {Failure}: {Detail}")]
    private static partial void LogTestUnreachable(ILogger logger, string model, string failure, string detail);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Listing the Gemini models failed: HTTP {StatusCode} {GoogleStatus}: {GoogleMessage}")]
    private static partial void LogListRejected(ILogger logger, int statusCode, string? googleStatus, string googleMessage);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Listing the Gemini models could not reach Gemini: {Failure}: {Detail}")]
    private static partial void LogListUnreachable(ILogger logger, string failure, string detail);

    private static Client? CreateGemini(GeminiOptions gemini, string? apiKey, HttpClient httpClient)
    {
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return null;
        }

        var http = new HttpOptions
        {
            Timeout = gemini.TimeoutSeconds * 1000,
            ApiVersion = gemini.ApiVersion,
            // Retries are the quota gate's job: it honours the provider's retry delay and the limits.
            RetryOptions = new HttpRetryOptions { Attempts = 1 },
        };
        if (!string.IsNullOrWhiteSpace(gemini.BaseUrl))
        {
            http.BaseUrl = gemini.BaseUrl;
        }

        return new Client(
            apiKey: apiKey,
            httpOptions: http,
            clientOptions: new ClientOptions { HttpClientFactory = () => httpClient });
    }
}
