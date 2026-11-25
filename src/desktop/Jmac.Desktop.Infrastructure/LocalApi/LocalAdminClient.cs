using Jmac.Desktop.Core.Local;
using Jmac.Desktop.Infrastructure.Api;
using Refit;

namespace Jmac.Desktop.Infrastructure.LocalApi;

public sealed record LocalTicketDto(string Ticket, DateTimeOffset ExpiresAt);

public sealed record LocalPairingCodeDto(string Code, DateTimeOffset ExpiresAt);

public sealed record LocalClientDto(
    Guid Id,
    LocalClientKind Kind,
    string? Name,
    string? Origin,
    DateTimeOffset CreatedAt,
    DateTimeOffset LastSeenAt,
    DateTimeOffset? RevokedAt);

/// <summary>Always sent, even empty: the API of 0.3.0 answers 404 to these requests without a body.</summary>
public sealed record LocalClientRequestDto(string? Name = null);

public sealed record SignOutEverywhereDto(int RevokedCount);

public sealed record LocalBackupDto(
    string FileName,
    LocalBackupKind Kind,
    DateTimeOffset CreatedAt,
    long SizeBytes);

/// <summary>Owner-only local administration endpoints on <c>/api/v1/local/*</c>.</summary>
public interface ILocalAdminApi
{
    [Post("/api/v1/local/tickets")]
    Task<LocalTicketDto> CreateTicketAsync([Body] LocalClientRequestDto request, CancellationToken cancellationToken);

    [Post("/api/v1/local/pairing-codes")]
    Task<LocalPairingCodeDto> CreatePairingCodeAsync([Body] LocalClientRequestDto request, CancellationToken cancellationToken);

    [Get("/api/v1/local/clients")]
    Task<IReadOnlyList<LocalClientDto>> ListClientsAsync(CancellationToken cancellationToken);

    [Delete("/api/v1/local/clients/{id}")]
    Task RevokeClientAsync(Guid id, CancellationToken cancellationToken);

    [Post("/api/v1/local/sign-out-everywhere")]
    Task<SignOutEverywhereDto> SignOutEverywhereAsync(CancellationToken cancellationToken);

    [Get("/api/v1/local/backups")]
    Task<IReadOnlyList<LocalBackupDto>> ListBackupsAsync(CancellationToken cancellationToken);

    [Post("/api/v1/local/backups")]
    Task<LocalBackupDto> CreateBackupAsync(CancellationToken cancellationToken);
}

internal sealed class LocalAdminClient(ILocalAdminApi api) : ILocalAdminClient
{
    public async Task<LocalBrowserTicket> CreateBrowserTicketAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dto = await api.CreateTicketAsync(new LocalClientRequestDto(), cancellationToken);
            return new LocalBrowserTicket(dto.Ticket, dto.ExpiresAt);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<LocalPairingCode> CreatePairingCodeAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dto = await api.CreatePairingCodeAsync(new LocalClientRequestDto(), cancellationToken);
            return new LocalPairingCode(dto.Code, dto.ExpiresAt);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<IReadOnlyList<LocalClientItem>> ListClientsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dtos = await api.ListClientsAsync(cancellationToken);
            return [.. dtos.Select(c => new LocalClientItem(c.Id, c.Kind, c.Name, c.Origin, c.CreatedAt, c.LastSeenAt, c.RevokedAt))];
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task RevokeClientAsync(Guid clientId, CancellationToken cancellationToken)
    {
        try
        {
            await api.RevokeClientAsync(clientId, cancellationToken);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<int> SignOutEverywhereAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dto = await api.SignOutEverywhereAsync(cancellationToken);
            return dto.RevokedCount;
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<IReadOnlyList<LocalBackupItem>> ListBackupsAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dtos = await api.ListBackupsAsync(cancellationToken);
            return [.. dtos.Select(b => new LocalBackupItem(b.FileName, b.Kind, b.CreatedAt, b.SizeBytes))];
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }

    public async Task<LocalBackupItem> CreateBackupAsync(CancellationToken cancellationToken)
    {
        try
        {
            var dto = await api.CreateBackupAsync(cancellationToken);
            return new LocalBackupItem(dto.FileName, dto.Kind, dto.CreatedAt, dto.SizeBytes);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }
    }
}
