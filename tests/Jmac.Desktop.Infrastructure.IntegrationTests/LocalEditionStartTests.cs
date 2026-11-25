using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Jmac.Desktop.Core.Accounts;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Platform;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Jmac.Desktop.Infrastructure.Data;
using Jmac.Desktop.Infrastructure.LocalApi;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.DependencyInjection;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>
/// The local edition end to end through the app's own services: they start the real API on 127.0.0.1, sign in with
/// this computer's key (no form), save the first-run profile and sync an offer; stopping leaves no API behind.
/// </summary>
public sealed class LocalEditionStartTests : IDisposable
{
    private static readonly string ApiDll = typeof(LocalEditionStartTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-local-edition-").FullName;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task App_services_start_the_api_sign_in_locally_and_sync_an_offer()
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
        var users = app.GetRequiredService<IUserClient>();
        int? apiPid = null;
        try
        {
            var started = await localApi.StartAsync(Ct);
            Assert.True(started.Ready, started.Message);
            apiPid = ListeningProcess(port);

            // No sign-in form: the key the API wrote into the data folder is enough.
            Assert.True(await auth.RestoreAsync(Ct));
            Assert.Equal(SignInMethod.Local, auth.Current?.Method);
            Assert.False(auth.Methods.Microsoft);

            await users.UpdateOwnerAsync(new OwnerProfile("Ada Lovelace", "ada@example.com", "en"), Ct);
            var me = await users.GetCurrentUserAsync(Ct);
            Assert.Equal(("Ada Lovelace", "ada@example.com", "en"), (me.DisplayName, me.Email, me.PreferredLanguage));

            var offer = await app.GetRequiredService<IOfferClient>().CreateAsync(
                new NewOffer(null, "Local Engineer", "On This Computer", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct);
            var sync = await app.GetRequiredService<OfferSync>().SyncAsync(Ct);
            Assert.Equal(SyncOutcome.Synced, sync.Outcome);
            Assert.Contains(await app.GetRequiredService<IOfferStore>().GetOffersAsync(Ct), o => o.Id == offer.Summary.Id);
        }
        finally
        {
            await localApi.StopAsync(CancellationToken.None);
        }

        Assert.NotNull(apiPid);
        Assert.False(IsAlive(apiPid.Value), $"The local API (PID {apiPid}) is still running after the app stopped it.");
    }

    [Fact]
    public async Task The_account_keys_and_offers_are_there_after_the_data_folder_moved()
    {
        var legacy = Path.Combine(_folder, "old", "Data");
        var current = Path.Combine(_folder, "JustMakeAwsomeCv");
        Guid offerId;
        Guid ownerId;
        await using (var before = await StartAppAsync(legacy))
        {
            try
            {
                ownerId = (await before.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct)).Id;
                offerId = (await before.GetRequiredService<IOfferClient>().CreateAsync(
                    new NewOffer(null, "Before The Move", "On This Computer", null, WorkMode.Remote, null, StageId.Applied), Guid.CreateVersion7(), Ct)).Summary.Id;
                Assert.Equal(SyncOutcome.Synced, (await before.GetRequiredService<OfferSync>().SyncAsync(Ct)).Outcome);
            }
            finally
            {
                await before.GetRequiredService<ILocalApi>().StopAsync(CancellationToken.None);
            }
        }

        SqliteConnection.ClearAllPools();
        Assert.Equal(new DataFolderResult(current, DataFolderState.Moved), new DataFolder(current, legacy).Prepare());

        await using var after = await StartAppAsync(current);
        try
        {
            // The same owner with the moved key, and the offer both in the local copy and in the API's database.
            Assert.Equal(ownerId, (await after.GetRequiredService<IUserClient>().GetCurrentUserAsync(Ct)).Id);
            Assert.Contains(await after.GetRequiredService<IOfferStore>().GetOffersAsync(Ct), o => o.Id == offerId);
            await after.GetRequiredService<LocalAccountData>().ResetLocalCopyAsync(Ct);
            Assert.Equal(SyncOutcome.Synced, (await after.GetRequiredService<OfferSync>().SyncAsync(Ct)).Outcome);
            Assert.Contains(await after.GetRequiredService<IOfferStore>().GetOffersAsync(Ct), o => o.Id == offerId);
        }
        finally
        {
            await after.GetRequiredService<ILocalApi>().StopAsync(CancellationToken.None);
        }
    }

