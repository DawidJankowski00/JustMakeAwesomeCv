using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Infrastructure.Api;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>The local edition's <see cref="ILocalApi"/>: starts the API through <see cref="LocalApiHost"/>.</summary>
internal sealed class LocalApiService(LocalApiHost host, ApiEndpoint endpoint, DesktopOptions options) : ILocalApi
{
    public bool Enabled => true;

    public string LogPath => host.Status.LogPath;

    public int Port => host.Port;

    public Uri BaseAddress => host.BaseAddress;

    public async Task<LocalApiStart> StartAsync(CancellationToken cancellationToken)
    {
        var status = await host.StartAsync(cancellationToken);
        return status.State == LocalApiState.Ready ? new LocalApiStart(true) : new LocalApiStart(false, status.Message);
    }

    public Task StopAsync(CancellationToken cancellationToken) => host.StopAsync(cancellationToken);

    public async Task<LocalApiStart> ChangePortAsync(int port, CancellationToken cancellationToken)
    {
        var status = await host.ChangePortAsync(port, cancellationToken);
        if (status.State != LocalApiState.Ready)
        {
            return new LocalApiStart(false, status.Message);
        }

        endpoint.BaseUrl = host.BaseAddress;
        try
        {
            SharedConnection.From(host.BaseAddress, new MicrosoftSignInOptions()).Save(options.DataDirectory);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // The desktop app already points at the new port; MCP catches up on next start.
        }

        return new LocalApiStart(true);
    }
}

/// <summary>Builds that talk to a server start no API of their own.</summary>
internal sealed class NoLocalApi : ILocalApi
{
    public bool Enabled => false;

    public string LogPath => string.Empty;

    public int Port => LocalPortSettings.DefaultPort;

    public Uri BaseAddress => new($"http://127.0.0.1:{Port}/");

    public Task<LocalApiStart> StartAsync(CancellationToken cancellationToken) => Task.FromResult(new LocalApiStart(true));

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public Task<LocalApiStart> ChangePortAsync(int port, CancellationToken cancellationToken) =>
        Task.FromResult(new LocalApiStart(false, "The local API is disabled in this build."));
}
