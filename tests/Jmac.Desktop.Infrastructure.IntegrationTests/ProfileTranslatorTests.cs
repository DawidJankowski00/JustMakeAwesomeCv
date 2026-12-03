using System.Net;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The other language of profile texts from the desktop app: the real API with fakes of Gemini and Claude Code.</summary>
public sealed class ProfileTranslatorTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly FakeRunner _runner = new();
    private readonly string _marker = GeminiFake.NewMarker();
    private DesktopApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IProfileTranslator Translator => _app.Services.GetRequiredService<IProfileTranslator>();

    private AiSettings Settings => _app.Services.GetRequiredService<AiSettings>();

    private TextToTranslate[] Texts => [new("a", "pl", $"Wdrożyłem 3 usługi w AWS {_marker}."), new("b", "pl", $"Napisałem testy w xUnit {_marker}.")];

    public async ValueTask InitializeAsync()
    {
        _app = await DesktopApp.StartAsync(
            factory, TestTokens.For($"desktop-translate-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, Ct, services => services.AddSingleton<ICliRunner>(_runner));
        var program = Path.Combine(_app.Folder, OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        await File.WriteAllTextAsync(program, "fake", Ct);
        await Settings.SetClaudePathAsync(program, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    private object Output(string second) => new
    {
        texts = new[]
        {
            new { key = "a", text = $"Deployed 3 services on AWS {_marker}." },
            new { key = "b", text = second },
        },
    };

    [Fact]
    public async Task The_server_proposes_by_default_and_a_changed_technology_is_not_used()
    {
        factory.Gemini.AnswerTranslation(_marker, Output($"Wrote the tests in NUnit {_marker}."));

        var proposals = await Translator.TranslateAsync(Texts, Ct);

        Assert.Equal([("a", (string?)$"Deployed 3 services on AWS {_marker}."), ("b", null)], proposals.Select(p => (p.Key, p.Text)));
        Assert.Equal((["xUnit"], ["NUnit"]), (proposals[1].Missing.ToArray(), proposals[1].Added.ToArray()), new TupleOfSequences());
        Assert.Empty(_runner.Inputs);
    }

    [Fact]
    public async Task Claude_code_proposes_when_chosen_and_its_answer_is_checked_by_the_same_rules()
    {
        await Settings.SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _runner.Answers.Enqueue(Envelope(Output($"Wrote the tests in xUnit {_marker}.")));

        var proposals = await Translator.TranslateAsync(Texts, Ct);

        Assert.Equal([$"Deployed 3 services on AWS {_marker}.", $"Wrote the tests in xUnit {_marker}."], proposals.Select(p => p.Text));
        Assert.StartsWith("<texts>\n", Assert.Single(_runner.Inputs), StringComparison.Ordinal);
        Assert.Empty(factory.Gemini.RequestsTo(GeminiFake.TranslationModel, _marker));
    }

    [Fact]
    public async Task Without_any_ai_it_says_so_with_its_own_code_and_nothing_is_tried_again()
    {
        var requests = 0;
        await using var app = await DesktopApp.StartAsync(factory, TestTokens.For($"desktop-translate-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, Ct, services =>
            services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(new Handlers(request =>
            {
                requests++;
                return new HttpResponseMessage(HttpStatusCode.ServiceUnavailable)
                {
                    RequestMessage = request,
                    Content = new StringContent("""{"code":"ai_not_configured"}""", Encoding.UTF8, "application/problem+json"),
                };
            })));

        var refused = await Assert.ThrowsAsync<ApiRejectedException>(() => app.Services.GetRequiredService<IProfileTranslator>().TranslateAsync(Texts, Ct));

        Assert.Equal(ProfileTranslation.NotConfigured, refused.Code);
        Assert.Equal(1, requests);
        await app.DisposeAsync();
        Directory.Delete(app.Folder, recursive: true);
    }

    private static string Envelope(object? structured) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "result",
        ["is_error"] = false,
        ["result"] = string.Empty,
        ["structured_output"] = structured,
        ["modelUsage"] = new Dictionary<string, object> { ["claude-sonnet-test"] = new { } },
    });

    private sealed class TupleOfSequences : IEqualityComparer<(string[], string[])>
    {
        public bool Equals((string[], string[]) x, (string[], string[]) y) => x.Item1.SequenceEqual(y.Item1) && x.Item2.SequenceEqual(y.Item2);

        public int GetHashCode((string[], string[]) obj) => 0;
    }

    private sealed class FakeRunner : ICliRunner
    {
        public Queue<string> Answers { get; } = new();

        public List<string> Inputs { get; } = [];

        public Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, string? input, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Inputs.Add(input ?? string.Empty);
            return Task.FromResult(new CliResult(0, Answers.Dequeue(), string.Empty));
        }
    }

    private sealed class Handlers(Func<HttpRequestMessage, HttpResponseMessage> answer) : IConfigureNamedOptions<HttpClientFactoryOptions>
    {
        public void Configure(string? name, HttpClientFactoryOptions options) =>
            options.HttpMessageHandlerBuilderActions.Add(handler => handler.PrimaryHandler = new Answering(answer));

        public void Configure(HttpClientFactoryOptions options) => Configure(Options.DefaultName, options);
    }

    private sealed class Answering(Func<HttpRequestMessage, HttpResponseMessage> answer) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) => Task.FromResult(answer(request));
    }
}
