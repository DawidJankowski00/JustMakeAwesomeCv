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
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Offer files in the working folder against the real API and local file storage: two desktop apps of the same user, each
/// with its own working folder, and the web app.
/// </summary>
public sealed class FilesTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nCV of Ada\n%%EOF");

    private readonly string _token = TestTokens.For($"desktop-files-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly List<string> _folders = [];
    private DesktopApp _laptop = null!;
    private DesktopApp _desktop = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _laptop = await StartAsync();
        _desktop = await StartAsync();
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

    private async Task<DesktopApp> StartAsync()
    {
        var app = await DesktopApp.StartAsync(factory, _token, null, Ct);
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

    private static string Trash(DesktopApp app) => Path.Combine(app.Folder, "trash");

    /// <summary>An offer saved on the server (with the template folders), synced by both apps.</summary>
    private async Task<Guid> OfferAsync(string title = "Developer")
    {
        var offer = await _laptop.Client.CreateAsync(
            new NewOffer(null, title, "Acme Files", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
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
        var view = await Files(app).GetAsync(offerId, Ct);
        var folders = await app.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Local.LocalDbContext>>().CreateDbContextAsync(Ct);
        await using (folders)
        {
            var id = folders.Folders.Single(f => f.OfferId == offerId && f.Kind == kind).Id;
            return view.Folders.Single(f => f.Id == id);
        }
    }

    private async Task<List<FileDto>> ServerFilesAsync(Guid offerId)
    {
        using var web = Web();
        return (await web.GetFromJsonAsync<List<FileDto>>(new Uri($"/api/v1/offers/{offerId}/files", UriKind.Relative), Json, Ct))!;
    }

    [Fact]
    public async Task Makes_the_offer_folder_with_the_template_folders_and_its_link()
    {
        var offerId = await OfferAsync("Python Developer");

        var view = await Files(_laptop).GetAsync(offerId, Ct);

        Assert.NotNull(view.Path);
        Assert.Matches(@"\d{4}-\d{2}-\d{2} Acme Files - Python Developer$", view.Path);
        Assert.True(File.Exists(Path.Combine(view.Path, WorkingFolderSync.MarkerFileName)));
        Assert.Equal(5, view.Folders.Count);
        Assert.All(view.Folders, folder => Assert.True(Directory.Exists(folder.Path)));
    }

    [Fact]
    public async Task A_file_added_here_reaches_the_other_computer_and_the_server()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV Ada.pdf"), Pdf, Ct);
        await File.WriteAllTextAsync(Path.Combine(cv.Path, "~$CV Ada.docx"), "lock", Ct);
        await File.WriteAllTextAsync(Path.Combine(cv.Path, "notes.exe"), "not an offer file", Ct);

        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        var server = Assert.Single(await ServerFilesAsync(offerId));
        Assert.Equal("CV Ada.pdf", server.FileName);
        Assert.Equal(Sha(Pdf), server.Sha256);
        var there = await FolderAsync(_desktop, offerId);
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(Path.Combine(there.Path, "CV Ada.pdf"), Ct));
        var here = await FolderAsync(_laptop, offerId);
        Assert.Equal(FileState.Synced, here.Files.Single(f => f.Name == "CV Ada.pdf").State);
        Assert.Equal(FileState.NotSupported, here.Files.Single(f => f.Name == "notes.exe").State);
        Assert.DoesNotContain(here.Files, f => f.Name.StartsWith("~$", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_file_deleted_here_is_deleted_on_the_server_and_recycled_on_the_other_computer()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        File.Delete(Path.Combine(cv.Path, "CV.pdf"));
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        Assert.Empty(await ServerFilesAsync(offerId));
        Assert.Empty((await FolderAsync(_desktop, offerId)).Files);
        Assert.Contains(Directory.EnumerateFiles(Trash(_desktop), "CV.pdf", SearchOption.AllDirectories), _ => true);
    }

    [Fact]
    public async Task A_changed_file_replaces_the_old_version_everywhere()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        var path = Path.Combine(cv.Path, "CV.pdf");
        await File.WriteAllBytesAsync(path, Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        var changed = Encoding.ASCII.GetBytes("%PDF-1.7\nCV of Ada, version 2\n%%EOF");
        await File.WriteAllBytesAsync(path, changed, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        Assert.Equal(Sha(changed), Assert.Single(await ServerFilesAsync(offerId)).Sha256);
        var there = await FolderAsync(_desktop, offerId);
        Assert.Equal(changed, await File.ReadAllBytesAsync(Path.Combine(there.Path, "CV.pdf"), Ct));
    }

    [Fact]
    public async Task A_file_changed_on_both_computers_keeps_both_versions()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        var fromLaptop = Encoding.ASCII.GetBytes("%PDF-1.7\nlaptop\n%%EOF");
        var fromDesktop = Encoding.ASCII.GetBytes("%PDF-1.7\ndesktop\n%%EOF");
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), fromLaptop, Ct);
        await File.WriteAllBytesAsync(Path.Combine((await FolderAsync(_desktop, offerId)).Path, "CV.pdf"), fromDesktop, Ct);
        await SyncAsync(_laptop);
        var desktop = await SyncAsync(_desktop);
        await SyncAsync(_laptop);

        Assert.Equal(SyncProblemKind.FileConflict, Assert.Single(desktop.Problems).Kind);
        Assert.Equal([Sha(fromDesktop), Sha(fromLaptop)], (await ServerFilesAsync(offerId)).Select(f => f.Sha256).Order());
        foreach (var app in new[] { _laptop, _desktop })
        {
            var folder = await FolderAsync(app, offerId);
            Assert.Equal(fromLaptop, await File.ReadAllBytesAsync(Path.Combine(folder.Path, "CV.pdf"), Ct));
            var conflict = Assert.Single(folder.Files, f => f.Name.StartsWith("CV (conflict", StringComparison.Ordinal));
            Assert.Equal(fromDesktop, await File.ReadAllBytesAsync(conflict.Path, Ct));
        }
    }

    [Fact]
    public async Task A_file_already_on_the_server_is_linked_not_uploaded_again()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);

        // What both agreed on is forgotten (an answer lost, or the local database made again).
        var contexts = _laptop.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Local.LocalDbContext>>();
        await using (var db = await contexts.CreateDbContextAsync(Ct))
        {
            db.SyncedFiles.RemoveRange(db.SyncedFiles);
            await db.SaveChangesAsync(Ct);
        }

        await SyncAsync(_laptop);

        Assert.Single(await ServerFilesAsync(offerId));
        Assert.Equal(FileState.Synced, (await FolderAsync(_laptop, offerId)).Files.Single().State);
    }

    [Fact]
    public async Task A_missing_folder_is_made_again_and_never_deletes_the_files_on_the_server()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);

        // Renamed in Explorer: the old folder is missing, a new directory appears.
        Directory.Move(cv.Path, cv.Path + " old");
        await SyncAsync(_laptop);

        Assert.Equal(2, (await ServerFilesAsync(offerId)).Count);
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Ct));
    }

    [Fact]
    public async Task A_new_directory_becomes_a_custom_folder_and_a_local_only_folder_is_never_sent()
    {
        var offerId = await OfferAsync();
        var view = await Files(_laptop).GetAsync(offerId, Ct);
        var custom = Path.Combine(view.Path!, "Interview prep");
        Directory.CreateDirectory(custom);
        await File.WriteAllTextAsync(Path.Combine(custom, "questions.md"), "# Questions", Ct);
        var notes = await FolderAsync(_laptop, offerId, FolderKind.Notes);
        await Files(_laptop).SetLocalOnlyAsync(notes.Id, true, Ct);
        await File.WriteAllTextAsync(Path.Combine(notes.Path, "private.txt"), "only here", Ct);

        await SyncAsync(_laptop);
        await SyncAsync(_desktop);

        var server = Assert.Single(await ServerFilesAsync(offerId));
        Assert.Equal("questions.md", server.FileName);
        var there = await Files(_desktop).GetAsync(offerId, Ct);
        Assert.Contains(there.Folders, f => f.Name == "Interview prep" && f.Files.Any(file => file.Name == "questions.md"));
        Assert.Equal(FileState.LocalOnly, (await FolderAsync(_laptop, offerId, FolderKind.Notes)).Files.Single().State);
    }

    [Fact]
    public async Task A_file_the_server_refuses_is_reported_once_and_stays_here()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllTextAsync(Path.Combine(cv.Path, "fake.pdf"), "not a PDF", Ct);

        var first = await SyncAsync(_laptop);
        var second = await SyncAsync(_laptop);

        Assert.Equal(new SyncProblem(SyncProblemKind.FileRefused, offerId, "fake.pdf"), Assert.Single(first.Problems));
        Assert.Empty(second.Problems);
        Assert.Empty(await ServerFilesAsync(offerId));
        Assert.Equal(FileState.Refused, (await FolderAsync(_laptop, offerId)).Files.Single().State);
    }

    [Fact]
    public async Task An_offer_deleted_elsewhere_moves_its_folder_to_the_recycle_bin()
    {
        var offerId = await OfferAsync();
        var path = (await Files(_desktop).GetAsync(offerId, Ct)).Path!;

        using var web = Web();
        (await web.DeleteAsync(new Uri($"/api/v1/offers/{offerId}", UriKind.Relative), Ct)).EnsureSuccessStatusCode();
        await SyncAsync(_desktop);

        Assert.False(Directory.Exists(path));
        Assert.Single(Directory.EnumerateDirectories(Trash(_desktop), Path.GetFileName(path), SearchOption.AllDirectories));
    }

    [Fact]
    public async Task Another_working_folder_gets_every_file_and_deletes_nothing()
    {
        var offerId = await OfferAsync();
        var cv = await FolderAsync(_laptop, offerId);
        await File.WriteAllBytesAsync(Path.Combine(cv.Path, "CV.pdf"), Pdf, Ct);
        await SyncAsync(_laptop);

        // The new folder already has the offer's folders, without their files (e.g. only the folders were copied).
        var offerPath = (await Files(_laptop).GetAsync(offerId, Ct)).Path!;
        var copy = Path.Combine(_laptop.Folder, "moved", WorkingFolderSync.OffersDirectory, Path.GetFileName(offerPath));
        foreach (var directory in Directory.EnumerateDirectories(offerPath))
        {
            Directory.CreateDirectory(Path.Combine(copy, Path.GetFileName(directory)));
        }

        File.Copy(Path.Combine(offerPath, WorkingFolderSync.MarkerFileName), Path.Combine(copy, WorkingFolderSync.MarkerFileName));
        var settings = _laptop.Services.GetRequiredService<Core.Settings.SettingsService>();
        var saved = await settings.LoadAsync(Ct);
        await settings.SaveAsync(saved with { WorkingFolder = Path.Combine(_laptop.Folder, "moved") }, Ct);
        await SyncAsync(_laptop);

        Assert.Single(await ServerFilesAsync(offerId));
        var moved = await FolderAsync(_laptop, offerId);
        Assert.StartsWith(Path.Combine(_laptop.Folder, "moved"), moved.Path, StringComparison.Ordinal);
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(Path.Combine(moved.Path, "CV.pdf"), Ct));
    }
}
