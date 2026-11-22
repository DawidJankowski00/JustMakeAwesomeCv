using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.Ai;

public sealed record ExtractRequestDto(string Text, string? Url);

public sealed record ExtractionSourceDto(string Provider, string Model, string PromptVersion, bool Cached);

/// <summary>The fields of the API's extraction answer the desktop form uses.</summary>
public sealed record ExtractionDto(string? Title, string? Company, string? Location, string? WorkMode, ExtractionSourceDto Source)
{
    public ExtractedOffer ToOffer(AiProvider provider) => new(
        Title,
        Company,
        Location,
        WorkMode switch
        {
            "Remote" => Core.Offers.WorkMode.Remote,
            "Hybrid" => Core.Offers.WorkMode.Hybrid,
            "OnSite" => Core.Offers.WorkMode.OnSite,
            _ => Core.Offers.WorkMode.Unknown,
        },
        provider,
        Source.Model);
}

/// <summary>The extraction prompt the server would send, for the local provider.</summary>
public sealed record ExtractionPromptDto(string PromptVersion, string System, string User, JsonElement Schema);

public sealed record ValidateExtractionDto(JsonElement Output, string Provider, string? Model, string PromptVersion);

/// <summary>The API's offer extraction: on the server, or prompt and check for a model run on this computer.</summary>
public interface IExtractionApi
{
    [Post("/api/v1/ai/extract-offer")]
    Task<ExtractionDto> ExtractAsync([Body] ExtractRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/ai/extract-offer/prompt")]
    Task<ExtractionPromptDto> PromptAsync([Body] ExtractRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/ai/extract-offer/validate")]
    Task<ExtractionDto> ValidateAsync([Body] ValidateExtractionDto request, CancellationToken cancellationToken);
}

/// <summary>The server's AI (the default provider; from the daily quota).</summary>
internal sealed class ServerOfferReader(IExtractionApi api) : IOfferReader
{
    public async Task<ExtractedOffer> ExtractAsync(string text, string? url, CancellationToken cancellationToken) =>
        (await FilesClient.CallAsync(() => api.ExtractAsync(new ExtractRequestDto(text, url), cancellationToken), cancellationToken)).ToOffer(AiProvider.Server);
}

/// <summary>A finished program: its exit code and what it wrote.</summary>
public sealed record CliResult(int ExitCode, string Output, string Error);

/// <summary>Runs a program (an interface so tests can see exactly what is started).</summary>
public interface ICliRunner
{
    /// <exception cref="TimeoutException">It ran longer than <paramref name="timeout"/> (it and its children were stopped).</exception>
    /// <exception cref="Win32Exception">It could not be started.</exception>
    Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, string? input, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken);
}

/// <summary>
/// Runs a program with its arguments as a list (never one command line to quote), the input through stdin, no window, and
/// stops it with all its children on timeout or cancellation.
/// </summary>
internal sealed class ProcessCliRunner : ICliRunner
{
    public async Task<CliResult> RunAsync(string program, IReadOnlyList<string> arguments, string? input, string workingDirectory, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo(program)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start) ?? throw new Win32Exception($"{program} could not be started.");
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(limit.Token);
            var error = process.StandardError.ReadToEndAsync(limit.Token);
            if (input is not null)
            {
                await process.StandardInput.WriteAsync(input.AsMemory(), limit.Token);
            }

            process.StandardInput.Close();
            await process.WaitForExitAsync(limit.Token);
            return new CliResult(process.ExitCode, await output, await error);
        }
        catch (OperationCanceledException)
        {
            Stop(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new TimeoutException($"{Path.GetFileName(program)} did not finish within {timeout.TotalSeconds:0} s.");
        }
    }

    private static void Stop(Process process)
    {
        try
        {
            if (!process.HasExited)
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception failure) when (failure is InvalidOperationException or Win32Exception)
        {
            // It has just ended.
        }
    }
}

