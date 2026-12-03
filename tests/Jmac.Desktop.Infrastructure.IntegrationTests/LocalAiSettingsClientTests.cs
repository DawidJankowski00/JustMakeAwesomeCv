using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Infrastructure.Ai;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The desktop app reads every answer of the local API's Gemini key test.</summary>
public sealed class LocalAiSettingsClientTests
{
    [Theory]
    [InlineData("ok", GeminiKeyTestState.Ok)]
    [InlineData("not_configured", GeminiKeyTestState.NotConfigured)]
    [InlineData("invalid_key", GeminiKeyTestState.InvalidKey)]
    [InlineData("rate_limited", GeminiKeyTestState.RateLimited)]
    [InlineData("unavailable", GeminiKeyTestState.Unavailable)]
    [InlineData("model_unavailable", GeminiKeyTestState.ModelUnavailable)]
    [InlineData("region_unsupported", GeminiKeyTestState.RegionUnsupported)]
    [InlineData("request_rejected", GeminiKeyTestState.RequestRejected)]
    [InlineData("provider_error", GeminiKeyTestState.ProviderError)]
    [InlineData("something_new", GeminiKeyTestState.Unavailable)]
    public async Task Reads_each_status_of_the_test(string status, GeminiKeyTestState expected)
    {
        var client = new LocalAiSettingsClient(new FakeApi(new TestLocalAiKeyResultDto(status == "ok", status)));

        var result = await client.TestAsync("key", TestContext.Current.CancellationToken);

        Assert.Equal(expected, result.State);
    }

    private sealed class FakeApi(TestLocalAiKeyResultDto answer) : ILocalAiSettingsApi
    {
        public Task<LocalAiSettingsDto> GetAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalAiSettingsDto> UpdateAsync(UpdateLocalAiSettingsDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TestLocalAiKeyResultDto> TestAsync(TestLocalAiKeyDto request, CancellationToken cancellationToken) =>
            Task.FromResult(answer);
    }
}