    [Fact]
    public async Task Opens_the_web_app_and_pairs_the_extension_when_the_api_serves_the_web_app()
    {
        var port = FreePort();
        var webApp = Directory.CreateDirectory(Path.Combine(_folder, "wwwroot")).FullName;
        await File.WriteAllTextAsync(Path.Combine(webApp, "index.html"), "<!doctype html><title>web app</title>", Ct);
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = _folder,
            DefaultWorkingFolder = Path.Combine(_folder, "work"),
            ApiBaseUrl = new Uri($"http://127.0.0.1:{port}/"),
            LocalEdition = true,
            LocalApiPort = port,
            LocalApiExecutable = ApiDll,
        });
        services.AddSingleton<INetworkStatus, SwitchableNetwork>();
        services.AddSingleton(new LocalApiOptions
        {
            DataDirectory = _folder,
            Port = port,
            ExecutablePath = ApiDll,
            ExtraEnvironment = new Dictionary<string, string> { ["WebApp__RootPath"] = webApp },
        });
        await using var app = services.BuildServiceProvider();
        await app.MigrateLocalDatabaseAsync(Ct);
        var localApi = app.GetRequiredService<ILocalApi>();
        try
        {
            var started = await localApi.StartAsync(Ct);
            Assert.True(started.Ready, started.Message);
            Assert.True(await app.GetRequiredService<IAuthService>().RestoreAsync(Ct));
            var admin = app.GetRequiredService<ILocalAdminClient>();

            var ticket = await admin.CreateBrowserTicketAsync(Ct);
            var pairing = await admin.CreatePairingCodeAsync(Ct);

            Assert.Equal(8, pairing.Code.Length);
            using var browser = new HttpClient { BaseAddress = localApi.BaseAddress };
            Assert.Contains("web app", await browser.GetStringAsync(new Uri("signin", UriKind.Relative), Ct), StringComparison.Ordinal);
            using var exchange = new StringContent($$"""{"ticket":"{{ticket.Ticket}}","name":"Test"}""", Encoding.UTF8, "application/json");
            var token = await browser.PostAsync(new Uri("api/v1/local/tickets/exchange", UriKind.Relative), exchange, Ct);
            Assert.Equal(HttpStatusCode.OK, token.StatusCode);
            Assert.Single(await admin.ListClientsAsync(Ct));
        }
        finally
        {
            await localApi.StopAsync(CancellationToken.None);
        }
    }

    private static async Task<ServiceProvider> StartAppAsync(string dataDirectory)
    {
        var port = FreePort();
        var services = new ServiceCollection().AddDesktopInfrastructure(new DesktopOptions
        {
            DataDirectory = dataDirectory,
            DefaultWorkingFolder = Path.Combine(Path.GetDirectoryName(dataDirectory)!, "work"),
            ApiBaseUrl = new Uri($"http://127.0.0.1:{port}/"),
            LocalEdition = true,
            LocalApiPort = port,
            LocalApiExecutable = ApiDll,
        });
        services.AddSingleton<INetworkStatus, SwitchableNetwork>();
        var app = services.BuildServiceProvider();
        await app.MigrateLocalDatabaseAsync(Ct);
        var started = await app.GetRequiredService<ILocalApi>().StartAsync(Ct);
        Assert.True(started.Ready, started.Message);
        Assert.True(await app.GetRequiredService<IAuthService>().RestoreAsync(Ct));
        return app;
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
            // A log file may still be closing.
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>The process that holds the API's port (the API this test's services started).</summary>
    private static int? ListeningProcess(int port) =>
        OperatingSystem.IsWindows() ? ListeningProcessOnWindows(port) : ListeningProcessOnLinux(port);

    private static int? ListeningProcessOnLinux(int port)
    {
        // LISTEN 0 512 127.0.0.1:47820 0.0.0.0:* users:(("dotnet",pid=1234,fd=200))
        using var ss = Process.Start(new ProcessStartInfo("ss", "-H -ltnp") { RedirectStandardOutput = true, UseShellExecute = false })!;
        var output = ss.StandardOutput.ReadToEnd();
        ss.WaitForExit();
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 6 && parts[3] == $"127.0.0.1:{port}")
            {
                var id = parts[5].Split("pid=")[^1].Split(',')[0];
                return int.TryParse(id, out var pid) ? pid : null;
            }
        }

        return null;
    }

    private static int? ListeningProcessOnWindows(int port)
    {
        using var netstat = Process.Start(new ProcessStartInfo("netstat", "-ano -p tcp") { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true })!;
        var output = netstat.StandardOutput.ReadToEnd();
        netstat.WaitForExit();
        foreach (var line in output.Split('\n'))
        {
            var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 5 && parts[1] == $"127.0.0.1:{port}" && parts[3] == "LISTENING" && int.TryParse(parts[4], out var pid))
            {
                return pid;
            }
        }

        return null;
    }

    private static bool IsAlive(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return !process.WaitForExit(TimeSpan.FromSeconds(5));
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
