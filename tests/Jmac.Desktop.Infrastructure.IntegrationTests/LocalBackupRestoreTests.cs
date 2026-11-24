using System.Net;
using System.Net.Sockets;
using System.Reflection;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.LocalApi;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Win32;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// Integration tests for local edition settings against a real <c>Jmac.Api</c> process:
/// on-demand backup + offline restore (stop API, replace database, restart API), port change, and HKCU Run auto-start.
/// </summary>
public sealed class LocalBackupRestoreTests : IDisposable
{
    private static readonly string ApiDll = typeof(LocalBackupRestoreTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-local-restore-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Backup_and_restore_replaces_the_database_while_restarting_the_real_api()
    {
        var port = FreePort();
        var address = new Uri($"http://127.0.0.1:{port}/");
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = _folder,
            DefaultWorkingFolder = Path.Combine(_folder, "work"),
            ApiBaseUrl = address,
            LocalEdition = true,
            LocalApiPort = port,
            LocalApiExecutable = ApiDll,
        });
        services.AddSingleton<INetworkStatus, SwitchableNetwork>();
        await using var app = services.BuildServiceProvider();
        await app.MigrateLocalDatabaseAsync(Ct);

        var localApi = app.GetRequiredService<ILocalApi>();
        var auth = app.GetRequiredService<IAuthService>();
        var admin = app.GetRequiredService<ILocalAdminClient>();
        var data = app.GetRequiredService<ILocalDataManager>();
        var offers = app.GetRequiredService<IOfferClient>();
        var sync = app.GetRequiredService<OfferSync>();

        try
        {
            Assert.True((await localApi.StartAsync(Ct)).Ready);
            Assert.True(await auth.RestoreAsync(Ct));

            // 1. Create an offer before taking a backup.
            var before = await offers.CreateAsync(
                new NewOffer(null, "Before Backup Role", "Alpha Corp", null, WorkMode.Remote, null, StageId.Applied),
                Guid.CreateVersion7(),
                Ct);

            var backup = await admin.CreateBackupAsync(Ct);
            Assert.NotEmpty(backup.FileName);
            Assert.Contains(await admin.ListBackupsAsync(Ct), b => b.FileName == backup.FileName);

            // 2. Create a second offer after the backup and sync so the desktop/MCP copy reaches version T > V0.
            var after = await offers.CreateAsync(
                new NewOffer(null, "After Backup Role", "Beta Corp", null, WorkMode.Remote, null, StageId.Applied),
                Guid.CreateVersion7(),
                Ct);

            var store = app.GetRequiredService<IOfferStore>();
            Assert.Equal(SyncOutcome.Synced, (await sync.SyncAsync(Ct)).Outcome);
            var localBeforeRestore = await store.GetOffersAsync(Ct);
            Assert.Contains(localBeforeRestore, o => o.Id == before.Summary.Id);
            Assert.Contains(localBeforeRestore, o => o.Id == after.Summary.Id);

            // 3. Restore the backup: saves a safety backup, stops API, replaces server/jmac.db, restarts API, resets offline copy & sync cursor.
            var restored = await data.RestoreBackupAsync(backup.FileName, Ct);
            Assert.True(restored.Ready, restored.Message);

            // 4. Create a new offer on the restored server (its version V0 + 1 <= old token T) and sync again.
            var afterRestore = await offers.CreateAsync(
                new NewOffer(null, "Post-Restore Role", "Gamma Corp", null, WorkMode.Remote, null, StageId.Applied),
                Guid.CreateVersion7(),
                Ct);
            Assert.Equal(SyncOutcome.Synced, (await sync.SyncAsync(Ct)).Outcome);

            // Desktop/MCP SQLite store must match the server: before + afterRestore present, post-backup offer gone.
            var localAfterRestore = await store.GetOffersAsync(Ct);
            Assert.Contains(localAfterRestore, o => o.Id == before.Summary.Id);
            Assert.Contains(localAfterRestore, o => o.Id == afterRestore.Summary.Id);
            Assert.DoesNotContain(localAfterRestore, o => o.Id == after.Summary.Id);

            // 5. Path traversal and non-SQLite files are refused.
            await Assert.ThrowsAsync<ArgumentException>(() => data.RestoreBackupAsync("../jmac.db", Ct));
            var bogus = Path.Combine(_folder, "server", "backups", "not-sqlite.db");
            await File.WriteAllTextAsync(bogus, "not a sqlite file", Ct);
            await Assert.ThrowsAsync<InvalidOperationException>(() => data.RestoreBackupAsync("not-sqlite.db", Ct));

            // 6. Ticket, pairing code, client list and sign-out-everywhere round-trip through the real API.
            var ticket = await admin.CreateBrowserTicketAsync(Ct);
            Assert.NotEmpty(ticket.Ticket);
            var pairing = await admin.CreatePairingCodeAsync(Ct);
            Assert.Equal(8, pairing.Code.Length);
            Assert.Empty(await admin.ListClientsAsync(Ct));
            Assert.Equal(0, await admin.SignOutEverywhereAsync(Ct));

            // 7. Port change restarts the API on a new port and keeps authenticated calls working.
            var newPort = FreePort();
            var switched = await localApi.ChangePortAsync(newPort, Ct);
            Assert.True(switched.Ready, switched.Message);
            Assert.Equal(newPort, localApi.Port);
            var me = await app.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct);
            Assert.NotNull(me);
        }
        finally
        {
            await localApi.StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public void Windows_auto_start_writes_and_removes_minimized_run_entry()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var testKey = $@"SOFTWARE\JustMakeAwsomeCv_Test_{Guid.NewGuid():N}";
        try
        {
            var autoStart = new WindowsAutoStart(testKey, "JustMakeAwsomeCv", () => @"C:\Apps\Jmac.Desktop.exe");
            Assert.True(autoStart.Supported);
            Assert.False(autoStart.IsEnabled());

            autoStart.SetEnabled(true);
            Assert.True(autoStart.IsEnabled());

            using (var key = Registry.CurrentUser.OpenSubKey(testKey))
            {
                Assert.Equal("\"C:\\Apps\\Jmac.Desktop.exe\" --minimized", key?.GetValue("JustMakeAwsomeCv"));
            }

            autoStart.SetEnabled(false);
            Assert.False(autoStart.IsEnabled());
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testKey, throwOnMissingSubKey: false);
        }
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // Best-effort cleanup.
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }
}
