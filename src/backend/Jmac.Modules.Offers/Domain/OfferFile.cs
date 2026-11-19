using Jmac.SharedKernel.Domain;

namespace Jmac.Modules.Offers.Domain;

public enum FileStatus : byte
{
    /// <summary>Upload URL issued; the client has not confirmed the upload yet.</summary>
    Pending = 0,

    /// <summary>Upload confirmed and the content passed validation.</summary>
    Available = 1,
}

/// <summary>Metadata of a file attached to an offer; the content is in object storage under <see cref="BlobKey"/>.</summary>
public sealed class OfferFile : UserOwnedEntity, ISoftDeletable
{
    private OfferFile()
    {
    }

    public OfferFile(
        Guid id, Guid userId, Guid offerId, Guid folderId, string fileName, string contentType,
        long sizeBytes, byte[] sha256, ChangeSource uploadedFrom)
        : base(id, userId)
    {
        OfferId = offerId;
        FolderId = folderId;
        Rename(fileName);
        ContentType = contentType;
        SizeBytes = sizeBytes;
        Sha256 = sha256;
        UploadedFrom = uploadedFrom;
        BlobKey = $"users/{userId:N}/offers/{offerId:N}/{id:N}";
    }

    public Guid OfferId { get; private set; }

    public Guid FolderId { get; private set; }

    public string FileName { get; private set; } = string.Empty;

    public string ContentType { get; private set; } = string.Empty;

    public long SizeBytes { get; private set; }

    public byte[] Sha256 { get; private set; } = [];

    public string BlobKey { get; private set; } = string.Empty;

    public FileStatus Status { get; private set; }

    public DateTimeOffset? UploadedAt { get; private set; }

    public ChangeSource UploadedFrom { get; private set; }

    public DateTimeOffset? DeletedAt { get; private set; }

    public void MarkAvailable(DateTimeOffset at)
    {
        Status = FileStatus.Available;
        UploadedAt = at;
    }

    public void Rename(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        FileName = fileName.Trim();
    }

    public void MoveTo(Guid folderId) => FolderId = folderId;

    public void MarkDeleted(DateTimeOffset at) => DeletedAt ??= at;
}
