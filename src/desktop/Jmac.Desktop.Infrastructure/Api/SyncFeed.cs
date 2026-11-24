using System.Globalization;
using System.Text.Json;
using Jmac.Desktop.Core.Files;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;
using Jmac.Desktop.Core.Users;
using Refit;

namespace Jmac.Desktop.Infrastructure.Api;

/// <summary>One row of the API's change feed; <see cref="Data"/> is null for a deleted row.</summary>
public sealed record ChangeDto(string Entity, Guid Id, ulong RowVersion, bool Deleted, JsonElement? Data);

public sealed record ChangesDto(IReadOnlyList<ChangeDto> Changes, string Token, bool HasMore);

/// <summary>The API's change feed.</summary>
public interface ISyncApi
{
    [Get("/api/v1/sync/changes")]
    Task<ChangesDto> GetChangesAsync(string? since, int limit, CancellationToken cancellationToken);
}

/// <summary>
/// Offers from the API's change feed. An offer's version (its ETag) is its row version, the same as the
/// API's <c>ETag</c> header, so a change made later on this computer is based on exactly this version.
/// Folders and files go to the file sync; the stage history is left for the milestone that shows it.
/// </summary>
internal sealed class SyncFeed(ISyncApi api) : ISyncFeed
{
    public const string OfferEntity = "offer";
    public const string FolderEntity = "offerFolder";
    public const string FileEntity = "offerFile";
    public const string ReminderEntity = "offerReminder";

    /// <summary>Rows per page (the API allows up to 2000).</summary>
    private const int PageSize = 500;

    public async Task<ChangesPage> GetChangesAsync(string? since, CancellationToken cancellationToken)
    {
        ChangesDto page;
        try
        {
            page = await api.GetChangesAsync(since, PageSize, cancellationToken);
        }
        catch (Exception failure) when (ApiFailures.Classify(failure, cancellationToken) is { } classified)
        {
            throw classified;
        }

        var offers = page.Changes
            .Where(change => change.Entity == OfferEntity)
            .Select(change => new RemoteOffer(change.Id, change.Deleted ? null : Offer(change)))
            .ToList();
        var folders = page.Changes
            .Where(change => change.Entity == FolderEntity)
            .Select(change => new RemoteFolder(change.Id, change.Deleted ? null : Folder(change)))
            .ToList();
        var files = page.Changes
            .Where(change => change.Entity == FileEntity)
            .Select(change => new RemoteFile(change.Id, change.Deleted ? null : Read(change, JmacApiJsonContext.Default.FileDto)?.ToFile()))
            .ToList();
        var reminders = page.Changes
            .Where(change => change.Entity == ReminderEntity)
            .Select(change => new RemoteReminder(change.Id, change.Deleted ? null : Read(change, JmacApiJsonContext.Default.ReminderDto).ToReminder()))
            .ToList();
        return new ChangesPage(offers, page.Token, page.HasMore) { Folders = folders, Files = files, Reminders = reminders };
    }

    private static OfferFolder Folder(ChangeDto change)
    {
        var data = Read(change, JmacApiJsonContext.Default.FolderChangeDto);
        return data.Folder.ToFolder(data.OfferId);
    }

    /// <summary>The data of a changed row; like an offer, a row without data stops the sync instead of being taken as deleted.</summary>
    private static T Read<T>(ChangeDto change, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> type)
        where T : class
    {
        try
        {
            return (change.Data is { ValueKind: not JsonValueKind.Null } data ? data.Deserialize(type) : null)
                ?? throw new ApiUnavailableException($"The change feed sent {change.Entity} {change.Id} without its data.");
        }
        catch (JsonException invalid)
        {
            throw new ApiUnavailableException($"The change feed sent {change.Entity} {change.Id} with data that cannot be read.", invalid);
        }
    }

    /// <summary>
    /// A changed offer. Its data must be there: an offer without it is never taken as deleted (that would drop
    /// the user's offer); the sync stops and tries again later.
    /// </summary>
    private static OfferDetail Offer(ChangeDto change)
    {
        try
        {
            return (change.Data is { ValueKind: not JsonValueKind.Null } data
                    ? data.Deserialize(JmacApiJsonContext.Default.OfferDetailsDto)?.ToDetail(ETag(change.RowVersion))
                    : null)
                ?? throw new ApiUnavailableException($"The change feed sent offer {change.Id} without its data.");
        }
        catch (JsonException invalid)
        {
            throw new ApiUnavailableException($"The change feed sent offer {change.Id} with data that cannot be read.", invalid);
        }
    }

    /// <summary>The API's ETag for a row version (<c>ETags.From</c>).</summary>
    public static string ETag(ulong rowVersion) => $"\"{rowVersion.ToString("x16", CultureInfo.InvariantCulture)}\"";
}
