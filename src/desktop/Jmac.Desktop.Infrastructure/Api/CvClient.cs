using System.Collections.Concurrent;
using System.Globalization;
using System.Text.Json;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Users;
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

public sealed record CvDto(Guid Id, string Name, string Language, bool IsMaster, int VersionNo, Guid? SourceOfferId, DateTimeOffset UpdatedAt, JsonElement Content)
{
    public CvDocument ToDocument() => new(Id, Name, Language, IsMaster, VersionNo, SourceOfferId, UpdatedAt, Content);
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

    [Get("/api/v1/cvs/{id}")]
    Task<CvDto> GetCvAsync(Guid id, CancellationToken cancellationToken);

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

    public async Task<CvDocument> GetCvAsync(Guid cvId, CancellationToken cancellationToken) =>
        (await FilesClient.CallAsync(() => api.GetCvAsync(cvId, cancellationToken), cancellationToken)).ToDocument();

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

/// <summary>
/// PDFs of CV versions kept in the app's folder: printed once per version, then opened from here (also offline). One
/// download per version at a time (two clicks share it); a file that is not a whole PDF is downloaded again.
/// </summary>
internal sealed class CvPdfCache(ICvClient client, DesktopOptions options) : ICvPdfs, IDisposable
{
    private readonly ConcurrentDictionary<Guid, SemaphoreSlim> _downloads = new();

    private string Folder => Path.Combine(options.DataDirectory, "cv-pdf");

    public async Task<string> GetAsync(Guid cvId, CvVersion version, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(version);
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, $"{version.Id.ToString("N", CultureInfo.InvariantCulture)}.pdf");
        var gate = _downloads.GetOrAdd(version.Id, _ => new SemaphoreSlim(1, 1));
        await gate.WaitAsync(cancellationToken);
        try
        {
            if (!IsPdf(path))
            {
                var download = Path.Combine(Folder, $".{Guid.NewGuid():N}.part");
                try
                {
                    await client.DownloadPdfAsync(cvId, version.VersionNo, download, cancellationToken);
                    if (!IsPdf(download))
                    {
                        throw new ApiUnavailableException($"The PDF of CV {cvId} version {version.VersionNo} is not a PDF.");
                    }

                    File.Move(download, path, overwrite: true);
                }
                finally
                {
                    File.Delete(download);
                }
            }

            return path;
        }
        finally
        {
            gate.Release();
        }
    }

    public Task ClearAsync(CancellationToken cancellationToken)
    {
        if (Directory.Exists(Folder))
        {
            Directory.Delete(Folder, recursive: true);
        }

        return Task.CompletedTask;
    }

    public void Dispose()
    {
        foreach (var gate in _downloads.Values)
        {
            gate.Dispose();
        }
    }

    /// <summary>A file that starts like a PDF.</summary>
    private static bool IsPdf(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            Span<byte> header = stackalloc byte[5];
            return stream.Length > 5 && stream.ReadAtLeast(header, 5, throwOnEndOfStream: false) == 5 && header.SequenceEqual("%PDF-"u8);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
