using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.Desktop.Infrastructure.Files;
using Jmac.Desktop.Infrastructure.Local;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Offer files when things go wrong: names from the server that must not be trusted, files changed or in use while
/// the sync runs, refusals, folders that collide or are deleted with work in them, signing out.
/// </summary>
public sealed class FilesEdgeTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() } };
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nCV of Ada\n%%EOF");
    private static readonly byte[] Pdf2 = Encoding.ASCII.GetBytes("%PDF-1.7\nCV of Ada, version 2\n%%EOF");

    private readonly string _token = TestTokens.For($"desktop-edges-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly List<string> _folders = [];
    private readonly FlakyRecycleBin _recycleBin = new();
    private DesktopApp _laptop = null!;
    private DesktopApp _desktop = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _laptop = await StartAsync();
        _desktop = await StartAsync(services => services.AddSingleton<IRecycleBin>(_recycleBin));
    }

    public async ValueTask DisposeAsync()
    {
        await _laptop.DisposeAsync();
        await _desktop.DisposeAsync();
        foreach (var folder in _folders)
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    private async Task<DesktopApp> StartAsync(Action<IServiceCollection>? replace = null)
    {
        var app = await DesktopApp.StartAsync(factory, _token, null, Ct, replace);
        _folders.Add(app.Folder);
        return app;
    }

    private HttpClient Web()
    {
        var web = factory.CreateClient();
        web.DefaultRequestHeaders.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", _token);
        return web;
    }

    private static string Sha(byte[] content) => Convert.ToHexStringLower(SHA256.HashData(content));

    private static IOfferFiles Files(DesktopApp app) => app.Services.GetRequiredService<IOfferFiles>();

    private static Task<LocalDbContext> DbAsync(DesktopApp app) =>
        app.Services.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(Ct);

    private async Task<Guid> OfferAsync()
    {
        var offer = await _laptop.Client.CreateAsync(
            new NewOffer(null, "Developer", "Acme Edges", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);
        return offer.Summary.Id;
    }

    private static async Task<SyncResult> SyncAsync(DesktopApp app)
    {
        var result = await app.Sync.SyncAsync(Ct);
        Assert.Equal(SyncOutcome.Synced, result.Outcome);
        return result;
    }

    private static async Task<FolderEntry> FolderAsync(DesktopApp app, Guid offerId, FolderKind kind = FolderKind.Cv)
    {
        await using var db = await DbAsync(app);
        var id = (await db.Folders.SingleAsync(f => f.OfferId == offerId && f.Kind == kind, Ct)).Id;
        return (await Files(app).GetAsync(offerId, Ct)).Folders.Single(f => f.Id == id);
    }

    private async Task<List<FileDto>> ServerFilesAsync(Guid offerId)
    {
        using var web = Web();
        return (await web.GetFromJsonAsync<List<FileDto>>(new Uri($"/api/v1/offers/{offerId}/files", UriKind.Relative), Json, Ct))!;
    }

    private async Task<List<FolderDto>> ServerFoldersAsync(Guid offerId)
    {
        using var web = Web();
        var offer = await web.GetFromJsonAsync<JsonElement>(new Uri($"/api/v1/offers/{offerId}", UriKind.Relative), Json, Ct);
        return offer.GetProperty("folders").Deserialize<List<FolderDto>>(Json)!;
    }

    [Fact]
    public async Task A_file_name_from_the_server_never_leaves_the_offer_folder()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);
        var file = Assert.Single(await ServerFilesAsync(offerId));

        // The feed names the file with a path out of the offer's folder, or a Windows device name.
        foreach (var name in new[] { "../../outside.pdf", "..\\..\\outside.pdf", "CON.pdf" })
        {
            await using (var db = await DbAsync(_desktop))
            {
                db.SyncedFiles.RemoveRange(db.SyncedFiles);
                var row = await db.RemoteFiles.SingleAsync(f => f.Id == file.Id, Ct);
                row.FileName = name;
                await db.SaveChangesAsync(Ct);
            }

            File.Delete(Path.Combine((await FolderAsync(_desktop, offerId)).Path, "CV.pdf"));
            await SyncAsync(_desktop);
        }

        var offersRoot = Path.Combine(_desktop.Folder, "work", WorkingFolderSync.OffersDirectory);
        Assert.Empty(Directory.EnumerateFiles(_desktop.Folder, "outside.pdf", SearchOption.AllDirectories));
        Assert.Empty(Directory.EnumerateFiles(offersRoot, "CON*", SearchOption.AllDirectories));
        Assert.Single(await ServerFilesAsync(offerId));
    }

    [Fact]
    public async Task A_file_saved_again_while_it_is_sent_is_sent_by_the_next_sync()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        var path = Path.Combine(cv.Path, "CV.pdf");
        await File.WriteAllBytesAsync(path, Pdf, Ct);
        var sync = _laptop.Services.GetRequiredService<WorkingFolderSync>();
        sync.AfterSnapshot = async live =>
        {
            sync.AfterSnapshot = null;
            await File.WriteAllBytesAsync(live, Pdf2, Ct);
            File.SetLastWriteTimeUtc(live, DateTime.UtcNow.AddMinutes(1));
        };

        await SyncAsync(_laptop);

        // What was hashed is what was sent: the other computer can read it.
        Assert.Equal(Sha(Pdf), Assert.Single(await ServerFilesAsync(offerId)).Sha256);
        await SyncAsync(_desktop);
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(Path.Combine((await FolderAsync(_desktop, offerId)).Path, "CV.pdf"), Ct));

        // The version saved meanwhile is not taken as sent.
        await SyncAsync(_laptop);
        Assert.Equal(Sha(Pdf2), Assert.Single(await ServerFilesAsync(offerId)).Sha256);
    }

    [Fact]
    public async Task Folders_whose_names_collide_get_their_own_directories()
    {
        var offerId = await OfferAsync();
        using (var web = Web())
        {
            foreach (var name in new[] { "Zadanie", "zadanie", "Zadanie." })
            {
                (await web.PostAsJsonAsync(new Uri($"/api/v1/offers/{offerId}/folders", UriKind.Relative), new { name }, Ct)).EnsureSuccessStatusCode();
            }
        }

        await SyncAsync(_laptop);
        await SyncAsync(_laptop);

        var view = await Files(_laptop).GetAsync(offerId, Ct);
        var directories = view.Folders.Where(f => f.Name.StartsWith("Zadanie", StringComparison.OrdinalIgnoreCase)).Select(f => Path.GetFileName(f.Path)).ToList();
        Assert.Equal(3, directories.Count);
        Assert.Equal(3, directories.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.Equal(8, (await ServerFoldersAsync(offerId)).Count);
    }

    [Fact]
    public async Task A_file_in_use_waits_for_the_next_sync_and_the_others_go_on()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "Old.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        File.Delete(Path.Combine(cv.Path, "Old.pdf"));
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "New.pdf"), Pdf2, Ct);
        await SyncAsync(_laptop);
        _recycleBin.FailNext = true;
        await SyncAsync(_desktop);

        var there = await FolderAsync(_desktop, offerId);
        Assert.Equal(["New.pdf", "Old.pdf"], there.Files.Select(f => f.Name).Order());

        await SyncAsync(_desktop);
        Assert.Equal("New.pdf", Assert.Single((await FolderAsync(_desktop, offerId)).Files).Name);
    }

    [Fact]
    public async Task A_changed_file_the_server_refuses_stays_as_it_is_without_a_conflict()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        var path = Path.Combine(cv.Path, "CV.pdf");
        await File.WriteAllBytesAsync(path, Pdf, Ct);
        await SyncAsync(_laptop);

        await File.WriteAllTextAsync(path, "not a PDF any more", Ct);
        var first = await SyncAsync(_laptop);
        var second = await SyncAsync(_laptop);

        Assert.Equal(SyncProblemKind.FileRefused, Assert.Single(first.Problems).Kind);
        Assert.Empty(second.Problems);
        Assert.Equal("not a PDF any more", await File.ReadAllTextAsync(path, Ct));
        var files = (await FolderAsync(_laptop, offerId)).Files;
        Assert.Equal(FileState.Refused, Assert.Single(files).State);
        Assert.Equal(Sha(Pdf), Assert.Single(await ServerFilesAsync(offerId)).Sha256);
    }

    [Fact]
    public async Task A_folder_deleted_elsewhere_keeps_a_file_changed_here()
    {
        var offerId = await OfferAsync();
        var notes = await FolderAsync(_laptop, offerId, FolderKind.Notes);
        var path = Path.Combine(notes.Path, "interview.md");
        await File.WriteAllTextAsync(path, "# Questions", Ct);
        await SyncAsync(_laptop);

        await File.WriteAllTextAsync(path, "# Questions\nAnswers written offline", Ct);
        using (var web = Web())
        {
            (await web.DeleteAsync(new Uri($"/api/v1/folders/{notes.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        }

        await SyncAsync(_laptop);
        await SyncAsync(_laptop);

        Assert.Equal("# Questions\nAnswers written offline", await File.ReadAllTextAsync(path, Ct));
        var server = Assert.Single(await ServerFilesAsync(offerId));
        Assert.Equal("interview.md", server.FileName);
        Assert.NotEqual(notes.Id, server.FolderId);
    }

    [Fact]
    public async Task A_folder_kept_only_here_stays_so_after_signing_out_and_in()
    {
        var offerId = await OfferAsync();
        var notes = await FolderAsync(_laptop, offerId, FolderKind.Notes);
        await Files(_laptop).SetLocalOnlyAsync(notes.Id, true, Ct);
        await File.WriteAllTextAsync(Path.Combine(notes.Path, "salary.txt"), "private", Ct);
        await SyncAsync(_laptop);

        await _laptop.Sync.ClearLocalCopyAsync(Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_laptop);

        Assert.Empty(await ServerFilesAsync(offerId));
        Assert.True((await FolderAsync(_laptop, offerId, FolderKind.Notes)).LocalOnly);
    }

    [Fact]
    public async Task A_folder_deleted_elsewhere_can_be_made_again_with_the_same_name()
    {
        var offerId = await OfferAsync();
        var offerPath = (await Files(_laptop).GetAsync(offerId, Ct)).Path!;
        Directory.CreateDirectory(Path.Combine(offerPath, "Interview prep"));
        await SyncAsync(_laptop);
        var first = (await ServerFoldersAsync(offerId)).Single(f => f.Name == "Interview prep");
        using (var web = Web())
        {
            (await web.DeleteAsync(new Uri($"/api/v1/folders/{first.Id}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        }

        await SyncAsync(_laptop);
        Directory.CreateDirectory(Path.Combine(offerPath, "Interview prep"));
        await SyncAsync(_laptop);

        var again = (await ServerFoldersAsync(offerId)).Single(f => f.Name == "Interview prep");
        Assert.NotEqual(first.Id, again.Id);
    }

    [Fact]
    public async Task A_file_renamed_elsewhere_is_renamed_here()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);
        var file = Assert.Single(await ServerFilesAsync(offerId));

        using (var web = Web())
        {
            (await web.PutAsJsonAsync(new Uri($"/api/v1/files/{file.Id}", UriKind.Relative), new { fileName = "CV Ada 2026.pdf" }, Ct)).EnsureSuccessStatusCode();
        }

        await SyncAsync(_desktop);

        var there = await FolderAsync(_desktop, offerId);
        Assert.Equal("CV Ada 2026.pdf", Assert.Single(there.Files).Name);
        Assert.Single(await ServerFilesAsync(offerId));
    }

    [Fact]
    public async Task A_new_version_sent_before_its_answer_was_lost_replaces_the_old_one_once()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        var path = Path.Combine(cv.Path, "CV.pdf");
        await File.WriteAllBytesAsync(path, Pdf, Ct);
        await SyncAsync(_laptop);

        // Version 2 reached the server; the answer did not.
        await File.WriteAllBytesAsync(path, Pdf2, Ct);
        var copy = Path.Combine(_laptop.Folder, "v2.pdf");
        await File.WriteAllBytesAsync(copy, Pdf2, Ct);
        await _laptop.Services.GetRequiredService<FilesClient>().UploadAsync(offerId, cv.Id, copy, "CV.pdf", Sha(Pdf2), Ct);

        await SyncAsync(_laptop);

        Assert.Equal(Sha(Pdf2), Assert.Single(await ServerFilesAsync(offerId)).Sha256);
        Assert.Equal(FileState.Synced, Assert.Single((await FolderAsync(_laptop, offerId)).Files).State);
    }

    /// <summary>The trash folder, failing once on request (a file another app keeps open).</summary>
    private sealed class FlakyRecycleBin : IRecycleBin
    {
        private readonly TrashFolderRecycleBin _trash = new(Path.Combine(Path.GetTempPath(), $"jmac-trash-{Guid.NewGuid():N}"));

        public bool FailNext { get; set; }

        public void RecycleFile(string path)
        {
            if (FailNext)
            {
                FailNext = false;
                throw new IOException("The file is in use.");
            }

            _trash.RecycleFile(path);
        }

        public void RecycleDirectory(string path) => _trash.RecycleDirectory(path);
    }
}
