using System.Globalization;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Offers;

/// <summary>
/// Reminders to follow up: an offer that is still open (applied or in progress) and has not changed for a number of
/// days (7 by default) waits for the user's follow-up. A reminder can be put off for a week; it comes back when the offer
/// stays unchanged. Kept on this computer.
/// </summary>
public sealed class FollowUps(ISettingsStore settings, TimeProvider time)
{
    public const int DefaultDays = 7;

    private const string SnoozedKey = "reminders.snoozed";
    private const string DaysKey = "reminders.days";

    /// <summary>The stages an offer waits for an answer in.</summary>
    private static readonly HashSet<StageId> Open =
        [StageId.Applied, StageId.HrContact, StageId.RecruitmentTask, StageId.TechnicalInterview, StageId.FinalStage];

    /// <summary>The offers that wait for a follow-up now.</summary>
    public async Task<IReadOnlySet<Guid>> DueAsync(IEnumerable<OfferSummary> offers, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(offers);
        var days = await DaysAsync(cancellationToken);
        var snoozed = await SnoozedAsync(cancellationToken);
        var now = time.GetUtcNow();
        return offers
            .Where(o => Open.Contains(o.Stage)
                && now - o.UpdatedAt >= TimeSpan.FromDays(days)
                && !(snoozed.TryGetValue(o.Id, out var until) && until > now))
            .Select(o => o.Id)
            .ToHashSet();
    }

    /// <summary>Puts the reminder of an offer off for a week.</summary>
    public async Task SnoozeAsync(Guid offerId, CancellationToken cancellationToken)
    {
        var now = time.GetUtcNow();
        var snoozed = (await SnoozedAsync(cancellationToken)).Where(entry => entry.Value > now).ToDictionary();
        snoozed[offerId] = now.AddDays(7);
        var value = string.Join(';', snoozed.Select(entry => $"{entry.Key:N}={entry.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}"));
        await settings.SetAsync(SnoozedKey, value, cancellationToken);
    }

    /// <summary>After how many days without a change an offer waits for a follow-up (1–60).</summary>
    public async Task<int> DaysAsync(CancellationToken cancellationToken) =>
        int.TryParse(await settings.GetAsync(DaysKey, cancellationToken), NumberStyles.Integer, CultureInfo.InvariantCulture, out var days) && days is >= 1 and <= 60
            ? days
            : DefaultDays;

    public Task SetDaysAsync(int days, CancellationToken cancellationToken) =>
        settings.SetAsync(DaysKey, days == DefaultDays ? null : Math.Clamp(days, 1, 60).ToString(CultureInfo.InvariantCulture), cancellationToken);

    private async Task<Dictionary<Guid, DateTimeOffset>> SnoozedAsync(CancellationToken cancellationToken)
    {
        var snoozed = new Dictionary<Guid, DateTimeOffset>();
        foreach (var entry in (await settings.GetAsync(SnoozedKey, cancellationToken) ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('=');
            if (parts.Length == 2 && Guid.TryParse(parts[0], out var id) && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
            {
                snoozed[id] = DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
        }

        return snoozed;
    }
}

/// <summary>How well the user's profile matches an offer (the server's AI, from the daily quota).</summary>
/// <param name="Score">0–100; null when the AI gave none.</param>
/// <param name="Matched">Requirements of the offer the profile has.</param>
/// <param name="Missing">Requirements of the offer the profile does not have.</param>
public sealed record OfferMatch(int? Score, IReadOnlyList<string> Matched, IReadOnlyList<string> Missing);

/// <summary>The match of an offer, through the API (a request to the server's AI).</summary>
/// <remarks>
/// Throws <see cref="Users.ApiUnavailableException"/> (no server, or the AI's limit for now: try later),
/// <see cref="Users.ApiRejectedException"/> (e.g. no profile or no CV to compare) or <see cref="Users.SessionExpiredException"/>.
/// </remarks>
public interface IOfferMatching
{
    Task<OfferMatch> MatchAsync(Guid offerId, CancellationToken cancellationToken);
}

/// <summary>Addresses of the web app (CVs are edited and tailored there).</summary>
public sealed class WebApp(SettingsService settings)
{
    /// <summary>The web app's page that tailors a CV to the offer.</summary>
    public async Task<Uri> TailorPageAsync(Guid offerId, CancellationToken cancellationToken) =>
        new((await settings.LoadAsync(cancellationToken)).WebBaseUrl, $"offers/{offerId:D}/tailor");

    /// <summary>The same page showing a CV draft (Claude made it) to review and approve.</summary>
    public async Task<Uri> TailorDraftPageAsync(Guid offerId, Guid draftId, CancellationToken cancellationToken) =>
        new((await settings.LoadAsync(cancellationToken)).WebBaseUrl, $"offers/{offerId:D}/tailor?draft={draftId:D}");

    /// <summary>The CV in the web app's creator.</summary>
    public async Task<Uri> CvPageAsync(Guid cvId, CancellationToken cancellationToken) =>
        new((await settings.LoadAsync(cancellationToken)).WebBaseUrl, $"editor/{cvId:D}");
}
