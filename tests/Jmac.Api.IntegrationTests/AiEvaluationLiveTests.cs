using Jmac.Api.IntegrationTests.Evaluation;
using Jmac.Api.IntegrationTests.Infrastructure;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// The AI evaluation set against the real Gemini API with the configured models and prompts. Opt-in: runs
/// only with a key in <c>JMAC_EVALUATION_GEMINI_API_KEY</c> (the "AI evaluation" workflow: nightly, on
/// prompt and AI configuration changes, and on demand). Writes a Markdown report to
/// <c>JMAC_EVALUATION_REPORT</c> (default: <c>ai-evaluation.md</c> next to the tests) and to the GitHub job
/// summary, and fails when a threshold is missed.
/// </summary>
public sealed class AiEvaluationLiveTests
{
    public const string KeyVariable = "JMAC_EVALUATION_GEMINI_API_KEY";

    [Fact]
    [Trait("Category", "Live")]
    public async Task The_configured_models_pass_the_evaluation_set()
    {
        var key = Environment.GetEnvironmentVariable(KeyVariable);
        Assert.SkipWhen(string.IsNullOrWhiteSpace(key), $"Live evaluation: set {KeyVariable} to a Gemini API key.");

        await using var factory = new ApiFactory(key);
        await factory.InitializeAsync();
        var runner = new EvaluationRunner(() =>
        {
            // A request may wait for a free per-minute slot of the free tier before the model answers.
            var client = factory.CreateClientForNewUser();
            client.Timeout = TimeSpan.FromMinutes(5);
            return client;
        }, factory.GitHub);

        var report = await runner.RunAsync(EvaluationSet.Load(), new EvaluationThresholds(), EvaluationSet.LoadRepositories());

        var markdown = report.ToMarkdown();
        var path = Environment.GetEnvironmentVariable("JMAC_EVALUATION_REPORT") is { Length: > 0 } configured
            ? configured
            : Path.Combine(AppContext.BaseDirectory, "ai-evaluation.md");
        var ct = TestContext.Current.CancellationToken;
        await File.WriteAllTextAsync(path, markdown, ct);
        if (Environment.GetEnvironmentVariable("GITHUB_STEP_SUMMARY") is { Length: > 0 } summary)
        {
            await File.AppendAllTextAsync(summary, markdown, ct);
        }

        TestContext.Current.SendDiagnosticMessage(markdown);
        Assert.True(report.Failures.Count == 0, string.Join(Environment.NewLine, report.Failures));
    }
}
