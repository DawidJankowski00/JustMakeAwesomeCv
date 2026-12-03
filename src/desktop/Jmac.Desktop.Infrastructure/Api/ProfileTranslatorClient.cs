using System.Text.Json;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record TranslateTextDto(string Key, string From, string Text);

public sealed record TranslateRequestDto(IReadOnlyList<TranslateTextDto> Texts);

public sealed record TranslatedTextDto(string Key, string To, string? Text, IReadOnlyList<string>? Missing, IReadOnlyList<string>? Added);

public sealed record TranslationResponseDto(IReadOnlyList<TranslatedTextDto> Texts);

public sealed record ValidateTranslationDto(TranslateRequestDto Request, JsonElement Output, string Provider, string? Model, string PromptVersion);

/// <summary>The API's translation endpoints.</summary>
public interface ITranslationApi
{
    [Post("/api/v1/ai/translate")]
    Task<TranslationResponseDto> TranslateAsync([Body] TranslateRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/ai/translate/prompt")]
    Task<ExtractionPromptDto> PromptAsync([Body] TranslateRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/ai/translate/validate")]
    Task<TranslationResponseDto> ValidateAsync([Body] ValidateTranslationDto request, CancellationToken cancellationToken);
}

/// <summary>
/// The other language of profile texts: the model is the server's or Claude Code on this computer, as chosen in the settings;
/// the API checks every answer with the same rules.
/// </summary>
internal sealed class ProfileTranslatorClient(ITranslationApi api, ILocalModel local, AiSettings settings) : IProfileTranslator
{
    public async Task<IReadOnlyList<TextProposal>> TranslateAsync(IReadOnlyList<TextToTranslate> texts, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(texts);
        var onServer = await settings.GetProviderAsync(cancellationToken) != AiProvider.ClaudeCode;
        var proposals = new List<TextProposal>();
        foreach (var batch in ProfileTranslation.Batches(texts))
        {
            var request = new TranslateRequestDto([.. batch.Select(t => new TranslateTextDto(t.Key, t.From, t.Text))]);
            var response = onServer
                ? await CallAsync(() => api.TranslateAsync(request, cancellationToken), cancellationToken)
                : await LocallyAsync(request, cancellationToken);
            proposals.AddRange(response.Texts.Select(t => new TextProposal(t.Key, t.Text, t.Missing ?? [], t.Added ?? [])));
        }

        return proposals;
    }

    private async Task<TranslationResponseDto> LocallyAsync(TranslateRequestDto request, CancellationToken cancellationToken)
    {
        var prompt = await CallAsync(() => api.PromptAsync(request, cancellationToken), cancellationToken);
        var answer = await local.AnswerAsync(prompt.System, prompt.User, prompt.Schema.GetRawText(), cancellationToken);
        return await CallAsync(
            () => api.ValidateAsync(new ValidateTranslationDto(request, answer.Output, "claude-code", answer.Model, prompt.PromptVersion), cancellationToken),
            cancellationToken);
    }

    /// <summary>Like the other clients; an API without any AI says so with its own code.</summary>
    private static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await FilesClient.CallAsync(call, cancellationToken);
        }
        catch (ApiUnavailableException failure) when (failure.InnerException is ApiException { Content: { } problem }
            && ApiFailures.ProblemCode(problem) == ProfileTranslation.NotConfigured)
        {
            throw new ApiRejectedException(ProfileTranslation.NotConfigured, "No AI is set up.", failure.InnerException);
        }
    }
}
