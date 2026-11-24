using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Endpoints;
using Jmac.Modules.Offers.Features;
using Jmac.Modules.Profile.Features;

namespace Jmac.Api.IntegrationTests;

/// <summary>Text search in SQL: lower case without diacritics on both sides (the desktop's rule), wildcards literal.</summary>
public sealed class SearchFoldingTests(ApiFactory factory)
{
    [Theory]
    [InlineData("łódź")]
    [InlineData("LODZ")]
    [InlineData("Łódź")]
    [InlineData("slask")]
    [InlineData("ŚLĄSK")]
    public async Task Offer_search_ignores_case_and_polish_letters(string query)
    {
        var client = factory.CreateClientForNewUser();
        await CreateOfferAsync(client, "Developer Łódź", "Śląsk Software");
        await CreateOfferAsync(client, "Tester Kraków", "Acme");

        var found = await SearchOffersAsync(client, query);

        Assert.Equal("Developer Łódź", Assert.Single(found.Items).Title);
    }

    [Theory]
    [InlineData("50%", "50% remote")]
    [InlineData("a_b", "a_b team")]
    [InlineData("x\\y", "x\\y path")]
    public async Task Wildcards_in_the_query_are_literal(string query, string expected)
    {
        var client = factory.CreateClientForNewUser();
        await CreateOfferAsync(client, "50% remote", "One");
        await CreateOfferAsync(client, "50 remote", "Two");
        await CreateOfferAsync(client, "a_b team", "Three");
        await CreateOfferAsync(client, "axb team", "Four");
        await CreateOfferAsync(client, "x\\y path", "Five");
        await CreateOfferAsync(client, "xzy path", "Six");

        var found = await SearchOffersAsync(client, query);

        Assert.Equal(expected, Assert.Single(found.Items).Title);
    }

    [Fact]
    public async Task Skill_search_ignores_polish_letters_and_takes_wildcards_literally()
    {
        var owner = factory.CreateClientForNewUser();
        var unique = $"Ścieżka{Guid.NewGuid():N}"[..20];
        await owner.PutJsonAsync("/api/v1/profile/skills", new ReplaceSkillsRequest([new UserSkillRequest(null, unique)]));

        var folded = await owner.GetJsonAsync<List<SkillResponse>>($"/api/v1/skills/search?q={Uri.EscapeDataString("sciezka" + unique[7..])}");
        var wildcard = await owner.GetJsonAsync<List<SkillResponse>>("/api/v1/skills/search?q=%25");

        Assert.Equal(unique, Assert.Single(folded).Name);
        Assert.Empty(wildcard);
    }

    private static Task<Page<OfferSummary>> SearchOffersAsync(HttpClient client, string query) =>
        client.GetJsonAsync<Page<OfferSummary>>($"/api/v1/offers?q={Uri.EscapeDataString(query)}");

    private static Task<HttpResponseMessage> CreateOfferAsync(HttpClient client, string title, string company) =>
        client.PostJsonAsync("/api/v1/offers", new CreateOfferRequest(null, title, company));
}
