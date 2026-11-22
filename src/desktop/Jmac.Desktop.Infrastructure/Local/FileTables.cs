using Jmac.Desktop.Core.Files;

namespace Jmac.Desktop.Infrastructure.Local;

/// <summary>An offer folder as the server has it, with what this computer knows about it (the <c>Folders</c> table).</summary>
public sealed class LocalFolder
{
    public Guid Id { get; set; }

    public Guid OfferId { get; set; }

    public Guid? ParentId { get; set; }

    public required string Name { get; set; }

    public FolderKind Kind { get; set; }

    public int SortOrder { get; set; }

    /// <summary>Deleted on the server; its directory is removed by the next file sync.</summary>
    public bool Deleted { get; set; }

    /// <summary>The folder's directory in the offer's folder (renamed when the folder is renamed elsewhere).</summary>
    public string? DirectoryName { get; set; }

    /// <summary>Kept only on this computer: the file sync leaves it alone.</summary>
    public bool LocalOnly { get; set; }
}

/// <summary>A file as the server has it (the <c>RemoteFiles</c> table, from the change feed).</summary>
public sealed class LocalRemoteFile
{
    public Guid Id { get; set; }

    public Guid OfferId { get; set; }

    public Guid FolderId { get; set; }

    public required string FileName { get; set; }

    public long SizeBytes { get; set; }

    public required string Sha256 { get; set; }
}

/// <summary>
/// A file the disk and the server agreed on at the last file sync (the <c>SyncedFiles</c> table): the server
/// file, where it is in the offer's folder and its content. Size and time tell whether it changed since,
/// without reading it again.
/// </summary>
public sealed class LocalSyncedFile
{
    public Guid RemoteId { get; set; }

    public Guid OfferId { get; set; }

    /// <summary>"folder/name" in the offer's folder.</summary>
    public required string RelativePath { get; set; }

    public required string Sha256 { get; set; }

    public long SizeBytes { get; set; }

    public long ModifiedTicks { get; set; }
}

/// <summary>The folder of an offer in the working folder (the <c>OfferDirectories</c> table).</summary>
public sealed class LocalOfferDirectory
{
    public Guid OfferId { get; set; }

    /// <summary>The directory name under "Offers".</summary>
    public required string Name { get; set; }
}

/// <summary>A file the server refused, not sent again until its content changes (the <c>RefusedFiles</c> table).</summary>
public sealed class LocalRefusedFile
{
    public Guid OfferId { get; set; }

    public required string RelativePath { get; set; }

    public required string Sha256 { get; set; }
}
