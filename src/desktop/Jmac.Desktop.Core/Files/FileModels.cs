using System.Globalization;
using System.Text;
using Jmac.Desktop.Core.Offers;
using Jmac.SharedKernel.Files;

namespace Jmac.Desktop.Core.Files;

/// <summary>The kind of an offer folder (the template folders have one each; folders added by the user are custom).</summary>
public enum FolderKind
{
    Custom,
    Cv,
    RecruitmentTask,
    Correspondence,
    Notes,
    Other,
}

/// <summary>A folder of an offer, as the API has it.</summary>
public sealed record OfferFolder(Guid Id, Guid OfferId, Guid? ParentId, string Name, FolderKind Kind, int SortOrder);

/// <summary>A file of an offer, as the API has it (its content is immutable: a changed file is a new file).</summary>
public sealed record OfferFile(Guid Id, Guid OfferId, Guid FolderId, string FileName, long SizeBytes, string Sha256);

/// <summary>A folder changed on the server; <see cref="Folder"/> is null for a deleted one.</summary>
public sealed record RemoteFolder(Guid Id, OfferFolder? Folder)
{
    public bool Deleted => Folder is null;
}

/// <summary>A file changed on the server; <see cref="File"/> is null for a deleted one.</summary>
public sealed record RemoteFile(Guid Id, OfferFile? File)
{
    public bool Deleted => File is null;
}

/// <summary>
/// The offer files in the working folder, kept in step with the server: the folders and files of every offer
/// are on disk, files added or changed on disk (also while the app was closed) are uploaded, files added
/// elsewhere are downloaded, and files deleted elsewhere go to the recycle bin.
/// </summary>
public interface IFileSync
{
    /// <summary>Keeps the folders and files of a page of the change feed (the disk is updated by <see cref="SyncAsync"/>).</summary>
    Task ApplyAsync(IReadOnlyList<RemoteFolder> folders, IReadOnlyList<RemoteFile> files, CancellationToken cancellationToken);

    /// <summary>Brings the working folder and the server in step.</summary>
    /// <exception cref="Users.ApiUnavailableException">The server could not be reached; the next sync continues.</exception>
    Task<IReadOnlyList<FileProblem>> SyncAsync(CancellationToken cancellationToken);

    /// <summary>Forgets the account's folders and files (the files on disk stay: they are the user's documents).</summary>
    Task ClearAsync(CancellationToken cancellationToken);
}

public enum FileProblemKind
{
    /// <summary>The file was changed here and elsewhere: both versions are kept, the one from here under a new name.</summary>
    Conflict,

    /// <summary>The server refused the file (e.g. its content does not match its type); it stays on this computer.</summary>
    Refused,
}

public sealed record FileProblem(FileProblemKind Kind, Guid OfferId, string FileName);

/// <summary>Whether a file in the working folder is on the server.</summary>
public enum FileState
{
    Synced,

    /// <summary>New or changed here; sent by the next sync.</summary>
    Waiting,

    /// <summary>In a folder kept only on this computer.</summary>
    LocalOnly,

    /// <summary>A type or size the server does not take (PDF, DOCX, ZIP, PNG, JPG, TXT, MD, EML up to 25 MB).</summary>
    NotSupported,

    /// <summary>The server refused it (e.g. its content does not match its type); sent again when it changes.</summary>
    Refused,
}

public sealed record FileEntry(string Name, string Path, FileState State);

public sealed record FolderEntry(Guid Id, string Name, string Path, bool LocalOnly, IReadOnlyList<FileEntry> Files, FolderKind Kind = FolderKind.Custom);

/// <summary>An offer's folder on disk with its folders and files; <see cref="Path"/> is null until the offer has folders.</summary>
public sealed record OfferFilesView(string? Path, IReadOnlyList<FolderEntry> Folders)
{
    public static readonly OfferFilesView None = new(null, []);
}

/// <summary>The offer folders on disk, for the details panel.</summary>
public interface IOfferFiles
{
    Task<OfferFilesView> GetAsync(Guid offerId, CancellationToken cancellationToken);

    /// <summary>Keeps the folder's files only on this computer (or sends them again).</summary>
    Task SetLocalOnlyAsync(Guid folderId, bool localOnly, CancellationToken cancellationToken);
}

/// <summary>Moves files and folders to the system recycle bin (Trash on macOS) instead of deleting them.</summary>
public interface IRecycleBin
{
    void RecycleFile(string path);

    void RecycleDirectory(string path);
}

/// <summary>Names on disk.</summary>
public static class OfferFolderNames
{
    /// <summary>Longest name of an offer's folder (the whole path must stay short on Windows).</summary>
    public const int MaxLength = 100;

    /// <summary>"2026-11-18 Company X - Python Developer": the day it was added, the company and the title.</summary>
    public static string For(OfferSummary offer)
    {
        ArgumentNullException.ThrowIfNull(offer);
        var date = offer.CreatedAt.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var name = Clean($"{date} {offer.Company.Trim()} - {offer.Title.Trim()}");
        return name.Length <= MaxLength ? name : name[..MaxLength].TrimEnd(' ', '.');
    }

    /// <summary>
    /// A name usable on Windows and macOS: reserved and control characters become spaces, runs of spaces become
    /// one, and it does not end with a dot or space.
    /// </summary>
    public static string Clean(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var builder = new StringBuilder(name.Length);
        foreach (var c in name)
        {
            var keep = !char.IsControl(c) && !FileRules.InvalidNameCharacters.Contains(c);
            var next = keep ? c : ' ';
            if (next != ' ' || (builder.Length > 0 && builder[^1] != ' '))
            {
                builder.Append(next);
            }
        }

        var cleaned = builder.ToString().Trim().TrimEnd('.').TrimEnd();
        if (cleaned.Length == 0)
        {
            return "_";
        }

        return IsReserved(cleaned) ? cleaned + "_" : cleaned;
    }

    /// <summary>A device name Windows does not allow as a file or folder name (CON, NUL, COM1, LPT1…, with any extension).</summary>
    public static bool IsReserved(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var stem = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        return stem is "CON" or "PRN" or "AUX" or "NUL"
            || (stem.Length == 4 && (stem.StartsWith("COM", StringComparison.Ordinal) || stem.StartsWith("LPT", StringComparison.Ordinal)) && stem[3] is >= '1' and <= '9');
    }

    /// <summary>
    /// "CV (conflict – LAPTOP 2026-11-22).pdf": the copy from this computer when a file was changed here and
    /// elsewhere.
    /// </summary>
    public static string Conflict(string fileName, string computer, DateTimeOffset when)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(computer);
        var extension = Path.GetExtension(fileName);
        var stem = Path.GetFileNameWithoutExtension(fileName);
        var day = when.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var suffix = $" (conflict – {Clean(computer)} {day})";

        // Within the server's limit, with room for " 2" when that name is taken too.
        var room = MaxConflictNameLength - suffix.Length - extension.Length;
        if (stem.Length > room)
        {
            stem = stem[..Math.Max(1, room)].TrimEnd();
        }

        return Clean(stem + suffix) + extension;
    }

    /// <summary>Longest conflict name (the server takes 255 characters).</summary>
    public const int MaxConflictNameLength = 240;

    /// <summary>Files never synced: temporary and system files, and the app's own.</summary>
    public static bool IsIgnored(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        return fileName.StartsWith("~$", StringComparison.Ordinal)
            || fileName.StartsWith('.')
            || fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
            || fileName.EndsWith(".part", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("Thumbs.db", StringComparison.OrdinalIgnoreCase)
            || fileName.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);
    }
}
