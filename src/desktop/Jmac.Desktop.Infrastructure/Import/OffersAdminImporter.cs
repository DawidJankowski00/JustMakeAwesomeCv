using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Import;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.SharedKernel;
using Jmac.SharedKernel.Files;
using Refit;

namespace Jmac.Desktop.Infrastructure.Import;

/// <summary>
/// Imports the old app (Offers_administrator). Every offer folder becomes an offer (with the same ID on every run, so
/// a second run only fills in what is missing), its files go to the offer's folders (the CV folder for CVs, "Other"
/// for the rest), its CVMaker JSON files become CVs linked to the offer, and the old main CV PDFs are copied into the
/// working folder. The old folders are only read, never changed; links (junctions) in them are not followed.
/// </summary>
internal sealed class OffersAdminImporter(
    IAuthService auth,
    IUserClient users,
    IOfferClient offers,
    IFilesApi filesApi,
    FilesClient files,
    ICvApi cvs,
    SettingsService settings) : IOldOffersImporter
{
    /// <summary>The folder in the working folder that gets the old main CVs (not synced: it is not under "Offers").</summary>
    public const string MainCvsDirectory = "Old main CVs";

    /// <summary>A CVMaker file bigger than this is not a CV.</summary>
    private const long MaxCvJsonBytes = 5 * 1024 * 1024;

    /// <summary>An info.txt bigger than this is read only up to it (the description takes 60,000 characters anyway).</summary>
    private const int MaxInfoBytes = 1024 * 1024;

    /// <summary>Never follows links out of the chosen folders; a subfolder that cannot be read is skipped.</summary>
    private static readonly EnumerationOptions Within = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true };

    private static readonly EnumerationOptions WithinRecursive = new() { AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = true, RecurseSubdirectories = true };

    private static readonly Encoding StrictUtf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <summary>The account the user ID below belongs to (the page lives as long as the app, across sign-ins).</summary>
    private (string Account, Guid UserId)? _user;

    static OffersAdminImporter() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    /// <summary>Reads the folders on a background thread (a big folder never blocks the window).</summary>
    public Task<ImportScan> ScanAsync(string offersFolder, string? mainCvsFolder, CancellationToken cancellationToken) =>
        Task.Run(() => Scan(offersFolder, mainCvsFolder, cancellationToken), cancellationToken);

    public async Task<ImportResult> ImportAsync(ImportCandidate candidate, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(candidate);
        var old = candidate.Offer;
        var offerId = OldOffers.ImportId(await UserIdAsync(cancellationToken), old.FolderName);
        ImportOutcome outcome;
        try
        {
            await offers.CreateAsync(
                new NewOffer(old.Url, old.Title, old.Company, old.Location, old.WorkMode, old.Description, old.Stage, offerId, old.AppliedAt),
                Guid.CreateVersion7(),
                cancellationToken);
            outcome = ImportOutcome.Imported;
        }
        catch (ApiRejectedException refused) when (refused.Code == Core.Sync.OfferSync.OfferIdTaken)
        {
            outcome = ImportOutcome.AlreadyImported;
        }
        catch (DuplicateOfferException duplicate) when (duplicate.ExistingOfferId == offerId)
        {
            outcome = ImportOutcome.AlreadyImported;
        }
        catch (DuplicateOfferException)
        {
            return new ImportResult(old.FolderName, ImportOutcome.Duplicate, 0, 0, []);
        }
        catch (ApiRejectedException refused)
        {
            return new ImportResult(old.FolderName, ImportOutcome.Refused, 0, 0, [refused.Code ?? "refused"]);
        }

        var problems = new List<string>();
        try
        {
            var filesAdded = await ImportFilesAsync(candidate, offerId, problems, cancellationToken);
            var cvsAdded = await ImportCvsAsync(candidate, offerId, problems, cancellationToken);
            return new ImportResult(old.FolderName, outcome, filesAdded, cvsAdded, problems);
        }
        catch (ApiRejectedException refused) when (refused.InnerException is ApiException { StatusCode: HttpStatusCode.NotFound })
        {
            // Imported before, then deleted in the new app: it stays deleted.
            return new ImportResult(old.FolderName, ImportOutcome.DeletedInApp, 0, 0, []);
        }
    }

    public async Task<int> CopyMainCvsAsync(string mainCvsFolder, CancellationToken cancellationToken)
    {
        var target = Path.Combine(await settings.GetWorkingFolderAsync(cancellationToken), MainCvsDirectory);
        var copied = 0;
        foreach (var source in Directory.EnumerateFiles(mainCvsFolder, "*.pdf", WithinRecursive))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var destination = Path.Combine(target, Path.GetRelativePath(mainCvsFolder, source));
            var from = new FileInfo(source);
            var to = new FileInfo(destination);

            // A copy made before has the source's size and time; anything else is copied again.
            if (to.Exists && to.Length == from.Length && to.LastWriteTimeUtc == from.LastWriteTimeUtc)
            {
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            File.Copy(source, destination, overwrite: true);
            File.SetLastWriteTimeUtc(destination, from.LastWriteTimeUtc);
            copied++;
        }

        return copied;
    }

    /// <summary>The user's ID for the account signed in now (read again after another sign-in).</summary>
    private async Task<Guid> UserIdAsync(CancellationToken cancellationToken)
    {
        var account = auth.Current is { } current ? LocalAccountData.Key(current) : string.Empty;
        if (_user is { } known && known.Account == account)
        {
            return known.UserId;
        }

        var id = (await users.GetCurrentUserAsync(cancellationToken)).Id;
        _user = (account, id);
        return id;
    }

    private static ImportScan Scan(string offersFolder, string? mainCvsFolder, CancellationToken cancellationToken)
    {
        var candidates = new List<ImportCandidate>();
        var unreadable = new List<string>();
        foreach (var directory in Directory.EnumerateDirectories(offersFolder, "*", Within).Order(StringComparer.OrdinalIgnoreCase))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var name = Path.GetFileName(directory);
            if (name.StartsWith('.') || (mainCvsFolder is not null && Same(directory, mainCvsFolder)))
            {
                continue;
            }

            try
            {
                candidates.Add(Read(directory));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                unreadable.Add(name);
            }
        }

        var mainCvs = mainCvsFolder is null
            ? []
            : Directory.EnumerateFiles(mainCvsFolder, "*.pdf", WithinRecursive)
                .Select(path => Path.GetRelativePath(mainCvsFolder, path))
                .Order(StringComparer.OrdinalIgnoreCase)
                .ToList();
        return new ImportScan(candidates, mainCvs, unreadable);
    }

    /// <summary>Uploads the files the offer does not have yet (the same name and content counts as there).</summary>
    private async Task<int> ImportFilesAsync(ImportCandidate candidate, Guid offerId, List<string> problems, CancellationToken cancellationToken)
    {
        if (candidate.Files.Count == 0)
        {
            return 0;
        }

        var folders = (await FilesClient.CallAsync(() => filesApi.GetOfferFoldersAsync(offerId, cancellationToken), cancellationToken)).Folders;
        var existing = await FilesClient.CallAsync(() => filesApi.ListFilesAsync(offerId, cancellationToken), cancellationToken);
        var cvFolder = folders.FirstOrDefault(f => f.Kind == FolderKind.Cv) ?? (folders.Count > 0 ? folders[0] : null);
        var otherFolder = folders.FirstOrDefault(f => f.Kind == FolderKind.Other) ?? cvFolder;
        if (cvFolder is null || otherFolder is null)
        {
            problems.Add("import.problem.noFolders");
            return 0;
        }

        var added = 0;
        foreach (var name in candidate.Files)
        {
            var path = Path.Combine(candidate.Folder, name);
            string sha;
            try
            {
                await using var stream = File.OpenRead(path);
                sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, cancellationToken));
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                problems.Add(name);
                continue;
            }

            if (existing.Any(f => string.Equals(f.FileName, name, StringComparison.OrdinalIgnoreCase) && string.Equals(f.Sha256, sha, StringComparison.OrdinalIgnoreCase)))
            {
                continue;
            }

            var folder = IsCv(name) ? cvFolder : otherFolder;
            try
            {
                await files.UploadAsync(offerId, folder.Id, path, name, sha, cancellationToken);
                added++;
            }
            catch (ApiRejectedException refused) when (refused.InnerException is not ApiException { StatusCode: HttpStatusCode.NotFound })
            {
                problems.Add(name);
            }
        }

        return added;
    }

    /// <summary>Saves the CVMaker files as CVs linked to the offer, unless a CV of that name is linked already.</summary>
    private async Task<int> ImportCvsAsync(ImportCandidate candidate, Guid offerId, List<string> problems, CancellationToken cancellationToken)
    {
        if (candidate.Cvs.Count == 0)
        {
            return 0;
        }

        var linked = (await FilesClient.CallAsync(() => cvs.GetCvsAsync(cancellationToken), cancellationToken))
            .Where(cv => cv.SourceOfferId == offerId)
            .Select(cv => cv.Name)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var added = 0;
        foreach (var file in candidate.Cvs)
        {
            var name = CvName(file);
            if (linked.Contains(name))
            {
                continue;
            }

            try
            {
                using var json = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(candidate.Folder, file), cancellationToken));

                // The same request on a retry: the key comes from the offer and the name.
                var key = DeterministicGuid.Create(offerId, $"cv:{name.ToUpperInvariant()}").ToString("D", CultureInfo.InvariantCulture);
                await FilesClient.CallAsync(() => cvs.CreateAsync(new CreateCvDto(name, json.RootElement.Clone(), offerId), key, cancellationToken), cancellationToken);
                linked.Add(name);
                added++;
            }
            catch (Exception failure) when (failure is JsonException or IOException or UnauthorizedAccessException or ApiRejectedException)
            {
                problems.Add(file);
            }
        }

        return added;
    }

    private static ImportCandidate Read(string directory)
    {
        var info = Path.Combine(directory, OldOffers.InfoFileName);
        var text = File.Exists(info) ? ReadText(info) : null;
        var created = Directory.GetCreationTimeUtc(directory);
        var written = Directory.GetLastWriteTimeUtc(directory);
        var time = new DateTimeOffset(created < written ? created : written, TimeSpan.Zero);
        var offer = OldOffers.Read(Path.GetFileName(directory), text, time);

        var uploads = new List<string>();
        var cvFiles = new List<string>();
        var skipped = new List<string>();
        foreach (var file in new DirectoryInfo(directory).EnumerateFiles("*", Within).OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase))
        {
            if (file.Name.Equals(OldOffers.InfoFileName, StringComparison.OrdinalIgnoreCase) || OfferFolderNames.IsIgnored(file.Name))
            {
                continue;
            }

            if (file.Extension.Equals(".json", StringComparison.OrdinalIgnoreCase) && IsCvMaker(file))
            {
                cvFiles.Add(file.Name);
            }
            else if (file.Length is > 0 and <= FileRules.MaxSizeBytes && FileRules.IsAllowedFileName(file.Name) && !OfferFolderNames.IsReserved(file.Name))
            {
                uploads.Add(file.Name);
            }
            else
            {
                skipped.Add(file.Name);
            }
        }

        return new ImportCandidate(directory, offer, uploads, cvFiles, skipped);
    }

    /// <summary>
    /// The text of an info.txt: UTF-8 (with or without BOM), or Windows-1250 for files saved by an older Polish editor;
    /// at most <see cref="MaxInfoBytes"/>.
    /// </summary>
    internal static string ReadText(string path)
    {
        byte[] bytes;
        using (var stream = File.OpenRead(path))
        {
            bytes = new byte[Math.Min(stream.Length, MaxInfoBytes)];
            stream.ReadExactly(bytes);
        }

        var start = bytes.AsSpan().StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]) ? 3 : 0;
        try
        {
            return StrictUtf8.GetString(bytes, start, bytes.Length - start);
        }
        catch (DecoderFallbackException)
        {
            return Encoding.GetEncoding(1250).GetString(bytes);
        }
    }

    /// <summary>A CVMaker document: a JSON object whose "personal" section is an object.</summary>
    private static bool IsCvMaker(FileInfo file)
    {
        if (file.Length is 0 or > MaxCvJsonBytes)
        {
            return false;
        }

        try
        {
            using var json = JsonDocument.Parse(File.ReadAllText(file.FullName));
            return json.RootElement.ValueKind == JsonValueKind.Object
                && json.RootElement.TryGetProperty("personal", out var personal) && personal.ValueKind == JsonValueKind.Object;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    private static bool IsCv(string name) =>
        (name.Contains("cv", StringComparison.OrdinalIgnoreCase) || name.Contains("resume", StringComparison.OrdinalIgnoreCase))
        && (name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) || name.EndsWith(".docx", StringComparison.OrdinalIgnoreCase));

    private static string CvName(string file)
    {
        var name = Path.GetFileNameWithoutExtension(file).Trim();
        return name.Length <= 200 ? name : name[..200];
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.TrimEndingDirectorySeparator(Path.GetFullPath(a)), Path.TrimEndingDirectorySeparator(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);
}
