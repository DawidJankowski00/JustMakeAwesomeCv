using System.Globalization;
using Jmac.Desktop.Core.Resources;
using Jmac.Desktop.Core.Settings;

namespace Jmac.Desktop.Core.Offers;

/// <summary>A system notification; <see cref="OfferId"/> is the offer it opens when clicked (null: the offer list).</summary>
public sealed record SystemNotice(string Title, string Body, Guid? OfferId);

/// <summary>The system's notifications (Windows notifications, the macOS Notification Center).</summary>
public interface ISystemNotifications
{
    /// <summary>Whether this system can show them (a test or an unsupported system cannot).</summary>
    bool IsSupported { get; }

    Task ShowAsync(SystemNotice notice, CancellationToken cancellationToken);
}

/// <summary>
/// Tells the user, with a system notification, when offers wait for a follow-up: one notice for every offer that became
/// due (the offer itself when there is one), and again a week later while it still waits. On by default; the user turns
/// it off in the settings. Kept on this computer.
/// </summary>
public sealed class FollowUpNotifier(FollowUps followUps, IOfferStore store, ISettingsStore settings, ISystemNotifications notifications, TimeProvider time)
{
    /// <summary>How long before an offer still waiting is mentioned again.</summary>
    public static readonly TimeSpan Repeat = TimeSpan.FromDays(7);

    /// <summary>The offers a notice names at most (the rest are counted).</summary>
    public const int Named = 3;

    private const string EnabledKey = "reminders.notifications";
    private const string NotifiedKey = "reminders.notified";

    public async Task<bool> GetEnabledAsync(CancellationToken cancellationToken) =>
        await settings.GetAsync(EnabledKey, cancellationToken) != "off";

    public Task SetEnabledAsync(bool enabled, CancellationToken cancellationToken) =>
        settings.SetAsync(EnabledKey, enabled ? null : "off", cancellationToken);

    /// <summary>Shows a notice for the offers that became due (or still wait a week later); the number of offers named.</summary>
    public async Task<int> NotifyAsync(CancellationToken cancellationToken)
    {
        if (!notifications.IsSupported || !await GetEnabledAsync(cancellationToken))
        {
            return 0;
        }

        var offers = await store.GetOffersAsync(cancellationToken);
        var due = await followUps.DueAsync(offers, cancellationToken);
        var now = time.GetUtcNow();

        // Only offers that still wait are remembered: one that got an answer and waits again later is new again.
        var notified = (await NotifiedAsync(cancellationToken)).Where(entry => due.Contains(entry.Key)).ToDictionary();
        var fresh = offers
            .Where(offer => due.Contains(offer.Id) && !(notified.TryGetValue(offer.Id, out var at) && now - at < Repeat))
            .OrderBy(offer => offer.UpdatedAt)
            .ToList();
        if (fresh.Count > 0)
        {
            await notifications.ShowAsync(Notice(fresh, await followUps.DaysAsync(cancellationToken)), cancellationToken);
            foreach (var offer in fresh)
            {
                notified[offer.Id] = now;
            }
        }

        await SaveNotifiedAsync(notified, cancellationToken);
        return fresh.Count;
    }

    private static SystemNotice Notice(List<OfferSummary> offers, int days)
    {
        var title = Texts.Get("followUps.notice.title");
        if (offers.Count == 1)
        {
            var offer = offers[0];
            return new SystemNotice(title, Texts.Format("followUps.notice.one", offer.Title, offer.Company, days), offer.Id);
        }

        var named = string.Join(", ", offers.Take(Named).Select(offer => $"{offer.Title} ({offer.Company})"));
        var body = offers.Count > Named
            ? Texts.Format("followUps.notice.manyMore", offers.Count, days, named, offers.Count - Named)
            : Texts.Format("followUps.notice.many", offers.Count, days, named);
        return new SystemNotice(title, body, null);
    }

    private async Task<Dictionary<Guid, DateTimeOffset>> NotifiedAsync(CancellationToken cancellationToken)
    {
        var notified = new Dictionary<Guid, DateTimeOffset>();
        foreach (var entry in (await settings.GetAsync(NotifiedKey, cancellationToken) ?? string.Empty).Split(';', StringSplitOptions.RemoveEmptyEntries))
        {
            var parts = entry.Split('=');
            if (parts.Length == 2 && Guid.TryParse(parts[0], out var id) && long.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds))
            {
                notified[id] = DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
        }

        return notified;
    }

    private Task SaveNotifiedAsync(Dictionary<Guid, DateTimeOffset> notified, CancellationToken cancellationToken) =>
        settings.SetAsync(
            NotifiedKey,
            notified.Count == 0 ? null : string.Join(';', notified.Select(entry => $"{entry.Key:N}={entry.Value.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture)}")),
            cancellationToken);
}
