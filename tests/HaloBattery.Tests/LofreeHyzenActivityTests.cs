using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #884: every Lofree Hyzen query counts as activity for the keyboard, so a 15 s poll kept it from ever
// sleeping. With an activity gate the Hyzen is asked only while someone types on it, at most once per
// HyzenFreshSeconds after a reading, and its last level stays shown (polling paused) while it is idle.
public sealed class LofreeHyzenActivityTests
{
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    private static void Poll(List<HidReplayStep> s) => s.Add(Enum(0x388d, Keys, Vendor));
    // #943 test build 7: an idle poll with nothing held now asks once per session without typing. Where a test is about what
    // happens before or around the first typed reading, that start-up question is one that cannot be sent (the receiver does
    // not open): nothing written, the row as before, and the next key press still asks at once.
    private static void StartNotSent(List<HidReplayStep> s) => s.Add(Open(Vendor) with { Failure = new IOException("injected: the receiver could not be opened") });
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); }
    private static (KeyboardTransactionsTransport T, LofreeProvider P) Rig(List<HidReplayStep> s, MchoseFakeActivity activity)
    {
        var t = new KeyboardTransactionsTransport(s);
        return (t, new LofreeProvider(t, t.Clock, t.Caps, hyzenActivity: activity));
    }

    [Fact]
    public async Task AnIdleHyzenIsAskedOnceAtStartAndThenNotAgainBeforeTheFirstReading()
    {
        // #943 test build 7: rewritten from AnIdleHyzenIsNeverAskedAndShowsNoLevelBeforeTheFirstReading. The first idle poll
        // now asks once at start (here the receiver does not open, so nothing is written); the row is as before (no level,
        // paused, waiting for typing), and the next idle poll sends nothing.
        var s = new List<HidReplayStep>(); Poll(s); StartNotSent(s); LofreeRemainingEnums(s); Poll(s); LofreeRemainingEnums(s);
        var activity = new MchoseFakeActivity { IsActive = false }; var (t, p) = Rig(s, activity);
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("lofree:0025", "Lofree HYZEN67", (int?)null, false, false, true, true, false),
            (status.Key, status.Name, status.Level, status.Online, status.Charging, status.PollingPaused, status.WakeOnInput, status.ChargingKnown));
        Assert.Equal(["k", "a"], activity.Configured.Select(path => System.Text.Encoding.UTF8.GetString(path)));
        Assert.Equal(1, activity.Starts);
        Assert.Contains("  asked once at start (no level yet) -> the question could not be sent, waiting for typing", p.Diagnostics);
        var next = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)null, false, true), (next.Level, next.Online, next.PollingPaused));
        Assert.Contains(p.Diagnostics, line => line.Contains("waiting for typing", StringComparison.Ordinal));
        Assert.Empty(activity.Held);
        t.Complete();   // one OpenPath that failed, no write
    }

    [Fact]
    public async Task TypingAsksOnceThenTheReadingIsKeptForFiveMinutesAndShownWhileIdle()
    {
        var s = new List<HidReplayStep>();
        Poll(s); Ask(s, 69); LofreeRemainingEnums(s);           // typing: asked
        Poll(s); LofreeRemainingEnums(s);                       // typing again within 300 s: not asked
        Poll(s); LofreeRemainingEnums(s);                       // idle: not asked, last level kept (paused)
        Poll(s); Ask(s, 68); LofreeRemainingEnums(s);           // typing after 300 s: asked again
        var activity = new MchoseFakeActivity(); var (t, p) = Rig(s, activity);
        var first = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)69, true, false, false), (first.Level, first.Online, first.PollingPaused, first.ChargingKnown));
        Assert.Equal([LofreeProvider.HyzenFreshSeconds], activity.Held);
        t.Clock.Milliseconds += 200_000;
        var cached = Assert.Single(await p.PollAsync());
        // #952 review: shown as available, but polling is paused: not a new measurement (no FreshKeys, no history).
        Assert.Equal(((int?)69, true, true, false), (cached.Level, cached.Online, cached.PollingPaused, cached.ChargingKnown));
        activity.IsActive = false;
        var idle = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)69, false, true, false), (idle.Level, idle.Online, idle.PollingPaused, idle.Charging));
        activity.IsActive = true; t.Clock.Milliseconds += 100_500;
        var again = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)68, true), (again.Level, again.Online));
        Assert.Equal(2, activity.Held.Count);
        t.Complete();
    }

    [Fact]
    public async Task OneKeyBetweenPollsIsEnoughEvenOutsideTheTenSecondWindow()
    {
        // #884 test build 1: one key to wake the keyboard, then nothing; the poll after it found no typing in
        // the last 10 s and the icon stayed "Not reported yet" for ~30 s. The gate's Wake now counts until asked.
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);      // idle: the start-up question (#943 test build 7), not sent
        Poll(s); Ask(s, 93); LofreeRemainingEnums(s);           // a key was pressed since: asked
        Poll(s); LofreeRemainingEnums(s);                       // the wake was used up: not asked again
        var activity = new MchoseFakeActivity { IsActive = false }; var (t, p) = Rig(s, activity);
        Assert.Equal(1, activity.Subscribers);
        Assert.Null(Assert.Single(await p.PollAsync()).Level);
        activity.Signal();
        var read = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)93, true), (read.Level, read.Online));
        var after = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)93, false, true), (after.Level, after.Online, after.PollingPaused));
        t.Complete();
        p.Dispose();
        Assert.Equal(0, activity.Subscribers);   // an injected gate is unsubscribed, not disposed
        Assert.Equal(0, activity.Disposals);
    }

    // #943 test build 5: an unanswered question a key press started is first asked again by itself 3, 5 and 7 s after each
    // unanswered one (the wake retries); only after those does the 30 s rule below apply. These two tests pinned the 30 s
    // rule right after the first unanswered question, which is what left one key press without a number; they now run
    // through the three retries first. Each unanswered question here is the receiver's "keyboard offline" (0.3 s).
    private static void Offline(List<HidReplayStep> s) { Poll(s); s.Add(Open(Vendor)); Transaction(s, 0xaa, 0); s.Add(Close()); LofreeRemainingEnums(s); }
    private static async Task UnansweredWakeRetries(KeyboardTransactionsTransport t, LofreeProvider p)
    {
        foreach (long gap in new long[] { 3_000, 5_000, 7_000 })
        {
            t.Clock.Milliseconds += gap;
            Assert.Null(Assert.Single(await p.PollAsync()).Level);
        }
        Assert.Contains("  woken by a key press: no answer after 3 more tries, back to waiting for typing", p.Diagnostics);
    }

    [Fact]
    public async Task AWakeDuringTheRetryWaitIsKeptForTheNextQuestion()
    {
        var s = new List<HidReplayStep>();
        Offline(s);                                                                                    // woke, but no answer
        Offline(s); Offline(s); Offline(s);                                                            // the three wake retries
        Poll(s); LofreeRemainingEnums(s);                                                              // 10 s later: retry wait
        Poll(s); Ask(s, 88); LofreeRemainingEnums(s);                                                  // 31 s: asked on the kept wake
        var activity = new MchoseFakeActivity { IsActive = false }; var (t, p) = Rig(s, activity);
        activity.Signal();
        Assert.Null(Assert.Single(await p.PollAsync()).Level);
        await UnansweredWakeRetries(t, p);
        activity.Signal();
        t.Clock.Milliseconds += 10_000;
        Assert.Null(Assert.Single(await p.PollAsync()).Level);
        t.Clock.Milliseconds += 21_000;
        Assert.Equal(88, Assert.Single(await p.PollAsync()).Level);
        t.Complete();
    }

    [Fact]
    public async Task AnUnansweredQuestionIsAskedAgainByTheWakeRetriesThenOnlyAfterThirtySeconds()
    {
        var s = new List<HidReplayStep>();
        Offline(s);                                                                                    // keyboard says offline
        Offline(s); Offline(s); Offline(s);                                                            // the three wake retries
        Poll(s); LofreeRemainingEnums(s);                                                              // 10 s later: not asked
        Poll(s); Ask(s, 55); LofreeRemainingEnums(s);                                                  // 31 s later: asked
        var activity = new MchoseFakeActivity(); var (t, p) = Rig(s, activity);
        var offline = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)null, false, false), (offline.Level, offline.Online, offline.PollingPaused));
        Assert.Equal(3d, p.RefreshInterval);
        await UnansweredWakeRetries(t, p);
        Assert.Empty(activity.Held);
        t.Clock.Milliseconds += 10_000;
        Assert.Null(Assert.Single(await p.PollAsync()).Level);
        Assert.Contains(p.Diagnostics, line => line.Contains("retrying later", StringComparison.Ordinal));
        t.Clock.Milliseconds += 21_000;
        Assert.Equal(55, Assert.Single(await p.PollAsync()).Level);
        t.Complete();
    }

    [Fact]
    public async Task UnpluggingTheReceiverStopsListeningAndForgetsTheLevel()
    {
        var s = new List<HidReplayStep>();
        Poll(s); Ask(s, 61); LofreeRemainingEnums(s);
        s.Add(Enum(0x388d)); LofreeRemainingEnums(s);
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);      // plugged back in: a new session's start-up question (#943 test build 7)
        var activity = new MchoseFakeActivity(); var (t, p) = Rig(s, activity);
        Assert.Equal(61, Assert.Single(await p.PollAsync()).Level);
        Assert.Empty(await p.PollAsync());
        Assert.Equal(1, activity.Closes);
        activity.IsActive = false;
        Assert.Null(Assert.Single(await p.PollAsync()).Level);   // plugged back in: the old 61 % is gone
        t.Complete();
    }

    [Fact]
    public async Task TheGateOnlyCoversTheHyzenNotTheFlowOrTheAulaMouse()
    {
        // No Hyzen receiver: the gate is never configured or started, and the other dialects are enumerated as before.
        var s = new List<HidReplayStep> { Enum(0x388d) }; LofreeRemainingEnums(s);
        var activity = new MchoseFakeActivity(); var (t, p) = Rig(s, activity);
        Assert.Empty(await p.PollAsync());
        Assert.Equal((0, 0), (activity.Starts, activity.Configured.Length));
        t.Complete();
    }
}
