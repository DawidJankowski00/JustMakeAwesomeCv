using System.Text.Json;
using WireMock.Logging;
using WireMock.Matchers;
using WireMock.RequestBuilders;
using WireMock.ResponseBuilders;
using WireMock.Server;

namespace Jmac.Api.IntegrationTests.Infrastructure;

/// <summary>
/// Stands in for the Gemini API: the API's real Google client talks to this server. Each test puts a
/// unique marker into its offer text and sets up the answers for requests that contain it, so tests
/// never see each other's requests.
/// </summary>
public sealed class GeminiFake : IDisposable
{
    public const string Model = "test-model";

    /// <summary>The tailoring model of the tests (a separate model, so its requests are told apart by the address).</summary>
    public const string TailoringModel = "test-tailoring-model";

    /// <summary>The model that describes repositories in the tests.</summary>
    public const string ProjectsModel = "test-projects-model";

    /// <summary>The model that proposes the other language of profile texts in the tests.</summary>
    public const string TranslationModel = "test-translation-model";

    /// <summary>The model that reads profile entries from a CV or LinkedIn PDF in the tests.</summary>
    public const string DocumentsModel = "test-documents-model";

    public const string ApiKey = "test-gemini-key";

    private readonly WireMockServer _server = WireMockServer.Start();

    public string Url => _server.Url!;

    /// <summary>A unique marker to put into the offer text of one test.</summary>
    /// <summary>
    /// Letters only: the answers are checked for numbers the source does not have, and a random digit group equal to one of
    /// a test ("50") would hide the difference.
    /// </summary>
    public static string NewMarker() =>
        $"marker-{string.Concat(Guid.NewGuid().ToString("N").Select(c => char.IsDigit(c) ? (char)('g' + (c - '0')) : c))}";

