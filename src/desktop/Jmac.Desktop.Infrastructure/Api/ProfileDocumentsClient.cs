using System.Net.Http.Headers;
using System.Text.Json;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Profile;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Ai;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record DocumentTextDto(string Text, int Pages);

public sealed record DocumentRequestDto(string Source, string Text);

public sealed record DocumentEntriesDto(
    string Source, string Text, IReadOnlyList<DocumentEntryData> Entries, string? Language, string? PromptVersion, bool AutoSave);

/// <summary>What Claude Code answered for a document (the schema of the API's prompt).</summary>
public sealed record DocumentOutputDto(string? Language, IReadOnlyList<DocumentEntryData>? Entries);

/// <summary>The API's endpoints for proposals from a CV or LinkedIn PDF.</summary>
public interface IProfileDocumentsApi
{
    [Post("/api/v1/profile/proposals/document-text")]
    Task<DocumentTextDto> TextAsync([Body] HttpContent pdf, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/from-document")]
    Task<ProposeFromDocumentResult> FromDocumentAsync([Body] DocumentRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/from-document/prompt")]
    Task<ExtractionPromptDto> PromptAsync([Body] DocumentRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/profile/proposals/from-entries")]
    Task<ProposeFromDocumentResult> FromEntriesAsync([Body] DocumentEntriesDto request, CancellationToken cancellationToken);
}

/// <summary>
/// Proposals from a PDF the user chose: the API reads its text layer, then the server's model or Claude Code on this
/// computer (as chosen in the AI settings) lists the entries, and the API keeps only what is written in the text.
/// </summary>
internal sealed class ProfileDocumentsClient(IProfileDocumentsApi api, ILocalModel local, AiSettings settings) : IProfileDocuments
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<ProposeFromDocumentResult> ProposeFromPdfAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (new FileInfo(path).Length > ProfileDocuments.MaxFileBytes)
        {
            throw new ApiRejectedException(ProfileDocuments.TooLarge, "The PDF is too large.");
        }

        using var content = new ByteArrayContent(await File.ReadAllBytesAsync(path, cancellationToken));
        content.Headers.ContentType = new MediaTypeHeaderValue("application/pdf");
        var text = await CallAsync(() => api.TextAsync(content, cancellationToken), cancellationToken);
        var request = new DocumentRequestDto(Path.GetFileName(path), text.Text);
        if (await settings.GetProviderAsync(cancellationToken) != AiProvider.ClaudeCode)
        {
            return await CallAsync(() => api.FromDocumentAsync(request, cancellationToken), cancellationToken);
        }

        var prompt = await CallAsync(() => api.PromptAsync(request, cancellationToken), cancellationToken);
        var answer = await local.AnswerAsync(prompt.System, prompt.User, prompt.Schema.GetRawText(), cancellationToken);
        var output = answer.Output.Deserialize<DocumentOutputDto>(Json) ?? new DocumentOutputDto(null, null);
        return await CallAsync(
            () => api.FromEntriesAsync(new DocumentEntriesDto(request.Source, request.Text, output.Entries ?? [], output.Language, prompt.PromptVersion, AutoSave: true), cancellationToken),
            cancellationToken);
    }

    public Task<ProposeFromDocumentResult> ProposeFromEntriesAsync(
        string source, string text, IReadOnlyList<DocumentEntryData> entries, CancellationToken cancellationToken) =>
        CallAsync(() => api.FromEntriesAsync(new DocumentEntriesDto(source, text, entries, null, null, AutoSave: true), cancellationToken), cancellationToken);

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
