using Jmac.SharedKernel.Text;

namespace Jmac.SharedKernel.Tests;

public sealed class SearchTextTests
{
    [Theory]
    [InlineData("Łódź", "lodz")]
    [InlineData("ŚLĄSK", "slask")]
    [InlineData("Zażółć gęślą jaźń", "zazolc gesla jazn")]
    [InlineData("Crème Brûlée", "creme brulee")]
    [InlineData("50% a_b", "50% a_b")]
    public void Fold_lower_cases_and_removes_diacritics(string value, string expected) =>
        Assert.Equal(expected, SearchText.Fold(value));

    [Fact]
    public void Contains_matches_by_the_folding_rule()
    {
        Assert.True(SearchText.Contains("Developer Łódź", "lodz"));
        Assert.True(SearchText.Contains("Śląsk Software", "ŚLĄSK"));
        Assert.False(SearchText.Contains("Kraków", "lodz"));
        Assert.False(SearchText.Contains(null, "x"));
    }
}
