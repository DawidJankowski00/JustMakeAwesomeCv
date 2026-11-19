using Jmac.SharedKernel;
using Microsoft.Extensions.Time.Testing;

namespace Jmac.SharedKernel.Tests;

public sealed class UuidV7IdGeneratorTests
{
    [Fact]
    public void NewId_returns_version_7_uuid()
    {
        var generator = new UuidV7IdGenerator(TimeProvider.System);

        var id = generator.NewId();

        Assert.Equal(7, id.Version);
    }

    [Fact]
    public void NewId_values_are_ordered_by_creation_time()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));
        var generator = new UuidV7IdGenerator(time);

        var first = generator.NewId();
        time.Advance(TimeSpan.FromMilliseconds(5));
        var second = generator.NewId();

        Assert.True(string.CompareOrdinal(first.ToString(), second.ToString()) < 0);
    }

    [Fact]
    public void NewId_never_repeats_within_the_same_millisecond()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 11, 19, 12, 0, 0, TimeSpan.Zero));
        var generator = new UuidV7IdGenerator(time);

        var ids = Enumerable.Range(0, 10_000).Select(_ => generator.NewId()).ToHashSet();

        Assert.Equal(10_000, ids.Count);
    }
}
