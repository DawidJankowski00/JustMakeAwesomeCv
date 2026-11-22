using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Users;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

public sealed record RequestUploadDto(Guid FolderId, string FileName, long SizeBytes, string Sha256, string Source = "Desktop");

public sealed record UploadUrlDto(Guid FileId, Uri UploadUrl, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string> RequiredHeaders);

public sealed record DownloadUrlDto(Uri Url, DateTimeOffset ExpiresAt);

/// <summary>An offer file as the API sends it (also the data of an <c>offerFile</c> row of the change feed).</summary>
public sealed record FileDto(Guid Id, Guid OfferId, Guid FolderId, string FileName, string ContentType, long SizeBytes, string Sha256, string Status)
{
    public OfferFile ToFile() => new(Id, OfferId, FolderId, FileName, SizeBytes, Sha256.ToLowerInvariant());
}

public sealed record FolderDto(Guid Id, Guid? ParentId, string Name, FolderKind Kind, int SortOrder)
{
    public OfferFolder ToFolder(Guid offerId) => new(Id, offerId, ParentId, Name, Kind, SortOrder);
}

/// <summary>The folders of an offer (from its details).</summary>
public sealed record OfferFoldersDto(IReadOnlyList<FolderDto> Folders);

/// <summary>The data of an <c>offerFolder</c> row of the change feed.</summary>
public sealed record FolderChangeDto(Guid OfferId, FolderDto Folder);

/// <summary>A new folder; the server gives it its ID (so a retry with the same idempotency key sends the same request).</summary>
public sealed record CreateFolderDto(string Name, Guid? Id = null, Guid? ParentId = null, FolderKind Kind = FolderKind.Custom);

/// <summary>The API's offer files and folders.</summary>
public interface IFilesApi
{
    [Post("/api/v1/offers/{offerId}/files/upload-url")]
    Task<UploadUrlDto> RequestUploadAsync(Guid offerId, [Body] RequestUploadDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    [Post("/api/v1/files/{id}/confirm")]
    Task<FileDto> ConfirmAsync(Guid id, CancellationToken cancellationToken);

    [Get("/api/v1/files/{id}/download-url")]
    Task<DownloadUrlDto> GetDownloadUrlAsync(Guid id, CancellationToken cancellationToken);

    [Delete("/api/v1/files/{id}")]
    Task DeleteAsync(Guid id, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);

    /// <summary>The offer's folders (the offer's details include them).</summary>
    [Get("/api/v1/offers/{offerId}")]
    Task<OfferFoldersDto> GetOfferFoldersAsync(Guid offerId, CancellationToken cancellationToken);

    [Get("/api/v1/offers/{offerId}/files")]
    Task<List<FileDto>> ListFilesAsync(Guid offerId, CancellationToken cancellationToken);

    [Post("/api/v1/offers/{offerId}/folders")]
    Task<FolderDto> CreateFolderAsync(Guid offerId, [Body] CreateFolderDto request, [Header("Idempotency-Key")] string idempotencyKey, CancellationToken cancellationToken);
}

/// <summary>
/// Offer files through the API: the content goes straight to storage through short-lived links the API
/// issues (the access token is never sent there). Errors become the app's cases (see <see cref="ApiFailures"/>).
/// </summary>
public sealed class FilesClient(IFilesApi api, IHttpClientFactory http)
{
    /// <summary>The HTTP client for storage links: no access token, no API address.</summary>
    public const string StorageClient = "jmac-storage";

    /// <summary>Registers the file, uploads its content and confirms it.</summary>
    /// <exception cref="ApiRejectedException">The API refused the file (its name, size or content).</exception>
    public async Task<OfferFile> UploadAsync(Guid offerId, Guid folderId, string path, string fileName, string sha256, CancellationToken cancellationToken)
    {
        var size = new FileInfo(path).Length;
        var upload = await CallAsync(
            () => api.RequestUploadAsync(offerId, new RequestUploadDto(folderId, fileName, size, sha256), Guid.CreateVersion7().ToString("D", CultureInfo.InvariantCulture), cancellationToken),
            cancellationToken);

        await using (var content = File.OpenRead(path))
        {
            using var request = new HttpRequestMessage(HttpMethod.Put, upload.UploadUrl) { Content = new StreamContent(content) };
            foreach (var (name, value) in upload.RequiredHeaders)
            {
                if (!request.Headers.TryAddWithoutValidation(name, value))
                {
                    request.Content.Headers.TryAddWithoutValidation(name, value);
                }
            }

            await SendToStorageAsync(request, cancellationToken);
        }

        return (await CallAsync(() => api.ConfirmAsync(upload.FileId, cancellationToken), cancellationToken)).ToFile();
    }

