using FsCheck;
using FsCheck.Fluent;
using Jmac.Desktop.Core.Offers;
using Jmac.Desktop.Core.Sync;

namespace Jmac.Desktop.Core.Tests;

/// <summary>
/// Two desktop apps and the web app work on the same offers in any order, with the network going away and
/// requests or answers lost on the way. Once everything is back online and synced, both apps have exactly
/// what the server has, nothing was saved twice and nothing added offline was lost without being reported.
/// </summary>
public sealed class OfferSyncPropertyTests
{
    private static readonly StageId[] StageChoices = [StageId.Saved, StageId.Applied, StageId.TechnicalInterview, StageId.Rejected];

    private static readonly string[] SharedLinks =
    [
        "https://justjoin.it/job-offer/acme-net",
        "https://justjoin.it/job-offer/acme-net?utm_source=newsletter",
        "https://nofluffjobs.com/pl/job/tester-beta",
    ];

    [Fact]
    public void Two_devices_converge_without_duplicates_or_lost_offers()
    {
        var property = Prop.ForAll(ArbMap.Default.ArbFor<int[]>(), ArbMap.Default.ArbFor<int>(), Scenario);
        Check.One(Config.QuickThrowOnFailure.WithMaxTest(300), property);
    }

    /// <summary>Each code is one step (who does what); the seed decides which requests are lost.</summary>
    private static void Scenario(int[] codes, int seed)
    {
        var server = new FakeServer();
        using var a = new Device(server);
        using var b = new Device(server);
        Device[] devices = [a, b];
        var random = new Random(seed);
        Fault Faults(string call) => random.Next(8) switch
        {
            0 => Fault.LostRequest,
            1 => Fault.LostAnswer,
            _ => Fault.None,
        };
        a.Link.Faults = Faults;
        b.Link.Faults = Faults;

        var created = new HashSet<Guid>();
        var droppedAsDuplicates = new HashSet<Guid>();
        void Note(SyncResult result) =>
            droppedAsDuplicates.UnionWith(result.Problems.Where(p => p.Kind == SyncProblemKind.Duplicate).Select(p => p.OfferId));

        var step = 0;
        foreach (var code in codes ?? [])
        {
            var value = code & int.MaxValue;
            var device = devices[value / 8 % 2];
            var arg = value / 16;
            switch (value % 8)
            {
                case 0:
                    var url = arg % 3 == 0 ? SharedLinks[arg / 3 % SharedLinks.Length] : null;
                    var offer = new NewOffer(url, $"Offer {step}", "Acme", null, WorkMode.Remote, null, StageChoices[arg % StageChoices.Length]);
                    created.Add(Run(device.Sync.CreateLocallyAsync(offer, Guid.CreateVersion7(), CancellationToken.None)).Summary.Id);
                    break;
                case 1 when device.Store.Offers.Count > 0:
                    var local = device.Store.Offers.Keys.ElementAt(arg % device.Store.Offers.Count);
                    Run(device.Sync.ChangeStageLocallyAsync(local, StageChoices[arg / 7 % StageChoices.Length], CancellationToken.None));
                    break;
                case 2 or 7:
                    Note(Run(device.Sync.SyncAsync(CancellationToken.None)));
                    break;
                case 3:
                    device.Network.IsOnline = !device.Network.IsOnline;
                    break;
                case 4 when server.Live.Any():
                    var changed = server.Live.ElementAt(arg % server.Live.Count());
                    server.ChangeStage(changed.Summary.Id, StageChoices[arg / 5 % StageChoices.Length], changed.ETag!);
                    break;
                case 5 when server.Live.Any():
                    server.Delete(server.Live.ElementAt(arg % server.Live.Count()).Summary.Id);
                    break;
                case 6:
                    server.ForgetIdempotencyKeys();
                    break;
            }

            step++;
        }

        // Everything back online: two rounds bring each device what the other one sent.
        foreach (var device in devices)
        {
            device.Network.IsOnline = true;
            device.Link.Faults = _ => Fault.None;
        }

        for (var round = 0; round < 2; round++)
        {
            foreach (var device in devices)
            {
                var result = Run(device.Sync.SyncAsync(CancellationToken.None));
                Assert.Equal(SyncOutcome.Synced, result.Outcome);
                Note(result);
            }
        }

        var expected = server.Live.ToDictionary(o => o.Summary.Id, o => (o.Summary.Stage, o.ETag));
        foreach (var device in devices)
        {
            Assert.Empty(device.Queue.Changes);
            Assert.Equal(
                expected.OrderBy(e => e.Key).ToList(),
                device.Store.Offers.ToDictionary(o => o.Key, o => (o.Value.Summary.Stage, o.Value.ETag)).OrderBy(e => e.Key).ToList());
        }

        // Each offer was created once (a retry after a lost answer never adds a second copy) ...
        var titles = server.Rows.Values.Select(r => r.Offer.Summary.Title).ToList();
        Assert.Equal(titles.Count, titles.Distinct(StringComparer.Ordinal).Count());

        // ... and every offer added offline reached the server, unless it was reported as already saved.
        Assert.All(created, id => Assert.True(server.Rows.ContainsKey(id) || droppedAsDuplicates.Contains(id), $"Offer {id} was lost."));
    }

    /// <summary>The fakes answer at once, so the steps run in order on this thread.</summary>
    private static T Run<T>(Task<T> task)
    {
        Assert.True(task.IsCompleted, "The fakes answer synchronously.");
        return task.GetAwaiter().GetResult();
    }
}
