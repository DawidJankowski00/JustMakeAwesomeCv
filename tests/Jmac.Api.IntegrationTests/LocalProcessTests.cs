using System.Diagnostics;
using System.Net;
using System.Net.Http.Headers;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using Jmac.Api.Auth;
using Jmac.Api.IntegrationTests.Infrastructure;
using Jmac.Api.Local;

namespace Jmac.Api.IntegrationTests;

/// <summary>
/// The local API as the desktop app starts it: its own build output run as a process on a real port, against the
/// test database. Covers what only a real Kestrel shows: loopback binding, a taken port, shutting down.
/// </summary>
public sealed class LocalProcessTests(ApiFactory factory) : IDisposable
{
    private static readonly string ApiDll = typeof(LocalProcessTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
        .Single(attribute => attribute.Key == "ApiDll").Value!;

    private readonly string _dataDirectory = Directory.CreateTempSubdirectory("jmac-local-process-").FullName;
    private readonly StringBuilder _output = new();
    private Process? _process;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public void Dispose()
    {
        if (_process is { HasExited: false })
        {
            _process.Kill(entireProcessTree: true);
            _process.WaitForExit();
        }

        _process?.Dispose();
        try
        {
            Directory.Delete(_dataDirectory, recursive: true);
        }
        catch (IOException)
        {
            // Best effort.
        }
    }

    private static int FreePort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        return ((IPEndPoint)listener.LocalEndpoint).Port;
    }

    private Process Start(int port)
    {
        var info = new ProcessStartInfo("dotnet")
        {
            WorkingDirectory = Path.GetDirectoryName(ApiDll)!,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.ArgumentList.Add(ApiDll);
        info.Environment["ASPNETCORE_ENVIRONMENT"] = LocalEnvironment.EnvironmentName;
        // Asks for every address on purpose: the local edition must still listen on loopback only.
        info.Environment["ASPNETCORE_URLS"] = $"http://0.0.0.0:{port}";
        info.Environment["Local__DataDirectory"] = _dataDirectory;
        info.Environment["Local__Port"] = port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        info.Environment["Database__MigrateOnStartup"] = "false";
        info.Environment["ConnectionStrings__jmacdb"] = factory.AppConnectionString;
        info.Environment["ConnectionStrings__jmacdb-migrations"] = factory.AdminConnectionString;
        info.Environment["ConnectionStrings__blobs"] = factory.BlobsConnectionString;
        info.Environment["PdfRenderer__BaseUrl"] = factory.PdfRenderer.Url;
        var process = Process.Start(info)!;
        process.OutputDataReceived += (_, line) => { lock (_output) { _output.AppendLine(line.Data); } };
        process.ErrorDataReceived += (_, line) => { lock (_output) { _output.AppendLine(line.Data); } };
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();
        _process = process;
        return process;
    }

    private string Output()
    {
        lock (_output)
        {
            return _output.ToString();
        }
    }

    private async Task<HttpClient> StartAndWaitAsync(int port)
    {
        var process = Start(port);
        var client = new HttpClient { BaseAddress = new Uri($"http://127.0.0.1:{port}/"), Timeout = TimeSpan.FromSeconds(5) };
        var clock = Stopwatch.StartNew();
        while (clock.Elapsed < TimeSpan.FromSeconds(60))
        {
            Assert.False(process.HasExited, $"The API exited with {(process.HasExited ? process.ExitCode : 0)}:\n{Output()}");
            try
            {
                if ((await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct)).IsSuccessStatusCode)
                {
                    return client;
                }
            }
            catch (HttpRequestException)
            {
                // Not listening yet.
            }

            await Task.Delay(200, Ct);
        }

        throw new TimeoutException($"The API did not start:\n{Output()}");
    }

    private static IPAddress? NetworkAddress() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(network => network.OperationalStatus == OperationalStatus.Up && network.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(network => network.GetIPProperties().UnicastAddresses)
            .Select(unicast => unicast.Address)
            .FirstOrDefault(address => address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(address));

    [Fact]
    public async Task The_api_listens_on_loopback_only()
    {
        var port = FreePort();
        using var client = await StartAndWaitAsync(port);
        var network = NetworkAddress();
        Assert.SkipWhen(network is null, "This computer has no network address besides loopback.");

        using var socket = new TcpClient();
        var refused = await Assert.ThrowsAsync<SocketException>(async () => await socket.ConnectAsync(network, port, Ct));

        Assert.Equal(SocketError.ConnectionRefused, refused.SocketErrorCode);
        Assert.Contains(LocalNetwork.VersionHeader, (await client.GetAsync(new Uri("/health/live", UriKind.Relative), Ct)).Headers.Select(h => h.Key));
    }

    [Fact]
    public async Task A_taken_port_ends_the_api_with_its_exit_code_and_a_clear_line()
    {
        var port = FreePort();
        using var taken = new TcpListener(IPAddress.Loopback, port);
        taken.Start();

        var process = Start(port);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        await process.WaitForExitAsync(timeout.Token);

        Assert.Equal(LocalNetwork.PortInUseExitCode, process.ExitCode);
        Assert.Contains($"Port {port} on 127.0.0.1 is already used by another program", Output(), StringComparison.Ordinal);
        Assert.Contains(LocalNetwork.PortKey, Output(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_owner_shuts_the_process_down()
    {
        var port = FreePort();
        using var client = await StartAndWaitAsync(port);
        var secret = Convert.ToBase64String(
            LocalClientSecretStore.UnprotectBytes(await File.ReadAllBytesAsync(Path.Combine(_dataDirectory, "server", "local-client.key"), Ct)));
        var token = (await (await client.PostJsonAsync("/api/v1/local/token", new LocalTokenRequest(secret))).ReadJsonAsync<LocalTokenResponse>()).AccessToken;

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri("/api/v1/local/shutdown", UriKind.Relative));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var response = await client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(20));
        await _process!.WaitForExitAsync(timeout.Token);
        Assert.Equal(0, _process.ExitCode);
    }
}
