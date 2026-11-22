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

/// <summary>
/// Kept inside an offer's folder: the offer it belongs to (the link survives a manual rename) and its folders
/// kept only on this computer (the choice survives signing out and in again).
/// </summary>
public sealed record OfferMarker(Guid OfferId, IReadOnlyList<Guid>? LocalOnly = null);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(OfferMarker))]
internal sealed partial class MarkerJsonContext : JsonSerializerContext;

/// <summary>
/// The offer files in the working folder (<c>Offers/&lt;date company - title&gt;/&lt;folder&gt;/</c>), kept in step
/// with the server by comparing three things at every sync: the files on disk, the server's files (from the
/// change feed) and what both agreed on last time (<see cref="LocalSyncedFile"/>). So changes made while the
/// app was closed count too, a file watcher only has to start a sync, and nothing depends on events.
/// <list type="bullet">
/// <item>A file added or changed here is uploaded from a copy taken at once (a file saved again meanwhile is
/// sent by the next sync); a changed file replaces the old one (content on the server never changes); one
/// already on the server with the same name and content (an upload whose answer was lost) is only linked.</item>
/// <item>A file added elsewhere is downloaded; one deleted elsewhere goes to the recycle bin; one deleted here
/// is deleted on the server (soft delete), unless its whole folder is missing: then the folder is made again
/// and filled, so a renamed or moved folder never deletes everything.</item>
/// <item>A file changed here and elsewhere: both versions are kept, the one from here as
/// "name (conflict – computer date).ext". A changed file the server refuses stays as it is here.</item>
/// <item>New directories in an offer's folder become custom folders; folders renamed or deleted elsewhere are
/// renamed or recycled here (one with files changed or added here stays). Folders kept only on this computer
/// are left alone.</item>
/// <item>Names from the server are untrusted: a file or folder name that is not allowed, is reserved on
/// Windows or would leave the offer's folder is skipped.</item>
/// <item>A file another app keeps open is skipped this time, never the whole sync.</item>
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
    WorkingFolderWatcher watcher,
    TimeProvider time,
    DesktopOptions options) : IFileSync, IOfferFiles
{
    public const string OffersDirectory = "Offers";
    public const string MarkerFileName = ".jmac.json";

    /// <summary>The working folder the agreed state belongs to; another folder starts from nothing (downloads, never deletes).</summary>
    public const string SyncedFolderKey = "files.syncedFolder";

    private static readonly StringComparer Names = StringComparer.OrdinalIgnoreCase;

    /// <summary>For tests: runs after the copy of a file to upload is taken, before it is sent.</summary>
    internal Func<string, Task>? AfterSnapshot { get; set; }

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
        // The sync's own writes are not changes to sync again.
        using var quiet = watcher.Suppress();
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
            var path = markers.TryGetValue(gone.OfferId, out var marked) ? marked.Path : Path.Combine(offersRoot, gone.Name);
            if (Directory.Exists(path) && !TryDisk(() => recycleBin.RecycleDirectory(path)))
            {
                // Open in another app: next time.
                continue;
            }

            db.OfferDirectories.Remove(gone);
            await db.SyncedFiles.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.RemoteFiles.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.RefusedFiles.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await db.Folders.Where(f => f.OfferId == gone.OfferId).ExecuteDeleteAsync(cancellationToken);
            await SaveAsync(db, cancellationToken);
        }

        var withFolders = await db.Folders.Select(f => f.OfferId).Distinct().ToListAsync(cancellationToken);
        foreach (var offerId in withFolders.Where(id => known.ContainsKey(id) && !waiting.Contains(id)))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                var offerDirectory = await OfferDirectoryAsync(db, known[offerId], offersRoot, markers, cancellationToken);
                await SyncOfferAsync(db, offerId, offerDirectory, markers.GetValueOrDefault(offerId)?.LocalOnly ?? [], problems, cancellationToken);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // A folder in use or not writable: this offer waits for the next sync, the others go on.
                db.ChangeTracker.Clear();
            }
        }

        return problems;
    }

    public async Task<OfferFilesView> GetAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var offerPath = await OfferPathAsync(offerId, cancellationToken);
        if (offerPath is null)
        {
            return OfferFilesView.None;
        }

        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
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
            entries.Add(new FolderEntry(folder.Id, folder.Name, folderPath, folder.LocalOnly, files, folder.Kind));
        }

        return new OfferFilesView(offerPath, entries);
    }

    public async Task SetLocalOnlyAsync(Guid folderId, bool localOnly, CancellationToken cancellationToken)
    {
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var folder = await db.Folders.FindAsync([folderId], cancellationToken);
        if (folder is null)
        {
            return;
        }

        folder.LocalOnly = localOnly;
        await db.SaveChangesAsync(cancellationToken);

        // Also in the offer's folder, so the choice survives signing out (which forgets the local state).
        if (await OfferPathAsync(folder.OfferId, cancellationToken) is { } path)
        {
            var localOnlyFolders = await db.Folders.Where(f => f.OfferId == folder.OfferId && f.LocalOnly).Select(f => f.Id).ToListAsync(cancellationToken);
            await WriteMarkerAsync(path, new OfferMarker(folder.OfferId, localOnlyFolders), cancellationToken);
        }
    }

    private async Task<string?> OfferPathAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var root = await settings.GetWorkingFolderAsync(cancellationToken);
        await using var db = await contexts.CreateDbContextAsync(cancellationToken);
        var directory = await db.OfferDirectories.AsNoTracking().FirstOrDefaultAsync(d => d.OfferId == offerId, cancellationToken);
        var path = directory is null ? null : Path.Combine(root, OffersDirectory, directory.Name);
        return path is not null && Directory.Exists(path) ? path : null;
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

        if (synced.TryGetValue(relative, out var agreed) && Unchanged(agreed, file))
        {
            return FileState.Synced;
        }

        return refused.ContainsKey(relative) ? FileState.Refused : FileState.Waiting;
    }

    /// <summary>The offer's folder: found by its marker (also after a manual rename), or made with a new name.</summary>
    private static async Task<string> OfferDirectoryAsync(
        LocalDbContext db, OfferSummary offer, string offersRoot, Dictionary<Guid, MarkedOffer> markers, CancellationToken cancellationToken)
    {
        var row = await db.OfferDirectories.FindAsync([offer.Id], cancellationToken);
        var path = markers.TryGetValue(offer.Id, out var marked) ? marked.Path : null;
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

        if (!File.Exists(Path.Combine(path, MarkerFileName)))
        {
            await WriteMarkerAsync(path, new OfferMarker(offer.Id), cancellationToken);
        }

        if (row is null)
        {
            db.OfferDirectories.Add(new LocalOfferDirectory { OfferId = offer.Id, Name = Path.GetFileName(path) });
        }
        else
        {
            row.Name = Path.GetFileName(path);
        }

        await SaveAsync(db, cancellationToken);
        return path;
    }

    private sealed record MarkedOffer(string Path, IReadOnlyList<Guid> LocalOnly);

    private static Dictionary<Guid, MarkedOffer> ReadMarkers(string offersRoot)
    {
        var markers = new Dictionary<Guid, MarkedOffer>();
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
                    markers.TryAdd(read.OfferId, new MarkedOffer(directory, read.LocalOnly ?? []));
                }
            }
            catch (Exception failure) when (failure is JsonException or IOException or UnauthorizedAccessException)
            {
                // Not ours, or being written: ignored.
            }
        }

        return markers;
    }

    /// <summary>Writes the hidden marker (a hidden file cannot be overwritten on Windows: it is shown first).</summary>
    private static async Task WriteMarkerAsync(string offerDirectory, OfferMarker marker, CancellationToken cancellationToken)
    {
        var path = Path.Combine(offerDirectory, MarkerFileName);
        if (File.Exists(path))
        {
            File.SetAttributes(path, File.GetAttributes(path) & ~FileAttributes.Hidden);
        }

        await File.WriteAllTextAsync(path, JsonSerializer.Serialize(marker, MarkerJsonContext.Default.OfferMarker), cancellationToken);
        File.SetAttributes(path, File.GetAttributes(path) | FileAttributes.Hidden);
    }

    private async Task SyncOfferAsync(
        LocalDbContext db, Guid offerId, string offerDirectory, IReadOnlyList<Guid> markedLocalOnly, List<FileProblem> problems, CancellationToken cancellationToken)
    {
        var folders = await db.Folders.Where(f => f.OfferId == offerId && f.ParentId == null).ToListAsync(cancellationToken);
        var synced = await db.SyncedFiles.Where(f => f.OfferId == offerId).ToListAsync(cancellationToken);
        foreach (var folder in folders.Where(f => markedLocalOnly.Contains(f.Id)))
        {
            folder.LocalOnly = true;
        }

        // Folders deleted elsewhere: their directory goes to the recycle bin, unless it has anything not synced
        // (a file added or changed here, a subfolder): then it stays and becomes a custom folder again.
        foreach (var folder in folders.Where(f => f.Deleted).ToList())
        {
            if (folder.DirectoryName is { } name && Directory.Exists(Path.Combine(offerDirectory, name)))
            {
                var path = Path.Combine(offerDirectory, name);
                bool NotSynced(FileInfo file)
                {
                    var agreed = synced.FirstOrDefault(s => Names.Equals(s.RelativePath, Relative(name, file.Name)));
                    return agreed is null || !Unchanged(agreed, file);
                }

                var keep = Directory.EnumerateDirectories(path).Any()
                    || new DirectoryInfo(path).EnumerateFiles().Any(f => !OfferFolderNames.IsIgnored(f.Name) && NotSynced(f));
                if (!keep && !TryDisk(() => recycleBin.RecycleDirectory(path)))
                {
                    continue;
                }
            }

            foreach (var agreed in synced.Where(s => folder.DirectoryName is { } dir && Names.Equals(Folder(s.RelativePath), dir)).ToList())
            {
                db.SyncedFiles.Remove(agreed);
                synced.Remove(agreed);
            }

            await db.RefusedFiles
                .Where(r => r.OfferId == offerId && folder.DirectoryName != null && r.RelativePath.StartsWith(folder.DirectoryName + "/"))
                .ExecuteDeleteAsync(cancellationToken);
            db.Folders.Remove(folder);
            folders.Remove(folder);
        }

        // Folders whose directory is missing (renamed or moved in Explorer / Finder): made again below and filled
        // from the server; their files are never taken as deleted here.
        var missing = folders
            .Where(f => f.DirectoryName is null || !Directory.Exists(Path.Combine(offerDirectory, f.DirectoryName)))
            .Select(f => f.Id)
            .ToHashSet();
        AssignDirectories(offerDirectory, folders.Where(f => !f.Deleted).ToList(), synced);
        await SaveAsync(db, cancellationToken);

        // New directories become custom folders.
        foreach (var directory in Directory.EnumerateDirectories(offerDirectory))
        {
            var name = Path.GetFileName(directory);
            if (name.StartsWith('.') || folders.Any(f => Names.Equals(f.DirectoryName, name)) || !FileRules.IsAllowedFolderName(name))
            {
                continue;
            }

            OfferFolder created;
            try
            {
                created = await api.CreateFolderAsync(offerId, name, cancellationToken);
            }
            catch (ApiRejectedException)
            {
                // The server does not take this folder: it stays here only.
                continue;
            }

            var folder = await db.Folders.FindAsync([created.Id], cancellationToken);
            if (folder is null)
            {
                folder = new LocalFolder { Id = created.Id, OfferId = offerId, Name = created.Name, Kind = created.Kind, SortOrder = created.SortOrder };
                db.Folders.Add(folder);
            }

            folder.DirectoryName = name;
            folders.Add(folder);
            await SaveAsync(db, cancellationToken);
        }

        await SyncFilesAsync(db, offerId, offerDirectory, folders.Where(f => !f.LocalOnly && f.DirectoryName is not null).ToList(), missing, problems, cancellationToken);
    }

    /// <summary>
    /// Gives every folder its own directory: the name from the server (cleaned), with " (2)" when another folder
    /// or a directory of the user has it. A folder renamed elsewhere is moved here; when the move fails, it keeps
    /// its directory. A new folder whose directory is already there (made here, then created on the server) takes it.
    /// </summary>
    private static void AssignDirectories(string offerDirectory, List<LocalFolder> folders, List<LocalSyncedFile> synced)
    {
        var assigned = new HashSet<string>(Names);
        var owned = folders.Where(f => f.DirectoryName is not null).Select(f => f.DirectoryName!).ToHashSet(Names);

        // Folders whose directory already has the right name keep it.
        var rest = new List<LocalFolder>();
        foreach (var folder in folders.OrderBy(f => f.SortOrder).ThenBy(f => f.Id))
        {
            if (folder.DirectoryName is { } current && Names.Equals(current, OfferFolderNames.Clean(folder.Name)) && assigned.Add(current))
            {
                Directory.CreateDirectory(Path.Combine(offerDirectory, current));
                continue;
            }

            rest.Add(folder);
        }

        foreach (var folder in rest)
        {
            var wanted = OfferFolderNames.Clean(folder.Name);
            var candidate = wanted;
            var n = 2;
            while (assigned.Contains(candidate)
                || (Directory.Exists(Path.Combine(offerDirectory, candidate)) && !Names.Equals(candidate, folder.DirectoryName)
                    && (folder.DirectoryName is not null || owned.Contains(candidate))))
            {
                candidate = $"{wanted} ({n++})";
            }

            var old = folder.DirectoryName;
            if (old is not null && !Names.Equals(old, candidate) && Directory.Exists(Path.Combine(offerDirectory, old)))
            {
                if (!TryDisk(() => Directory.Move(Path.Combine(offerDirectory, old), Path.Combine(offerDirectory, candidate))))
                {
                    // In use: it keeps its directory until the next sync.
                    assigned.Add(old);
                    continue;
                }

                foreach (var file in synced.Where(s => Names.Equals(Folder(s.RelativePath), old)))
                {
                    file.RelativePath = candidate + file.RelativePath[old.Length..];
                }
            }

            Directory.CreateDirectory(Path.Combine(offerDirectory, candidate));
            folder.DirectoryName = candidate;
            assigned.Add(candidate);
        }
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
        foreach (var directory in byDirectory.Keys)
        {
            foreach (var file in new DirectoryInfo(Path.Combine(offerDirectory, directory)).EnumerateFiles().Where(f => !OfferFolderNames.IsIgnored(f.Name)))
            {
                disk[Relative(directory, file.Name)] = file;
            }
        }

        // Where a server file belongs here; null for a name that is not allowed or would leave the offer's folder.
        string? Expected(LocalRemoteFile file) =>
            byId.TryGetValue(file.FolderId, out var folder) && FileRules.IsAllowedFileName(file.FileName) && !OfferFolderNames.IsReserved(file.FileName)
                && Inside(offerDirectory, Path.Combine(offerDirectory, folder.DirectoryName!, file.FileName))
                ? Relative(folder.DirectoryName!, file.FileName)
                : null;
        string Full(string relative) => Path.Combine(offerDirectory, relative.Replace('/', Path.DirectorySeparatorChar));
        var handled = new HashSet<string>(Names);
        var linked = new HashSet<Guid>();

        // 1. What both agreed on last time.
        foreach (var agreed in synced.ToList())
        {
            var path = agreed.RelativePath;
            if (!byDirectory.ContainsKey(Folder(path)))
            {
                // A folder kept only here now: nothing is sent, deleted or downloaded for it.
                linked.Add(agreed.RemoteId);
                continue;
            }

            try
            {
                await ReconcileAgreedAsync();
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Open in another app: this file waits for the next sync.
                handled.Add(path);
                linked.Add(agreed.RemoteId);
            }

            async Task ReconcileAgreedAsync()
            {
                var server = remoteById.GetValueOrDefault(agreed.RemoteId);
                disk.TryGetValue(path, out var local);
                Snapshot? snapshot = null;
                if (local is not null)
                {
                    snapshot = Unchanged(agreed, local) ? new Snapshot(agreed.Sha256, agreed.SizeBytes, agreed.ModifiedTicks) : Read(local);
                }

                if (local is not null && snapshot is null)
                {
                    // Being written by another app: next time.
                    handled.Add(path);
                    linked.Add(agreed.RemoteId);
                    return;
                }

                var changedHere = snapshot is not null && snapshot.Sha256 != agreed.Sha256;

                // Renamed or moved elsewhere (and not changed here): moved here too.
                if (server is not null && local is not null && !changedHere
                    && Expected(server) is { } expected && !Names.Equals(expected, path) && !disk.ContainsKey(expected))
                {
                    File.Move(local.FullName, Full(expected));
                    disk.Remove(path);
                    local = new FileInfo(Full(expected));
                    disk[expected] = local;
                    agreed.RelativePath = path = expected;
                }

                if (local is null)
                {
                    // Deleted here: deleted on the server too, unless the whole folder was missing (made again above).
                    if (server is not null && !missing.Contains(byDirectory[Folder(path)].Id))
                    {
                        await DeleteRemoteAsync(db, remote, server, cancellationToken);
                    }

                    db.SyncedFiles.Remove(agreed);
                    await SaveAsync(db, cancellationToken);
                    return;
                }

                if (!changedHere)
                {
                    if (server is not null)
                    {
                        handled.Add(path);
                        linked.Add(server.Id);
                        return;
                    }

                    // Deleted (or replaced) elsewhere.
                    recycleBin.RecycleFile(local.FullName);
                    disk.Remove(path);
                    db.SyncedFiles.Remove(agreed);
                    await SaveAsync(db, cancellationToken);
                    return;
                }

                // Changed here. Already on the server (an upload whose answer was lost)?
                var same = remote.FirstOrDefault(r => r.Id != agreed.RemoteId && Names.Equals(Expected(r), path) && r.Sha256 == snapshot!.Sha256);
                if (same is not null)
                {
                    db.SyncedFiles.Remove(agreed);
                    Agree(db, offerId, same, path, snapshot!);
                    linked.Add(same.Id);
                    handled.Add(path);
                    if (server is not null)
                    {
                        await DeleteRemoteAsync(db, remote, server, cancellationToken);
                    }

                    await SaveAsync(db, cancellationToken);
                    return;
                }

                // Refused before with this content: it stays here, the server keeps the old version.
                if (refused.Any(r => Names.Equals(r.RelativePath, path) && r.Sha256 == snapshot!.Sha256))
                {
                    handled.Add(path);
                    if (server is not null)
                    {
                        linked.Add(server.Id);
                    }

                    return;
                }

                // Replaced elsewhere too: both versions are kept, the one from here under a new name.
                var newer = remote.FirstOrDefault(r => r.Id != agreed.RemoteId && Names.Equals(Expected(r), path) && !synced.Any(s => s.RemoteId == r.Id));
                var target = path;
                if (server is null && newer is not null)
                {
                    target = MoveToConflictName(local, offerDirectory, path, disk);
                    problems.Add(new FileProblem(FileProblemKind.Conflict, offerId, local.Name));
                    local = new FileInfo(Full(target));
                }

                handled.Add(target);
                var uploaded = await UploadAsync(db, offerId, byDirectory[Folder(target)], target, local, refused, problems, cancellationToken);
                if (uploaded is null)
                {
                    // Refused (or changed while it was read): the old version stays on the server and here nothing is
                    // overwritten; the next change is sent again.
                    if (server is not null && Names.Equals(target, path))
                    {
                        linked.Add(server.Id);
                    }
                    else
                    {
                        db.SyncedFiles.Remove(agreed);
                    }

                    await SaveAsync(db, cancellationToken);
                    return;
                }

                db.SyncedFiles.Remove(agreed);
                remote.Add(uploaded);
                linked.Add(uploaded.Id);
                if (server is not null)
                {
                    await DeleteRemoteAsync(db, remote, server, cancellationToken);
                }

                await SaveAsync(db, cancellationToken);
            }
        }

        // 2. Files on disk the server does not know yet.
        foreach (var (path, local) in disk.ToList())
        {
            if (handled.Contains(path) || !Uploadable(local))
            {
                continue;
            }

            try
            {
                var snapshot = Read(local);
                if (snapshot is null || refused.Any(r => Names.Equals(r.RelativePath, path) && r.Sha256 == snapshot.Sha256))
                {
                    continue;
                }

                var match = remote.FirstOrDefault(r => !linked.Contains(r.Id) && Names.Equals(Expected(r), path));
                if (match is not null && match.Sha256 == snapshot.Sha256)
                {
                    // The same file on both sides (e.g. the local copy was forgotten, or an answer was lost).
                    Agree(db, offerId, match, path, snapshot);
                    linked.Add(match.Id);
                    handled.Add(path);
                    await SaveAsync(db, cancellationToken);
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
                if (await UploadAsync(db, offerId, byDirectory[Folder(target)], target, file, refused, problems, cancellationToken) is { } uploaded)
                {
                    remote.Add(uploaded);
                    linked.Add(uploaded.Id);
                }

                await SaveAsync(db, cancellationToken);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                handled.Add(path);
            }
        }

        // 3. Files of the server not here yet.
        foreach (var file in remote.Where(r => !linked.Contains(r.Id)).ToList())
        {
            if (Expected(file) is not { } path || handled.Contains(path))
            {
                continue;
            }

            try
            {
                if (disk.TryGetValue(path, out var occupied))
                {
                    // A file of the same name that is not this one: kept under a new name.
                    MoveToConflictName(occupied, offerDirectory, path, disk);
                    problems.Add(new FileProblem(FileProblemKind.Conflict, offerId, occupied.Name));
                }

                await api.DownloadAsync(new OfferFile(file.Id, offerId, file.FolderId, file.FileName, file.SizeBytes, file.Sha256), Full(path), cancellationToken);
                var downloaded = new FileInfo(Full(path));
                disk[path] = downloaded;
                Agree(db, offerId, file, path, new Snapshot(file.Sha256, downloaded.Length, downloaded.LastWriteTimeUtc.Ticks));
                await SaveAsync(db, cancellationToken);
            }
            catch (OfferNotFoundException)
            {
                db.RemoteFiles.Remove(file);
                await SaveAsync(db, cancellationToken);
            }
            catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
            {
                // Its place is in use: next time.
            }
        }
    }

    /// <summary>
    /// Uploads a copy of the file taken at once, so what is hashed is what is sent; when the file changed while the
    /// copy was taken, it waits for the next sync. A refusal is reported once and not sent again until the content
    /// changes.
    /// </summary>
    private async Task<LocalRemoteFile?> UploadAsync(
        LocalDbContext db, Guid offerId, LocalFolder folder, string path, FileInfo local, List<LocalRefusedFile> refused,
        List<FileProblem> problems, CancellationToken cancellationToken)
    {
        var copies = Path.Combine(options.DataDirectory, "uploads");
        Directory.CreateDirectory(copies);
        var copy = Path.Combine(copies, $"{Guid.NewGuid():N}{Path.GetExtension(local.Name)}");
        try
        {
            var snapshot = Snap(local, copy);
            if (snapshot is null)
            {
                return null;
            }

            if (AfterSnapshot is { } hook)
            {
                await hook(local.FullName);
            }

            OfferFile uploaded;
            try
            {
                uploaded = await api.UploadAsync(offerId, folder.Id, copy, local.Name, snapshot.Sha256, cancellationToken);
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

                var entry = new LocalRefusedFile { OfferId = offerId, RelativePath = path, Sha256 = snapshot.Sha256 };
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

            // Agreed on the version that was sent: a file saved again meanwhile differs and is sent next time.
            Agree(db, offerId, row, path, snapshot);
            return row;
        }
        finally
        {
            File.Delete(copy);
        }
    }

    private async Task DeleteRemoteAsync(LocalDbContext db, List<LocalRemoteFile> remote, LocalRemoteFile file, CancellationToken cancellationToken)
    {
        await api.DeleteAsync(file.Id, cancellationToken);
        db.RemoteFiles.Remove(file);
        remote.Remove(file);
    }

    /// <summary>The content of a file with the size and time it had: what was hashed is what these describe.</summary>
    private sealed record Snapshot(string Sha256, long SizeBytes, long ModifiedTicks);

    private static void Agree(LocalDbContext db, Guid offerId, LocalRemoteFile file, string path, Snapshot snapshot) =>
        db.SyncedFiles.Add(new LocalSyncedFile
        {
            RemoteId = file.Id,
            OfferId = offerId,
            RelativePath = path,
            Sha256 = file.Sha256,
            SizeBytes = snapshot.SizeBytes,
            ModifiedTicks = snapshot.ModifiedTicks,
        });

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

    private static bool Unchanged(LocalSyncedFile agreed, FileInfo local)
    {
        local.Refresh();
        return local.Exists && agreed.SizeBytes == local.Length && agreed.ModifiedTicks == local.LastWriteTimeUtc.Ticks;
    }

    /// <summary>A type, name and size the server takes.</summary>
    private static bool Uploadable(FileInfo file) =>
        file.Length is > 0 and <= FileRules.MaxSizeBytes && FileRules.IsAllowedFileName(file.Name);

    /// <summary>The content of the file, or null when it changed while it was read or another app has it open for writing.</summary>
    private static Snapshot? Read(FileInfo file)
    {
        try
        {
            file.Refresh();
            var (size, ticks) = (file.Length, file.LastWriteTimeUtc.Ticks);
            string sha;
            using (var stream = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                sha = Convert.ToHexStringLower(SHA256.HashData(stream));
            }

            file.Refresh();
            return file.Length == size && file.LastWriteTimeUtc.Ticks == ticks ? new Snapshot(sha, size, ticks) : null;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Copies the file and hashes the copy; null when it changed during the copy or cannot be read now.</summary>
    private static Snapshot? Snap(FileInfo file, string copy)
    {
        try
        {
            file.Refresh();
            var (size, ticks) = (file.Length, file.LastWriteTimeUtc.Ticks);
            using (var source = new FileStream(file.FullName, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (var target = File.Create(copy))
            {
                source.CopyTo(target);
            }

            file.Refresh();
            if (file.Length != size || file.LastWriteTimeUtc.Ticks != ticks)
            {
                return null;
            }

            using var stream = File.OpenRead(copy);
            return new Snapshot(Convert.ToHexStringLower(SHA256.HashData(stream)), size, ticks);
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Runs a disk operation; false when the file or folder is in use or not writable now.</summary>
    private static bool TryDisk(Action operation)
    {
        try
        {
            operation();
            return true;
        }
        catch (Exception failure) when (failure is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>True when <paramref name="path"/> is inside <paramref name="directory"/> (names from the server never leave it).</summary>
    private static bool Inside(string directory, string path)
    {
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(path).StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    private static async Task SaveAsync(LocalDbContext db, CancellationToken cancellationToken)
    {
        if (db.ChangeTracker.HasChanges())
        {
            await db.SaveChangesAsync(cancellationToken);
        }
    }

    private static string Relative(string folder, string fileName) => $"{folder}/{fileName}";

    private static string Folder(string relative) => relative[..relative.IndexOf('/', StringComparison.Ordinal)];
}
