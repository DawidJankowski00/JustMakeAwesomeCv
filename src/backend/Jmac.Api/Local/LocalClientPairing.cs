using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using Jmac.Api.Auth;
using Jmac.Endpoints;
using Jmac.Modules.Identity.Domain;
using Jmac.Modules.Identity.Persistence;
using Jmac.SharedKernel;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.EntityFrameworkCore;

namespace Jmac.Api.Local;

public sealed record CreateLocalTicketRequest(string? Name = null);

public sealed record LocalTicketResponse(string Ticket, DateTimeOffset ExpiresAt);

public sealed record ExchangeLocalTicketRequest(string Ticket, string? Name = null);

public sealed record CreatePairingCodeRequest(string? Name = null);

public sealed record LocalPairingCodeResponse(string Code, DateTimeOffset ExpiresAt);

public sealed record PairExtensionRequest(string Code, string? Origin = null, string? Name = null);

public sealed record LocalClientSummary(
    Guid Id,
    LocalClientKind Kind,
    string? Name,
    string? Origin,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? RevokedAt);

public sealed record SignOutEverywhereResponse(int RevokedCount);

/// <summary>
/// In-memory store for short-lived, single-use browser tickets (60 s) and extension pairing codes (5 min).
/// Both are bound to the current API process lifetime and expire automatically.
/// </summary>
internal sealed class LocalOneTimeStore(TimeProvider time)
{
    public static readonly TimeSpan TicketLifetime = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan PairingCodeLifetime = TimeSpan.FromMinutes(5);
    public const int PairingCodeLength = 8;

    private const int TicketByteLength = 32;
    private const string PairingAlphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    private readonly Lock _gate = new();
    private readonly List<OneTimeEntry> _tickets = [];
    private readonly List<OneTimeEntry> _pairingCodes = [];

    public LocalTicketResponse IssueTicket(string? name)
    {
        var now = time.GetUtcNow();
        var expiresAt = now.Add(TicketLifetime);
        var ticket = Convert.ToBase64String(RandomNumberGenerator.GetBytes(TicketByteLength))
            .TrimEnd('=')
            .Replace('+', '-')
            .Replace('/', '_');
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(ticket));

        lock (_gate)
        {
            PruneExpired(_tickets, now);
            _tickets.Add(new OneTimeEntry(hash, NormalizeName(name), expiresAt));
        }

        return new LocalTicketResponse(ticket, expiresAt);
    }

    public bool TryConsumeTicket(string? ticket, out string? name)
    {
        name = null;
        if (string.IsNullOrWhiteSpace(ticket))
        {
            return false;
        }

        var candidate = SHA256.HashData(Encoding.UTF8.GetBytes(ticket.Trim()));
        return TryConsume(_tickets, candidate, out name);
    }

    public LocalPairingCodeResponse IssuePairingCode(string? name)
    {
        var now = time.GetUtcNow();
        var expiresAt = now.Add(PairingCodeLifetime);
        var code = string.Create(PairingCodeLength, PairingAlphabet, static (span, alphabet) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = alphabet[RandomNumberGenerator.GetInt32(alphabet.Length)];
            }
        });
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes(code));

        lock (_gate)
        {
            PruneExpired(_pairingCodes, now);
            _pairingCodes.Add(new OneTimeEntry(hash, NormalizeName(name), expiresAt));
        }

        return new LocalPairingCodeResponse(code, expiresAt);
    }

    public bool TryConsumePairingCode(string? code, out string? name)
    {
        name = null;
        var normalized = NormalizeCode(code);
        if (normalized.Length != PairingCodeLength)
        {
            return false;
        }

        var candidate = SHA256.HashData(Encoding.UTF8.GetBytes(normalized));
        return TryConsume(_pairingCodes, candidate, out name);
    }

    private bool TryConsume(List<OneTimeEntry> entries, byte[] candidateHash, out string? name)
    {
        var now = time.GetUtcNow();
        name = null;

        lock (_gate)
        {
            PruneExpired(entries, now);
            var matchedIndex = -1;
            for (var i = 0; i < entries.Count; i++)
            {
                if (CryptographicOperations.FixedTimeEquals(entries[i].Hash, candidateHash))
                {
                    matchedIndex = i;
                }
            }

            if (matchedIndex < 0)
            {
                return false;
            }

            name = entries[matchedIndex].Name;
            entries.RemoveAt(matchedIndex);
            return true;
        }
    }

    private static void PruneExpired(List<OneTimeEntry> entries, DateTimeOffset now) =>
        entries.RemoveAll(entry => entry.ExpiresAt <= now);

    private static string NormalizeCode(string? code)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.Empty;
        }

        return code.Trim().Replace("-", string.Empty, StringComparison.Ordinal).ToUpperInvariant();
    }

    private static string? NormalizeName(string? name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return null;
        }

        var trimmed = name.Trim();
        return trimmed.Length > LocalClient.MaxNameLength ? trimmed[..LocalClient.MaxNameLength] : trimmed;
    }

    private sealed record OneTimeEntry(byte[] Hash, string? Name, DateTimeOffset ExpiresAt);
}

