using System.Text.Json;
using Jmac.SharedKernel.Urls;

namespace Jmac.SharedKernel.Tests;

public sealed class OfferUrlTests
{
    private static readonly JsonDocument Fixture =
        JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "fixtures", "url-normalization.json")));

    public static TheoryData<string, string, string, string?> Cases()
    {
        var data = new TheoryData<string, string, string, string?>();
        foreach (var item in Fixture.RootElement.GetProperty("cases").EnumerateArray())
        {
            data.Add(
                item.GetProperty("input").GetString()!,
                item.GetProperty("normalized").GetString()!,
                item.GetProperty("source").GetString()!,
                item.GetProperty("externalId").GetString());
        }

        return data;
    }

    public static TheoryData<string> InvalidCases() =>
        new(Fixture.RootElement.GetProperty("invalid").EnumerateArray().Select(item => item.GetString()!));

    [Theory]
    [MemberData(nameof(Cases))]
    public void Normalizes_offer_urls(string input, string normalized, string source, string? externalId)
    {
        Assert.True(OfferUrl.TryParse(input, out var url));

        Assert.Equal(normalized, url!.Normalized);
        Assert.Equal(Enum.Parse<OfferSource>(source), url.Source);
        Assert.Equal(externalId, url.ExternalId);
    }

    [Theory]
    [MemberData(nameof(InvalidCases))]
    public void Rejects_values_that_are_not_absolute_http_urls(string input)
    {
        Assert.False(OfferUrl.TryParse(input, out var url));
        Assert.Null(url);
    }

    [Fact]
    public void Url_variants_of_the_same_offer_share_the_hash()
    {
        Assert.True(OfferUrl.TryParse("https://www.praca.pl/programista-net-gdansk_7654321.html?utm_source=x", out var first));
        Assert.True(OfferUrl.TryParse("https://praca.pl/programista-net-gdansk_7654321.html/", out var second));

        Assert.Equal(first!.Hash, second!.Hash);
        Assert.Equal(32, first.Hash.Length);
    }
}
