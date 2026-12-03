using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>Proposals from a CV PDF from the desktop app: the real API with fakes of Gemini and Claude Code.</summary>
public sealed class ProfileDocumentsClientTests(ApiFactory factory) : IAsyncLifetime
{
    private readonly FakeRunner _runner = new();
    private readonly string _marker = GeminiFake.NewMarker();
    private DesktopApp _app = null!;
    private string _pdf = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private IProfileDocuments Documents => _app.Services.GetRequiredService<IProfileDocuments>();

    private AiSettings Settings => _app.Services.GetRequiredService<AiSettings>();

    private static object Output => new
    {
        language = "en",
        entries = new object[]
        {
            new { kind = "experience", quote = "Senior .NET Developer at Northwind Traders", name = "Senior .NET Developer", organization = "Northwind Traders", bullets = new[] { "Moved 12 services to Kubernetes." } },
            new { kind = "skill", quote = "Docker", name = "Docker" },
            new { kind = "skill", quote = "Rust everywhere", name = "Rust" },
        },
    };

    public async ValueTask InitializeAsync()
    {
        _app = await DesktopApp.StartAsync(
            factory, TestTokens.For($"desktop-documents-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, Ct, services => services.AddSingleton<ICliRunner>(_runner));
        var program = Path.Combine(_app.Folder, OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        await File.WriteAllTextAsync(program, "fake", Ct);
        await Settings.SetClaudePathAsync(program, Ct);
        _pdf = Path.Combine(_app.Folder, "alex cv.pdf");
        await File.WriteAllBytesAsync(_pdf, CvPdfs.Cv(_marker), Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    [Fact]
    public async Task The_server_reads_the_pdf_by_default_and_keeps_only_what_is_written_in_it()
    {
        factory.Gemini.AnswerDocument(_marker, Output);

        var result = await Documents.ProposeFromPdfAsync(_pdf, Ct);

        Assert.Equal(["Docker", "Senior .NET Developer, Northwind Traders"], result.Created.Select(p => p.Title).Order());
        Assert.Equal("alex cv.pdf", result.Created[0].SourceLabel);
        Assert.Equal(["Moved 12 services to Kubernetes."], result.Created.Single(p => p.Kind == ProposalKind.Experience).Experience!.Bullets.Select(b => b.TextEn));
        Assert.Equal(("Rust", "quote_not_in_text"), (result.Refused.Single().Name, result.Refused.Single().Reason));
        Assert.Empty(_runner.Inputs);
    }

    [Fact]
    public async Task Claude_code_reads_it_when_chosen_and_its_answer_is_checked_by_the_same_rules()
    {
        await Settings.SetProviderAsync(AiProvider.ClaudeCode, Ct);
        _runner.Answers.Enqueue(Envelope(Output));

        var result = await Documents.ProposeFromPdfAsync(_pdf, Ct);

        Assert.Equal(2, result.Created.Count);
        Assert.Equal("Rust", result.Refused.Single().Name);
        Assert.StartsWith("<document>\n", Assert.Single(_runner.Inputs), StringComparison.Ordinal);
        Assert.Empty(factory.Gemini.RequestsTo(GeminiFake.DocumentsModel, _marker));
    }

    [Fact]
    public async Task A_scanned_or_too_large_pdf_is_refused_with_its_code()
    {
        var scan = Path.Combine(_app.Folder, "scan.pdf");
        await File.WriteAllBytesAsync(scan, CvPdfs.Scan(), Ct);
        Assert.Equal("document_no_text", (await Assert.ThrowsAsync<ApiRejectedException>(() => Documents.ProposeFromPdfAsync(scan, Ct))).Code);

        var large = Path.Combine(_app.Folder, "large.pdf");
        await File.WriteAllBytesAsync(large, new byte[ProfileDocuments.MaxFileBytes + 1], Ct);
        Assert.Equal(ProfileDocuments.TooLarge, (await Assert.ThrowsAsync<ApiRejectedException>(() => Documents.ProposeFromPdfAsync(large, Ct))).Code);
    }

    private static string Envelope(object? structured) => JsonSerializer.Serialize(new Dictionary<string, object?>
    {
        ["type"] = "result",
        ["is_error"] = false,
        ["result"] = string.Empty,
        ["structured_output"] = structured,
        ["modelUsage"] = new Dictionary<string, object> { ["claude-sonnet-test"] = new { } },
    });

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
}