/// <summary>
/// Tracks active (non-revoked) local clients in memory so JWT validation rejects revoked tokens immediately
/// without hitting SQLite on every request, and throttles <see cref="LocalClient.LastSeenAt"/> writes.
/// </summary>
internal sealed class LocalClientStateStore
{
    private static readonly TimeSpan LastSeenUpdateInterval = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<Guid, DateTimeOffset> _activeClients = new();

    public void Hydrate(IEnumerable<LocalClient> activeClients, LocalOriginRegistry originRegistry)
    {
        _activeClients.Clear();
        var origins = new List<string>();
        foreach (var client in activeClients)
        {
            if (client.IsRevoked)
            {
                continue;
            }

            _activeClients[client.Id] = client.LastSeenAt;
            if (client.Kind == LocalClientKind.Extension && !string.IsNullOrWhiteSpace(client.Origin))
            {
                origins.Add(client.Origin);
            }
        }

        originRegistry.ReplaceAll(origins);
    }

    public void RegisterActive(Guid clientId, DateTimeOffset now) => _activeClients[clientId] = now;

    public bool IsActive(Guid clientId) => _activeClients.ContainsKey(clientId);

    public void MarkRevoked(Guid clientId) => _activeClients.TryRemove(clientId, out _);

    public void ClearAll() => _activeClients.Clear();

    public bool ShouldUpdateLastSeen(Guid clientId, DateTimeOffset now)
    {
        while (_activeClients.TryGetValue(clientId, out var lastSeen))
        {
            if (now - lastSeen < LastSeenUpdateInterval)
            {
                return false;
            }

            if (_activeClients.TryUpdate(clientId, now, lastSeen))
            {
                return true;
            }
        }

        return false;
    }
}

internal static class LocalClientPairingEndpoints
{
    public static void MapLocalClientPairingEndpoints(this RouteGroupBuilder local)
    {
        local.MapPost("/tickets", CreateTicket)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("CreateLocalTicket")
            .WithSummary("Creates a single-use browser ticket valid for 60 seconds.");

        local.MapPost("/tickets/exchange", ExchangeTicketAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LocalNetwork.AttemptsPolicy)
            .WithName("ExchangeLocalTicket")
            .WithSummary("Exchanges a single-use browser ticket for a revocable 30-day browser token.");

        local.MapPost("/pairing-codes", CreatePairingCode)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("CreateLocalPairingCode")
            .WithSummary("Creates a single-use 8-character extension pairing code valid for 5 minutes.");

        local.MapPost("/pair", PairExtensionAsync)
            .AllowAnonymous()
            .RequireRateLimiting(LocalNetwork.AttemptsPolicy)
            .RequireCors(LocalNetwork.PairingCorsPolicy)
            .WithName("PairLocalExtension")
            .WithSummary("Pairs a browser extension using a pairing code and registers its origin.");

        local.MapGet("/clients", ListClientsAsync)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("ListLocalClients")
            .WithSummary("Lists all local browser and extension clients.");

        local.MapDelete("/clients/{id:guid}", RevokeClientAsync)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("RevokeLocalClient")
            .WithSummary("Revokes a single browser or extension client immediately.");

        local.MapPost("/sign-out-everywhere", SignOutEverywhereAsync)
            .RequireAuthorization(LocalNetwork.OwnerOnlyPolicy)
            .WithName("SignOutLocalClientsEverywhere")
            .WithSummary("Revokes every browser and extension client immediately.");
    }

