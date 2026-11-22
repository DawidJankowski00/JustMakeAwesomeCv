using System.ComponentModel;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Infrastructure.Ai;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Claude Code as the local AI provider, against the real API (the prompt and the check of the answer) with a fake program
/// runner that records exactly what would be started.
/// </summary>
public sealed class LocalAiTests(ApiFactory factory) : IAsyncLifetime
{
    private const string Offer = "Senior .NET Developer w Acme (Gdańsk, hybrydowo). Wymagania: C#, k8s, SQL.";

    private readonly FakeRunner _runner = new();
    private DesktopApp _app = null!;
    private string _program = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private ILocalAi Local => _app.Services.GetRequiredService<ILocalAi>();

    public async ValueTask InitializeAsync()
    {
        _app = await DesktopApp.StartAsync(
            factory,
            TestTokens.For($"desktop-ai-{Guid.NewGuid():N}", "Ada", "ada@example.com"),
            null,
            Ct,
            services => services.AddSingleton<ICliRunner>(_runner));

        // The program only has to exist; the fake runner answers for it.
        _program = Path.Combine(_app.Folder, OperatingSystem.IsWindows() ? "claude.exe" : "claude");
        await File.WriteAllTextAsync(_program, "fake", Ct);
        await _app.Services.GetRequiredService<AiSettings>().SetClaudePathAsync(_program, Ct);
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var held in _runner.Held)
        {
            // Windows keeps a folder with an open file (the app leaves it); Linux and macOS delete it anyway.
            var folder = Path.GetDirectoryName(held.Name)!;
            await held.DisposeAsync();
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }

