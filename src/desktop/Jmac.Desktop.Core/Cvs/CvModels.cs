using System.Text.Json;

namespace Jmac.Desktop.Core.Cvs;

/// <summary>A CV document of the user (edited in the web app); one per language can be the main CV.</summary>
public sealed record CvSummary(Guid Id, string Name, string Language, bool IsMain, int CurrentVersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt);

/// <summary>A CV with its content (the CVMaker JSON document: settings, personal, summary, experience…).</summary>
public sealed record CvDocument(Guid Id, string Name, string Language, bool IsMain, int VersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt, JsonElement Content);

/// <summary>A saved version of a CV (versions never change).</summary>
public sealed record CvVersion(Guid Id, int VersionNo, string CreatedBy, string? ChangeNote, DateTimeOffset CreatedAt);

/// <summary>The user's CVs through the API.</summary>
/// <remarks>
/// Throws <see cref="Users.ApiUnavailableException"/> (no server), <see cref="Users.ApiRejectedException"/> (a refusal,
/// e.g. a PDF that cannot be printed) or <see cref="Users.SessionExpiredException"/> (sign in again).
/// </remarks>
public interface ICvClient
{
    Task<IReadOnlyList<CvSummary>> GetCvsAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<CvVersion>> GetVersionsAsync(Guid cvId, CancellationToken cancellationToken);

    /// <summary>The CV's current version with its content.</summary>
    Task<CvDocument> GetCvAsync(Guid cvId, CancellationToken cancellationToken);

    /// <summary>Makes the CV the main one for its language ("pl" or "en").</summary>
    Task SetMainAsync(string language, Guid cvId, CancellationToken cancellationToken);

    /// <summary>Saves the PDF of a version (printed on the server with the preview's templates) to <paramref name="target"/>.</summary>
    Task DownloadPdfAsync(Guid cvId, int versionNo, string target, CancellationToken cancellationToken);
}