    private static Ok<LocalTicketResponse> CreateTicket(
        LocalOneTimeStore store,
        CreateLocalTicketRequest? request = null) =>
        TypedResults.Ok(store.IssueTicket(request?.Name));

    private static async Task<Results<Ok<LocalClientTokenResponse>, ProblemHttpResult>> ExchangeTicketAsync(
        ExchangeLocalTicketRequest request,
        LocalOneTimeStore store,
        LocalClientStateStore clientState,
        LocalTokenIssuer issuer,
        IIdGenerator idGenerator,
        TimeProvider time,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        if (request is null || !store.TryConsumeTicket(request.Ticket, out var issuedName))
        {
            return TypedResults.Problem(
                detail: "The browser ticket is invalid or has expired.",
                statusCode: StatusCodes.Status401Unauthorized,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_local_ticket" });
        }

        var now = time.GetUtcNow();
        var client = new LocalClient(
            idGenerator.NewId(),
            LocalClientKind.Browser,
            string.IsNullOrWhiteSpace(request.Name) ? issuedName : request.Name,
            origin: null,
            now);

        db.LocalClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        clientState.RegisterActive(client.Id, now);

        var (displayName, email) = await GetOwnerIdentityAsync(db, cancellationToken);
        return TypedResults.Ok(issuer.IssueClientToken(client.Id, LocalClientKind.Browser, displayName, email));
    }

    private static Ok<LocalPairingCodeResponse> CreatePairingCode(
        LocalOneTimeStore store,
        CreatePairingCodeRequest? request = null) =>
        TypedResults.Ok(store.IssuePairingCode(request?.Name));

    private static async Task<Results<Ok<LocalClientTokenResponse>, ProblemHttpResult>> PairExtensionAsync(
        HttpContext httpContext,
        PairExtensionRequest request,
        LocalOneTimeStore store,
        LocalClientStateStore clientState,
        LocalOriginRegistry originRegistry,
        LocalTokenIssuer issuer,
        IIdGenerator idGenerator,
        TimeProvider time,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        if (request is null)
        {
            return InvalidPairingCode();
        }

        var headerOrigin = httpContext.Request.Headers.Origin.ToString();
        var rawOrigin = string.IsNullOrWhiteSpace(headerOrigin) ? request.Origin : headerOrigin;

        if (!LocalOriginRegistry.TryNormalizeExtensionOrigin(rawOrigin, out var normalizedOrigin))
        {
            return InvalidExtensionOrigin("A valid chrome-extension://<id> origin is required to pair an extension.");
        }

        if (!string.IsNullOrWhiteSpace(headerOrigin)
            && !string.IsNullOrWhiteSpace(request.Origin)
            && (!LocalOriginRegistry.TryNormalizeExtensionOrigin(request.Origin, out var requestedOrigin)
                || !string.Equals(normalizedOrigin, requestedOrigin, StringComparison.OrdinalIgnoreCase)))
        {
            return InvalidExtensionOrigin("The requested extension origin must match the request Origin header.");
        }

        if (!store.TryConsumePairingCode(request.Code, out var issuedName))
        {
            return InvalidPairingCode();
        }

        var now = time.GetUtcNow();
        var client = new LocalClient(
            idGenerator.NewId(),
            LocalClientKind.Extension,
            string.IsNullOrWhiteSpace(request.Name) ? issuedName : request.Name,
            normalizedOrigin,
            now);

        db.LocalClients.Add(client);
        await db.SaveChangesAsync(cancellationToken);
        clientState.RegisterActive(client.Id, now);
        originRegistry.Allow(normalizedOrigin);

        var (displayName, email) = await GetOwnerIdentityAsync(db, cancellationToken);
        return TypedResults.Ok(issuer.IssueClientToken(client.Id, LocalClientKind.Extension, displayName, email));
    }

    private static async Task<Ok<IReadOnlyList<LocalClientSummary>>> ListClientsAsync(
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        var clients = await db.LocalClients
            .AsNoTracking()
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new LocalClientSummary(
                c.Id,
                c.Kind,
                c.Name,
                c.Origin,
                c.CreatedAt,
                c.LastSeenAt,
                c.RevokedAt))
            .ToListAsync(cancellationToken);

        return TypedResults.Ok<IReadOnlyList<LocalClientSummary>>(clients);
    }