        await _app.DisposeAsync();
        Directory.Delete(_app.Folder, recursive: true);
    }

    private static string Envelope(object? structured = null, string result = "", bool isError = false) =>
        JsonSerializer.Serialize(new Dictionary<string, object?>
        {
            ["type"] = "result",
            ["subtype"] = "success",
            ["is_error"] = isError,
            ["result"] = result,
            ["structured_output"] = structured,
            ["modelUsage"] = new Dictionary<string, object> { ["claude-sonnet-test"] = new { } },
        });

    private static object Answer(string title = ".NET Developer") => new
    {
        title,
        company = "Acme",
        location = "Gdańsk",
        workMode = "Hybrid",
        seniority = "Senior",
        contractTypes = Array.Empty<string>(),
        salary = (object?)null,
        requiredSkills = new[] { "C#", "k8s", "SQL" },
        niceToHaveSkills = Array.Empty<string>(),
        responsibilities = Array.Empty<string>(),
        language = "pl",
    };

    [Fact]
    public async Task Runs_claude_code_without_tools_in_an_empty_folder_with_the_offer_through_stdin()
    {
        _runner.Answers.Enqueue(Envelope(Answer()));

        var offer = await Local.ExtractAsync(Offer, "https://example.com/jobs/1", Ct);

        Assert.Equal((".NET Developer", "Acme", "Gdańsk", WorkMode.Hybrid, AiProvider.ClaudeCode, "claude-sonnet-test"),
            (offer.Title, offer.Company, offer.Location, offer.WorkMode, offer.Provider, offer.Model));
        var call = Assert.Single(_runner.Calls);
        Assert.Equal(_program, call.Program);

        // The safety flags, exactly.
        var schemaAt = call.Arguments.ToList().IndexOf("--json-schema") + 1;
        var systemAt = call.Arguments.ToList().IndexOf("--system-prompt-file") + 1;
        Assert.Equal(ClaudeCode.Flags(call.Arguments[schemaAt], call.Arguments[systemAt]), call.Arguments);
        Assert.Equal(
            ["-p", "--output-format", "json", "--json-schema", "--tools", "", "--strict-mcp-config", "--safe-mode", "--setting-sources", "",
             "--disable-slash-commands", "--no-session-persistence", "--permission-mode", "manual", "--system-prompt-file"],
            call.Arguments.Where((_, i) => i != schemaAt && i != systemAt));
        Assert.DoesNotContain(call.Arguments, a => a.Contains("bypass", StringComparison.OrdinalIgnoreCase) || a.Contains("dangerously", StringComparison.OrdinalIgnoreCase));

        // The offer only through stdin, inside its block; the server's instructions in a file of the empty folder.
        Assert.DoesNotContain(call.Arguments, a => a.Contains("Acme", StringComparison.Ordinal));
        Assert.StartsWith("<offer url=\"https://example.com/jobs/1\">", call.Input, StringComparison.Ordinal);
        Assert.Contains(Offer, call.Input, StringComparison.Ordinal);
        Assert.Equal(Path.Combine(call.WorkingDirectory, "system.md"), call.Arguments[systemAt]);
        Assert.Equal(["system.md"], call.FilesInWorkingDirectory);
        Assert.False(string.IsNullOrWhiteSpace(call.SystemPrompt));
        Assert.False(Directory.Exists(call.WorkingDirectory));
        Assert.Equal(ClaudeCode.Timeout, call.Timeout);
        using var schema = JsonDocument.Parse(call.Arguments[schemaAt]);
        Assert.True(schema.RootElement.GetProperty("properties").TryGetProperty("requiredSkills", out _));
    }

    [Fact]
    public async Task Takes_the_json_of_the_result_text_too_and_the_server_cleans_it()
    {
        _runner.Answers.Enqueue(Envelope(result: "```json\n" + JsonSerializer.Serialize(Answer("<b>Dev</b>")) + "\n```"));

        var offer = await Local.ExtractAsync(Offer, null, Ct);

        Assert.Equal("Dev", offer.Title);
    }

    [Fact]
    public async Task Asks_once_more_when_the_answer_is_not_the_json_and_then_gives_up()
    {
        _runner.Answers.Enqueue(Envelope(result: "Here is the offer: Acme, .NET"));
        _runner.Answers.Enqueue(Envelope(Answer()));
        Assert.Equal("Acme", (await Local.ExtractAsync(Offer, null, Ct)).Company);
        Assert.Contains("not a JSON object", _runner.Calls[1].Input, StringComparison.Ordinal);

        _runner.Calls.Clear();
        _runner.Answers.Enqueue(Envelope(result: "no"));
        _runner.Answers.Enqueue(Envelope(result: "still no"));
        var failure = await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct));
        Assert.Equal(LocalAiException.InvalidAnswer, failure.Code);
        Assert.Equal(2, _runner.Calls.Count);
    }

    [Fact]
    public async Task Says_when_claude_code_is_not_signed_in_does_not_answer_in_time_or_is_missing()
    {
        _runner.Answers.Enqueue(Envelope(result: "Not logged in · Please run /login", isError: true));
        Assert.Equal(LocalAiException.NotSignedIn, (await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct))).Code);

        _runner.Failure = new TimeoutException("90 s");
        Assert.Equal(LocalAiException.TimedOut, (await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct))).Code);

        _runner.Failure = null;
        await _app.Services.GetRequiredService<AiSettings>().SetClaudePathAsync(Path.Combine(_app.Folder, "missing.exe"), Ct);
        Assert.Equal(LocalAiException.NotInstalled, (await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct))).Code);
    }

    [Theory]
    [InlineData("2.1.330 (Claude Code)", LocalAiState.Ready)]
    [InlineData("3.0.1 (Claude Code)", LocalAiState.Untested)]
    [InlineData("1.9.0 (Claude Code)", LocalAiState.Untested)]
    public async Task Tests_the_installation_version_and_sign_in(string version, LocalAiState state)
    {
        _runner.Versions.Enqueue(version);
        _runner.Answers.Enqueue(Envelope(new { ok = true }));

        var status = await Local.CheckAsync(_program, Ct);

        Assert.Equal((state, _program), (status.State, status.Path));
        Assert.Equal(["--version"], _runner.Calls[0].Arguments);
    }

    [Fact]
    public async Task Tests_a_signed_out_or_missing_installation()
    {
        _runner.Versions.Enqueue("2.1.330 (Claude Code)");
        _runner.Answers.Enqueue(Envelope(result: "Not logged in · Please run /login", isError: true));
        Assert.Equal(LocalAiState.NotSignedIn, (await Local.CheckAsync(_program, Ct)).State);

        Assert.Equal(LocalAiState.NotInstalled, (await Local.CheckAsync(Path.Combine(_app.Folder, "missing.exe"), Ct)).State);
    }

    [Fact]
    public async Task A_folder_still_held_by_a_stopped_program_does_not_break_the_check()
    {
        _runner.HoldOnVersion = true;
        _runner.Answers.Enqueue(Envelope(new { ok = true }));

        var status = await Local.CheckAsync(_program, Ct);

        Assert.Equal(LocalAiState.Ready, status.State);
    }

    [Fact]
    public async Task Says_why_when_there_is_no_envelope_and_takes_the_first_fenced_json()
    {
        // Signed out, said only on stderr (stdout empty).
        _runner.Answers.Enqueue(string.Empty);
        _runner.Errors.Enqueue("Error: Not logged in. Please run /login");
        Assert.Equal(LocalAiException.NotSignedIn, (await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct))).Code);

        // A refused flag (a changed CLI): its message, not a crash.
        _runner.Answers.Enqueue(string.Empty);
        _runner.Errors.Enqueue("error: unknown option '--safe-mode'");
        var refused = await Assert.ThrowsAsync<LocalAiException>(() => Local.ExtractAsync(Offer, null, Ct));
        Assert.Equal(LocalAiException.Failed, refused.Code);
        Assert.Contains("--safe-mode", refused.Message, StringComparison.Ordinal);

        // Valid JSON that is not the envelope.
        foreach (var notAnObject in new[] { "null", "[]", "true", "\"text\"" })
        {
            Assert.Equal(LocalAiException.Failed, Assert.Throws<LocalAiException>(() => ClaudeCode.ReadEnvelope(notAnObject)).Code);
        }

        // Two fenced blocks: the first is the answer.
        var twoBlocks = Envelope(result: "```json\n" + JsonSerializer.Serialize(Answer()) + "\n```\nNote:\n```\n{not json}\n```");
        var (answer, _) = ClaudeCode.ReadEnvelope(twoBlocks);
        Assert.Equal("Acme", answer?.GetProperty("company").GetString());
    }

    [Theory]
    [InlineData("2.1.330 (Claude Code)", "2.1.330")]
    [InlineData("99999999999.1.0", null)]
    [InlineData("no version", null)]
    public void Reads_the_version(string output, string? expected) =>
        Assert.Equal(expected is null ? null : Version.Parse(expected), ClaudeCode.ParseVersion(output));

    [Fact]
    public async Task Reads_offers_on_the_server_or_on_this_computer_as_chosen()
    {
        var ai = _app.Services.GetRequiredService<OfferAi>();
        _runner.Answers.Enqueue(Envelope(Answer()));
        await _app.Services.GetRequiredService<AiSettings>().SetProviderAsync(AiProvider.ClaudeCode, Ct);

        Assert.Equal(AiProvider.ClaudeCode, (await ai.ExtractAsync(Offer, null, onServer: false, Ct)).Provider);
        Assert.Single(_runner.Calls);
    }

    private sealed record Call(string Program, IReadOnlyList<string> Arguments, string? Input, string WorkingDirectory, TimeSpan Timeout,
        IReadOnlyList<string> FilesInWorkingDirectory, string? SystemPrompt);

    /// <summary>Records each start and answers with the queued envelopes (and versions for "--version").</summary>
    private sealed class FakeRunner : ICliRunner
    {
        public List<Call> Calls { get; } = [];

        public Queue<string> Answers { get; } = new();

        public Queue<string> Versions { get; } = new();

        public Queue<string> Errors { get; } = new();

        /// <summary>"--version" leaves a file open in its folder (a stopped program not yet released by the system).</summary>
        public bool HoldOnVersion { get; set; }

        public List<FileStream> Held { get; } = [];

        public Exception? Failure { get; set; }

        public Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, string? input, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
        {
            var files = Directory.EnumerateFiles(workingDirectory).Select(Path.GetFileName).OfType<string>().ToList();
            var system = Path.Combine(workingDirectory, "system.md");
            Calls.Add(new Call(program, [.. arguments], input, workingDirectory, timeout, files, File.Exists(system) ? File.ReadAllText(system) : null));
            if (!File.Exists(program))
            {
                return Task.FromException<CliResult>(new Win32Exception("not found"));
            }

            if (arguments is ["--version"])
            {
                if (HoldOnVersion)
                {
                    Held.Add(new FileStream(Path.Combine(workingDirectory, "held.log"), FileMode.Create, FileAccess.ReadWrite, FileShare.None));
                }

                return Task.FromResult(new CliResult(0, Versions.Count > 0 ? Versions.Dequeue() : "2.1.330 (Claude Code)", string.Empty));
            }

            if (Failure is { } failure)
            {
                return Task.FromException<CliResult>(failure);
            }

            var error = Errors.Count > 0 ? Errors.Dequeue() : string.Empty;
            return Task.FromResult(new CliResult(0, Answers.Dequeue(), error));
        }
    }
}

