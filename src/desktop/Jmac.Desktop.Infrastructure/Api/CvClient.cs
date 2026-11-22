using System.Globalization;
using System.Text.Json;
using Jmac.Desktop.Core.Cvs;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record CvSummaryDto(Guid Id, string Name, string Language, string TemplateId, bool IsMaster, int CurrentVersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt)
{
    public CvSummary ToSummary() => new(Id, Name, Language, IsMaster, CurrentVersionNo, SourceOfferId, UpdatedAt);
}

public sealed record CvVersionDto(Guid Id, int VersionNo, string CreatedBy, string? ChangeNote, DateTimeOffset CreatedAt)
{
    public CvVersion ToVersion() => new(Id, VersionNo, CreatedBy, ChangeNote, CreatedAt);
}

public sealed record SetMasterDto(Guid CvId);

public sealed record CvPdfDto(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>A CVMaker document saved as a CV (the import of the old offer folders).</summary>
public sealed record CreateCvDto(string Name, JsonElement Content, Guid? SourceOfferId, bool IsMaster = false, string Author = "User");

public sealed record CreatedCvDto(Guid Id, string Name);

/// <summary>The API's CVs.</summary>
public interface ICvApi
{
    [Get("/api/v1/cvs")]
    Task<List<CvSummaryDto>> GetCvsAsync(CancellationToken cancellationToken);

    [Get("/api/v1/cvs/{id}/versions")]
    Task<List<CvVersionDto>> GetVersionsAsync(Guid id, CancellationToken cancellationToken);

    [Put("/api/v1/cvs/masters/{language}")]
    Task SetMasterAsync(string language, [Body] SetMasterDto request, CancellationToken cancellationToken);

    [Post("/api/v1/cvs/{id}/versions/{versionNo}/pdf")]
    Task<CvPdfDto> GetPdfAsync(Guid id, int versionNo, CancellationToken cancellationToken);

    [Post("/api/v1/cvs")]
    Task<CreatedCvDto> CreateAsync([Body] CreateCvDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>The user's CVs; PDFs come through the storage client (a short-lived link, no access token).</summary>
internal sealed class CvClient(ICvApi api, FilesClient files) : ICvClient
{
    public async Task<IReadOnlyList<CvSummary>> GetCvsAsync(CancellationToken cancellationToken) =>
        [.. (await FilesClient.CallAsync(() => api.GetCvsAsync(cancellationToken), cancellationToken)).Select(cv => cv.ToSummary())];

    public async Task<IReadOnlyList<CvVersion>> GetVersionsAsync(Guid cvId, CancellationToken cancellationToken) =>
        [.. (await FilesClient.CallAsync(() => api.GetVersionsAsync(cvId, cancellationToken), cancellationToken)).Select(v => v.ToVersion())];

    public Task SetMainAsync(string language, Guid cvId, CancellationToken cancellationToken) =>
        FilesClient.CallAsync(
            async () =>
            {
                await api.SetMasterAsync(language, new SetMasterDto(cvId), cancellationToken);
                return true;
            },
            cancellationToken);

    public async Task DownloadPdfAsync(Guid cvId, int versionNo, string target, CancellationToken cancellationToken)
    {
        var link = await FilesClient.CallAsync(() => api.GetPdfAsync(cvId, versionNo, cancellationToken), cancellationToken);
        await files.DownloadLinkAsync(link.Url, target, expectedSha256: null, cancellationToken);
    }
}

/// <summary>PDFs of CV versions kept in the app's folder: printed once per version, then opened from here (also offline).</summary>
internal sealed class CvPdfCache(ICvClient client, DesktopOptions options) : ICvPdfs
{
    public async Task<string> GetAsync(Guid cvId, CvVersion version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        var folder = Path.Combine(options.DataDirectory, "cv-pdf");
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, $"{version.Id.ToString("N", CultureInfo.InvariantCulture)}.pdf");
        if (!File.Exists(path))
        {
            await client.DownloadPdfAsync(cvId, version.VersionNo, path, cancellationToken);
        }

        return path;
    }
}
