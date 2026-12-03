using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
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

namespace Jmac.Modules.Ai.Translation;

/// <summary>
/// Proposes the other language of profile texts. The texts are delimited, untrusted data; the model has no tools and answers
/// in a strict schema; the server then keeps a translation only when it has the same numbers, technologies and names as its
/// source (<see cref="TranslationRules"/>). An answer made elsewhere (Claude Code) is checked by the same rules. Nothing is
/// saved in the profile: the user accepts or edits each proposal.
/// </summary>
internal sealed class EntryTranslator(
    AiRunner runner,
    AiDbContext db,
    ISkillCatalog catalog,
    ICurrentUser currentUser,
    IIdGenerator ids,
    IOptionsMonitor<AiOptions> options)
{
    /// <summary>Changes with every prompt, schema or rule change; part of the cache key.</summary>
    public const string PromptVersion = "translate-entry/v1";

    public const string SchemaName = "entry_translation";

    private static readonly string Instructions = AiText.ReadPrompt("translate-entry.v1.md");

    private static readonly JsonSerializerOptions BlockJson = new(JsonSerializerDefaults.Web) { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly ChatResponseFormat Format = ChatResponseFormat.ForJsonSchema(
        AIJsonUtilities.CreateJsonSchema(typeof(TranslationOutput), serializerOptions: AiRunner.Json),
        SchemaName,
        "Translations of short CV texts between Polish and English.");

    /// <summary>The prompt for a model run elsewhere (no model call, no quota).</summary>
    public static ExtractionPrompt Prompt(TranslateRequest request) =>
        new(PromptVersion, Instructions, Block(request), ((ChatResponseFormatJson)Format).Schema!.Value);

    public async Task<Result<TranslationResponse>> TranslateAsync(TranslateRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var settings = options.CurrentValue.Translation;
        var block = Block(request);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(block)));
        var cached = await db.Extractions.AsNoTracking()
            .Where(e => e.InputHash == hash && e.PromptVersion == PromptVersion && e.Provider == settings.Provider && e.Model == settings.Model)
            .OrderByDescending(e => e.CreatedAt)
            .Select(e => e.Output)
            .FirstOrDefaultAsync(cancellationToken);
        if (cached is not null && JsonSerializer.Deserialize<TranslationOutput>(cached, AiRunner.Json) is { } stored)
        {
            return await CheckAsync(request, stored, new ExtractionSource(settings.Provider, settings.Model, PromptVersion, Cached: true), cancellationToken);
        }

        var messages = new List<ChatMessage> { new(ChatRole.System, Instructions), new(ChatRole.User, block) };
        var chatOptions = new ChatOptions { ResponseFormat = Format, MaxOutputTokens = settings.MaxOutputTokens, Temperature = settings.Temperature };
        Providers.GeminiSettings.Apply(chatOptions, settings);
        var answer = await runner.RunAsync<TranslationOutput>(AiFeatures.Translation, settings, messages, chatOptions, cancellationToken);
        if (!answer.IsSuccess)
        {
            return answer.Error;
        }

        db.Extractions.Add(new AiExtraction(
            ids.NewId(), currentUser.RequiredUserId, hash, answer.Value.Provider, answer.Value.Model, PromptVersion,
            JsonSerializer.Serialize(answer.Value.Value, AiRunner.Json), answer.Value.InputTokens, answer.Value.OutputTokens, answer.Value.DurationMs));
        await db.SaveChangesAsync(cancellationToken);
        return await CheckAsync(request, answer.Value.Value, new ExtractionSource(answer.Value.Provider, answer.Value.Model, PromptVersion, Cached: false), cancellationToken);
    }

    /// <summary>Checks an answer made elsewhere with the same rules as the server's own.</summary>
    public async Task<Result<TranslationResponse>> ValidateAsync(ValidateTranslationRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.PromptVersion != PromptVersion)
        {
            return Error.Validation("ai_prompt_outdated", $"The answer is for {request.PromptVersion}; the current prompt is {PromptVersion}.");
        }

        var model = AiText.Plain(request.Model, 100) ?? "unknown";
        return await CheckAsync(request.Request, request.Output, new ExtractionSource(request.Provider, model, PromptVersion, Cached: false), cancellationToken);
    }

    /// <summary>The texts as one delimited JSON block that their own text cannot close.</summary>
    internal static string Block(TranslateRequest request)
    {
        var texts = request.Texts.Select(t => new { key = t.Key, from = t.From, to = Other(t.From), text = t.Text });
        return $"<texts>\n{AiText.Defuse(JsonSerializer.Serialize(texts, BlockJson), "texts")}\n</texts>";
    }

    private static string Other(string language) => language == "pl" ? "en" : "pl";

    /// <summary>One proposal per requested text, in its order; a translation that changes a fact is not used.</summary>
    private async Task<Result<TranslationResponse>> CheckAsync(
        TranslateRequest request, TranslationOutput output, ExtractionSource source, CancellationToken cancellationToken)
    {
        var answers = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var answer in output.Texts ?? [])
        {
            if (answer?.Key is { } key && AiText.Plain(answer.Text, TranslateRequestValidator.MaxTextLength) is { } text)
            {
                answers.TryAdd(key, text);
            }
        }

        var texts = new List<string>();
        foreach (var text in request.Texts)
        {
            texts.Add(text.Text);
            texts.Add(answers.GetValueOrDefault(text.Key) ?? string.Empty);
        }

        var named = await catalog.FindInTextsAsync(texts, cancellationToken);
        var results = new List<TranslatedText>();
        for (var i = 0; i < request.Texts.Count; i++)
        {
            var text = request.Texts[i];
            var to = Other(text.From);
            if (!answers.TryGetValue(text.Key, out var translation))
            {
                results.Add(new TranslatedText(text.Key, to, null, [], []));
                continue;
            }

            var (missing, added) = TranslationRules.Compare(text.Text, translation, named[2 * i], named[(2 * i) + 1]);
            var used = missing.Count == 0 && added.Count == 0;
            results.Add(new TranslatedText(text.Key, to, used ? translation : null, missing, added));
        }

        return new TranslationResponse(results, source);
    }
}
