using System.Text;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Infrastructure.Files;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Http;
using Microsoft.Extensions.Options;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Verifies that the desktop app's file sync (upload, download, delete, custom folder) works unchanged
/// when the API runs with <c>Storage:Provider=Local</c>.
/// </summary>
public sealed class LocalStorageFileSyncTests(ApiFactory factory) : IAsyncLifetime
{
    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nLocal storage desktop sync\n%%EOF");

    private readonly string _token = TestTokens.For($"desktop-local-storage-{Guid.NewGuid():N}", "Ada", "ada@example.com");
    private readonly List<string> _folders = [];
    private WebApplicationFactory<Program> _localApi = null!;
    private string _storageRoot = string.Empty;
    private DesktopApp _laptop = null!;
    private DesktopApp _desktop = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        var storageParent = Directory.CreateTempSubdirectory("jmac-desktop-local-storage-").FullName;
        _folders.Add(storageParent);
        _storageRoot = Path.Combine(storageParent, "files");
        Directory.CreateDirectory(_storageRoot);

        _localApi = factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Storage:Provider", LocalStorageOptions.LocalProviderName);
            builder.UseSetting("Storage:RootPath", _storageRoot);
            builder.UseSetting("Storage:EnsureContainer", "false");
            builder.UseSetting("Database:MigrateOnStartup", "false");
        });

        _laptop = await StartDesktopAsync();
        _desktop = await StartDesktopAsync();
    }

    public async ValueTask DisposeAsync()
    {
        await _laptop.DisposeAsync();
        await _desktop.DisposeAsync();
        await _localApi.DisposeAsync();
        foreach (var folder in _folders)
        {
            if (Directory.Exists(folder))
            {
                Directory.Delete(folder, recursive: true);
            }
        }
    }

    [Fact]
    public async Task Two_desktop_apps_sync_files_through_local_file_storage()
    {
        var offer = await _laptop.Client.CreateAsync(
            new NewOffer(null, "Backend Engineer", "Local Corp", null, WorkMode.Remote, null, StageId.Applied),
            Guid.CreateVersion7(),
            Ct);
        Assert.Equal(SyncOutcome.Synced, (await _laptop.Sync.SyncAsync(Ct)).Outcome);
        Assert.Equal(SyncOutcome.Synced, (await _desktop.Sync.SyncAsync(Ct)).Outcome);

        var laptopCv = await GetCvFolderAsync(_laptop, offer.Summary.Id);
        var desktopCv = await GetCvFolderAsync(_desktop, offer.Summary.Id);

        // Laptop uploads a PDF through the signed /api/v1/storage endpoint.
        var laptopFile = Path.Combine(laptopCv.Path, "CV Ada.pdf");
        await File.WriteAllBytesAsync(laptopFile, Pdf, Ct);
        Assert.Equal(SyncOutcome.Synced, (await _laptop.Sync.SyncAsync(Ct)).Outcome);
        Assert.NotEmpty(Directory.GetFiles(_storageRoot, "*", SearchOption.AllDirectories));

        // Desktop downloads the PDF through the signed /api/v1/storage endpoint and verifies SHA-256.
        Assert.Equal(SyncOutcome.Synced, (await _desktop.Sync.SyncAsync(Ct)).Outcome);
        var desktopFile = Path.Combine(desktopCv.Path, "CV Ada.pdf");
        Assert.True(File.Exists(desktopFile));
        Assert.Equal(Pdf, await File.ReadAllBytesAsync(desktopFile, Ct));

        // Laptop deletes the file; Desktop recycles its local copy.
        File.Delete(laptopFile);
        Assert.Equal(SyncOutcome.Synced, (await _laptop.Sync.SyncAsync(Ct)).Outcome);
        Assert.Equal(SyncOutcome.Synced, (await _desktop.Sync.SyncAsync(Ct)).Outcome);
        Assert.False(File.Exists(desktopFile));
    }

    private async Task<DesktopApp> StartDesktopAsync()
    {
        var folder = Directory.CreateTempSubdirectory("jmac-desktop-").FullName;
        _folders.Add(folder);
        return await DesktopApp.StartAsync(
            factory,
            _token,
            folder,
            Ct,
            replace: services =>
            {
                // Point both API and storage HTTP clients at the LocalStorage-backed TestServer.
                services.AddSingleton(new DesktopOptions
                {
                    DataDirectory = folder,
                    DefaultWorkingFolder = Path.Combine(folder, "work"),
                    ApiBaseUrl = _localApi.Server.BaseAddress,
                });
                services.AddSingleton<IConfigureOptions<HttpClientFactoryOptions>>(
                    new ApiServerHandlers(_localApi.Server, includeStorage: true));
            });
    }

    private static async Task<FolderEntry> GetCvFolderAsync(DesktopApp app, Guid offerId)
    {
        var files = app.Services.GetRequiredService<IOfferFiles>();
        var view = await files.GetAsync(offerId, Ct);
        var dbFactory = app.Services.GetRequiredService<Microsoft.EntityFrameworkCore.IDbContextFactory<Local.LocalDbContext>>();
        await using var db = await dbFactory.CreateDbContextAsync(Ct);
        var cvId = db.Folders.Single(f => f.OfferId == offerId && f.Kind == FolderKind.Cv).Id;
        return view.Folders.Single(f => f.Id == cvId);
    }
}