    /// <summary>Answers requests containing <paramref name="marker"/> with <paramref name="output"/> as the model's JSON.</summary>
    public void Answer(string marker, object output, string finishReason = "STOP", TimeSpan? delay = null)
    {
        var response = Response.Create()
            .WithStatusCode(200)
            .WithHeader("Content-Type", "application/json")
            .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), finishReason));
        _server.Given(RequestWith(marker)).AtPriority(10).RespondWith(delay is { } wait ? response.WithDelay(wait) : response);
    }

    /// <summary>The first request gets <paramref name="status"/> (a server error), the next ones <paramref name="output"/>.</summary>
    public void FailOnceThenAnswer(string marker, int status, object output)
    {
        _server.Given(RequestWith(marker)).InScenario(marker).WillSetStateTo("failed").AtPriority(1)
            .RespondWith(Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json")
                .WithBody(ErrorBody(status, "Simulated failure", "UNAVAILABLE")));
        Answer(marker, output);
    }

    /// <summary>Every request is rejected with <paramref name="status"/> (e.g. 400 for an unknown model, 403 for a bad key).</summary>
    public void Reject(string marker, int status) =>
        _server.Given(RequestWith(marker)).AtPriority(1)
            .RespondWith(Response.Create().WithStatusCode(status).WithHeader("Content-Type", "application/json")
                .WithBody(ErrorBody(status, "Simulated rejection", "INVALID_ARGUMENT")));

    /// <summary>
    /// Requests sent with <paramref name="apiKey"/> (a key test) get <paramref name="status"/> with Google's error
    /// body: its <c>status</c> and <paramref name="message"/> followed by the key (to check it is never logged).
    /// </summary>
    public void RejectKey(string apiKey, int status, string googleStatus, string message) =>
        _server.Given(KeyRequest(apiKey)).AtPriority(1).RespondWith(Response.Create()
            .WithStatusCode(status)
            .WithHeader("Content-Type", "application/json")
            .WithBody(JsonSerializer.Serialize(new
            {
                error = new
                {
                    code = status,
                    message = $"{message} ({apiKey})",
                    status = googleStatus,
                },
            })));

    /// <summary>Requests sent with <paramref name="apiKey"/> get <paramref name="fault"/> (a cut connection, an empty answer).</summary>
    public void BreakKey(string apiKey, FaultType fault) =>
        _server.Given(KeyRequest(apiKey)).AtPriority(1).RespondWith(Response.Create().WithFault(fault));

    /// <summary>
    /// The model list for <paramref name="apiKey"/>: each model as Gemini lists it (name, methods, thinking). Only on
    /// <c>v1beta</c>, the API version where the configured <c>-latest</c> aliases exist.
    /// </summary>
    public void ListModels(string apiKey, params object[] models) =>
        _server.Given(Request.Create().UsingGet().WithPath("/v1beta/models").WithHeader("x-goog-api-key", apiKey))
            .AtPriority(1)
            .RespondWith(Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(JsonSerializer.Serialize(new { models })));

    /// <summary>The model list for <paramref name="apiKey"/> is refused with <paramref name="status"/>.</summary>
    public void RejectModelList(string apiKey, int status, string googleStatus) =>
        _server.Given(Request.Create().UsingGet().WithPath(new WildcardMatcher("*/models")).WithHeader("x-goog-api-key", apiKey))
            .AtPriority(1)
            .RespondWith(Response.Create()
                .WithStatusCode(status)
                .WithHeader("Content-Type", "application/json")
                .WithBody(JsonSerializer.Serialize(new { error = new { code = status, message = $"Simulated {googleStatus} ({apiKey})", status = googleStatus } })));

    /// <summary>A model as Gemini's list gives it.</summary>
    public static object ListedModel(string id, bool thinking = false, params string[] methods) => new
    {
        name = $"models/{id}",
        displayName = $"Display {id}",
        supportedGenerationMethods = methods.Length == 0 ? new[] { "generateContent", "countTokens" } : methods,
        inputTokenLimit = 1_048_576,
        outputTokenLimit = 65_536,
        thinking,
    };

    /// <summary>Answers requests to <paramref name="model"/> containing <paramref name="marker"/> with <paramref name="output"/>.</summary>
    public void AnswerWith(string model, string marker, object output) =>
        _server.Given(Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{model}:generateContent")).WithBody(new WildcardMatcher($"*{marker}*")))
            .AtPriority(10)
            .RespondWith(Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), "STOP")));

    /// <summary>Requests sent with <paramref name="apiKey"/> are answered after <paramref name="delay"/>.</summary>
    public void DelayKey(string apiKey, TimeSpan delay) =>
        _server.Given(KeyRequest(apiKey)).AtPriority(1).RespondWith(Response.Create()
            .WithStatusCode(200)
            .WithHeader("Content-Type", "application/json")
            .WithBody(Candidate("OK", "STOP"))
            .WithDelay(delay));

    /// <summary>
    /// Answers tailoring requests containing <paramref name="marker"/>: the first request gets the first
    /// output, the second the second, and so on (the last one repeats).
    /// </summary>
    public void AnswerTailoring(string marker, params object[] outputs)
    {
        static IResponseBuilder Reply(object output) => Response.Create()
            .WithStatusCode(200)
            .WithHeader("Content-Type", "application/json")
            .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), "STOP"));
        IRequestBuilder Tailoring() => Request.Create().UsingPost()
            .WithPath(new WildcardMatcher($"*/{TailoringModel}:generateContent"))
            .WithBody(new WildcardMatcher($"*{marker}*"));

        if (outputs.Length == 1)
        {
            _server.Given(Tailoring()).AtPriority(5).RespondWith(Reply(outputs[0]));
            return;
        }

        // Answer i moves the scenario to state i + 1; the last answer keeps its state, so it repeats.
        for (var i = 0; i < outputs.Length; i++)
        {
            var step = _server.Given(Tailoring()).InScenario($"tailoring-{marker}");
            if (i > 0)
            {
                step = step.WhenStateIs($"answered-{i}");
            }

            step.WillSetStateTo($"answered-{Math.Min(i + 1, outputs.Length - 1)}").AtPriority(5).RespondWith(Reply(outputs[i]));
        }
    }

    /// <summary>Answers requests to describe a repository containing <paramref name="marker"/>.</summary>
    public void AnswerProject(string marker, object output) =>
        _server.Given(ProjectRequest(marker)).AtPriority(10).RespondWith(Response.Create()
            .WithStatusCode(200)
            .WithHeader("Content-Type", "application/json")
            .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), "STOP")));

    public void RejectProject(string marker, int status) =>
        _server.Given(ProjectRequest(marker)).AtPriority(1).RespondWith(Response.Create()
            .WithStatusCode(status)
            .WithHeader("Content-Type", "application/json")
            .WithBody(ErrorBody(status, "Simulated rejection", "INVALID_ARGUMENT")));

    /// <summary>Answers requests to translate profile texts containing <paramref name="marker"/>.</summary>
    public void AnswerTranslation(string marker, object output) =>
        _server.Given(Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{TranslationModel}:generateContent")).WithBody(new WildcardMatcher($"*{marker}*")))
            .AtPriority(10)
            .RespondWith(Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), "STOP")));

    /// <summary>Answers requests to read profile entries from a document containing <paramref name="marker"/>.</summary>
    public void AnswerDocument(string marker, object output) =>
        _server.Given(Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{DocumentsModel}:generateContent")).WithBody(new WildcardMatcher($"*{marker}*")))
            .AtPriority(10)
            .RespondWith(Response.Create()
                .WithStatusCode(200)
                .WithHeader("Content-Type", "application/json")
                .WithBody(Candidate(JsonSerializer.Serialize(output, HttpJson.Options), "STOP")));

    private static IRequestBuilder ProjectRequest(string marker) =>
        Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{ProjectsModel}:generateContent")).WithBody(new WildcardMatcher($"*{marker}*"));

    /// <summary>The bodies of the requests to <paramref name="model"/> that contained <paramref name="marker"/>.</summary>
    public IReadOnlyList<JsonElement> RequestsTo(string model, string marker) =>
        _server.LogEntries
            .Where(entry => entry.RequestMessage?.Body?.Contains(marker, StringComparison.Ordinal) == true
                && entry.RequestMessage.Path.Contains($"/{model}:", StringComparison.Ordinal))
            .Select(Body)
            .ToList();

    /// <summary>Answers with a blocked candidate (no text, <c>SAFETY</c>).</summary>
    public void Refuse(string marker) =>
        _server.Given(RequestWith(marker)).AtPriority(10).RespondWith(Response.Create()
            .WithStatusCode(200)
            .WithHeader("Content-Type", "application/json")
            .WithBody("""{"candidates":[{"finishReason":"SAFETY","index":0}],"modelVersion":"test-model"}"""));

    /// <summary>The first <paramref name="times"/> requests get a per-minute <c>429</c> with a retry delay, then <paramref name="output"/>.</summary>
    public void RateLimitThenAnswer(string marker, int times, string retryDelay, object output)
    {
        for (var i = 0; i < times; i++)
        {
            var step = _server.Given(RequestWith(marker)).InScenario(marker);
            if (i > 0)
            {
                step = step.WhenStateIs($"limited-{i}");
            }

            step.WillSetStateTo($"limited-{i + 1}")
                .AtPriority(1)
                .RespondWith(Error429("GenerateRequestsPerMinutePerProjectPerModel-FreeTier", retryDelay));
        }

        Answer(marker, output);
    }

    /// <summary>Every request gets a <c>429</c> for the daily limit.</summary>
    public void DailyLimit(string marker) =>
        _server.Given(RequestWith(marker)).AtPriority(1)
            .RespondWith(Error429("GenerateRequestsPerDayPerProjectPerModel-FreeTier", "30s"));

    /// <summary>The bodies of the requests that contained <paramref name="marker"/>.</summary>
    public IReadOnlyList<JsonElement> Requests(string marker) =>
        _server.LogEntries
            .Where(entry => entry.RequestMessage?.Body?.Contains(marker, StringComparison.Ordinal) == true)
            .Select(Body)
            .ToList();

    /// <summary>The request paths and API keys of the requests that contained <paramref name="marker"/>.</summary>
    public IReadOnlyList<(string Path, string? ApiKey)> Calls(string marker) =>
        _server.LogEntries
            .Where(entry => entry.RequestMessage?.Body?.Contains(marker, StringComparison.Ordinal) == true)
            .Select(entry => (
                entry.RequestMessage!.Path,
                entry.RequestMessage.Headers?.TryGetValue("x-goog-api-key", out var key) == true ? key.FirstOrDefault() : null))
            .ToList();

    public void Dispose() => _server.Dispose();

    private static IRequestBuilder KeyRequest(string apiKey) =>
        Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{Model}:generateContent")).WithHeader("x-goog-api-key", apiKey);

    /// <summary>Requests to the extraction model (the tailoring model has its own answers).</summary>
    private static IRequestBuilder RequestWith(string marker) =>
        Request.Create().UsingPost().WithPath(new WildcardMatcher($"*/{Model}:generateContent")).WithBody(new WildcardMatcher($"*{marker}*"));

    private static JsonElement Body(ILogEntry entry) => JsonDocument.Parse(entry.RequestMessage!.Body!).RootElement.Clone();

    private static string Candidate(string text, string finishReason) => JsonSerializer.Serialize(new
    {
        candidates = new[]
        {
            new
            {
                content = new { role = "model", parts = new[] { new { text } } },
                finishReason,
                index = 0,
            },
        },
        usageMetadata = new { promptTokenCount = 120, candidatesTokenCount = 80, totalTokenCount = 200 },
        modelVersion = Model,
    });

    private static string ErrorBody(int code, string message, string status) =>
        JsonSerializer.Serialize(new { error = new { code, message, status } });

    private static IResponseBuilder Error429(string quotaId, string retryDelay) => Response.Create()
        .WithStatusCode(429)
        .WithHeader("Content-Type", "application/json")
        .WithBody(JsonSerializer.Serialize(new
        {
            error = new
            {
                code = 429,
                message = "You exceeded your current quota, please check your plan and billing details.",
                status = "RESOURCE_EXHAUSTED",
                details = new object[]
                {
                    new Dictionary<string, object>
                    {
                        ["@type"] = "type.googleapis.com/google.rpc.QuotaFailure",
                        ["violations"] = new[] { new { quotaMetric = "generativelanguage.googleapis.com/generate_content_free_tier_requests", quotaId } },
                    },
                    new Dictionary<string, object>
                    {
                        ["@type"] = "type.googleapis.com/google.rpc.RetryInfo",
                        ["retryDelay"] = retryDelay,
                    },
                },
            },
        }));
}
