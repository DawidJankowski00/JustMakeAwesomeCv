using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Google.GenAI;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Providers;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Quotas;

/// <summary>A validated structured answer of a model and what it cost.</summary>
internal sealed record AiAnswer<T>(T Value, string Provider, string Model, int? InputTokens, int? OutputTokens, int DurationMs);

/// <summary>
/// Runs one structured model call for a feature, inside every limit: the kill switch, the user's daily
/// quota, the model's shared daily limit (kept in the database) and its per-minute limits (the gate).
/// A provider <c>429</c> is retried after the delay it asks for; a daily limit reported by the provider
/// marks the model as used up until the quota day ends.
/// </summary>
internal sealed partial class AiRunner(
    AiChatClients clients,
    AiQuotaGate gate,
    AiUserLocks userLocks,
    AiQuotaClock clock,
    AiDbContext db,
    IAiUserQuota userQuota,
    ICurrentUser currentUser,
    IOptionsMonitor<AiOptions> options,
    TimeProvider time,
    ILogger<AiRunner> logger)
{
    /// <summary>Serializer settings of the model's JSON output (and of the schema it is asked for).</summary>
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
    };

    /// <summary>Reads the model's JSON: like <see cref="Json"/>, but an enum value outside the schema becomes null.</summary>
    private static readonly JsonSerializerOptions ReadJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new LenientEnumConverter() },
    };

    private const int MaxAttempts = 3;

    /// <summary>Whether the feature can be used now, without calling the model (for the usage overview).</summary>
    public async Task<Error?> CheckAvailabilityAsync(string feature, AiFeatureOptions settings, CancellationToken cancellationToken)
    {
        if (!options.CurrentValue.Enabled)
        {
            return AiErrors.Disabled;
        }

        var client = clients.Get(settings);
        if (!client.IsSuccess)
        {
            return client.Error;
        }

        return await CheckDailyLimitsAsync(settings, cancellationToken);
    }

    /// <summary>Requests the current user made today across all AI features, and their daily quota.</summary>
    public async Task<(int Used, int Limit)> UserUsageAsync(CancellationToken cancellationToken)
    {
        var (day, _) = clock.Today();
        var used = await db.UsageDaily.Where(u => u.Day == day).SumAsync(u => (int?)u.Requests, cancellationToken) ?? 0;
        var limit = options.CurrentValue.UserDailyRequestQuota
            ?? await userQuota.GetDailyRequestQuotaAsync(cancellationToken);
        return (used, limit);
    }

    /// <summary>
    /// Runs one structured call. The optional <c>reject</c> check of a well-formed answer returns null to
    /// accept it, or the feedback for one more try; a rejected answer is not counted against the user's
    /// quota, like a malformed one.
    /// </summary>
    public async Task<Result<AiAnswer<T>>> RunAsync<T>(
        string feature,
        AiFeatureOptions settings,
        IList<ChatMessage> messages,
        ChatOptions chatOptions,
        CancellationToken cancellationToken,
        Func<T, string?>? reject = null)
    {
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(chatOptions);

        if (!options.CurrentValue.Enabled)
        {
            return AiErrors.Disabled;
        }

        var client = clients.Get(settings);
        if (!client.IsSuccess)
        {
            return client.Error;
        }

        // From the quota check to the count, one call per user at a time (see AiUserLocks).
        using var userLock = await userLocks.AcquireAsync(currentUser.RequiredUserId, cancellationToken);
        if (await CheckDailyLimitsAsync(settings, cancellationToken) is { } limit)
        {
            return limit;
        }

        var modelKey = $"{settings.Provider}:{settings.Model}";
        var maxWait = TimeSpan.FromSeconds(settings.MaxWaitSeconds);
        var estimatedTokens = (messages.Sum(m => m.Text.Length) / 4) + settings.MaxOutputTokens;
        var waited = TimeSpan.Zero;
        var stopwatch = Stopwatch.StartNew();

        for (var attempt = 1; attempt <= MaxAttempts; attempt++)
        {
            // One wait budget for the whole request: slot waits and retry delays together.
            var slot = await gate.AcquireAsync(modelKey, settings, estimatedTokens, maxWait - waited, cancellationToken);
            if (!slot.IsSuccess)
            {
                return slot.Error;
            }

            waited += slot.Value;

            var (day, resetsAt) = clock.Today();
            var sentToday = await db.AddModelRequestAsync(day, settings.Provider, settings.Model, exhausted: false, cancellationToken);
            if (sentToday > settings.RequestsPerDay)
            {
                return AiErrors.QuotaExhausted("provider", resetsAt, clock.Now);
            }

            TimeSpan retryIn;
            Error failure;
            try
            {
                var response = await client.Value.GetResponseAsync(messages, chatOptions, cancellationToken);
                var answer = Read<T>(response, settings, stopwatch);
                var feedback = answer.IsSuccess ? reject?.Invoke(answer.Value.Value) : null;
                if (answer.IsSuccess && feedback is null)
                {
                    await db.AddUserUsageAsync(
                        currentUser.RequiredUserId, day, feature, answer.Value.InputTokens, answer.Value.OutputTokens, cancellationToken);
                    return answer;
                }

                var error = answer.Error ?? AiErrors.InvalidResponse;
                if (feedback is not null && attempt < 2)
                {
                    // The model sees its answer and what was wrong with it.
                    messages.Add(new ChatMessage(ChatRole.Assistant, JsonSerializer.Serialize(answer.Value.Value, Json)));
                    messages.Add(new ChatMessage(ChatRole.User, feedback));
                }

                // A refusal is final; a malformed or rejected answer gets one more try.
                if (error == AiErrors.Refused || attempt >= 2)
                {
                    return error;
                }

                retryIn = TimeSpan.Zero;
                failure = error;
            }
            catch (ApiException exception) when (exception.StatusCode == 429)
            {
                var details = exception.Message + exception.InnerException?.Message;
                if (DailyQuota().IsMatch(details))
                {
                    LogDailyLimit(logger, settings.Model);
                    await db.AddModelRequestAsync(day, settings.Provider, settings.Model, exhausted: true, cancellationToken);
                    return AiErrors.QuotaExhausted("provider", resetsAt, clock.Now);
                }

                retryIn = RetryDelay(details) ?? Backoff(attempt);
                failure = Error.TooManyRequests("ai_busy", "The AI model is busy; try again shortly.", retryIn);
                LogRateLimited(logger, settings.Model, retryIn);
            }
            catch (ApiException exception) when (exception.StatusCode >= 500)
            {
                LogProviderError(logger, exception, settings.Model, exception.StatusCode);
                retryIn = Backoff(attempt);
                failure = AiErrors.Unavailable;
            }
            catch (ApiException exception)
            {
                // 400/401/403/404: a configuration problem (key, model id); retrying does not help.
                LogProviderError(logger, exception, settings.Model, exception.StatusCode);
                return AiErrors.Unavailable;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
            {
                LogProviderError(logger, exception, settings.Model, 0);
                retryIn = Backoff(attempt);
                failure = AiErrors.Unavailable;
            }

            // Out of attempts, or the provider asks for a longer wait than a request should take.
            if (attempt >= MaxAttempts || waited + retryIn > maxWait)
            {
                return failure;
            }

            await Task.Delay(retryIn, time, cancellationToken);
            waited += retryIn;
        }

        return AiErrors.Unavailable;
    }

    private async Task<Error?> CheckDailyLimitsAsync(AiFeatureOptions settings, CancellationToken cancellationToken)
    {
        var (day, resetsAt) = clock.Today();
        var (used, limit) = await UserUsageAsync(cancellationToken);
        if (used >= limit)
        {
            return AiErrors.QuotaExhausted("user", resetsAt, clock.Now);
        }

        var model = await db.ModelUsageDaily.AsNoTracking()
            .FirstOrDefaultAsync(m => m.Day == day && m.Provider == settings.Provider && m.Model == settings.Model, cancellationToken);
        return model is not null && (model.Exhausted || model.Requests >= settings.RequestsPerDay)
            ? AiErrors.QuotaExhausted("provider", resetsAt, clock.Now)
            : null;
    }

    private static Result<AiAnswer<T>> Read<T>(ChatResponse response, AiFeatureOptions settings, Stopwatch stopwatch)
    {
        if (response.FinishReason == ChatFinishReason.ContentFilter)
        {
            return AiErrors.Refused;
        }

        var text = response.Text;
        if (string.IsNullOrWhiteSpace(text))
        {
            // No text and no other reason: the model stopped without an answer (e.g. a blocked prompt).
            return response.FinishReason == ChatFinishReason.Stop ? AiErrors.InvalidResponse : AiErrors.Refused;
        }

        T? value;
        try
        {
            value = JsonSerializer.Deserialize<T>(StripFence(text), ReadJson);
        }
        catch (JsonException)
        {
            return AiErrors.InvalidResponse;
        }

        if (value is null)
        {
            return AiErrors.InvalidResponse;
        }

        var usage = response.Usage;
        return new AiAnswer<T>(
            value,
            settings.Provider,
            settings.Model,
            (int?)usage?.InputTokenCount,
            (int?)usage?.OutputTokenCount,
            (int)stopwatch.ElapsedMilliseconds);
    }

    /// <summary>Some models wrap JSON in a Markdown code fence even with a JSON response type.</summary>
    private static string StripFence(string text)
    {
        var trimmed = text.Trim();
        if (!trimmed.StartsWith("```", StringComparison.Ordinal))
        {
            return trimmed;
        }

        var start = trimmed.IndexOf('\n', StringComparison.Ordinal);
        var end = trimmed.LastIndexOf("```", StringComparison.Ordinal);
        return start >= 0 && end > start ? trimmed[(start + 1)..end] : trimmed;
    }

    /// <summary>The <c>retryDelay</c> of the error's <c>RetryInfo</c> ("34s", "1.5s").</summary>
    private static TimeSpan? RetryDelay(string details)
    {
        var match = RetryDelayPattern().Match(details);
        return match.Success && double.TryParse(match.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds)
            ? TimeSpan.FromSeconds(seconds)
            : null;
    }

    /// <summary>Exponential backoff with jitter when the provider gives no delay: about 1 s, 2 s, 4 s.</summary>
    private static TimeSpan Backoff(int attempt) =>
        TimeSpan.FromMilliseconds((Math.Pow(2, attempt - 1) * 1000) + Random.Shared.Next(0, 250));

    [GeneratedRegex("\"retryDelay\"\\s*:\\s*\"(\\d+(?:\\.\\d+)?)s\"")]
    private static partial Regex RetryDelayPattern();

    /// <summary>The quota that was hit is a daily one (e.g. <c>GenerateRequestsPerDayPerProjectPerModel-FreeTier</c>).</summary>
    [GeneratedRegex("PerDay", RegexOptions.IgnoreCase)]
    private static partial Regex DailyQuota();

    [LoggerMessage(Level = LogLevel.Warning, Message = "The daily limit of model {Model} is used up.")]
    private static partial void LogDailyLimit(ILogger logger, string model);

    [LoggerMessage(Level = LogLevel.Information, Message = "Model {Model} is rate limited; retrying in {Delay}.")]
    private static partial void LogRateLimited(ILogger logger, string model, TimeSpan delay);

    [LoggerMessage(Level = LogLevel.Error, Message = "The AI provider failed for model {Model} (status {Status}).")]
    private static partial void LogProviderError(ILogger logger, Exception exception, string model, int status);
}
