using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Modules.Ai.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Api.IntegrationTests;

/// <summary>The AI usage counters are single-statement upserts (<c>INSERT … ON CONFLICT … DO UPDATE</c>): parallel requests never lose a count.</summary>
public sealed class AiUsageCounterTests(ApiFactory factory)
{
    private const int Parallel = 20;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Twenty_parallel_requests_count_exactly_twenty()
    {
        var userId = Guid.CreateVersion7();
        var model = $"model-{Guid.NewGuid():N}";
        var day = DateOnly.FromDateTime(DateTime.UtcNow);

        var totals = await Task.WhenAll(Enumerable.Range(0, Parallel).Select(_ => Task.Run(async () =>
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AiDbContext>();
            await db.AddUserUsageAsync(userId, day, "extraction", inputTokens: 1, outputTokens: 2, Ct);
            return await db.AddModelRequestAsync(day, "test", model, exhausted: false, Ct);
        }, Ct)));

        using var check = factory.Services.CreateScope();
        var context = check.ServiceProvider.GetRequiredService<AiDbContext>();
        var user = await context.UsageDaily.IgnoreQueryFilters().AsNoTracking().SingleAsync(u => u.UserId == userId && u.Day == day, Ct);
        var models = await context.ModelUsageDaily.AsNoTracking().SingleAsync(m => m.Model == model && m.Day == day, Ct);

        Assert.Equal((Parallel, Parallel, 2L * Parallel), (user.Requests, (int)user.InputTokens, user.OutputTokens));
        Assert.Equal(Parallel, models.Requests);
        Assert.Equal(Enumerable.Range(1, Parallel), totals.Order());
    }
}