    /// <summary>Downloads the file to <paramref name="target"/> (through a temporary file next to it), checking its content.</summary>
    /// <exception cref="Core.Offers.OfferNotFoundException">The file is no longer on the server.</exception>
    public async Task DownloadAsync(OfferFile file, string target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        DownloadUrlDto link;
        try
        {
            link = await CallAsync(() => api.GetDownloadUrlAsync(file.Id, cancellationToken), cancellationToken);
        }
        catch (ApiRejectedException refused) when (refused.InnerException is ApiException { StatusCode: HttpStatusCode.NotFound })
        {
            throw new Core.Offers.OfferNotFoundException();
        }

        await DownloadLinkAsync(link.Url, target, file.Sha256, cancellationToken);
    }

    /// <summary>
    /// Downloads a storage link to <paramref name="target"/> through a temporary file next to it; with
    /// <paramref name="expectedSha256"/>, content that does not match is never kept.
    /// </summary>
    public async Task DownloadLinkAsync(Uri url, string target, string? expectedSha256, CancellationToken cancellationToken)
    {
        var temporary = Path.Combine(Path.GetDirectoryName(target)!, $".jmac-{Guid.NewGuid():N}.part");
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            using var response = await SendToStorageAsync(request, cancellationToken, HttpCompletionOption.ResponseHeadersRead);
            string hash;
            await using (var output = File.Create(temporary))
            await using (var input = await response.Content.ReadAsStreamAsync(cancellationToken))
            {
                using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                int read;
                while ((read = await input.ReadAsync(buffer, cancellationToken)) > 0)
                {
                    sha.AppendData(buffer, 0, read);
                    await output.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                }

                hash = Convert.ToHexStringLower(sha.GetHashAndReset());
            }

            if (expectedSha256 is not null && !string.Equals(hash, expectedSha256, StringComparison.OrdinalIgnoreCase))
            {
                throw new ApiUnavailableException($"The content of {Path.GetFileName(target)} does not match its SHA-256.");
            }

            File.Move(temporary, target);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    /// <summary>Deletes the file on the server (soft delete); one already deleted is fine.</summary>
    public async Task DeleteAsync(Guid id, CancellationToken cancellationToken)
    {
        try
        {
            await CallAsync(
                async () =>
                {
                    await api.DeleteAsync(id, Guid.CreateVersion7().ToString("D", CultureInfo.InvariantCulture), cancellationToken);
                    return true;
                },
                cancellationToken);
        }
        catch (ApiRejectedException refused) when (refused.InnerException is ApiException { StatusCode: HttpStatusCode.NotFound })
        {
            // Deleted already.
        }
    }

    /// <summary>
    /// Creates a custom folder. A retry of the same request (the resilience handler) sends the same body and key, so
    /// the API answers it again; a folder whose answer was lost arrives with the next pull and takes its directory.
    /// </summary>
    public async Task<OfferFolder> CreateFolderAsync(Guid offerId, string name, CancellationToken cancellationToken)
    {
        var key = Guid.CreateVersion7().ToString("D", CultureInfo.InvariantCulture);
        var folder = await CallAsync(() => api.CreateFolderAsync(offerId, new CreateFolderDto(name), key, cancellationToken), cancellationToken);
        return folder.ToFolder(offerId);
    }

    private async Task<HttpResponseMessage> SendToStorageAsync(HttpRequestMessage request, CancellationToken cancellationToken, HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead)
    {
        HttpResponseMessage response;
        try
        {
            response = await http.CreateClient(StorageClient).SendAsync(request, completion, cancellationToken);
        }
        catch (HttpRequestException failure)
        {
            throw new ApiUnavailableException("The file storage could not be reached.", failure);
        }
        catch (TaskCanceledException failure) when (!cancellationToken.IsCancellationRequested)
        {
            throw new ApiUnavailableException("The file storage did not answer in time.", failure);
        }

        if (!response.IsSuccessStatusCode)
        {
            // An expired link or a storage error: the next sync asks for a new link.
            var status = (int)response.StatusCode;
            response.Dispose();
            throw new ApiUnavailableException($"The file storage answered {status}.");
        }

        return response;
    }

    /// <summary>An API call whose failures become the app's cases.</summary>
    internal static async Task<T> CallAsync<T>(Func<Task<T>> call, CancellationToken cancellationToken)
    {
        try
        {
            return await call();
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}
