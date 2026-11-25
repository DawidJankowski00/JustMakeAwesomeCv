namespace Jmac.Infrastructure.Files;

/// <summary>Metadata of a stored object.</summary>
public sealed record StoredObject(long SizeBytes, string? ContentType);

/// <summary>A pre-signed URL clients use to upload or download a single object directly.</summary>
public sealed record SignedUrl(Uri Url, DateTimeOffset ExpiresAt, IReadOnlyDictionary<string, string>? RequiredHeaders = null);

/// <summary>
/// Object storage for user files. Clients upload and download directly with short-lived, single-object
/// signed URLs issued after an authorization check, so file content never passes through the API.
/// </summary>
public interface IFileStorage
{
    Task<SignedUrl> GetUploadUrlAsync(string key, string contentType, CancellationToken cancellationToken);

    Task<SignedUrl> GetDownloadUrlAsync(string key, string fileName, CancellationToken cancellationToken);

    Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken);

    /// <summary>Stores a file the server made itself (e.g. a rendered PDF), replacing an older one.</summary>
    Task PutAsync(string key, ReadOnlyMemory<byte> content, string contentType, CancellationToken cancellationToken);

    /// <summary>Reads the first bytes of an object (file signature checks); none when there is no such object.</summary>
    Task<byte[]> ReadHeaderAsync(string key, int length, CancellationToken cancellationToken);

    /// <summary>The whole object (small ones the server made itself), or null when there is none.</summary>
    Task<byte[]?> ReadAllAsync(string key, CancellationToken cancellationToken);

    Task DeleteAsync(string key, CancellationToken cancellationToken);
}
