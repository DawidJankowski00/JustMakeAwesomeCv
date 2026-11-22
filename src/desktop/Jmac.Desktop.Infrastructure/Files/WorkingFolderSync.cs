using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Settings;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.Local;
using Jmac.SharedKernel.Files;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Desktop.Infrastructure.Files;

/// <summary>The link between an offer's folder and the offer, kept inside the folder (survives a manual rename).</summary>
public sealed record OfferMarker(Guid OfferId);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OfferMarker))]
internal sealed partial class MarkerJsonContext : JsonSerializerContext;

/// <summary>
/// The offer files in the working folder (<c>Offers/&lt;date company - title&gt;/&lt;folder&gt;/</c>), kept in step
/// with the server by comparing three things at every sync: the files on disk, the server's files (from the
/// change feed) and what both agreed on last time (<see cref="LocalSyncedFile"/>). So changes made while the
/// app was closed count too, a file watcher only has to start a sync, and nothing depends on events.
/// <list type="bullet">
/// <item>A file added or changed here is uploaded (a changed file replaces the old one: content on the server
/// never changes); one already on the server with the same name and content (an upload whose answer was lost)
/// is only linked.</item>
/// <item>A file added elsewhere is downloaded; one deleted elsewhere goes to the recycle bin; one deleted here
/// is deleted on the server (soft delete), unless its whole folder is missing: then the folder is made again
/// and filled, so a renamed or moved folder never deletes everything.</item>
/// <item>A file changed here and elsewhere: both versions are kept, the one from here as
/// "name (conflict – computer date).ext".</item>
/// <item>New directories in an offer's folder become custom folders; folders renamed or deleted elsewhere are
/// renamed or recycled here. Folders kept only on this computer are left alone.</item>
/// </list>
/// Offers created here wait until the server has them (their folders come from the server).
/// </summary>
internal sealed class WorkingFolderSync(
    IDbContextFactory<LocalDbContext> contexts,
    IOfferStore offers,
    IPendingChanges queue,
    SettingsService settings,
    ISettingsStore store,
    FilesClient api,
    IRecycleBin recycleBin,
    TimeProvider time,
    DesktopOptions options) : IFileSync, IOfferFiles
{
    public const string OffersDirectory = "Offers";
    public const string MarkerFileName = ".jmac.json";

    /// <summary>The working folder the agreed state belongs to; another folder starts from nothing (downloads, never deletes).</summary>
    public const string SyncedFolderKey = "files.syncedFolder";

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    public async Task ApplyAsync(IReadOnlyList<RemoteFolder> folders, IReadOnlyList<RemoteFile> files, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folders);
        ArgumentNullException.ThrowIfNull(files);
        if (folders.Count == 0 && files.Count == 0)
        {
            return;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        foreach (var change in folders)
        {
            var local = await db.Folders.FindAsync([change.Id], cancellationToken);
            if (change.Folder is not { } folder)
            {
                if (local is not null)
                {
                    local.Deleted = true;
                }

                continue;
            }

            if (local is null)
            {
                local = new LocalFolder { Id = folder.Id, Name = folder.Name };
                db.Folders.Add(local);
            }

            local.OfferId = folder.OfferId;
            local.ParentId = folder.ParentId;
            local.Name = folder.Name;
            local.Kind = folder.Kind;
            local.SortOrder = folder.SortOrder;
            local.Deleted = false;
        }

        foreach (var change in files)
        {
            var local = await db.RemoteFiles.FindAsync([change.Id], cancellationToken);
            if (change.File is not { } file)
            {
                if (local is not null)
                {
                    db.RemoteFiles.Remove(local);
                }

                continue;
            }

            if (local is null)
            {
                local = new LocalRemoteFile { Id = file.Id, FileName = file.FileName, Sha256 = file.Sha256 };
                db.RemoteFiles.Add(local);
            }

            Copy(file, local);
        }

        await db.SaveChangesAsync(cancellationToken);
    }

    public async Task ClearAsync(CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Folders.ExecuteDeleteAsync(cancellationToken);
        await db.RemoteFiles.ExecuteDeleteAsync(cancellationToken);
        await db.SyncedFiles.ExecuteDeleteAsync(cancellationToken);
        await db.OfferDirectories.ExecuteDeleteAsync(cancellationToken);
        await db.RefusedFiles.ExecuteDeleteAsync(cancellationToken);
        await store.SetAsync(SyncedFolderKey, null, cancellationToken);
    }

    public async Task<IReadOnlyList<FileProblem>> SyncAsync(CancellationToken cancellationToken)
    {
        var root = await settings.GetWorkingFolderAsync(cancellationToken);
        var offersRoot = Path.Combine(root, OffersDirectory);
        Directory.CreateDirectory(offersRoot);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);

        if (await store.GetAsync(SyncedFolderKey, cancellationToken) != root)
        {
            // Another working folder: what was agreed belongs to the old one.
            await db.SyncedFiles.ExecuteDeleteAsync(cancellationToken);
            await db.OfferDirectories.ExecuteDeleteAsync(cancellationToken);
            await db.RefusedFiles.ExecuteDeleteAsync(cancellationToken);
            await store.SetAsync(SyncedFolderKey, root, cancellationToken);
        }

        var problems = new List<FileProblem>();
        var known = (await offers.GetOffersAsync(cancellationToken)).ToDictionary(o => o.Id);
        var waiting = (await queue.GetAsync(cancellationToken))
            .Where(c => c.Kind == PendingKind.CreateOffer).Select(c => c.OfferId).ToHashSet();
        var markers = ReadMarkers(offersRoot);

        // Offers deleted elsewhere: their folders go to the recycle bin.
        foreach (var gone in await db.OfferDirectories.Where(d => !known.Keys.Contains(d.OfferId)).ToListAsync(cancellationToken))
        {
            var path = markers.GetValueOrDefault(gone.OfferId) ?? Path.Combine(offersRoot, gone.Name);
            if (Directory.Exists(path))
            {
                recycleBin.RecycleDirectory(path);
            }

            db.OfferDirectories.Remove(gone);
            await db.SyncedFiles.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.RemoteFiles.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.Folders.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.SaveChangesAsync(cancellationToken);
        }

        var withFolders = await db.Folders.Select(f => f.OfferId).Distinct().ToListAsync(cancellationToken);
        foreach (var offerId in withFolders.Where(id => known.ContainsKey(id) && !waiting.Contains(id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            var offerDirectory = await OfferDirectoryAsync(db, known[offerId], offersRoot, markers, cancellationToken);
            await SyncOfferAsync(db, offerId, offerDirectory, problems, cancellationToken);
        }

        return problems;
    }

    public async Task<OfferFilesView> GetAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var root = await settings.GetWorkingFolderAsync(cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var directory = await db.OfferDirectories.AsNoTracking().FirstOrDefaultAsync(d => d.OfferId == offerId, cancellationToken);
        var offerPath = directory is null ? null : Path.Combine(root, OffersDirectory, directory.Name);
        if (offerPath is null || !Directory.Exists(offerPath))
        {
            return OfferFilesView.None;
        }

        var folders = await db.Folders.AsNoTracking()
            .Where(f => f.OfferId == offerId && !f.Deleted && f.ParentId == null && f.DirectoryName != null)
            .OrderBy(f => f.SortOrder).ThenBy(f => f.Name)
            .ToListAsync(cancellationToken);
        var synced = (await db.SyncedFiles.AsNoTracking().Where(f => f.OfferId == offerId).ToListAsync(cancellationToken))
            .ToDictionary(f => f.RelativePath, Names);
        var refused = (await db.RefusedFiles.AsNoTracking().Where(f => f.OfferId == offerId).ToListAsync(cancellationToken))
            .ToDictionary(f => f.RelativePath, Names);

        var entries = new List<FolderEntry>();
        foreach (var folder in folders)
        {
            var folderPath = Path.Combine(offerPath, folder.DirectoryName!);
            var files = !Directory.Exists(folderPath)
                ? []
                : new DirectoryInfo(folderPath).EnumerateFiles()
                    .Where(f => !OfferFolderNames.IsIgnored(f.Name))
                    .OrderBy(f => f.Name, Names)
                    .Select(f => new FileEntry(f.Name, f.FullName, State(folder, f, Relative(folder.DirectoryName!, f.Name), synced, refused)))
                    .ToList();
            entries.Add(new FolderEntry(folder.Id, folder.Name, folderPath, folder.LocalOnly, files));
        }

        return new OfferFilesView(offerPath, entries);
    }

    public async Task SetLocalOnlyAsync(Guid folderId, bool localOnly, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        await db.Folders.Where(f => f.Id == folderId).ExecuteUpdateAsync(set => set.SetProperty(f => f.LocalOnly, localOnly), cancellationToken);
    }

    private static FileState State(LocalFolder folder, FileInfo file, string relative, Dictionary<string, LocalSyncedFile> synced, Dictionary<string, LocalRefusedFile> refused)
    {
        if (folder.LocalOnly)
        {
            return FileState.LocalOnly;
        }

        if (!Uploadable(file))
        {
            return FileState.NotSupported;
        }

        if (synced.TryGetValue(relative, out var agreed) && agreed.SizeBytes == file.Length && agreed.ModifiedTicks == file.LastWriteTimeUtc.Ticks)
        {
            return FileState.Synced;
        }

        return refused.ContainsKey(relative) ? FileState.Refused : FileState.Waiting;
    }

    /// <summary>The offer's folder: found by its marker (also after a manual rename), or made with a new name.</summary>
    private static async Task<string> OfferDirectoryAsync(
        LocalDbContext db, OfferSummary offer, string offersRoot, Dictionary<Guid, string> markers, CancellationToken cancellationToken)
    {
        var row = await db.OfferDirectories.FindAsync([offer.Id], cancellationToken);
        var path = markers.GetValueOrDefault(offer.Id);
        if (path is null && row is not null && Directory.Exists(Path.Combine(offersRoot, row.Name)))
        {
            path = Path.Combine(offersRoot, row.Name);
        }

        if (path is null)
        {
            var name = OfferFolderNames.For(offer);
            path = Path.Combine(offersRoot, name);
            var n = 2;
            while (Directory.Exists(path))
            {
                path = Path.Combine(offersRoot, $"{name} ({n++})");
            }

            Directory.CreateDirectory(path);
        }

        var marker = Path.Combine(path, MarkerFileName);
        if (!File.Exists(marker))
        {
            await File.WriteAllTextAsync(marker, JsonSerializer.Serialize(new OfferMarker(offer.Id), MarkerJsonContext.Default.OfferMarker), cancellationToken);
            File.SetAttributes(marker, File.GetAttributes(marker) | FileAttributes.Hidden);
        }

        if (row is null)
        {
            db.OfferDirectories.Add(new LocalOfferDirectory { OfferId = offer.Id, Name = Path.GetFileName(path) });
        }
        else
        {
            row.Name = Path.GetFileName(path);
        }

        await db.SaveChangesAsync(cancellationToken);
        return path;
    }

    private static Dictionary<Guid, string> ReadMarkers(string offersRoot)
    {
        var markers = new Dictionary<Guid, string>();
        foreach (var directory in Directory.EnumerateDirectories(offersRoot))
        {
            var marker = Path.Combine(directory, MarkerFileName);
            if (!File.Exists(marker))
            {
                continue;
            }

            try
            {
                if (JsonSerializer.Deserialize(File.ReadAllText(marker), MarkerJsonContext.Default.OfferMarker) is { } read)
                {
                    markers.TryAdd(read.OfferId, directory);
                }
            }
            catch (Exception failure) when (failure is JsonException or IOException)
            {
                // Not ours, or being written: ignored.
            }
        }

        return markers;
    }

    private async Task SyncOfferAsync(LocalDbContext db, Guid offerId, string offerDirectory, List<FileProblem> problems, CancellationToken cancellationToken)
    {
        var folders = await db.Folders.Where(f => f.OfferId == offerId && f.ParentId == null).ToListAsync(cancellationToken);
        var synced = await db.SyncedFiles.Where(f => f.OfferId == offerId).ToListAsync(cancellationToken);

        // Folders deleted elsewhere: their directory goes to the recycle bin, unless it has files never synced
        // (then it stays and becomes a custom folder again: nothing of the user's is lost).
        foreach (var folder in folders.Where(f => f.Deleted).ToList())
        {
            if (folder.DirectoryName is { } name && Directory.Exists(Path.Combine(offerDirectory, name)))
            {
                var path = Path.Combine(offerDirectory, name);
                var unsynced = Directory.EnumerateFiles(path)
                    .Any(f => !OfferFolderNames.IsIgnored(Path.GetFileName(f)) && !synced.Any(s => Names.Equals(s.RelativePath, Relative(name, Path.GetFileName(f)))));
                if (!unsynced)
                {
                    recycleBin.RecycleDirectory(path);
                }
            }

            db.Folders.Remove(folder);
            folders.Remove(folder);
        }

        // Folders whose directory is missing (renamed or moved in Explorer / Finder): made again below and filled
        // from the server; their files are never taken as deleted here.
        var missing = folders
            .Where(f => f.DirectoryName is null || !Directory.Exists(Path.Combine(offerDirectory, f.DirectoryName)))
            .Select(f => f.Id)
            .ToHashSet();

        // Folders on disk, renamed when renamed elsewhere.
        foreach (var folder in folders)
        {
            var wanted = OfferFolderNames.Clean(folder.Name);
            if (folder.DirectoryName is { } old && !Names.Equals(old, wanted)
                && Directory.Exists(Path.Combine(offerDirectory, old)) && !Directory.Exists(Path.Combine(offerDirectory, wanted)))
            {
                Directory.Move(Path.Combine(offerDirectory, old), Path.Combine(offerDirectory, wanted));
                foreach (var file in synced.Where(s => s.RelativePath.StartsWith(old + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    file.RelativePath = wanted + file.RelativePath[old.Length..];
                }
            }

            folder.DirectoryName = wanted;
            Directory.CreateDirectory(Path.Combine(offerDirectory, wanted));
        }

        await db.SaveChangesAsync(cancellationToken);

        // New directories become custom folders.
        foreach (var directory in Directory.EnumerateDirectories(offerDirectory))
        {
            var name = Path.GetFileName(directory);
            if (name.StartsWith('.') || folders.Any(f => Names.Equals(f.DirectoryName, name)) || !FileRules.IsAllowedFolderName(name))
            {
                continue;
            }

            var created = await api.CreateFolderAsync(offerId, name, cancellationToken);
            var folder = await db.Folders.FindAsync([created.Id], cancellationToken);
            if (folder is null)
            {
                folder = new LocalFolder { Id = created.Id, OfferId = offerId, Name = created.Name, Kind = created.Kind, SortOrder = created.SortOrder };
                db.Folders.Add(folder);
            }

            folder.DirectoryName = name;
            folders.Add(folder);
            await db.SaveChangesAsync(cancellationToken);
        }

        await SyncFilesAsync(db, offerId, offerDirectory, folders.Where(f => !f.LocalOnly).ToList(), missing, problems, cancellationToken);
    }

    private async Task SyncFilesAsync(
        LocalDbContext db, Guid offerId, string offerDirectory, List<LocalFolder> folders, HashSet<Guid> missing, List<FileProblem> problems,
        CancellationToken cancellationToken)
    {
        var byId = folders.ToDictionary(f => f.Id);
        var byDirectory = folders.ToDictionary(f => f.DirectoryName!, Names);
        var remote = await db.RemoteFiles.Where(f => f.OfferId == offerId).ToListAsync(cancellationToken);
        var remoteById = remote.ToDictionary(f => f.Id);
        var synced = await db.SyncedFiles.Where(f => f.OfferId == offerId).ToListAsync(cancellationToken);
        var refused = await db.RefusedFiles.Where(f => f.OfferId == offerId).ToListAsync(cancellationToken);

        // Files on disk in the folders that are synced.
        var disk = new Dictionary<string, FileInfo>(Names);
        foreach (var directory in folders.Select(folder => folder.DirectoryName!))
        {
            foreach (var file in new DirectoryInfo(Path.Combine(offerDirectory, directory)).EnumerateFiles().Where(f => !OfferFolderNames.IsIgnored(f.Name)))
            {
                disk[Relative(directory, file.Name)] = file;
            }
        }

        string? Expected(LocalRemoteFile file) => byId.TryGetValue(file.FolderId, out var folder) ? Relative(folder.DirectoryName!, file.FileName) : null;
        string Full(string relative) => Path.Combine(offerDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
        var handled = new HashSet<string>(Names);
        var linked = new HashSet<Guid>();

        // 1. What both agreed on last time.
        foreach (var agreed in synced.ToList())
        {
            if (!byDirectory.ContainsKey(Folder(agreed.RelativePath)))
            {
                // A folder kept only here now: nothing is sent, deleted or downloaded for it.
                linked.Add(agreed.RemoteId);
                continue;
            }

            var server = remoteById.GetValueOrDefault(agreed.RemoteId);
            disk.TryGetValue(agreed.RelativePath, out var local);
            string? localSha = null;
            if (local is not null)
            {
                localSha = Unchanged(agreed, local) ? agreed.Sha256 : Hash(local);
            }

            if (local is not null && localSha is null)
            {
                // Being written by another app: next time.
                handled.Add(agreed.RelativePath);
                linked.Add(agreed.RemoteId);
                continue;
            }

            var changedHere = local is not null && localSha != agreed.Sha256;

            // Renamed or moved elsewhere (and not changed here): moved here too.
            if (server is not null && local is not null && !changedHere
                && Expected(server) is { } expected && !Names.Equals(expected, agreed.RelativePath) && !disk.ContainsKey(expected))
            {
                File.Move(local.FullName, Full(expected));
                disk.Remove(agreed.RelativePath);
                local = new FileInfo(Full(expected));
                disk[expected] = local;
                agreed.RelativePath = expected;
            }

            if (local is null)
            {
                // Deleted here: deleted on the server too, unless the whole folder was missing (made again above).
                if (server is not null && !missing.Contains(byDirectory[Folder(agreed.RelativePath)].Id))
                {
                    await api.DeleteAsync(server.Id, cancellationToken);
                    db.RemoteFiles.Remove(server);
                    remote.Remove(server);
                }

                db.SyncedFiles.Remove(agreed);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            if (!changedHere)
            {
                if (server is not null)
                {
                    handled.Add(agreed.RelativePath);
                    linked.Add(server.Id);
                    continue;
                }

                // Deleted (or replaced) elsewhere.
                recycleBin.RecycleFile(local.FullName);
                disk.Remove(agreed.RelativePath);
                db.SyncedFiles.Remove(agreed);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Changed here. Already on the server (an upload whose answer was lost)?
            var path = agreed.RelativePath;
            var same = remote.FirstOrDefault(r => r.Id != agreed.RemoteId && Names.Equals(Expected(r), path) && r.Sha256 == localSha);
            db.SyncedFiles.Remove(agreed);
            if (same is not null)
            {
                Agree(db, offerId, same, path, local);
                linked.Add(same.Id);
                handled.Add(path);
                if (server is not null)
                {
                    await DeleteRemoteAsync(db, remote, server, cancellationToken);
                }

                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            // Replaced elsewhere too: both versions are kept, the one from here under a new name.
            var newer = remote.FirstOrDefault(r => r.Id != agreed.RemoteId && Names.Equals(Expected(r), path) && !synced.Any(s => s.RemoteId == r.Id));
            if (server is null && newer is not null)
            {
                path = MoveToConflictName(local, offerDirectory, path, disk);
                problems.Add(new FileProblem(FileProblemKind.Conflict, offerId, local.Name));
                local = new FileInfo(Full(path));
            }

            handled.Add(path);
            if (await UploadAsync(db, offerId, byDirectory[Folder(path)], path, local, localSha!, refused, problems, cancellationToken) is { } uploaded)
            {
                remote.Add(uploaded);
                linked.Add(uploaded.Id);
                if (server is not null)
                {
                    await DeleteRemoteAsync(db, remote, server, cancellationToken);
                }
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        // 2. Files on disk the server does not know yet.
        foreach (var (path, local) in disk.ToList())
        {
            if (handled.Contains(path) || !Uploadable(local))
            {
                continue;
            }

            var sha = Hash(local);
            if (sha is null || refused.Any(r => Names.Equals(r.RelativePath, path) && r.Sha256 == sha))
            {
                continue;
            }

            var match = remote.FirstOrDefault(r => !linked.Contains(r.Id) && Names.Equals(Expected(r), path));
            if (match is not null && match.Sha256 == sha)
            {
                // The same file on both sides (e.g. the local copy was forgotten, or an answer was lost).
                Agree(db, offerId, match, path, local);
                linked.Add(match.Id);
                handled.Add(path);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            var target = path;
            var file = local;
            if (match is not null)
            {
                target = MoveToConflictName(local, offerDirectory, path, disk);
                problems.Add(new FileProblem(FileProblemKind.Conflict, offerId, local.Name));
                file = new FileInfo(Full(target));
            }

            handled.Add(target);
            if (await UploadAsync(db, offerId, byDirectory[Folder(target)], target, file, sha, refused, problems, cancellationToken) is { } uploaded)
            {
                remote.Add(uploaded);
                linked.Add(uploaded.Id);
            }

            await db.SaveChangesAsync(cancellationToken);
        }

        // 3. Files of the server not here yet.
        foreach (var file in remote.Where(r => !linked.Contains(r.Id)).ToList())
        {
            if (Expected(file) is not { } path)
            {
                continue;
            }

            if (disk.TryGetValue(path, out var occupied))
            {
                // A file of the same name that is not this one: kept under a new name.
                MoveToConflictName(occupied, offerDirectory, path, disk);
                problems.Add(new FileProblem(FileProblemKind.Conflict, offerId, occupied.Name));
            }

            try
            {
                await api.DownloadAsync(new OfferFile(file.Id, offerId, file.FolderId, file.FileName, file.SizeBytes, file.Sha256), Full(path), cancellationToken);
            }
            catch (OfferNotFoundException)
            {
                db.RemoteFiles.Remove(file);
                await db.SaveChangesAsync(cancellationToken);
                continue;
            }

            var downloaded = new FileInfo(Full(path));
            disk[path] = downloaded;
            Agree(db, offerId, file, path, downloaded);
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    /// <summary>Uploads a file; a refusal is reported once and not sent again until the content changes.</summary>
    private async Task<LocalRemoteFile?> UploadAsync(
        LocalDbContext db, Guid offerId, LocalFolder folder, string path, FileInfo local, string sha, List<LocalRefusedFile> refused,
        List<FileProblem> problems, CancellationToken cancellationToken)
    {
        OfferFile uploaded;
        try
        {
            uploaded = await api.UploadAsync(offerId, folder.Id, local.FullName, local.Name, sha, cancellationToken);
        }
        catch (ApiRejectedException)
        {
            problems.Add(new FileProblem(FileProblemKind.Refused, offerId, local.Name));
            var earlier = refused.FirstOrDefault(r => Names.Equals(r.RelativePath, path));
            if (earlier is not null)
            {
                db.RefusedFiles.Remove(earlier);
                refused.Remove(earlier);
            }

            var entry = new LocalRefusedFile { OfferId = offerId, RelativePath = path, Sha256 = sha };
            db.RefusedFiles.Add(entry);
            refused.Add(entry);
            return null;
        }

        var row = await db.RemoteFiles.FindAsync([uploaded.Id], cancellationToken);
        if (row is null)
        {
            row = new LocalRemoteFile { Id = uploaded.Id, FileName = uploaded.FileName, Sha256 = uploaded.Sha256 };
            db.RemoteFiles.Add(row);
        }

        Copy(uploaded, row);
        Agree(db, offerId, row, path, local);
        return row;
    }

    private async Task DeleteRemoteAsync(LocalDbContext db, List<LocalRemoteFile> remote, LocalRemoteFile file, CancellationToken cancellationToken)
    {
        await api.DeleteAsync(file.Id, cancellationToken);
        db.RemoteFiles.Remove(file);
        remote.Remove(file);
    }

    private static void Agree(LocalDbContext db, Guid offerId, LocalRemoteFile file, string path, FileInfo local)
    {
        local.Refresh();
        db.SyncedFiles.Add(new LocalSyncedFile
        {
            RemoteId = file.Id,
            OfferId = offerId,
            RelativePath = path,
            Sha256 = file.Sha256,
            SizeBytes = local.Length,
            ModifiedTicks = local.LastWriteTimeUtc.Ticks,
        });
    }

    private string MoveToConflictName(FileInfo file, string offerDirectory, string path, Dictionary<string, FileInfo> disk)
    {
        var folder = Folder(path);
        var name = OfferFolderNames.Conflict(file.Name, options.ComputerName, time.GetUtcNow());
        var target = Relative(folder, name);
        var n = 2;
        while (disk.ContainsKey(target) || File.Exists(Path.Combine(offerDirectory, folder, Path.GetFileName(target))))
        {
            target = Relative(folder, $"{Path.GetFileNameWithoutExtension(name)} {n++}{Path.GetExtension(name)}");
        }

        var full = Path.Combine(offerDirectory, folder, Path.GetFileName(target));
        File.Move(file.FullName, full);
        disk.Remove(path);
        disk[target] = new FileInfo(full);
        return target;
    }

    private static void Copy(OfferFile file, LocalRemoteFile row)
    {
        row.OfferId = file.OfferId;
        row.FolderId = file.FolderId;
        row.FileName = file.FileName;
        row.SizeBytes = file.SizeBytes;
        row.Sha256 = file.Sha256;
    }

    private static bool Unchanged(LocalSyncedFile agreed, FileInfo local) =>
        agreed.SizeBytes == local.Length && agreed.ModifiedTicks == local.LastWriteTimeUtc.Ticks;

    /// <summary>A type, name and size the server takes.</summary>
    private static bool Uploadable(FileInfo file) =>
        file.Length is > 0 and <= FileRules.MaxSizeBytes && FileRules.IsAllowedFileName(file.Name);

    /// <summary>The SHA-256 of the content, or null when another app has the file open for writing.</summary>
    private static string? Hash(FileInfo file)
    {
        try
        {
            using var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read);
            return Convert.ToHexStringLower(SHA256.HashData(stream));
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static string Relative(string folder, string fileName) => $"{folder}/{fileName}";

    private static string Folder(string relative) => relative[..relative.IndexOf('/', StringComparison.Ordinal)];
}