/// <summary>The real process runner: arguments as a list, input through stdin, stopped on timeout.</summary>
public sealed class ProcessCliRunnerTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Passes_the_input_through_stdin()
    {
        var runner = new ProcessCliRunner();
        var folder = Directory.CreateTempSubdirectory("jmac-cli-").FullName;
        try
        {
            var (program, arguments) = OperatingSystem.IsWindows() ? ("sort.exe", Array.Empty<string>()) : ("cat", Array.Empty<string>());

            var result = await runner.RunAsync(program, arguments, "zażółć \"quoted\" <offer>", folder, TimeSpan.FromSeconds(30), Ct);

            Assert.Equal(0, result.ExitCode);
            Assert.Equal("zażółć \"quoted\" <offer>", result.Output.Trim());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Gives_the_result_of_a_program_that_ends_without_reading_a_large_input()
    {
        var runner = new ProcessCliRunner();
        var folder = Directory.CreateTempSubdirectory("jmac-cli-").FullName;
        try
        {
            var (program, arguments) = OperatingSystem.IsWindows() ? ("cmd.exe", new[] { "/c", "exit 3" }) : ("sh", new[] { "-c", "exit 3" });

            // Far more than a pipe's buffer: writing it fails once the program has ended.
            var result = await runner.RunAsync(program, arguments, new string('x', 4 * 1024 * 1024), folder, TimeSpan.FromSeconds(30), Ct);

            Assert.Equal(3, result.ExitCode);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task Stops_a_program_that_runs_too_long_with_its_children()
    {
        var runner = new ProcessCliRunner();
        var folder = Directory.CreateTempSubdirectory("jmac-cli-").FullName;
        var marker = Path.Combine(folder, "still-running.txt");
        try
        {
            // The marker is written only by a program that was not stopped.
            var (program, arguments) = OperatingSystem.IsWindows()
                ? ("powershell.exe", new[] { "-NoProfile", "-Command", $"Start-Sleep -Seconds 4; Set-Content -Path '{marker}' -Value x" })
                : ("sh", new[] { "-c", $"sleep 4; echo x > '{marker}'" });
            var started = DateTime.UtcNow;

            await Assert.ThrowsAsync<TimeoutException>(() => runner.RunAsync(program, arguments, null, folder, TimeSpan.FromSeconds(1), Ct));

            Assert.True(DateTime.UtcNow - started < TimeSpan.FromSeconds(15));
            await Task.Delay(TimeSpan.FromSeconds(7), Ct);
            Assert.False(File.Exists(marker));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public async Task A_cancelled_run_is_a_cancellation_not_a_timeout()
    {
        var runner = new ProcessCliRunner();
        var folder = Directory.CreateTempSubdirectory("jmac-cli-").FullName;
        try
        {
            var (program, arguments) = OperatingSystem.IsWindows()
                ? ("powershell.exe", new[] { "-NoProfile", "-Command", "Start-Sleep -Seconds 30" })
                : ("sleep", new[] { "30" });
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cancel.CancelAfter(TimeSpan.FromSeconds(1));

            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(program, arguments, null, folder, TimeSpan.FromSeconds(60), cancel.Token));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }
}

/// <summary>
/// The real Claude Code of this computer (opt-in, not in CI: set JMAC_CLAUDE_CLI to its program; it uses a few tokens of the
/// signed-in Claude account). Run during this milestone and before each release to catch CLI changes.
/// </summary>
[Trait("Category", "LiveCli")]
public sealed class LiveClaudeCodeTests(ApiFactory factory)
{
    [Fact]
    public async Task Reads_an_offer_with_the_installed_claude_code()
    {
        var program = Environment.GetEnvironmentVariable("JMAC_CLAUDE_CLI");
        Assert.SkipWhen(string.IsNullOrEmpty(program), "Set JMAC_CLAUDE_CLI to run the live Claude Code check.");
        var ct = TestContext.Current.CancellationToken;
        await using var app = await DesktopApp.StartAsync(factory, TestTokens.For($"desktop-live-{Guid.NewGuid():N}", "Ada", "ada@example.com"), null, ct);
        try
        {
            await app.Services.GetRequiredService<AiSettings>().SetClaudePathAsync(program, ct);
            var local = app.Services.GetRequiredService<ILocalAi>();

            var status = await local.CheckAsync(program, ct);
            Assert.Equal(LocalAiState.Ready, status.State);
            var offer = await local.ExtractAsync("Senior .NET Developer w Acme Software (Gdańsk, praca hybrydowa). Wymagania: C#, ASP.NET Core, SQL Server.", null, ct);

            Assert.Equal("Acme Software", offer.Company);
            Assert.Contains(".NET", offer.Title, StringComparison.Ordinal);
            Assert.Equal(WorkMode.Hybrid, offer.WorkMode);
        }
        finally
        {
            Directory.Delete(app.Folder, recursive: true);
        }
    }
}
