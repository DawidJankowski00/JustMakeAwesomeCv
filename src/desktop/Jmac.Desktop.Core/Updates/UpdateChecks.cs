using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Resources;

namespace Jmac.Desktop.Core.Updates;

/// <summary>Whether the user can see the app's window now (it may be minimized or hidden in the tray).</summary>
public interface IAppWindow
{
    bool IsHidden { get; }
}

/// <summary>How often a running app looks for a new version (the build's settings).</summary>
public sealed record UpdateSchedule(TimeSpan Every)
{
    /// <summary>The shortest time between two checks, whatever the settings say and however often the computer wakes up.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromHours(1);

    public static readonly UpdateSchedule Default = new(TimeSpan.FromHours(6));

    public TimeSpan Every { get; } = Every < Shortest ? Shortest : Every;

    public static UpdateSchedule FromHours(double? hours) =>
        hours is { } value and > 0 and <= 24 * 30 ? new UpdateSchedule(TimeSpan.FromHours(value)) : Default;
}

/// <summary>
/// Looks for updates as long as the app runs: at the start, then every few hours by the clock, and soon after the
/// computer wakes up. Each check is <see cref="AppUpdater.StartAsync"/>: nothing is asked when the user turned automatic
/// checks off, and never two checks at a time. An update that becomes ready while the window is hidden is announced once
/// with a system notification; the app never restarts by itself.
/// </summary>
public sealed class UpdateChecks(
    AppUpdater updater, UpdateSchedule schedule, TimeProvider time, ISystemNotifications? notifications = null, IAppWindow? window = null)
{
    /// <summary>
    /// How often the clock is read. Timers stand still while the computer sleeps, so the time since the last check is
    /// compared instead of waiting for all of it.
    /// </summary>
    public static readonly TimeSpan Tick = TimeSpan.FromMinutes(1);

    /// <summary>A longer gap between two ticks means that the computer slept.</summary>
    public static readonly TimeSpan SleepGap = TimeSpan.FromMinutes(5);

    private string? _announced;

    /// <summary>Runs until cancelled; started on the window's thread, it stays there. A failed check never ends it.</summary>
    public async Task RunAsync(CancellationToken cancellationToken)
    {
        try
        {
            var checkedAt = await CheckAsync(cancellationToken);
            var tickedAt = time.GetUtcNow();
            var wokeUp = false;
            while (true)
            {
                await Task.Delay(Tick, time, cancellationToken);
                var now = time.GetUtcNow();
                var elapsed = now - checkedAt;

                // Just awake the network is often not there yet: checked at the next tick. A clock set back counts as due.
                var slept = now - tickedAt > SleepGap;
                var due = !slept && (elapsed < TimeSpan.Zero || elapsed >= schedule.Every || (wokeUp && elapsed >= UpdateSchedule.Shortest));
                wokeUp = slept;
                if (due)
                {
                    checkedAt = await CheckAsync(cancellationToken);
                }
                else
                {
                    await AnnounceAsync(cancellationToken);
                }

                // A long download is not sleep.
                tickedAt = time.GetUtcNow();
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            // The app is closing.
        }
    }

    private async Task<DateTimeOffset> CheckAsync(CancellationToken cancellationToken)
    {
        await updater.StartAsync(cancellationToken);
        await AnnounceAsync(cancellationToken);
        return time.GetUtcNow();
    }

    /// <summary>Once for a version: with a notification when the window is hidden, otherwise the banner has said it.</summary>
    private async Task AnnounceAsync(CancellationToken cancellationToken)
    {
        if (!updater.IsReady || updater.Version is not { } version || version == _announced)
        {
            return;
        }

        _announced = version;
        if (notifications is not { IsSupported: true } || window is not { IsHidden: true })
        {
            return;
        }

        try
        {
            await notifications.ShowAsync(
                new SystemNotice(Texts.Format("updates.notice.title", version), Texts.Get("updates.notice.body"), null), cancellationToken);
        }
        catch (Exception exception) when (exception is not (OperationCanceledException or OutOfMemoryException))
        {
            // Notifications do not work on this computer: the banner and the settings page still say it.
        }
    }
}
