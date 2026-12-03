using Jmac.Modules.Ai;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Jmac.Api.IntegrationTests;

/// <summary>The AI configuration is checked when the API starts, nested sections included.</summary>
public sealed class AiOptionsTests
{
    private static AiOptions Load(Dictionary<string, string?> settings)
    {
        var builder = WebApplication.CreateEmptyBuilder(new WebApplicationOptions());
        builder.Configuration.AddInMemoryCollection(settings);
        builder.AddAiModule();
        using var services = builder.Services.BuildServiceProvider();
        return services.GetRequiredService<IOptions<AiOptions>>().Value;
    }

    [Theory]
    [InlineData("Ai:Extraction:TokensPerMinute", "0")]
    [InlineData("Ai:Extraction:RequestsPerMinute", "0")]
    [InlineData("Ai:Extraction:Model", "")]
    [InlineData("Ai:Tailoring:Model", "")]
    [InlineData("Ai:Projects:Model", "")]
    [InlineData("Ai:Translation:Model", "")]
    [InlineData("Ai:Documents:Model", "")]
    [InlineData("Ai:Tailoring:RequestsPerDay", "0")]
    [InlineData("Ai:Gemini:TimeoutSeconds", "-10")]
    public void Rejects_invalid_nested_values(string key, string value)
    {
        var settings = new Dictionary<string, string?> { ["Ai:Extraction:Model"] = "m", ["Ai:Tailoring:Model"] = "t", ["Ai:Projects:Model"] = "p", ["Ai:Translation:Model"] = "tr", ["Ai:Documents:Model"] = "d", [key] = value };

        var error = Assert.Throws<OptionsValidationException>(() => Load(settings));

        Assert.Contains(key.Split(':')[^1], error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Accepts_a_valid_section()
    {
        var options = Load(new Dictionary<string, string?> { ["Ai:Extraction:Model"] = "m", ["Ai:Tailoring:Model"] = "t", ["Ai:Projects:Model"] = "p", ["Ai:Translation:Model"] = "tr", ["Ai:Documents:Model"] = "d", ["Ai:Extraction:RequestsPerMinute"] = "5" });

        Assert.Equal(5, options.Extraction.RequestsPerMinute);
    }
}
