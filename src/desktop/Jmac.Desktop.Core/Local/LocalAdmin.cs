using System.Globalization;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Local;

/// <summary>A single-use ticket for opening the web app in the user's browser without signing in.</summary>
public sealed record LocalBrowserTicket(string Ticket, DateTimeOffset ExpiresAt);

/// <summary>An 8-character single-use code for pairing the browser extension.</summary>
public sealed record LocalPairingCode(string Code, DateTimeOffset ExpiresAt);

/// <summary>Kind of paired client talking to the local API.</summary>
public enum LocalClientKind
{
    Browser = 0,
    Extension = 1,
}

/// <summary>One browser or extension client known to the local API.</summary>
public sealed record LocalClientItem(
    Guid Id,
    LocalClientKind Kind,
    string? Name,
    string? Origin,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? RevokedAt);

/// <summary>Category of a SQLite database backup.</summary>
public enum LocalBackupKind
{
    Daily = 0,
    PreMigration = 1,
}

/// <summary>Metadata of one SQLite database backup in the server backups folder.</summary>
public sealed record LocalBackupItem(
    string FileName,
    LocalBackupKind Kind,
    DateTimeOffset CreatedAt,
    long SizeBytes);

/// <summary>Builds the local web app URL for a one-time browser sign-in ticket.</summary>
public static class LocalWebAppUrl
{
    public static Uri ForTicket(Uri baseAddress, string ticket)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket);
        return new Uri(baseAddress, $"signin#ticket={Uri.EscapeDataString(ticket)}");
    }

    /// <summary>With the page the web app shows after signing in.</summary>
    public static Uri ForTicket(Uri baseAddress, string ticket, string returnPath)
    {
        ArgumentNullException.ThrowIfNull(baseAddress);
        ArgumentException.ThrowIfNullOrWhiteSpace(ticket);
        return new Uri(baseAddress, $"signin?redirect={Uri.EscapeDataString(WebAppLink.SafeReturnPath(returnPath))}#ticket={Uri.EscapeDataString(ticket)}");
    }

    public static string FormatPairingCode(string code)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(code);
        var clean = code.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
        return clean.Length == 8 ? $"{clean[..4]}-{clean[4..]}" : clean;
    }
}

/// <summary>Persists the user-chosen loopback port for the local API.</summary>
public sealed class LocalPortSettings(ISettingsStore store)
{
    private const string PortKey = "local.apiPort";

    public const int DefaultPort = 47820;
    public const int MinPort = 1024;
    public const int MaxPort = 65535;

    public async Task<int> GetPortAsync(int fallback, CancellationToken cancellationToken)
    {
        var saved = await store.GetAsync(PortKey, cancellationToken);
        return TryParsePort(saved, out var port) ? port : fallback;
    }

    public Task SetPortAsync(int port, CancellationToken cancellationToken)
    {
        if (port is < MinPort or > MaxPort)
        {
            throw new ArgumentOutOfRangeException(nameof(port), $"Port must be between {MinPort} and {MaxPort}.");
        }

        return store.SetAsync(PortKey, port == DefaultPort ? null : port.ToString(CultureInfo.InvariantCulture), cancellationToken);
    }

    public static bool TryParsePort(string? raw, out int port)
    {
        port = 0;
        if (string.IsNullOrWhiteSpace(raw))
        {
            return false;
        }

        return int.TryParse(raw.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port)
            && port is >= MinPort and <= MaxPort;
    }
}

/// <summary>Owner-only administrative endpoints of the local API (tickets, pairing, clients, backups).</summary>
public interface ILocalAdminClient
{
    Task<LocalBrowserTicket> CreateBrowserTicketAsync(CancellationToken cancellationToken);

    Task<LocalPairingCode> CreatePairingCodeAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<LocalClientItem>> ListClientsAsync(CancellationToken cancellationToken);

    Task RevokeClientAsync(Guid clientId, CancellationToken cancellationToken);

    Task<int> SignOutEverywhereAsync(CancellationToken cancellationToken);

    Task<IReadOnlyList<LocalBackupItem>> ListBackupsAsync(CancellationToken cancellationToken);

    Task<LocalBackupItem> CreateBackupAsync(CancellationToken cancellationToken);
}

/// <summary>Manages the local data folder and offline restore of SQLite backups.</summary>
public interface ILocalDataManager
{
    string DataDirectory { get; }

    /// <summary>Stops the local API, replaces <c>server/jmac.db</c> with the named backup, and starts the API again.</summary>
    Task<LocalApiStart> RestoreBackupAsync(string backupFileName, CancellationToken cancellationToken);
}

/// <summary>Controls "Start with Windows" (minimized to the tray via HKCU Run).</summary>
public interface IWindowsAutoStart
{
    bool Supported { get; }

    bool IsEnabled();

    void SetEnabled(bool enabled);
}

/// <summary>Asks the user to confirm a destructive action (such as restoring a database backup).</summary>
public interface IUserConfirmation
{
    Task<bool> ConfirmAsync(string title, string message, string accept, string cancel);
}

/// <summary>Result of installing or updating the unpacked browser extension in the user's data folder.</summary>
public sealed record ExtensionInstall(string DirectoryPath, string? Version, bool Updated);

/// <summary>Copies the bundled unpacked local-edition browser extension into <c>&lt;data&gt;/extension</c> and keeps it current.</summary>
public interface IExtensionSetup
{
    Task<ExtensionInstall?> InstallAsync(CancellationToken cancellationToken);
}
