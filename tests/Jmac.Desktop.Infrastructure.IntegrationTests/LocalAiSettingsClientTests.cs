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

    [Fact]
    public async Task Reads_the_models_and_sends_a_choice()
    {
        var api = new FakeApi(new TestLocalAiKeyResultDto(true, "ok"))
        {
            Models = new LocalAiModelsDto(
                "invalid_key",
                [new LocalAiModelDto("gemini-a", "Gemini A", true)],
                [new LocalAiFeatureModelDto("extraction", "gemini-flash-lite-latest", "gemini-a")]),
        };
        var client = new LocalAiSettingsClient(api);

        var listed = await client.GetModelsAsync(TestContext.Current.CancellationToken);
        var chosen = await client.ChooseModelAsync("tailoring", null, TestContext.Current.CancellationToken);

        Assert.Equal(GeminiKeyTestState.InvalidKey, listed.Status);
        Assert.Equal(new GeminiModelOption("gemini-a", "Gemini A", true), Assert.Single(listed.Available));
        Assert.Equal(new GeminiFeatureModel("extraction", "gemini-flash-lite-latest", "gemini-a"), Assert.Single(listed.Features));
        Assert.Equal(new ChooseLocalAiModelDto("tailoring", null), Assert.Single(api.Chosen));
        Assert.Equal(listed.Status, chosen.Status);
    }

    private sealed class FakeApi(TestLocalAiKeyResultDto answer) : ILocalAiSettingsApi
    {
        public LocalAiModelsDto Models { get; init; } = new("ok", [], []);

        public List<ChooseLocalAiModelDto> Chosen { get; } = [];

        public Task<LocalAiModelsDto> GetModelsAsync(CancellationToken cancellationToken) => Task.FromResult(Models);

        public Task<LocalAiModelsDto> ChooseModelAsync(ChooseLocalAiModelDto request, CancellationToken cancellationToken)
        {
            Chosen.Add(request);
            return Task.FromResult(Models);
        }

        public Task<LocalAiSettingsDto> GetAsync(CancellationToken cancellationToken) => throw new NotSupportedException();

        public Task<LocalAiSettingsDto> UpdateAsync(UpdateLocalAiSettingsDto request, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<TestLocalAiKeyResultDto> TestAsync(TestLocalAiKeyDto request, CancellationToken cancellationToken) =>
            Task.FromResult(answer);
    }
}
