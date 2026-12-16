using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Ai;
using Jmac.Desktop.Core.Cvs;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Updates;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Local;
using Jmac.Desktop.Infrastructure.LocalApi;
using Jmac.Desktop.Infrastructure.Mcp;
using Jmac.Desktop.Infrastructure.Updates;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Velopack.Locators;
using Velopack.Sources;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The check before every release: version N is in use with data, finds version N+1 in a local feed, downloads it and
/// restarts into it. Afterwards every part has the new version and nothing of the user's is lost. The app's own
/// services, the real API process, real packages and real files; only the folder swap is done here instead of by
/// Velopack's Update.exe, which needs an installed app (docs/setup/desktop-release.md lists what is left to check by hand).
/// </summary>
public sealed class WholeUpdateTests : IDisposable
{
    private const string AppId = "JustMakeAwsomeCv";
    private const string Old = "1.4.0";
    private const string New = "1.5.0";
    private const string ExtensionOrigin = "chrome-extension://abcdefghijklmnopabcdefghijklmnop";

    private static readonly string ApiDll = typeof(WholeUpdateTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private static readonly byte[] Pdf = Encoding.ASCII.GetBytes("%PDF-1.7\nkept by the update\n%%EOF");

    private readonly string _root = Directory.CreateTempSubdirectory("jmac-whole-update-").FullName;
    private readonly int _port = FreePort();

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private string App => Path.Combine(_root, "app");

    private string Data => Path.Combine(_root, "data");

    private string Work => Path.Combine(_root, "work");

    private string Feed => Path.Combine(_root, "feed");

    private string Packages => Path.Combine(_root, "packages");

    private string DatabasePath => Path.Combine(Data, "server", "jmac.db");

    private static DateTime Released(string version) => new(2026, version == Old ? 11 : 12, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task An_update_brings_every_part_to_the_new_version_and_keeps_everything_the_user_has()
    {
        Assert.NotEqual(LocalApiOptions.DefaultPort, _port);
        Directory.CreateDirectory(Packages);
        var oldServer = Release(Old, App);
        Guid ownerId;
        Guid offerId;
        Guid cvId;
        string browserToken;
        string extensionToken;
        string file;
        Dictionary<string, string> before;

        await using (var app = await StartAppAsync(Old, oldServer))
        {
            try
            {
                // Version N in use: an owner, an offer with a file, a CV made in the web app, settings, a key, a connected browser.
                await app.GetRequiredService<IUserClient>().UpdateOwnerAsync(new OwnerProfile("Ada Lovelace", "ada@example.com", "en"), Ct);
                ownerId = (await app.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct)).Id;
                offerId = (await app.GetRequiredService<IOfferClient>().CreateAsync(
                    new NewOffer(null, "Analyst", "Engines Ltd", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct)).Summary.Id;
                await SyncAsync(app);
                file = Path.Combine(await CvFolderAsync(app, offerId), "CV Ada.pdf");
                await File.WriteAllBytesAsync(file, Pdf, Ct);
                await SyncAsync(app);
                (browserToken, extensionToken) = await ConnectBrowserAsync(app);
                cvId = await CreateCvAsync(browserToken);
                await app.GetRequiredService<IGeminiKeyClient>().SaveAsync("an-invented-key-for-this-test", Ct);
                await app.GetRequiredService<UpdateSettings>().SetAutomaticAsync(false, Ct);
                Assert.Contains($"web app {Old}", await PageAsync(), StringComparison.Ordinal);
                Assert.Equal(AllParts(Old), await PartsAsync(app));
                Assert.DoesNotContain(await app.GetRequiredService<ILocalAdminClient>().ListBackupsAsync(Ct), backup => backup.Kind == LocalBackupKind.PreMigration);

                // Version N+1 is published and downloaded; version N goes on until the restart.
                Publish(New);
                var updates = app.GetRequiredService<IAppUpdates>();
                var found = await updates.CheckAsync(Ct);
                Assert.Equal(new AvailableUpdate(New), found);
                await updates.DownloadAsync(found!, progress: null, Ct);
                Assert.Equal(
                    [new PartVersion(AppPart.App, PartState.Waiting, Old, New), .. AllParts(Old).Skip(1)],
                    await PartsAsync(app));

                await updates.ApplyAndRestartAsync(found!, Ct);
                before = Snapshot();
                Assert.NotEmpty(before);
            }
            finally
            {
                await app.GetRequiredService<ILocalApi>().StopAsync(CancellationToken.None);
            }
        }

        // The restart: the new files with the data of the old version.
        var newServer = BuiltVersion.Copy(ApiDll, Path.Combine(_root, "expected", "Jmac.Api.dll"), New, Released(New));
        await using var updated = await StartAppAsync(New, newServer);
        try
        {
            Assert.Equal(AllParts(New), await PartsAsync(updated));
            Assert.Contains($"web app {New}", await PageAsync(), StringComparison.Ordinal);

            // The database: backed up as it was, then migrated.
            var backup = Assert.Single(
                await updated.GetRequiredService<ILocalAdminClient>().ListBackupsAsync(Ct), item => item.Kind == LocalBackupKind.PreMigration);
            var backupPath = Path.Combine(Data, "server", "backups", backup.FileName);
            Assert.Equal(0, await CountAsync(backupPath, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'profile_Proposals'"));
            Assert.Equal(1, await CountAsync(backupPath, "SELECT COUNT(*) FROM \"offers_Offers\""));
            Assert.Equal(1, await CountAsync(DatabasePath, "SELECT COUNT(*) FROM sqlite_master WHERE name = 'profile_Proposals'"));

            // The user's data, read from the new server.
            var owner = await updated.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct);
            Assert.Equal((ownerId, "Ada Lovelace"), (owner.Id, owner.DisplayName));
            Assert.Equal("Engines Ltd", (await updated.GetRequiredService<IOfferClient>().GetOfferAsync(offerId, Ct)).Summary.Company);
            var cv = await updated.GetRequiredService<ICvClient>().GetCvAsync(cvId, Ct);
            Assert.Equal("Made before the update", cv.Content.GetProperty("summary").GetString());
            Assert.True((await updated.GetRequiredService<IGeminiKeyClient>().GetAsync(Ct)).Configured);
            Assert.False(await updated.GetRequiredService<UpdateSettings>().GetAutomaticAsync(Ct));

            // Files, keys and the working folder are the same files, also after a sync.
            await SyncAsync(updated);
            var after = Snapshot();
            Assert.All(before, kept => Assert.Equal(kept.Value, after.GetValueOrDefault(kept.Key)));
            Assert.Equal(Pdf, await File.ReadAllBytesAsync(file, Ct));

            // The browser and its extension stay signed in, and the extension learns which version waits for it.
            using var browser = new HttpClient { BaseAddress = Address };
            Assert.Equal(HttpStatusCode.OK, (await browser.SendAsync(Request("api/v1/me", browserToken), Ct)).StatusCode);
            var waiting = await browser.SendAsync(Request("api/v1/local/extension", extensionToken, ExtensionOrigin), Ct);
            Assert.Equal(HttpStatusCode.OK, waiting.StatusCode);
            Assert.Equal(New, (await waiting.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("version").GetString());
        }
        finally
        {
            await updated.GetRequiredService<ILocalApi>().StopAsync(CancellationToken.None);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // A log file may still be closing.
        }
    }

    private Uri Address => new($"http://127.0.0.1:{_port}/");

    private static PartVersion[] AllParts(string version) =>
        [.. Enum.GetValues<AppPart>().Select(part => new PartVersion(part, PartState.Current, version))];

    private static async Task<IReadOnlyList<PartVersion>> PartsAsync(IServiceProvider app) =>
        await app.GetRequiredService<IInstalledParts>().ReadAsync(Ct);

    private static async Task SyncAsync(IServiceProvider app) =>
        Assert.Equal(SyncOutcome.Synced, (await app.GetRequiredService<OfferSync>().SyncAsync(Ct)).Outcome);

    /// <summary>The app of a version, as it starts: its services, the local database, its server and the local sign-in.</summary>
    private async Task<ServiceProvider> StartAppAsync(string version, string serverVersion)
    {
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = Data,
            DefaultWorkingFolder = Work,
            ApiBaseUrl = Address,
            LocalEdition = true,
            LocalApiPort = _port,
            McpServerDirectory = Path.Combine(App, "mcp"),
            ExtensionDirectory = Path.Combine(App, "extension"),
        });
        services.AddSingleton<INetworkStatus, SwitchableNetwork>();
        services.AddSingleton(new LocalApiOptions
        {
            DataDirectory = Data,
            Port = _port,
            ExecutablePath = Path.Combine(App, "api", "Jmac.Api.dll"),
            ExpectedVersion = serverVersion,
            StartupTimeout = TimeSpan.FromSeconds(45),
            ShutdownTimeout = TimeSpan.FromSeconds(10),
        });
        services.AddSingleton<IAppUpdates>(provider => new VelopackUpdates(
            new SimpleFileSource(Directory.CreateDirectory(Feed)),
            new TestVelopackLocator(AppId, version, Packages, logger: null),
            NullLogger.Instance,
            provider.GetRequiredService<LocalApiUpdateStop>(),
            apply: (_, asset) => ReplaceApp(asset.Version.ToString())));
        var app = services.BuildServiceProvider();
        await app.MigrateLocalDatabaseAsync(Ct);
        var started = await app.GetRequiredService<ILocalApi>().StartAsync(Ct);
        Assert.True(started.Ready, started.Message);
        Assert.True(await app.GetRequiredService<IAuthService>().RestoreAsync(Ct));
        return app;
    }

    /// <summary>The files of a release, as the release script lays them out; returns the whole version its server reports.</summary>
    private static string Release(string version, string folder)
    {
        var written = Released(version);
        var built = Path.GetDirectoryName(ApiDll)!;
        foreach (var source in Directory.GetFiles(built, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, "api", Path.GetRelativePath(built, source));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(source, target);
        }

        var server = BuiltVersion.Copy(ApiDll, Path.Combine(folder, "api", "Jmac.Api.dll"), version, written);
        Write(Path.Combine(folder, "api", "wwwroot", "index.html"), $"<!doctype html><title>web app {version}</title>");
        Write(Path.Combine(folder, "extension", "manifest.json"), $$"""{"manifest_version":3,"version":"{{version}}"}""");
        Write(Path.Combine(folder, "Jmac.Desktop.exe"), $"app {version}");

        // Never started here: any built assembly with a version stands in for the MCP server's program.
        BuiltVersion.Copy(ApiDll, Path.Combine(folder, "mcp", McpServerSetup.ExecutableName), version, written);
        return server;

        void Write(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            File.SetLastWriteTimeUtc(path, written);
        }
    }

    /// <summary>A full package as vpk makes it and the feed that names it (of every channel: the default one depends on the system).</summary>
    private void Publish(string version)
    {
        var folder = Path.Combine(_root, "publish");
        Release(version, folder);
        var package = Path.Combine(Directory.CreateDirectory(Feed).FullName, PackageName(version));
        using (var zip = ZipFile.Open(package, ZipArchiveMode.Create))
        {
            using (var nuspec = new StreamWriter(zip.CreateEntry($"{AppId}.nuspec").Open(), Encoding.UTF8))
            {
                nuspec.Write($"""
                    <?xml version="1.0" encoding="utf-8"?>
                    <package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd">
                      <metadata>
                        <id>{AppId}</id>
                        <version>{version}</version>
                        <title>{AppId}</title>
                        <authors>{AppId}</authors>
                        <description>{AppId}</description>
                        <mainExe>Jmac.Desktop.exe</mainExe>
                      </metadata>
                    </package>
                    """);
            }

            foreach (var file in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
            {
                zip.CreateEntryFromFile(file, PackagedApp + Path.GetRelativePath(folder, file).Replace('\\', '/'), CompressionLevel.Fastest);
            }
        }

        Directory.Delete(folder, recursive: true);
        var bytes = File.ReadAllBytes(package);
        var feed = JsonSerializer.Serialize(new
        {
            Assets = new[]
            {
                new
                {
                    PackageId = AppId,
                    Version = version,
                    Type = "Full",
                    FileName = Path.GetFileName(package),
#pragma warning disable CA5350 // The feed format has a SHA-1 field; vpk writes both hashes.
                    SHA1 = Convert.ToHexString(SHA1.HashData(bytes)),
#pragma warning restore CA5350
                    SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    Size = bytes.LongLength,
                },
            },
        });
        foreach (var channel in new[] { "win", "osx", "linux" })
        {
            File.WriteAllText(Path.Combine(Feed, $"releases.{channel}.json"), feed);
        }
    }

    private const string PackagedApp = "lib/app/";

    private static string PackageName(string version) => $"{AppId}-{version}-full.nupkg";

    /// <summary>
    /// What Update.exe does once the app is closed: the folder of the old version makes place for the downloaded one. The
    /// server must be stopped by now, or its files could not be deleted. Version N also gets the database of its time: it
    /// did not know the latest migration of the profile yet.
    /// </summary>
    private void ReplaceApp(string version)
    {
        TakeBackLatestProfileMigration();
        Directory.Delete(App, recursive: true);
        using var zip = ZipFile.OpenRead(Path.Combine(Packages, PackageName(version)));
        foreach (var entry in zip.Entries.Where(entry => entry.FullName.StartsWith(PackagedApp, StringComparison.Ordinal)))
        {
            var target = Path.Combine(App, entry.FullName[PackagedApp.Length..]);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target);
        }
    }

    private void TakeBackLatestProfileMigration()
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = DatabasePath, Pooling = false }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            DROP TABLE "profile_Proposals";
            DROP TABLE "profile_ProposalSettings";
            """;
        command.ExecuteNonQuery();
        command.CommandText = """DELETE FROM "__EFMigrationsHistory_profile" WHERE "MigrationId" LIKE '%ProfileProposals'""";
        Assert.Equal(1, command.ExecuteNonQuery());
    }

    private static async Task<long> CountAsync(string database, string query)
    {
        await using var connection = new SqliteConnection(
            new SqliteConnectionStringBuilder { DataSource = database, Mode = SqliteOpenMode.ReadOnly, Pooling = false }.ToString());
        await connection.OpenAsync(Ct);
        await using var command = connection.CreateCommand();
#pragma warning disable CA2100 // The queries are constants of this test.
        command.CommandText = query;
#pragma warning restore CA2100
        return (long)(await command.ExecuteScalarAsync(Ct))!;
    }

    private static async Task<string> CvFolderAsync(IServiceProvider app, Guid offerId)
    {
        var view = await app.GetRequiredService<IOfferFiles>().GetAsync(offerId, Ct);
        await using var db = await app.GetRequiredService<IDbContextFactory<LocalDbContext>>().CreateDbContextAsync(Ct);
        var cvFolder = await db.Folders.SingleAsync(folder => folder.OfferId == offerId && folder.Kind == FolderKind.Cv, Ct);
        return view.Folders.Single(folder => folder.Id == cvFolder.Id).Path;
    }

    /// <summary>The web app signed in with a ticket and the extension paired with a code, as in a browser.</summary>
    private async Task<(string Browser, string Extension)> ConnectBrowserAsync(IServiceProvider app)
    {
        var admin = app.GetRequiredService<ILocalAdminClient>();
        using var browser = new HttpClient { BaseAddress = Address };

        var ticket = await admin.CreateBrowserTicketAsync(Ct);
        using var exchange = JsonContent.Create(new { ticket = ticket.Ticket, name = "Browser" });
        var signedIn = await browser.PostAsync(new Uri("api/v1/local/tickets/exchange", UriKind.Relative), exchange, Ct);

        var code = await admin.CreatePairingCodeAsync(Ct);
        using var pair = new HttpRequestMessage(HttpMethod.Post, new Uri("api/v1/local/pair", UriKind.Relative))
        {
            Content = JsonContent.Create(new { code = code.Code, name = "Extension" }),
        };
        pair.Headers.Add("Origin", ExtensionOrigin);
        return (await TokenAsync(signedIn), await TokenAsync(await browser.SendAsync(pair, Ct)));

        static async Task<string> TokenAsync(HttpResponseMessage response)
        {
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            return (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("accessToken").GetString()!;
        }
    }

    private async Task<Guid> CreateCvAsync(string token)
    {
        using var browser = new HttpClient { BaseAddress = Address };
        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("api/v1/cvs", UriKind.Relative))
        {
            Content = JsonContent.Create(new
            {
                name = "Main CV",
                content = new { settings = new { template = "ats", lang = "en" }, summary = "Made before the update", experience = Array.Empty<object>() },
                isMaster = true,
            }),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var created = await browser.SendAsync(request, Ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        return (await created.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("id").GetGuid();
    }

    private async Task<string> PageAsync()
    {
        using var browser = new HttpClient { BaseAddress = Address };
        return await browser.GetStringAsync(new Uri("signin", UriKind.Relative), Ct);
    }

    private static HttpRequestMessage Request(string path, string token, string? origin = null)
    {
        var request = new HttpRequestMessage(HttpMethod.Get, new Uri(path, UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (origin is not null)
        {
            request.Headers.Add("Origin", origin);
        }

        return request;
    }

    /// <summary>What the server keeps next to its database (files, keys, the protected API key) and the working folder, by content.</summary>
    private Dictionary<string, string> Snapshot()
    {
        var server = Path.Combine(Data, "server");
        return Directory.GetFiles(server, "*", SearchOption.AllDirectories)
            .Where(path => Path.GetRelativePath(server, path).Split(Path.DirectorySeparatorChar)[0] is var first
                && first is not ("logs" or "backups")
                && !first.StartsWith("jmac.db", StringComparison.Ordinal))
            .Concat(Directory.GetFiles(Work, "*", SearchOption.AllDirectories))
            .ToDictionary(path => Path.GetRelativePath(_root, path), path => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path))));
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