/// <summary>
/// Claude Code installed by the user, as the local AI provider. It only runs the model: the prompt comes from the API (the
/// same as the server's own call) and the answer is checked and cleaned by the API with the server's rules. Every call:
/// <list type="bullet">
/// <item>an empty temporary working directory (no offer folder, no repository, no project CLAUDE.md), deleted after;</item>
/// <item>no tools (<c>--tools ""</c>), no MCP servers (<c>--strict-mcp-config</c> without a config), no customizations or
/// settings files (<c>--safe-mode</c>, <c>--setting-sources ""</c>), no commands, no saved session, and a permission mode that
/// asks (never one that skips the prompts);</item>
/// <item>the offer through stdin, never in the arguments; at most 90 s, then it is stopped with its children;</item>
/// <item>the answer in the API's schema (<c>--json-schema</c>); an answer that is not one gets one retry.</item>
/// </list>
/// </summary>
internal sealed partial class ClaudeCode(IExtractionApi api, ICliRunner runner, AiSettings settings) : ILocalAi
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(90);

    /// <summary>The versions the flags and the answer format were checked with.</summary>
    public static readonly Version TestedFrom = new(2, 1, 300);

    public static readonly Version TestedBefore = new(3, 0, 0);

    /// <summary>The flags of every call (pinned by a test: a change here is a change of the safety rules).</summary>
    public static IReadOnlyList<string> Flags(string schema, string systemPromptFile) =>
    [
        "-p",
        "--output-format", "json",
        "--json-schema", schema,
        "--tools", string.Empty,
        "--strict-mcp-config",
        "--safe-mode",
        "--setting-sources", string.Empty,
        "--disable-slash-commands",
        "--no-session-persistence",
        "--permission-mode", "manual",
        "--system-prompt-file", systemPromptFile,
    ];

    public async Task<ExtractedOffer> ExtractAsync(string text, string? url, CancellationToken cancellationToken)
    {
        var program = await ProgramAsync(cancellationToken);
        var prompt = await FilesClient.CallAsync(() => api.PromptAsync(new ExtractRequestDto(text, url), cancellationToken), cancellationToken);
        var schema = prompt.Schema.GetRawText();

        var (answer, model) = await AskAsync(program, prompt.System, prompt.User, schema, cancellationToken);
        if (answer is null)
        {
            // One retry, told what was wrong.
            (answer, model) = await AskAsync(
                program, prompt.System, $"{prompt.User}\n\nYour previous answer was not a JSON object in the required schema. Answer only with that JSON object.", schema, cancellationToken);
        }

        if (answer is null)
        {
            throw new LocalAiException(LocalAiException.InvalidAnswer, "Claude Code did not answer in the required schema.");
        }

        var checkedAnswer = await FilesClient.CallAsync(
            () => api.ValidateAsync(new ValidateExtractionDto(answer.Value, "claude-code", model, prompt.PromptVersion), cancellationToken),
            cancellationToken);
        return checkedAnswer.ToOffer(AiProvider.ClaudeCode);
    }

    public async Task<LocalAiStatus> CheckAsync(CancellationToken cancellationToken)
    {
        string program;
        try
        {
            program = await ProgramAsync(cancellationToken);
        }
        catch (LocalAiException)
        {
            return new LocalAiStatus(LocalAiState.NotInstalled, null, null);
        }

        var version = await VersionAsync(program, cancellationToken);
        if (version is null)
        {
            return new LocalAiStatus(LocalAiState.NotInstalled, null, program);
        }

        try
        {
            const string schema = """{"type":"object","properties":{"ok":{"type":"boolean"}},"required":["ok"],"additionalProperties":false}""";
            var (answer, _) = await AskAsync(program, "Answer only with the requested JSON.", "Answer with ok set to true.", schema, cancellationToken);
            var tested = version >= TestedFrom && version < TestedBefore;
            var shown = version.ToString(3);
            if (answer is null)
            {
                return new LocalAiStatus(LocalAiState.Failed, shown, program);
            }

            return new LocalAiStatus(tested ? LocalAiState.Ready : LocalAiState.Untested, shown, program);
        }
        catch (LocalAiException failure)
        {
            var state = failure.Code == LocalAiException.NotSignedIn ? LocalAiState.NotSignedIn : LocalAiState.Failed;
            return new LocalAiStatus(state, version.ToString(3), program);
        }
    }

    /// <summary>
    /// The answer of the envelope (<c>--output-format json</c>): the structured output, or the result text when it is the
    /// JSON object itself (also inside a code fence); null when it is not one.
    /// </summary>
    internal static (JsonElement? Answer, string? Model) ReadEnvelope(string output)
    {
        JsonDocument envelope;
        try
        {
            envelope = JsonDocument.Parse(output);
        }
        catch (JsonException)
        {
            throw new LocalAiException(LocalAiException.Failed, "Claude Code did not answer with its JSON envelope.");
        }

        using (envelope)
        {
            var root = envelope.RootElement;
            var result = root.TryGetProperty("result", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() ?? string.Empty : string.Empty;
            if (root.TryGetProperty("is_error", out var isError) && isError.ValueKind == JsonValueKind.True)
            {
                if (result.Contains("Not logged in", StringComparison.OrdinalIgnoreCase) || result.Contains("/login", StringComparison.Ordinal))
                {
                    throw new LocalAiException(LocalAiException.NotSignedIn, "Claude Code is not signed in.");
                }

                var shown = result.Length > 300 ? result[..300] : result;
                throw new LocalAiException(LocalAiException.Failed, $"Claude Code failed: {shown}");
            }

            var model = root.TryGetProperty("modelUsage", out var usage) && usage.ValueKind == JsonValueKind.Object
                ? usage.EnumerateObject().Select(p => p.Name).FirstOrDefault()
                : null;
            if (root.TryGetProperty("structured_output", out var structured) && structured.ValueKind == JsonValueKind.Object)
            {
                return (structured.Clone(), model);
            }

            var json = Fence().Match(result) is { Success: true } fenced ? fenced.Groups["json"].Value : result;
            try
            {
                using var answer = JsonDocument.Parse(json);
                if (answer.RootElement.ValueKind != JsonValueKind.Object)
                {
                    return (null, model);
                }

                return (answer.RootElement.Clone(), model);
            }
            catch (JsonException)
            {
                return (null, model);
            }
        }
    }

    /// <summary>"2.1.330 (Claude Code)" → 2.1.330.</summary>
    internal static Version? ParseVersion(string output) =>
        VersionPattern().Match(output) is { Success: true } match
            ? new Version(int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture), int.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture))
            : null;

    private async Task<(JsonElement? Answer, string? Model)> AskAsync(string program, string system, string input, string schema, CancellationToken cancellationToken)
    {
        var work = Directory.CreateTempSubdirectory("jmac-claude-").FullName;
        try
        {
            var systemFile = Path.Combine(work, "system.md");
            await File.WriteAllTextAsync(systemFile, system, cancellationToken);
            CliResult result;
            try
            {
                result = await runner.RunAsync(program, Flags(schema, systemFile), input, work, Timeout, cancellationToken);
            }
            catch (TimeoutException failure)
            {
                throw new LocalAiException(LocalAiException.TimedOut, failure.Message, failure);
            }
            catch (Win32Exception failure)
            {
                throw new LocalAiException(LocalAiException.NotInstalled, failure.Message, failure);
            }

            return ReadEnvelope(result.Output);
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch (IOException)
            {
                // A child still closing its handles: the system's temporary folder is cleaned later.
            }
        }
    }

    private async Task<Version?> VersionAsync(string program, CancellationToken cancellationToken)
    {
        var work = Directory.CreateTempSubdirectory("jmac-claude-").FullName;
        try
        {
            var result = await runner.RunAsync(program, ["--version"], null, work, TimeSpan.FromSeconds(15), cancellationToken);
            return result.ExitCode == 0 ? ParseVersion(result.Output) : null;
        }
        catch (Exception failure) when (failure is TimeoutException or Win32Exception)
        {
            return null;
        }
        finally
        {
            Directory.Delete(work, recursive: true);
        }
    }

    /// <summary>The program chosen in the settings, or "claude" found on the PATH.</summary>
    private async Task<string> ProgramAsync(CancellationToken cancellationToken)
    {
        if (await settings.GetClaudePathAsync(cancellationToken) is { } chosen)
        {
            return File.Exists(chosen) ? chosen : throw new LocalAiException(LocalAiException.NotInstalled, $"{chosen} does not exist.");
        }

        var names = OperatingSystem.IsWindows() ? new[] { "claude.exe" } : ["claude"];
        foreach (var directory in (Environment.GetEnvironmentVariable("PATH") ?? string.Empty).Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var name in names)
            {
                var candidate = Path.Combine(directory.Trim('"'), name);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var installed = Path.Combine(home, ".local", "bin", names[0]);
        return File.Exists(installed) ? installed : throw new LocalAiException(LocalAiException.NotInstalled, "Claude Code was not found.");
    }

    [GeneratedRegex(@"```(?:json)?\s*(?<json>\{.*\})\s*```", RegexOptions.Singleline)]
    private static partial Regex Fence();

    [GeneratedRegex(@"(\d+)\.(\d+)\.(\d+)")]
    private static partial Regex VersionPattern();
}