    private static async Task<Results<NoContent, ProblemHttpResult>> RevokeClientAsync(
        Guid id,
        LocalClientStateStore clientState,
        LocalOriginRegistry originRegistry,
        TimeProvider time,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        var client = await db.LocalClients.FirstOrDefaultAsync(c => c.Id == id, cancellationToken);
        if (client is null)
        {
            return TypedResults.Problem(
                detail: $"Local client '{id}' was not found.",
                statusCode: StatusCodes.Status404NotFound,
                extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "client_not_found" });
        }

        if (client.Revoke(time.GetUtcNow()))
        {
            await db.SaveChangesAsync(cancellationToken);
        }

        clientState.MarkRevoked(id);

        if (client.Kind == LocalClientKind.Extension && !string.IsNullOrWhiteSpace(client.Origin))
        {
            var stillActiveForOrigin = await db.LocalClients
                .AsNoTracking()
                .AnyAsync(c => c.Id != id && c.RevokedAt == null && c.Origin == client.Origin, cancellationToken);
            if (!stillActiveForOrigin)
            {
                originRegistry.Remove(client.Origin);
            }
        }

        return TypedResults.NoContent();
    }

    private static async Task<Ok<SignOutEverywhereResponse>> SignOutEverywhereAsync(
        LocalClientStateStore clientState,
        LocalOriginRegistry originRegistry,
        TimeProvider time,
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        // Loaded and saved (not a bulk update), so every revoked client gets its own new row version.
        var now = time.GetUtcNow();
        var active = await db.LocalClients.Where(c => c.RevokedAt == null).ToListAsync(cancellationToken);
        var revokedCount = active.Count(client => client.Revoke(now));
        await db.SaveChangesAsync(cancellationToken);

        clientState.ClearAll();
        originRegistry.Clear();
        return TypedResults.Ok(new SignOutEverywhereResponse(revokedCount));
    }

    private static async Task<(string DisplayName, string? Email)> GetOwnerIdentityAsync(
        IdentityDbContext db,
        CancellationToken cancellationToken)
    {
        var owner = await db.Users
            .AsNoTracking()
            .Where(u => u.ExternalSubjectId == LocalTokenIssuer.OwnerSubject)
            .Select(u => new { u.DisplayName, u.Email })
            .FirstOrDefaultAsync(cancellationToken);

        return (owner?.DisplayName ?? LocalIdentityInitializer.DefaultOwnerName(), owner?.Email);
    }

    private static ProblemHttpResult InvalidPairingCode() =>
        TypedResults.Problem(
            detail: "The pairing code is invalid or has expired.",
            statusCode: StatusCodes.Status401Unauthorized,
            extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_pairing_code" });

    private static ProblemHttpResult InvalidExtensionOrigin(string detail) =>
        TypedResults.Problem(
            detail: detail,
            statusCode: StatusCodes.Status400BadRequest,
            extensions: new Dictionary<string, object?> { [ErrorResults.CodeExtension] = "invalid_extension_origin" });
}
