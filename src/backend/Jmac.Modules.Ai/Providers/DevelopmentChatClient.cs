using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.Quotas;
using Microsoft.Extensions.AI;

namespace Jmac.Modules.Ai.Providers;

/// <summary>
/// A stand-in model for local development and browser tests: answers from simple text rules, without
/// any network call or API key. Only registered in the Development and Testing environments.
/// </summary>
internal sealed partial class DevelopmentChatClient : IChatClient
{
    private static readonly string[] KnownSkills =
        ["C#", ".NET", "ASP.NET Core", "Java", "Python", "TypeScript", "JavaScript", "React", "Angular", "SQL", "PostgreSQL", "Docker", "Kubernetes", "Azure", "AWS"];

    public Task<ChatResponse> GetResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, CancellationToken cancellationToken = default)
    {
        var text = messages.LastOrDefault(m => m.Role == ChatRole.User)?.Text ?? string.Empty;
        var offer = OfferBlock().Match(text) is { Success: true } match ? match.Groups[1].Value : text;
        var lines = offer.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        var output = new ExtractionOutput(
            Title: lines.FirstOrDefault() is { } first ? first[..Math.Min(first.Length, 120)] : null,
            Company: null,
            Location: null,
            WorkMode: WorkMode(offer),
            Seniority: null,
            ContractTypes: [],
            Salary: null,
            RequiredSkills: KnownSkills.Where(skill => offer.Contains(skill, StringComparison.OrdinalIgnoreCase)).ToList(),
            NiceToHaveSkills: [],
            Responsibilities: [],
            Language: Polish().IsMatch(offer) ? "pl" : "en");

        var json = JsonSerializer.Serialize(output, AiRunner.Json);
        return Task.FromResult(new ChatResponse(new ChatMessage(ChatRole.Assistant, json))
        {
            FinishReason = ChatFinishReason.Stop,
            ModelId = AiProviders.Development,
        });
    }

    public async IAsyncEnumerable<ChatResponseUpdate> GetStreamingResponseAsync(
        IEnumerable<ChatMessage> messages, ChatOptions? options = null, [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        var response = await GetResponseAsync(messages, options, cancellationToken);
        foreach (var update in response.ToChatResponseUpdates())
        {
            yield return update;
        }
    }

    private static ExtractedWorkMode WorkMode(string offer)
    {
        if (Remote().IsMatch(offer))
        {
            return ExtractedWorkMode.Remote;
        }

        return Hybrid().IsMatch(offer) ? ExtractedWorkMode.Hybrid : ExtractedWorkMode.Unknown;
    }

    public object? GetService(Type serviceType, object? serviceKey = null) =>
        serviceKey is null && serviceType.IsInstanceOfType(this) ? this : null;

    public void Dispose()
    {
    }

    [GeneratedRegex("<offer[^>]*>\\n?(.*)\\n?</offer>", RegexOptions.Singleline)]
    private static partial Regex OfferBlock();

    [GeneratedRegex("remote|zdaln", RegexOptions.IgnoreCase)]
    private static partial Regex Remote();

    [GeneratedRegex("hybrid|hybryd", RegexOptions.IgnoreCase)]
    private static partial Regex Hybrid();

    [GeneratedRegex("[ąćęłńóśźż]", RegexOptions.IgnoreCase)]
    private static partial Regex Polish();
}
