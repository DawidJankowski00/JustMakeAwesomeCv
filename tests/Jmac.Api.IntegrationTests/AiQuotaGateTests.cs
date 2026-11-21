using Jmac.Modules.Ai;
using Jmac.Modules.Ai.Quotas;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.Api.IntegrationTests;

/// <summary>The per-minute gate on its own (no API host): it spaces requests out instead of failing them.</summary>
public sealed class AiQuotaGateTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static AiFeatureOptions Limits(int rpm = 2, int tpm = 1000, int maxWait = 60) =>
        new() { Model = "m", RequestsPerMinute = rpm, TokensPerMinute = tpm, MaxWaitSeconds = maxWait };

    [Fact]
    public async Task Lets_requests_through_up_to_the_per_minute_limit()
    {
        var gate = new AiQuotaGate(new FakeTimeProvider());

        Assert.True((await gate.AcquireAsync("gemini:m", Limits(), 10, TimeSpan.FromSeconds(60), Ct)).IsSuccess);
        Assert.True((await gate.AcquireAsync("gemini:m", Limits(), 10, TimeSpan.FromSeconds(60), Ct)).IsSuccess);
    }

    [Fact]
    public async Task Waits_for_the_oldest_request_to_leave_the_minute()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(), 10, TimeSpan.FromSeconds(60), Ct);
        time.Advance(TimeSpan.FromSeconds(20));
        await gate.AcquireAsync("gemini:m", Limits(), 10, TimeSpan.FromSeconds(60), Ct);

        var third = gate.AcquireAsync("gemini:m", Limits(), 10, TimeSpan.FromSeconds(60), Ct);
        Assert.False(third.IsCompleted);

        time.Advance(TimeSpan.FromSeconds(39));
        Assert.False(third.IsCompleted);
        time.Advance(TimeSpan.FromSeconds(1));
        Assert.True((await third).IsSuccess);
    }

    [Fact]
    public async Task Answers_busy_when_the_next_slot_is_further_away_than_the_longest_wait()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(rpm: 1, maxWait: 10), 10, TimeSpan.FromSeconds(10), Ct);

        var result = await gate.AcquireAsync("gemini:m", Limits(rpm: 1, maxWait: 10), 10, TimeSpan.FromSeconds(10), Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("ai_busy", result.Error.Code);
        Assert.Equal(60, result.Error.Details?["retryAfter"]);
    }

    [Fact]
    public async Task Counts_tokens_as_well_as_requests()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000), 700, TimeSpan.FromSeconds(60), Ct);

        var second = await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000, maxWait: 0), 400, TimeSpan.FromSeconds(0), Ct);

        Assert.Equal("ai_busy", second.Error?.Code);
        Assert.True((await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000), 300, TimeSpan.FromSeconds(60), Ct)).IsSuccess);
    }

    [Fact]
    public async Task Keeps_models_apart()
    {
        var gate = new AiQuotaGate(new FakeTimeProvider());
        await gate.AcquireAsync("gemini:a", Limits(rpm: 1, maxWait: 0), 10, TimeSpan.FromSeconds(0), Ct);

        Assert.True((await gate.AcquireAsync("gemini:b", Limits(rpm: 1, maxWait: 0), 10, TimeSpan.FromSeconds(0), Ct)).IsSuccess);
    }

    [Fact]
    public async Task Gives_waiting_requests_the_freed_slots_one_by_one()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(rpm: 1), 10, TimeSpan.FromSeconds(120), Ct);

        var waiting = Enumerable.Range(0, 2).Select(_ => gate.AcquireAsync("gemini:m", Limits(rpm: 1), 10, TimeSpan.FromSeconds(120), Ct)).ToList();
        time.Advance(TimeSpan.FromSeconds(60));
        await Task.WhenAny(waiting);
        Assert.Equal(1, waiting.Count(w => w.IsCompleted));

        time.Advance(TimeSpan.FromSeconds(60));
        var results = await Task.WhenAll(waiting);
        Assert.All(results, result => Assert.True(result.IsSuccess));
    }

    [Fact]
    public async Task Lets_through_a_request_estimated_above_the_token_limit_when_the_minute_is_empty()
    {
        var gate = new AiQuotaGate(new FakeTimeProvider());

        var result = await gate.AcquireAsync("gemini:m", Limits(rpm: 10, tpm: 1000), 5000, TimeSpan.Zero, Ct);

        Assert.True(result.IsSuccess);
    }

    [Fact]
    public async Task Waits_no_longer_than_the_budget_left_for_the_request()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(rpm: 1), 10, TimeSpan.FromSeconds(60), Ct);

        var result = await gate.AcquireAsync("gemini:m", Limits(rpm: 1, maxWait: 120), 10, TimeSpan.FromSeconds(5), Ct);

        Assert.Equal("ai_busy", result.Error?.Code);
    }
}

/// <summary>The quota day of the provider: midnight Pacific time, standard and daylight saving time.</summary>
public sealed class AiQuotaClockTests
{
    private static (DateOnly Day, DateTimeOffset ResetsAt) At(string utc) =>
        new AiQuotaClock(Options.Create(new AiOptions()), new FakeTimeProvider(DateTimeOffset.Parse(utc, System.Globalization.CultureInfo.InvariantCulture))).Today();

    [Theory]
    [InlineData("2026-11-21T07:59:59Z", "2026-11-20", "2026-11-21T08:00:00Z")]
    [InlineData("2026-11-21T08:00:00Z", "2026-11-21", "2026-11-22T08:00:00Z")]
    [InlineData("2026-03-08T07:30:00Z", "2026-03-07", "2026-03-08T08:00:00Z")]
    [InlineData("2026-03-08T12:00:00Z", "2026-03-08", "2026-03-09T07:00:00Z")]
    [InlineData("2026-11-01T12:00:00Z", "2026-11-01", "2026-11-02T08:00:00Z")]
    public void Starts_each_day_at_midnight_in_California(string now, string day, string resetsAt)
    {
        var (today, reset) = At(now);

        Assert.Equal(DateOnly.Parse(day, System.Globalization.CultureInfo.InvariantCulture), today);
        Assert.Equal(DateTimeOffset.Parse(resetsAt, System.Globalization.CultureInfo.InvariantCulture), reset);
    }
}
