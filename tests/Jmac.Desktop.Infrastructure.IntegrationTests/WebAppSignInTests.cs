using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Infrastructure.LocalApi;
using Jmac.SharedKernel.Local;
using Microsoft.Data.Sqlite;
using Microsoft.Win32;

namespace Jmac.Desktop.Infrastructure.IntegrationTests;

/// <summary>The web app's sign-in button: the app's own address and what a second start of the app does with it.</summary>
public sealed class WebAppSignInTests : IDisposable
{
    private static readonly string ApiDll = typeof(WebAppSignInTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _folder = Directory.CreateTempSubdirectory("jmac-web-sign-in-").FullName;
    private readonly List<Uri> _opened = [];

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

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

    private WebAppOpener Opener() => new(_folder, _opened.Add);

    [Fact]
    public async Task Opens_the_web_app_signed_in_through_the_api_that_runs()
    {
        await using var host = Host();
        Assert.Equal(LocalApiState.Ready, (await host.StartAsync(Ct)).State);
        SharedConnection.From(host.BaseAddress).Save(_folder);

        Assert.True(await Opener().TryOpenAsync("/offers", TimeSpan.Zero, Ct));

        await AssertSignsInAsync(host.BaseAddress, "/offers");
    }

    [Fact]
    public async Task Waits_for_the_api_of_an_app_that_is_just_starting()
    {
        await using var host = Host();
        SharedConnection.From(host.BaseAddress).Save(_folder);
        var opening = Opener().TryOpenAsync("/cvs", TimeSpan.FromSeconds(60), Ct);
        await Task.Delay(500, Ct);
        Assert.False(opening.IsCompleted);

        Assert.Equal(LocalApiState.Ready, (await host.StartAsync(Ct)).State);

        Assert.True(await opening);
        await AssertSignsInAsync(host.BaseAddress, "/cvs");
    }

    [Fact]
    public async Task Without_the_api_or_the_key_the_app_starts_instead()
    {
        SharedConnection.From(new Uri($"http://127.0.0.1:{FreePort()}/")).Save(_folder);
        Assert.False(await Opener().TryOpenAsync("/cvs", TimeSpan.Zero, Ct));

        using var server = new ServerStub("/health/ready");
        SharedConnection.From(server.Address).Save(_folder);
        Assert.False(await Opener().TryOpenAsync("/cvs", TimeSpan.Zero, Ct));
        Assert.Empty(_opened);
        Assert.Equal(["/health/ready"], server.Paths);
    }

    [Fact]
    public async Task The_key_is_sent_to_this_computer_only_whatever_the_connection_file_says()
    {
        Directory.CreateDirectory(Path.Combine(_folder, "server"));
        await File.WriteAllBytesAsync(LocalDataPaths.ClientKeyPath(_folder), LocalClientSecret.Protect(new byte[LocalClientSecret.ByteLength]), Ct);
        using var server = new ServerStub("/health/ready");
        // A name that is not this computer, on the stub's port.
        SharedConnection.From(new Uri($"http://jmac.invalid:{server.Address.Port}/")).Save(_folder);

        using var usual = new ServerStub("/health/ready");

        Assert.False(await new WebAppOpener(_folder, _opened.Add, usual.Address.Port).TryOpenAsync("/cvs", TimeSpan.Zero, Ct));

        // The usual port of this computer was asked instead, never the address from the file.
        Assert.Empty(server.Paths);
        Assert.Equal(["/health/ready", "/api/v1/local/token"], usual.Paths);
    }

    [Fact]
    public void Registers_and_removes_the_apps_address_for_the_current_user()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "Windows registry.");
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        var classes = $@"SOFTWARE\JustMakeAwsomeCv_Test_{Guid.NewGuid():N}";
        try
        {
            var protocol = new WebAppProtocol(classes, () => @"C:\Apps\My Folder\Jmac.Desktop.exe");
            protocol.Register();
            protocol.Register();

            Assert.Equal(string.Empty, Value(classes + @"\justmakeawsomecv", "URL Protocol"));
            Assert.Equal("\"C:\\Apps\\My Folder\\Jmac.Desktop.exe\" \"%1\"", Value(classes + @"\justmakeawsomecv\shell\open\command", null));

            // Another installation took it over: it keeps it.
            new WebAppProtocol(classes, () => @"C:\Other\Jmac.Desktop.exe").Register();
            protocol.Unregister();
            Assert.Equal("\"C:\\Other\\Jmac.Desktop.exe\" \"%1\"", Value(classes + @"\justmakeawsomecv\shell\open\command", null));

            new WebAppProtocol(classes, () => @"C:\Other\Jmac.Desktop.exe").Unregister();
            using var gone = Registry.CurrentUser.OpenSubKey(classes + @"\justmakeawsomecv");
            Assert.Null(gone);
            protocol.Unregister();
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(classes, throwOnMissingSubKey: false);
        }
    }

    private static string? Value(string path, string? name)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        using var key = Registry.CurrentUser.OpenSubKey(path);
        return key?.GetValue(name) as string;
    }

    private LocalApiHost Host()
    {
        var webApp = Directory.CreateDirectory(Path.Combine(_folder, "wwwroot")).FullName;
        File.WriteAllText(Path.Combine(webApp, "index.html"), "<!doctype html>");
        return new LocalApiHost(new LocalApiOptions
        {
            DataDirectory = _folder,
            Port = FreePort(),
            ExecutablePath = ApiDll,
            StartupTimeout = TimeSpan.FromSeconds(60),
            ExtraEnvironment = new Dictionary<string, string> { ["WebApp__RootPath"] = webApp },
        });
    }

    /// <summary>The opened address is the sign-in page with the page to return to, and its ticket gives a browser token.</summary>
    private async Task AssertSignsInAsync(Uri baseAddress, string page)
    {
        var address = Assert.Single(_opened);
        Assert.StartsWith($"{baseAddress}signin?redirect={Uri.EscapeDataString(page)}#ticket=", address.AbsoluteUri, StringComparison.Ordinal);
        var ticket = Uri.UnescapeDataString(address.Fragment["#ticket=".Length..]);
        using var browser = new HttpClient { BaseAddress = baseAddress };
        using var body = new StringContent(JsonSerializer.Serialize(new { ticket, name = "Test" }), Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.OK, (await browser.PostAsync(new Uri("api/v1/local/tickets/exchange", UriKind.Relative), body, Ct)).StatusCode);
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    /// <summary>A server of this computer that answers 200 to one path and notes what it was asked.</summary>
    private sealed class ServerStub : IDisposable
    {
        private readonly HttpListener _listener = new();

        public ServerStub(string ready)
        {
            Address = new Uri($"http://127.0.0.1:{FreePort()}/");
            _listener.Prefixes.Add(Address.AbsoluteUri);
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    try
                    {
                        var context = await _listener.GetContextAsync();
                        Paths.Add(context.Request.Url!.AbsolutePath);
                        context.Response.StatusCode = context.Request.Url.AbsolutePath == ready ? 200 : 404;
                        context.Response.Close();
                    }
                    catch (Exception exception) when (exception is HttpListenerException or ObjectDisposedException)
                    {
                        return;
                    }
                }
            });
        }

        public Uri Address { get; }

        public List<string> Paths { get; } = [];

        public void Dispose() => _listener.Close();
    }
}
