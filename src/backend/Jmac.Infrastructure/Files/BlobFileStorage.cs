using Azure;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Azure.Storage.Sas;

namespace Jmac.Infrastructure.Files;

/// <summary>
/// Azure Blob Storage implementation. With Microsoft Entra credentials (production, Managed Identity) it
/// issues User Delegation SAS tokens; with a shared key (Azurite in development and tests) it issues
/// service SAS tokens. Each token is valid for one blob, one permission and a few minutes.
/// </summary>
public sealed class BlobFileStorage(BlobServiceClient service, TimeProvider time) : IFileStorage, IDisposable
{
    public const string ContainerName = "user-files";
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(5);

    private readonly SemaphoreSlim _keyLock = new(1, 1);
    private UserDelegationKey? _delegationKey;

    private BlobContainerClient Container => service.GetBlobContainerClient(ContainerName);

    public void Dispose() => _keyLock.Dispose();

    public async Task<SignedUrl> GetUploadUrlAsync(string key, string contentType, CancellationToken cancellationToken)
    {
        var signed = await SignAsync(key, BlobSasPermissions.Create | BlobSasPermissions.Write, builder => builder.ContentType = contentType, cancellationToken);
        return signed with
        {
            RequiredHeaders = new Dictionary<string, string>(StringComparer.Ordinal)
            {
                ["x-ms-blob-type"] = "BlockBlob",
                ["Content-Type"] = contentType,
            },
        };
    }

    public Task<SignedUrl> GetDownloadUrlAsync(string key, string fileName, CancellationToken cancellationToken) =>
        SignAsync(
            key,
            BlobSasPermissions.Read,
            builder => builder.ContentDisposition = $"attachment; filename*=UTF-8''{Uri.EscapeDataString(fileName)}",
            cancellationToken);

    public async Task<StoredObject?> GetAsync(string key, CancellationToken cancellationToken)
    {
        try
        {
            var properties = await Container.GetBlobClient(key).GetPropertiesAsync(cancellationToken: cancellationToken);
            return new StoredObject(properties.Value.ContentLength, properties.Value.ContentType);
        }
        catch (RequestFailedException exception) when (exception.Status == 404)
        {
            return null;
        }
    }

    public async Task PutAsync(string key, BinaryData content, string contentType, CancellationToken cancellationToken) =>
        await Container.GetBlobClient(key).UploadAsync(
            content,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } },
            cancellationToken);

    public async Task<byte[]> ReadHeaderAsync(string key, int length, CancellationToken cancellationToken)
    {
        var options = new BlobDownloadOptions { Range = new HttpRange(0, length) };
        var result = await Container.GetBlobClient(key).DownloadContentAsync(options, cancellationToken);
        return result.Value.Content.ToArray();
    }

    public async Task DeleteAsync(string key, CancellationToken cancellationToken) =>
        await Container.GetBlobClient(key).DeleteIfExistsAsync(DeleteSnapshotsOption.IncludeSnapshots, cancellationToken: cancellationToken);

    /// <summary>Creates the container when it does not exist (development and tests; production creates it in Bicep).</summary>
    public async Task EnsureContainerAsync(CancellationToken cancellationToken) =>
        await Container.CreateIfNotExistsAsync(cancellationToken: cancellationToken);

    /// <summary>
    /// Lets browsers on the given origins upload and download with signed URLs (files go directly between
    /// the browser and storage). Used for the local emulator; in Azure the rules come from Bicep.
    /// </summary>
    public async Task ConfigureCorsAsync(IReadOnlyList<string> origins, CancellationToken cancellationToken)
    {
        var properties = (await service.GetPropertiesAsync(cancellationToken)).Value;
        properties.Cors =
        [
            new BlobCorsRule
            {
                AllowedOrigins = string.Join(',', origins),
                AllowedMethods = "GET,HEAD,PUT,OPTIONS",
                AllowedHeaders = "*",
                ExposedHeaders = "*",
                MaxAgeInSeconds = 3600,
            },
        ];
        await service.SetPropertiesAsync(properties, cancellationToken);
    }

    private async Task<SignedUrl> SignAsync(
        string key, BlobSasPermissions permissions, Action<BlobSasBuilder> configure, CancellationToken cancellationToken)
    {
        var blob = Container.GetBlobClient(key);
        var now = time.GetUtcNow();
        var expiresAt = now + Lifetime;
        var builder = new BlobSasBuilder(permissions, expiresAt)
        {
            BlobContainerName = ContainerName,
            BlobName = key,
            Resource = "b",
            StartsOn = now.AddMinutes(-2),
            Protocol = blob.Uri.Scheme == Uri.UriSchemeHttps ? SasProtocol.Https : SasProtocol.HttpsAndHttp,
        };
        configure(builder);

        if (blob.CanGenerateSasUri)
        {
            return new SignedUrl(blob.GenerateSasUri(builder), expiresAt);
        }

        var delegationKey = await GetDelegationKeyAsync(now, cancellationToken);
        var uri = new BlobUriBuilder(blob.Uri) { Sas = builder.ToSasQueryParameters(delegationKey, service.AccountName) };
        return new SignedUrl(uri.ToUri(), expiresAt);
    }

    private async Task<UserDelegationKey> GetDelegationKeyAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        await _keyLock.WaitAsync(cancellationToken);
        try
        {
            if (_delegationKey is null || _delegationKey.SignedExpiresOn - now < TimeSpan.FromMinutes(30))
            {
                _delegationKey = (await service.GetUserDelegationKeyAsync(now.AddMinutes(-2), now.AddHours(2), cancellationToken)).Value;
            }

            return _delegationKey;
        }
        finally
        {
            _keyLock.Release();
        }
    }
}
