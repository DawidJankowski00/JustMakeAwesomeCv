using System.Collections.Concurrent;
using Jmac.SharedKernel.Results;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Quotas;

/// <summary>
/// One AI call at a time per user: the daily quota is checked before the call and counted after it, so
/// parallel requests of one user could otherwise all pass the check on the last free request. In memory,
/// like the per-minute gate (one API instance).
/// </summary>
internal sealed class AiUserLocks
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _locks = new();

    public async Task<IDisposable> AcquireAsync(Guid userId, CancellationToken cancellationToken)
    {
        var semaphore = _locks.GetOrAdd(userId, _ => new SemaphoreSlim(1, 1));
        await semaphore.WaitAsync(cancellationToken);
        return new Release(semaphore);
    }

    private sealed class Release(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}

/// <summary>The quota day: the provider's daily limits and the per-user quotas reset at its end.</summary>
internal sealed class AiQuotaClock(IOptions<AiOptions> options, TimeProvider time)
{
    private readonly TimeZoneInfo _zone = TimeZoneInfo.FindSystemTimeZoneById(options.Value.QuotaTimeZone);

    public DateTimeOffset Now => time.GetUtcNow();

    /// <summary>Today in the quota time zone and the moment the next day starts.</summary>
    public (DateOnly Day, DateTimeOffset ResetsAt) Today()
    {
        var now = time.GetUtcNow();
        var local = TimeZoneInfo.ConvertTime(now, _zone);
        var day = DateOnly.FromDateTime(local.DateTime);
        var nextMidnight = local.Date.AddDays(1);
        var resetsAt = new DateTimeOffset(nextMidnight, _zone.GetUtcOffset(nextMidnight));
        return (day, resetsAt);
    }
}

/// <summary>
/// Spaces requests out so they stay within a model's per-minute limits (requests and tokens) instead of
/// failing with <c>429</c>. Limits are per model and shared by every user, as on the provider's side.
/// In memory: the API runs as one instance; the daily limits are kept in the database.
/// </summary>
internal sealed class AiQuotaGate(TimeProvider time)
{
    private static readonly TimeSpan Window = TimeSpan.FromMinutes(1);

    private readonly Dictionary<string, Queue<(DateTimeOffset At, int Tokens)>> _windows = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();

    /// <summary>
    /// Waits for a free slot of the model (at most <paramref name="maxWait"/>, what is left of the request's
    /// wait budget) and takes it, returning how long it waited; answers <c>ai_busy</c> with the time to
    /// the next slot when waiting longer would be needed.
    /// </summary>
    public async Task<Result<TimeSpan>> AcquireAsync(
        string modelKey, AiFeatureOptions limits, int estimatedTokens, TimeSpan maxWait, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(limits);
        var tokens = Math.Clamp(estimatedTokens, 1, limits.TokensPerMinute);
        var waited = TimeSpan.Zero;

        while (true)
        {
            var wait = TryTake(modelKey, limits, tokens);
            if (wait == TimeSpan.Zero)
            {
                return waited;
            }

            if (waited + wait > maxWait)
            {
                return Error.TooManyRequests(
                    "ai_busy", "The AI model is at its per-minute limit; try again shortly.", wait);
            }

            await Task.Delay(wait, time, cancellationToken);
            waited += wait;
        }
    }

    /// <summary>Takes a slot and returns zero, or returns how long until one may be free.</summary>
    private TimeSpan TryTake(string modelKey, AiFeatureOptions limits, int tokens)
    {
        lock (_lock)
        {
            var now = time.GetUtcNow();
            if (!_windows.TryGetValue(modelKey, out var window))
            {
                window = new Queue<(DateTimeOffset, int)>();
                _windows[modelKey] = window;
            }

            while (window.Count > 0 && window.Peek().At + Window <= now)
            {
                window.Dequeue();
            }

            var used = window.Sum(entry => entry.Tokens);
            if (window.Count < limits.RequestsPerMinute && used + tokens <= limits.TokensPerMinute)
            {
                window.Enqueue((now, tokens));
                return TimeSpan.Zero;
            }

            // The oldest requests leave the window first: wait until enough of them have.
            var freedTokens = 0;
            var freedRequests = 0;
            foreach (var (at, entryTokens) in window)
            {
                freedTokens += entryTokens;
                freedRequests++;
                if (window.Count - freedRequests < limits.RequestsPerMinute && used - freedTokens + tokens <= limits.TokensPerMinute)
                {
                    return at + Window - now;
                }
            }

            return Window;
        }
    }
}
