using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Infrastructure.Api;
using Jmac.SharedKernel.Local;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>
/// Opens the web app signed in through the local API that already runs, without starting the app: what a second start of
/// the app does with the web app's sign-in address.
/// </summary>
public sealed class WebAppOpener
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(250);

    private readonly string _dataDirectory;
    private readonly Action<Uri> _open;
    private readonly int _defaultPort;

    public WebAppOpener(string dataDirectory)
        : this(dataDirectory, OpenInBrowser)
    {
    }

    internal WebAppOpener(string dataDirectory, Action<Uri> open, int defaultPort = LocalPortSettings.DefaultPort)
    {
        _defaultPort = defaultPort;
        _dataDirectory = dataDirectory;
        _open = open;
    }

    /// <summary>
    /// True when the web app was opened. Waits up to <paramref name="patience"/> for the API of an app that is just
    /// starting. Best-effort: never throws, so the app can start normally instead.
    /// </summary>
    public async Task<bool> TryOpenAsync(string returnPath, TimeSpan patience, CancellationToken cancellationToken = default)
    {
        try
        {
            // Only this computer, whatever the file says: the secret goes to this address.
            var baseAddress = new Uri(string.Create(CultureInfo.InvariantCulture, $"http://127.0.0.1:{Port()}/"));
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
            var waited = Stopwatch.StartNew();
            while (!await IsReadyAsync(http, baseAddress, cancellationToken))
            {
                if (waited.Elapsed >= patience)
                {
                    return false;
                }

                await Task.Delay(PollInterval, cancellationToken);
            }

            if (await CreateTicketAsync(http, baseAddress, cancellationToken) is not { } ticket)
            {
                return false;
            }

            _open(LocalWebAppUrl.ForTicket(baseAddress, ticket, returnPath));
            return true;
        }
        catch (Exception exception) when (exception is HttpRequestException or JsonException or Win32Exception or InvalidOperationException or OperationCanceledException)
        {
            return false;
        }
    }

    private int Port() =>
        SharedConnection.Read(_dataDirectory)?.ApiBaseUrl is { IsLoopback: true, Port: >= LocalPortSettings.MinPort and <= LocalPortSettings.MaxPort } address
            ? address.Port
            : _defaultPort;

    private static async Task<bool> IsReadyAsync(HttpClient http, Uri baseAddress, CancellationToken cancellationToken)
    {
        try
        {
            using var response = await http.GetAsync(new Uri(baseAddress, "health/ready"), cancellationToken);
            return response.IsSuccessStatusCode;
        }
        catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private async Task<string?> CreateTicketAsync(HttpClient http, Uri baseAddress, CancellationToken cancellationToken)
    {
        if (LocalClientSecret.TryReadBase64(LocalDataPaths.ClientKeyPath(_dataDirectory)) is not { } secret)
        {
            return null;
        }

        using var token = await http.PostAsJsonAsync(
            new Uri(baseAddress, "api/v1/local/token"), new LocalTokenRequestDto(secret), JmacApiJsonContext.Default.LocalTokenRequestDto, cancellationToken);
        if (!token.IsSuccessStatusCode
            || await token.Content.ReadFromJsonAsync(JmacApiJsonContext.Default.LocalTokenDto, cancellationToken) is not { } owner)
        {
            return null;
        }

        using var request = new HttpRequestMessage(HttpMethod.Post, new Uri(baseAddress, "api/v1/local/tickets"));
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", owner.AccessToken);
        request.Content = JsonContent.Create(new LocalClientRequestDto(), JmacApiJsonContext.Default.LocalClientRequestDto);
        using var ticket = await http.SendAsync(request, cancellationToken);
        return ticket.IsSuccessStatusCode
            ? (await ticket.Content.ReadFromJsonAsync(JmacApiJsonContext.Default.LocalTicketDto, cancellationToken))?.Ticket
            : null;
    }

    private static void OpenInBrowser(Uri address)
    {
        using var browser = Process.Start(new ProcessStartInfo(address.AbsoluteUri) { UseShellExecute = true });
    }
}
