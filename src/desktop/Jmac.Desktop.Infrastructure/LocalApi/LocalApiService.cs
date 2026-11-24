using Jmac.Desktop.Core.Local;

namespace Jmac.Desktop.Infrastructure.LocalApi;

/// <summary>The local edition's <see cref="ILocalApi"/>: starts the API through <see cref="LocalApiHost"/>.</summary>
internal sealed class LocalApiService(LocalApiHost host) : ILocalApi
{
    public bool Enabled => true;

    public string LogPath => host.Status.LogPath;

    public async Task<LocalApiStart> StartAsync(CancellationToken cancellationToken)
    {
        var status = await host.StartAsync(cancellationToken);
        return status.State == LocalApiState.Ready ? new LocalApiStart(true) : new LocalApiStart(false, status.Message);
    }

    public Task StopAsync(CancellationToken cancellationToken) => host.StopAsync(cancellationToken);
}

/// <summary>Builds that talk to a server start no API of their own.</summary>
internal sealed class NoLocalApi : ILocalApi
{
    public bool Enabled => false;

    public string LogPath => string.Empty;

    public Task<LocalApiStart> StartAsync(CancellationToken cancellationToken) => Task.FromResult(new LocalApiStart(true));

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
