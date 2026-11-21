using System.Collections.Concurrent;
using Google.GenAI;
using Google.GenAI.Types;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// Gives each AI feature the <see cref="IChatClient"/> of its configured provider and model. Features
/// depend only on <see cref="IChatClient"/>, so switching a provider is a configuration change.
/// </summary>
internal sealed class AiChatClients(IOptions<AiOptions> options, IHostEnvironment environment) : IDisposable
{
    private readonly ConcurrentDictionary<string, IChatClient> _clients = new(StringComparer.Ordinal);

    /// <summary>
    /// The Gemini client's own long-lived HTTP client, outside the HTTP client factory on purpose: the
    /// factory's default resilience handler would retry a 429 at once, ignoring the provider's retry delay
    /// and the daily limit. The runner retries in step with the provider's limits instead.
    /// </summary>
    private readonly HttpClient _http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = TimeSpan.FromSeconds(options.Value.Gemini.TimeoutSeconds + 5),
    };

    private Client? _gemini;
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

    public void Dispose()
    {
        _gemini?.Dispose();
        _http.Dispose();
    }

    private Client? Gemini()
    {
        lock (_clients)
        {
            if (!_geminiCreated)
            {
                _gemini = CreateGemini(options.Value.Gemini, _http);
                _geminiCreated = true;
            }

            return _gemini;
        }
    }

    private static Client? CreateGemini(GeminiOptions gemini, HttpClient httpClient)
    {
        if (string.IsNullOrWhiteSpace(gemini.ApiKey))
        {
            return null;
        }

        var http = new HttpOptions
        {
            Timeout = gemini.TimeoutSeconds * 1000,
            // Retries are the quota gate's job: it honours the provider's retry delay and the limits.
            RetryOptions = new HttpRetryOptions { Attempts = 1 },
        };
        if (!string.IsNullOrWhiteSpace(gemini.BaseUrl))
        {
            http.BaseUrl = gemini.BaseUrl;
        }

        return new Client(
            apiKey: gemini.ApiKey,
            httpOptions: http,
            clientOptions: new ClientOptions { HttpClientFactory = () => httpClient });
    }
}
