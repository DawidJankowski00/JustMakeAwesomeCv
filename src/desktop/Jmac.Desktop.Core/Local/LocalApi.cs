namespace Jmac.Desktop.Core.Local;

/// <summary>How starting the local API ended: ready, or failed with a message for the user.</summary>
public sealed record LocalApiStart(bool Ready, string? Message = null);

/// <summary>
/// The API the local edition starts on this computer (<c>LocalApiHost</c>). In other builds it is not
/// <see cref="Enabled"/> and the app talks to a server instead.
/// </summary>
public interface ILocalApi
{
    bool Enabled { get; }

    /// <summary>The API's log, for the start-up error page.</summary>
    string LogPath { get; }

    /// <summary>Loopback TCP port the local API listens on.</summary>
    int Port { get; }

    /// <summary>Base URL of the local API (<c>http://127.0.0.1:&lt;port&gt;/</c>).</summary>
    Uri BaseAddress { get; }

    /// <summary>Starts the API (or attaches to a running one) and waits until it is ready; never throws for start-up failures.</summary>
    Task<LocalApiStart> StartAsync(CancellationToken cancellationToken);

    /// <summary>Stops the API this app started (when the app closes); an API it only attached to keeps running.</summary>
    Task StopAsync(CancellationToken cancellationToken);

    /// <summary>Stops the local API on its current port and restarts it on <paramref name="port"/>.</summary>
    Task<LocalApiStart> ChangePortAsync(int port, CancellationToken cancellationToken);
}
