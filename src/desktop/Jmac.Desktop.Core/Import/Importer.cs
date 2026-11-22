namespace Jmac.Desktop.Core.Import;

/// <summary>An old offer folder ready to import: the offer, the files to upload and the CVMaker CVs in it.</summary>
/// <param name="Folder">The full path of the old folder.</param>
/// <param name="Offer">The offer read from it.</param>
/// <param name="Files">Files of an allowed type and size (sent to the offer's folders).</param>
/// <param name="Cvs">CVMaker JSON files (saved as CVs linked to the offer).</param>
/// <param name="Skipped">Files that are not imported (type or size the server does not take).</param>
public sealed record ImportCandidate(string Folder, OldOffer Offer, IReadOnlyList<string> Files, IReadOnlyList<string> Cvs, IReadOnlyList<string> Skipped);

/// <summary>What a folder of the old app has to import.</summary>
/// <param name="Offers">The offer folders.</param>
/// <param name="MainCvFiles">The old main CV PDFs (with the archive).</param>
/// <param name="Unreadable">Folders that could not be read (named in the preview, never fatal).</param>
public sealed record ImportScan(IReadOnlyList<ImportCandidate> Offers, IReadOnlyList<string> MainCvFiles, IReadOnlyList<string> Unreadable);

public enum ImportOutcome
{
    Imported,

    /// <summary>Imported before (the same folder): only what was missing was added.</summary>
    AlreadyImported,

    /// <summary>The same posting is already saved (added in the new app); nothing was imported for it.</summary>
    Duplicate,

    /// <summary>The server refused the offer (e.g. a field too long).</summary>
    Refused,

    /// <summary>Imported before and then deleted in the new app: it stays deleted.</summary>
    DeletedInApp,
}

/// <summary>The result of one folder: what was added and what went wrong (text keys and names).</summary>
public sealed record ImportResult(string FolderName, ImportOutcome Outcome, int FilesAdded, int CvsAdded, IReadOnlyList<string> Problems);

/// <summary>Imports the offers, files and main CVs of the old app (Offers_administrator).</summary>
/// <remarks>Needs the server: throws <see cref="Users.ApiUnavailableException"/> or <see cref="Users.SessionExpiredException"/>.</remarks>
public interface IOldOffersImporter
{
    /// <summary>Reads the old offer folders (and the main CV folder, when given) without changing anything.</summary>
    Task<ImportScan> ScanAsync(string offersFolder, string? mainCvsFolder, CancellationToken cancellationToken);

    /// <summary>Imports one folder; importing it again adds only what is missing.</summary>
    Task<ImportResult> ImportAsync(ImportCandidate candidate, CancellationToken cancellationToken);

    /// <summary>Copies the old main CV PDFs (with their archive) into the working folder, on this computer only.</summary>
    /// <returns>The number of files copied (files already there are not copied again).</returns>
    Task<int> CopyMainCvsAsync(string mainCvsFolder, CancellationToken cancellationToken);
}
