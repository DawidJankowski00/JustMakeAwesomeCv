using System.Net;
using System.Text.Json;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Users;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record EditableCvDto(
    Guid Id, string Name, string Language, bool IsMaster, int VersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt, JsonElement Content, bool CanUndo, bool CanRedo);

public sealed record EditCvDto(IReadOnlyList<CvEdit> Edits);

public sealed record EditedCvDto(EditableCvDto Cv, IReadOnlyList<CvChange> Changes, IReadOnlyList<CvTechnologyWarning> Warnings);

/// <summary>The API's changes of a CV. The key makes a repeated request (a lost answer) the same change, not a second one.</summary>
public interface ICvEditApi
{
    [Get("/api/v1/cvs/{id}")]
    Task<IApiResponse<EditableCvDto>> GetAsync(Guid id, CancellationToken cancellationToken);

    [Post("/api/v1/cvs/{id}/edits")]
    Task<IApiResponse<EditedCvDto>> EditAsync(
        Guid id, [Body] EditCvDto request, [Header("If-Match")] string eTag, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/cvs/{id}/undo")]
    Task<IApiResponse<EditableCvDto>> UndoAsync(
        Guid id, [Header("If-Match")] string eTag, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/cvs/{id}/redo")]
    Task<IApiResponse<EditableCvDto>> RedoAsync(
        Guid id, [Header("If-Match")] string eTag, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>Changes of the user's CVs. A refusal carries the server's reason, so the one who asked can fix the edit.</summary>
internal sealed class CvEditClient(ICvEditApi api) : ICvEditClient
{
    private static string NewKey() => Guid.CreateVersion7().ToString();

    public Task<EditableCv> GetAsync(Guid cvId, CancellationToken cancellationToken) =>
        CallAsync(() => api.GetAsync(cvId, cancellationToken), Editable, cancellationToken);

    public Task<EditedCv> EditAsync(EditableCv cv, IReadOnlyList<CvEdit> edits, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cv);
        return CallAsync(
            () => api.EditAsync(cv.Cv.Id, new EditCvDto(edits), cv.ETag, NewKey(), cancellationToken),
            (edited, eTag) => new EditedCv(Editable(edited.Cv, eTag), edited.Changes, edited.Warnings),
            cancellationToken);
    }

    public Task<EditableCv> UndoAsync(EditableCv cv, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cv);
        return CallAsync(() => api.UndoAsync(cv.Cv.Id, cv.ETag, NewKey(), cancellationToken), Editable, cancellationToken);
    }

    public Task<EditableCv> RedoAsync(EditableCv cv, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(cv);
        return CallAsync(() => api.RedoAsync(cv.Cv.Id, cv.ETag, NewKey(), cancellationToken), Editable, cancellationToken);
    }

    private static EditableCv Editable(EditableCvDto cv, string eTag) => new(
        new CvDocument(cv.Id, cv.Name, cv.Language, cv.IsMaster, cv.VersionNo, cv.SourceOfferId, cv.UpdatedAt, cv.Content), eTag, cv.CanUndo, cv.CanRedo);

    private static async Task<TResult> CallAsync<T, TResult>(Func<Task<IApiResponse<T>>> call, Func<T, string, TResult> read, CancellationToken cancellationToken)
    {
        try
        {
            return await FilesClient.CallAsync(
                async () =>
                {
                    using var response = await call();
                    if (response.Error is { } error)
                    {
                        throw error;
                    }

                    return response.Content is { } content && response.Headers?.ETag?.Tag is { } eTag
                        ? read(content, eTag)
                        : throw new ApiUnavailableException("The API's answer has no CV or no ETag.");
                },
                cancellationToken);
        }
        catch (ApiRejectedException rejected)
            when (rejected.Code is { } code && code != "cv_not_found" && rejected.InnerException is ApiException
            {
                StatusCode: HttpStatusCode.BadRequest or HttpStatusCode.Conflict or HttpStatusCode.PreconditionFailed or HttpStatusCode.UnprocessableEntity,
            } problem)
        {
            var (reason, edit) = Reason(problem.Content);
            throw new CvEditRefusedException(code, reason ?? rejected.Message, edit, rejected);
        }
    }

    /// <summary>The detail of a Problem Details answer (or the invalid fields), and which edit it is about.</summary>
    private static (string? Reason, int? Edit) Reason(string? problem)
    {
        if (string.IsNullOrEmpty(problem))
        {
            return (null, null);
        }

        var fields = CvDraftClient.Reasons(problem);
        try
        {
            using var json = JsonDocument.Parse(problem);
            var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return (null, null);
            }

            var detail = root.TryGetProperty("detail", out var text) && text.ValueKind == JsonValueKind.String ? text.GetString() : null;
            int? edit = root.TryGetProperty("edit", out var index) && index.TryGetInt32(out var position) ? position : null;
            return (fields.Count > 0 ? string.Join(" ", fields) : detail, edit);
        }
        catch (JsonException)
        {
            return (null, null);
        }
    }
}
