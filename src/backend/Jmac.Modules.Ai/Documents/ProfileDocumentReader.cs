using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Modules.Ai.Domain;
using Jmac.Modules.Ai.Features;
using Jmac.Modules.Ai.Persistence;
using Jmac.Modules.Ai.Quotas;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Contracts;
using Jmac.SharedKernel.Results;
using Jmac.SharedKernel.Users;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Options;

namespace Jmac.Modules.Ai.Documents;

/// <summary>The model's answer for a document: the entries, each with its quote.</summary>
public sealed record DocumentOutput(string? Language, IReadOnlyList<DocumentEntry>? Entries);

/// <summary>
/// Asks the configured model for the profile entries of a CV or LinkedIn PDF's text. The text is delimited, untrusted
/// data; the model has no tools and answers in a strict schema. The answer is not checked here: the profile module
/// keeps only entries whose quote and facts are in the text, for this answer and for one made elsewhere alike.
/// </summary>
internal sealed class ProfileDocumentReader(
    AiRunner runner,
    AiDbContext db,
    ICurrentUser currentUser,
    IIdGenerator ids,
    IOptionsMonitor<AiOptions> options) : IProfileDocumentReader
{
    public const string Version = "read-profile-document/v1";

    public const string SchemaName = "profile_document";

    private static readonly string Instructions = AiText.ReadPrompt("read-profile-document.v1.md");

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(DocumentOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "The entries of a person's CV library read from their CV, each with the quote it comes from.");

    public string PromptVersion => Version;

    public DocumentPrompt Prompt(string text) =>
        new(Version, Instructions, Block(text), ((ChatResponseFormatJson)Format).Schema!.Value);

    public async Task<Result<DocumentReading>> ReadAsync(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        var settings = options.CurrentValue.Documents;
        var block = Block(text);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(block)));
        var cached = await db.Extractions.AsNoTracking()
            .Where(e => e.InputHash == hash && e.PromptVersion == Version && e.Provider == settings.Provider && e.Model == settings.Model)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.Output)
            .FirstOrDefaultAsync(cancellationToken);
        if (cached is not null && JsonSerializer.Deserialize<DocumentOutput>(cached, AiRunner.Json) is { } stored)
        {
            return new DocumentReading(stored.Language, stored.Entries ?? [], settings.Provider, settings.Model, Cached: true);
        }

        var messages = new List<ChatMessage> { new(ChatRole.System, Instructions), new(ChatRole.User, block) };
        var chatOptions = new ChatOptions { ResponseFormat = Format, MaxOutputTokens = settings.MaxOutputTokens, Temperature = settings.Temperature };
        Providers.GeminiSettings.Apply(chatOptions, settings);
        var answer = await runner.RunAsync<DocumentOutput>(AiFeatures.Documents, settings, messages, chatOptions, cancellationToken);
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        db.Extractions.Add(new AiExtraction(
            ids.NewId(), currentUser.RequiredUserId, hash, answer.Value.Provider, answer.Value.Model, Version,
            JsonSerializer.Serialize(answer.Value.Value, AiRunner.Json), answer.Value.InputTokens, answer.Value.OutputTokens, answer.Value.DurationMs));
        await db.SaveChangesAsync(cancellationToken);
        var output = answer.Value.Value;
        return new DocumentReading(output.Language, output.Entries ?? [], answer.Value.Provider, answer.Value.Model, Cached: false);
    }

    /// <summary>The text as one delimited block that the text itself cannot close.</summary>
    internal static string Block(string text) => $"<document>\n{AiText.Defuse(text, "document")}\n</document>";
}
