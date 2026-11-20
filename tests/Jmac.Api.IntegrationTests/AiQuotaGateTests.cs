using Jmac.Modules.Ai;
using Jmac.Modules.Ai.Quotas;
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

        Assert.True((await gate.AcquireAsync("gemini:m", Limits(), 10, Ct)).IsSuccess);
        Assert.True((await gate.AcquireAsync("gemini:m", Limits(), 10, Ct)).IsSuccess);
    }

    [Fact]
    public async Task Waits_for_the_oldest_request_to_leave_the_minute()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(), 10, Ct);
        time.Advance(TimeSpan.FromSeconds(20));
        await gate.AcquireAsync("gemini:m", Limits(), 10, Ct);

        var third = gate.AcquireAsync("gemini:m", Limits(), 10, Ct);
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
        await gate.AcquireAsync("gemini:m", Limits(rpm: 1, maxWait: 10), 10, Ct);

        var result = await gate.AcquireAsync("gemini:m", Limits(rpm: 1, maxWait: 10), 10, Ct);

        Assert.False(result.IsSuccess);
        Assert.Equal("ai_busy", result.Error.Code);
        Assert.Equal(60, result.Error.Details?["retryAfter"]);
    }

    [Fact]
    public async Task Counts_tokens_as_well_as_requests()
    {
        var time = new FakeTimeProvider();
        var gate = new AiQuotaGate(time);
        await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000), 700, Ct);

        var second = await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000, maxWait: 0), 400, Ct);

        Assert.Equal("ai_busy", second.Error?.Code);
        Assert.True((await gate.AcquireAsync("gemini:m", Limits(rpm: 100, tpm: 1000), 300, Ct)).IsSuccess);
    }

    [Fact]
    public async Task Keeps_models_apart()
    {
        var gate = new AiQuotaGate(new FakeTimeProvider());
        await gate.AcquireAsync("gemini:a", Limits(rpm: 1, maxWait: 0), 10, Ct);

        Assert.True((await gate.AcquireAsync("gemini:b", Limits(rpm: 1, maxWait: 0), 10, Ct)).IsSuccess);
    }
}
