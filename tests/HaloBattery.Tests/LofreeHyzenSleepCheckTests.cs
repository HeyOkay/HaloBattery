using System.Text.Json.Nodes;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.History;
using HaloBattery.Core.Presentation;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Notifications;
using HaloBattery.Tray.Shell;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #943 (test build 3): with no questions while idle the Hyzen sleeps again, but its held level stayed drawn as live after
// it had fallen asleep ("Device Offline" in Lofree's web driver). After 240 s without typing (and never inside the
// five-minute hold after a reading) Halo now sends only the online question AA: asleep -> the asleep row with the last
// level until the next key press; online -> unchanged, next check after 8, 16, then 30 minutes; no answer after accepted
// writes -> unchanged, the same growing gaps (#952 review); START taken but never acknowledged (the #943 reporter's
// sleeping HYZEN67) -> asleep; nothing sent -> one retry after 30 s, then the same gaps; no
// running activity listener -> nothing sent at all. Real KeyboardActivityGate + PollingCoordinator on one injected
// monotonic clock; the replay script fails on any HID step it doesn't list, so a poll with only Poll +
// LofreeRemainingEnums proves nothing was sent.
public sealed class LofreeHyzenSleepCheckTests
{
    private const string Key = "lofree:0025";
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    private static void Idle(List<HidReplayStep> s) { s.Add(Enum(0x388d, Keys, Vendor)); LofreeRemainingEnums(s); }
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); LofreeRemainingEnums(s); }
    // Exactly one start/AA/end transaction, no 1A. Online byte (payload[7]): 0 = asleep, 7 = online.
    private static void Check(List<HidReplayStep> s, byte online) { s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, online); s.Add(Close()); LofreeRemainingEnums(s); }
    private static void NoAnswer(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1)) with { Failure = new IOException("injected: the receiver did not take the question") });
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // #952 review: the receiver takes START (and acknowledges it) and AA, but the AA reply never comes: every read until
    // the 3 s deadline is empty, END is still written, and its wait has no time left.
    private static void Silent(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); s.Add(Read(64, 100, LofreeReply(1)));
        s.Add(Write(LofreeFrame(0xaa))); for (int i = 0; i < 29; i++) s.Add(Read(64, 100));
        s.Add(Write(LofreeFrame(2)));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // #943 (the reporter's test build 4 Diagnostics, keyboard asleep per Lofree's web driver): the receiver takes START but
    // never acknowledges it. Every read until the 3 s deadline is empty; AA and END are never written.
    private static void NoStartAck(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); for (int i = 0; i < 30; i++) s.Add(Read(64, 100));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // Real hidapi: a refused write comes back as -1 (an IOException mapped to -1), and the start acknowledgement is still
    // awaited; with no write accepted this is "not sent", never asleep.
    private static void StartRefused(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1)) with { Failure = new IOException("injected: write returned -1") });
        for (int i = 0; i < 30; i++) s.Add(Read(64, 100));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // #966 review: the receiver takes START, but the first read of the acknowledgement wait throws (hidapi turns a negative
    // read result into an IOException). The wait stops at once: AA and END are never written.
    private static void StartReadFails(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); s.Add(Read(64, 100) with { Failure = new IOException("injected: hid_read returned -1") });
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    // The receiver takes START and sends a report during the 3 s wait, but never the acknowledgement: it is talking, so this
    // is not the all-empty wait of a sleeping HYZEN67.
    private static void StartOtherReport(List<HidReplayStep> s)
    {
        s.Add(Enum(0x388d, Keys, Vendor)); s.Add(Open(Vendor));
        s.Add(Write(LofreeFrame(1))); s.Add(Read(64, 100, Beat(0xff))); for (int i = 0; i < 29; i++) s.Add(Read(64, 100));
        s.Add(Close()); LofreeRemainingEnums(s);
    }
    private static void Unplugged(List<HidReplayStep> s) { s.Add(Enum(0x388d)); LofreeRemainingEnums(s); }

    private sealed class Listener : IKeyboardActivityListener
    {
        public bool Starts = true;
        public bool Start(Action<int, string> observe, CancellationToken token = default) => Starts;
        public void Close() { }
        public void Dispose() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly KeyboardTransactionsTransport T;
        public readonly KeyboardActivityGate Gate;
        public readonly Listener L = new();
        public readonly LofreeProvider P;
        public readonly PollingCoordinator C;
        public PollSnapshot? Last;
        public Rig(List<HidReplayStep> s, bool nativeWriteErrorsAsNegative = false)
        {
            T = new KeyboardTransactionsTransport(s);
            double Now() => T.Clock.Milliseconds / 1000d;
            Gate = new KeyboardActivityGate(Now, L);
            P = new LofreeProvider(T, T.Clock, T.Caps, nativeWriteErrorsAsNegative, hyzenActivity: Gate, monotonicSeconds: Now);
            C = new PollingCoordinator([new(P)]);
        }
        public void At(double seconds) { long ms = (long)(seconds * 1000); Assert.True(ms >= T.Clock.Milliseconds); T.Clock.Milliseconds = ms; }
        public void Type() => Gate.Observe(1, "k");
        public async Task<DeviceStatus?> PollAsync() { Last = await C.PollOnceAsync(force: true); return Last.Statuses.SingleOrDefault(status => status.Key == Key); }
        public async Task<DeviceStatus> PollAt(double seconds) { At(seconds); return (await PollAsync())!; }
        // The first poll configures the gate's paths (typing before it is not on a known path), then a key at 1 s is read.
        public async Task ReadAt1(int level)
        {
            Assert.Null((await PollAt(0)).Level);
            At(1); Type();
            Assert.Equal(level, (await PollAsync())!.Level);
        }
        public void Dispose() { C.Dispose(); P.Dispose(); Gate.Dispose(); }
    }

    private static (int?, bool, bool, bool) Shape(DeviceStatus row) => (row.Level, row.Online, row.PollingPaused, row.Asleep);

    [Fact]
    public async Task TheFirstCheckComesTwoHundredFortySecondsAfterTheLastKeyAsksOnlyAAAndAnAsleepAnswerGreysTheRowUntilTyping()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);        // 0 s: before typing; 1 s: typed, read 83 %
        Idle(s);                    // 100 s: typing again inside the hold: held, nothing sent
        Idle(s);                    // 339 s: 239 s after the last key: nothing sent
        Check(s, 0);                // 340 s: 240 s: one AA transaction, the receiver says asleep
        Idle(s); Idle(s);           // 400 s, 4000 s: asleep, nothing sent
        Ask(s, 82);                 // 4001 s: a key press: AA + 1A as before
        Idle(s);                    // 4020 s: idle again: not asleep any more, held and paused
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type();
        Assert.Equal(((int?)83, true, true, false), Shape((await rig.PollAsync())!));

        var before = await rig.PollAt(339);
        Assert.Equal(((int?)83, false, true, false), Shape(before));
        Assert.Contains("  idle 239 s: online check in 1 s", rig.P.Diagnostics);

        var asleep = await rig.PollAt(340);
        Assert.Equal(((int?)83, false, false, true), Shape(asleep));
        Assert.Equal((false, false, true, "keyboard"), (asleep.Charging, asleep.ChargingKnown, asleep.WakeOnInput, asleep.Kind));
        Assert.Contains("  idle 240 s: asked whether the keyboard is online -> asleep, showing the last level", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("cmd 1a", StringComparison.Ordinal));
        // Greyed tray icon (not active), the asleep tooltip, not live in the widget and never the One Ring device.
        var icon = new TrayPreferences(new JsonObject()).RenderOptions(asleep, 32, false, 0);
        Assert.Equal(((int?)83, false, false), (icon.Level, icon.Online, icon.ForceActive));
        Assert.False(DeviceLiveRow.ShownAsLive(asleep));
        var mouse = new DeviceStatus("mouse", "Mouse", 60, Kind: "mouse");
        Assert.Equal(["mouse"], WidgetLayout.Order([mouse, asleep], null).Select(d => d.Key));
        // Not a reading: no history sample through the tray's own rule, and no alert even with a 95 % threshold.
        var history = new BatteryHistory();
        int Samples() => history.SnapshotJson()["devices"]?[Key]?["samples"]?.AsArray().Count ?? 0;
        history.Record(Key, 84, false, true, 1000); history.Record(Key, 83, false, true, 1100);
        int samples = Samples();
        if (TrayApplication.IsNewSample(rig.Last!, asleep))
            history.Record(asleep.Key, asleep.Level, asleep.Charging, asleep.Online, 1200, asleep.IsCoarseReading);
        Assert.Equal(samples, Samples());
        var alerts = new List<BatteryNotification>();
        var notifications = new BatteryNotificationManager(Substitute.For<IUserNotificationState>(), alerts.Add, milliseconds: () => 0);
        notifications.Process(asleep, new NotificationOptions(Low: 95, Connected: true));
        Assert.Empty(alerts);

        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(400)));
        Assert.Contains("  asleep: waiting for typing", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(4000)));

        rig.At(4001); rig.Type();
        var woke = (await rig.PollAsync())!;
        Assert.Equal(((int?)82, true, false, false), Shape(woke));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(rig.Last!, woke));
        Assert.Equal(((int?)82, false, true, false), Shape(await rig.PollAt(4020)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AnOnlineAnswerKeepsTheRowAndTheNextChecksComeEightSixteenThenEveryThirtyMinutes()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Idle(s); Check(s, 7);       // 339 s nothing, 340 s online
        Idle(s); Check(s, 7);       // +479 nothing, +480
        Idle(s); Check(s, 7);       // +959 nothing, +960
        Idle(s); Check(s, 7);       // +1799 nothing, +1800
        Idle(s); Check(s, 7);       // +1799 nothing, +1800 (cap)
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        double at = 340;
        foreach (double gap in new double[] { 0, 480, 960, 1800, 1800 })
        {
            at += gap;
            Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(at - 1)));
            var row = await rig.PollAt(at);
            Assert.Equal(((int?)83, false, true, false), Shape(row));   // the display stays as it was
            Assert.Contains(rig.P.Diagnostics, line => line.StartsWith($"  idle {at - 100:F0} s: asked whether the keyboard is online -> online, next check in ", StringComparison.Ordinal));
        }
        Assert.Contains("  idle 5280 s: asked whether the keyboard is online -> online, next check in 1800 s", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task TheFirstCheckNeverComesInsideTheFiveMinuteHoldAfterAReading()
    {
        // The key at 1 s and the reading that ends at 1.6 s (two transactions of three 100 ms reads): 240 s after the key
        // is 241 s, but the hold after the reading runs until 301.6 s, so the first check waits for it.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);
        Idle(s); Idle(s);           // 241 s, 301 s: nothing sent
        Check(s, 0);                // 302 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(241)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(301)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(302)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AQuestionThatCouldNotBeSentIsRetriedOnceAfterThirtySecondsThenWaitsTheGrowingGaps()
    {
        // #952 review: the 30 s retry is kept only for a question no write of which was accepted, and only once in a row:
        // a second failure waits 480 s, so a receiver that refuses every write is not asked every 30 s while idle.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        NoAnswer(s);                // 340 s: START refused
        Idle(s);                    // 369 s: nothing sent
        NoAnswer(s);                // 370 s: refused again
        Idle(s);                    // 849 s: nothing sent
        Check(s, 0);                // 850 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(340)));
        Assert.Contains("  idle 240 s: the online question could not be sent, next try in 30 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(369)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(370)));
        Assert.Contains("  idle 270 s: the online question could not be sent again, next check in 480 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(849)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(850)));
        rig.T.Complete();
    }

    [Fact]
    public async Task RepliesLostAfterTheQuestionWasTakenWaitEightSixteenThenThirtyMinutesAndNeverMeanAsleep()
    {
        // #952 review: START and AA are written and acknowledged/accepted, but the AA reply is lost, again and again. The
        // question may still have reached the keyboard and restarted its sleep timer, so a silent check waits the same
        // growing gaps as an online answer (never 30 s), measured from the silent check, and keeps the last reading.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Idle(s); Silent(s);         // 339 s nothing, 340 s silent
        Idle(s); Idle(s); Silent(s); // 370 s and 819 s nothing, 820 s silent
        Idle(s); Silent(s);         // +959 nothing, +960 silent
        Idle(s); Silent(s);         // +1799 nothing, +1800 silent
        Idle(s); Silent(s);         // +1799 nothing, +1800 silent (cap)
        Idle(s); Check(s, 7);       // an answer later still counts on: +1799 nothing, +1800 online
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(339)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(340)));
        Assert.Contains("    cmd aa: no answer", rig.P.Diagnostics);
        Assert.Contains("  idle 240 s: asked whether the keyboard is online -> no answer, next check in 480 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(370)));     // no 30 s retry
        double at = 340;
        foreach (double gap in new double[] { 480, 960, 1800, 1800 })
        {
            at += gap;
            Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(at - 1)));
            Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(at)));  // never asleep, level kept
        }
        Assert.Contains("  idle 5280 s: asked whether the keyboard is online -> no answer, next check in 1800 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(at + 1799)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(at + 1800)));
        Assert.Contains("  idle 7080 s: asked whether the keyboard is online -> online, next check in 1800 s", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task AStartFrameTheReceiverNeverAcknowledgesMeansAsleepGreysTheRowAndSendsNothingUntilTyping()
    {
        // #943 test build 4: with the HYZEN67 asleep ("Device Offline" in Lofree's web driver) the reporter's Diagnostics
        // showed "cmd aa: no start acknowledgement" at idle 353 s and 1167 s, and build 4 treated that as no answer (never
        // asleep). START taken but never acknowledged now means asleep: the asleep row with the last level, AA never
        // written, nothing more sent until a key press, which reads the level as usual.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);        // 0 s: before typing; 1 s: typed, read 83 %
        Idle(s);                    // 100 s: typing inside the hold: held, nothing sent
        Idle(s);                    // 339 s: nothing sent
        NoStartAck(s);              // 453 s: idle 353 s, START unacknowledged, no AA, no END
        Idle(s); Idle(s);           // 500 s, 4000 s: asleep, nothing sent
        Ask(s, 82);                 // 4001 s: a key press: AA + 1A as before
        Idle(s);                    // 4020 s: idle again: held and paused, not asleep
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(339)));

        var asleep = await rig.PollAt(453);
        Assert.Equal(((int?)83, false, false, true), Shape(asleep));
        Assert.Equal((false, false, true, "keyboard"), (asleep.Charging, asleep.ChargingKnown, asleep.WakeOnInput, asleep.Kind));
        Assert.Contains("    cmd aa: no start acknowledgement", rig.P.Diagnostics);
        Assert.Contains("  idle 353 s: asked whether the keyboard is online -> no start acknowledgement (asleep), showing the last level", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("no answer", StringComparison.Ordinal));
        var icon = new TrayPreferences(new JsonObject()).RenderOptions(asleep, 32, false, 0);
        Assert.Equal(((int?)83, false, false), (icon.Level, icon.Online, icon.ForceActive));
        Assert.False(DeviceLiveRow.ShownAsLive(asleep));

        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(500)));
        Assert.Contains("  asleep: waiting for typing", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("cmd", StringComparison.Ordinal));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(4000)));

        rig.At(4001); rig.Type();
        var woke = (await rig.PollAsync())!;
        Assert.Equal(((int?)82, true, false, false), Shape(woke));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.Equal(((int?)82, false, true, false), Shape(await rig.PollAt(4020)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AReadErrorAfterAnAcceptedStartIsATransportErrorThatKeepsTheRowHeldAndNeverMeansAsleep()
    {
        // #966 review (HeyOkay): START accepted, then the first read throws an IOException. Wait returns at once, so this is
        // not the reporter's three seconds of empty reads. It must not latch the asleep state: the row stays held and paused,
        // and the next check waits the growing gaps a silent check got before #966 (480 s, then 960 s), not until typing.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        StartReadFails(s);          // 340 s: START accepted, the read throws
        Idle(s); Idle(s);           // 400 s, 819 s: nothing sent
        StartReadFails(s);          // 820 s: the same again
        Idle(s);                    // 1779 s: nothing sent
        Check(s, 7);                // 1780 s: online
        using var rig = new Rig(s, nativeWriteErrorsAsNegative: true);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        var row = await rig.PollAt(340);
        Assert.Equal(((int?)83, false, true, false), Shape(row));
        Assert.Contains("    read: injected: hid_read returned -1", rig.P.Diagnostics);
        Assert.Contains("    cmd aa: no start acknowledgement (the read failed)", rig.P.Diagnostics);
        Assert.Contains("  idle 240 s: asked whether the keyboard is online -> the reply could not be read, next check in 480 s", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("asleep", StringComparison.Ordinal));
        var icon = new TrayPreferences(new JsonObject()).RenderOptions(row, 32, false, 0);
        Assert.Equal(((int?)83, true, true), (icon.Level, icon.Online, icon.ForceActive));
        Assert.True(DeviceLiveRow.ShownAsLive(row));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(400)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(819)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(820)));
        Assert.Contains("  idle 720 s: asked whether the keyboard is online -> the reply could not be read, next check in 960 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(1779)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(1780)));
        Assert.Contains("  idle 1680 s: asked whether the keyboard is online -> online, next check in 1800 s", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task AStartWaitThatRanOutWhileTheReceiverSentOtherReportsIsNoAnswerNotAsleep()
    {
        // Only a wait in which every read came back empty is the sleeping keyboard's unacknowledged START. A receiver that
        // sent anything else in those 3 s is talking: no answer, growing gaps, never asleep.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        StartOtherReport(s);        // 340 s
        Idle(s);                    // 819 s: nothing sent
        Check(s, 0);                // 820 s: asleep
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(340)));
        Assert.Contains("    cmd aa: no start acknowledgement", rig.P.Diagnostics);
        Assert.Contains("  idle 240 s: asked whether the keyboard is online -> no answer, next check in 480 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(819)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(820)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AStartFrameTheReceiverRefusedIsNotSentNotAsleepEvenThoughTheAcknowledgementWasAwaited()
    {
        // With real hidapi a refused START comes back as -1 and Command still waits for the acknowledgement. No write was
        // accepted, so this stays "not sent" (one 30 s retry), never the asleep path of an unacknowledged START.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        StartRefused(s);            // 340 s: write refused, no acknowledgement
        Idle(s);                    // 369 s: nothing sent
        Check(s, 7);                // 370 s: the retry, online
        using var rig = new Rig(s, nativeWriteErrorsAsNegative: true);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(340)));
        Assert.Contains("    cmd aa: no start acknowledgement", rig.P.Diagnostics);
        Assert.Contains("  idle 240 s: the online question could not be sent, next try in 30 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(369)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(370)));
        Assert.Contains("  idle 270 s: asked whether the keyboard is online -> online, next check in 480 s", rig.P.Diagnostics);
        rig.T.Complete();
    }

    [Fact]
    public async Task AListenerThatDoesNotStartAfterAReadingSendsNothingAndIdleTimeCountsOnlyOnceItRuns()
    {
        // #952 review: past the idle deadline (340 s) the Raw Input listener fails to start. Typing can't be seen, so 240 s
        // of quiet is not established: no idle check, no level question, the last level held as before. When the listener
        // runs again (4001 s), idle time counts from then, not from the last key it saw at 100 s.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Idle(s); Idle(s);           // 400 s, 4000 s: listener down, nothing sent
        Idle(s); Idle(s);           // 4001 s, 4240 s: listener back, nothing sent
        Check(s, 0);                // 4241 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        rig.L.Starts = false;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(400)));
        Assert.Contains("  not asked: the keyboard activity listener did not start, so typing can't be seen", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("idle", StringComparison.Ordinal));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(4000)));
        rig.L.Starts = true;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(4001)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(4240)));
        Assert.Contains("  idle 239 s: online check in 1 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(4241)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AListenerThatDoesNotStartWhileTheKeyboardIsAsleepHoldsTheLevelAndAsksAgainOnlyAfterItRuns()
    {
        // An asleep row needs a working listener to end it with a key press: while it can't start, the row goes back to the
        // held level and nothing is sent; once it runs again, the next check waits a full 240 s from then.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Check(s, 0);                // 340 s: asleep
        Idle(s);                    // 400 s: listener down
        Idle(s); Idle(s);           // 500 s, 739 s: listener back, nothing sent
        Check(s, 0);                // 740 s: asleep again
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.True((await rig.PollAt(340)).Asleep);
        rig.L.Starts = false;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(400)));
        rig.L.Starts = true;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(500)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(739)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(740)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AChangedPathSetOnTheReceiverRestartsTheIdleTime()
    {
        // A new keyboard collection on the receiver changes the configured paths, and the gate forgets the last key press
        // (here at 299 s). Idle time then counts from that poll (300 s), not from the reading at 1 s, so no check at 302 s.
        var keys2 = Info(0x388d, 0x25, "k2", page: 1, usage: 6, iface: 2, product: "HYZEN67@Lofree");
        void Idle2(List<HidReplayStep> list) { list.Add(Enum(0x388d, Keys, keys2, Vendor)); LofreeRemainingEnums(list); }
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);
        Idle2(s); Idle2(s); Idle2(s); // 300 s, 302 s, 539 s: nothing sent
        s.Add(Enum(0x388d, Keys, keys2, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 0); s.Add(Close()); LofreeRemainingEnums(s);   // 540 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(299); rig.Type();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(300)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(302)));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(539)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(540)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AWakeLatchedBeforeTheListenerFailedToStartAsksNothingWhenItRunsAgainUntilTheIdleCheckIsDue()
    {
        // #952 review (the reviewer's timeline): read at 1 s; a key at 310 s, after the five-minute hold, raises the gate's
        // Wake (pending until asked); the listener fails to start at 311 s and runs again at 1000 s with no further key. The
        // wake came from the lost session, so nothing is written at 1000 s: the next question is the idle check 240 s later.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);
        Idle(s);                    // 311 s: listener down, nothing sent
        Idle(s); Idle(s);           // 1000 s, 1239 s: listener back, no key: nothing sent
        Check(s, 0);                // 1240 s: the idle check, AA only
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(310); rig.Type();
        Assert.Equal(340d, rig.Gate.NextWake);      // the key raised Wake (floor moved from 301.6 s to 310 + 30 s)
        rig.L.Starts = false;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(311)));
        Assert.Contains("  not asked: the keyboard activity listener did not start, so typing can't be seen", rig.P.Diagnostics);
        rig.L.Starts = true;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(1000)));
        Assert.Contains("  idle 0 s: online check in 240 s", rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("cmd", StringComparison.Ordinal));
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(1239)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(1240)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AKeyPressedAfterTheListenerRunsAgainStillAsksAtTheNextPoll()
    {
        // Same lost session as above, then one key at 1005 s on the recovered listener: its wake is kept, so the poll at
        // 1020 s (outside the ten-second typing window) asks AA + 1A and shows a fresh reading.
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);
        Idle(s);                    // 311 s: listener down
        Idle(s);                    // 1000 s: listener back, no key
        Ask(s, 82);                 // 1020 s: the key at 1005 s: asked
        Idle(s);                    // 1021 s: the wake was used up
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(310); rig.Type();
        rig.L.Starts = false;
        await rig.PollAt(311);
        rig.L.Starts = true;
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(1000)));
        rig.At(1005); rig.Type();
        Assert.Equal(1035d, rig.Gate.NextWake);
        var woke = await rig.PollAt(1020);
        Assert.Equal(((int?)82, true, false, false), Shape(woke));
        Assert.Contains(Key, rig.Last!.FreshKeys);
        Assert.Equal(((int?)82, false, true, false), Shape(await rig.PollAt(1021)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AWakeFromPathsTheReceiverNoLongerHasAsksNothingButAKeyOnItsNewPathsDoes()
    {
        // #952 review: a key at 310 s on collection "k" raises Wake; at 311 s the receiver's keyboard collection is "k2"
        // instead, so the gate forgets "k" and its key press. That wake must not ask. A key on "k2" at 320 s is typing on
        // the new paths: its wake asks at 340 s (outside the ten-second window).
        var keys2 = Info(0x388d, 0x25, "k2", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83);
        s.Add(Enum(0x388d, keys2, Vendor)); LofreeRemainingEnums(s);    // 311 s: new path set, nothing sent
        s.Add(Enum(0x388d, keys2, Vendor)); s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, 82); s.Add(Close()); LofreeRemainingEnums(s);   // 340 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(310); rig.Type();
        Assert.Equal(340d, rig.Gate.NextWake);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(311)));
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("cmd", StringComparison.Ordinal));
        rig.At(320); rig.Gate.Observe(1, "k2");
        Assert.Equal(350d, rig.Gate.NextWake);
        Assert.Equal(((int?)82, true, false, false), Shape(await rig.PollAt(340)));
        rig.T.Complete();
    }

    [Fact]
    public async Task AKeyPressEndsTheBackoffAndTheNextCheckCountsFromTheNewKeyAndReading()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Check(s, 7);                // 340 s: online, next check would be 820 s
        Ask(s, 82);                 // 500 s: typed: read 82 % (ends 500.6 s)
        Idle(s);                    // 800 s: inside the new hold: nothing sent
        Check(s, 0);                // 801 s: max(500 + 240, 500.6 + 300), not the old 820 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        await rig.PollAt(340);
        rig.At(500); rig.Type();
        Assert.Equal(((int?)82, true, false, false), Shape((await rig.PollAsync())!));
        Assert.Equal(((int?)82, false, true, false), Shape(await rig.PollAt(800)));
        Assert.Equal(((int?)82, false, false, true), Shape(await rig.PollAt(801)));
        rig.T.Complete();
    }

    [Fact]
    public async Task UnpluggingTheReceiverWhileTheKeyboardIsAsleepClearsTheAsleepState()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Check(s, 0);                // 340 s: asleep
        Unplugged(s);
        Idle(s);                    // plugged back in: waiting for typing, no level, not asleep
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.True((await rig.PollAt(340)).Asleep);
        Assert.Null(await rig.PollAt(350));
        Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(360)));
        rig.T.Complete();
    }

    [Fact]
    public async Task TurningTheLofreeTypeOffWhileTheKeyboardIsAsleepClearsTheAsleepState()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        Check(s, 0);                // 340 s: asleep
        Idle(s);                    // turned off and on again: waiting for typing, no level, not asleep
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.True((await rig.PollAt(340)).Asleep);
        rig.C.SetProviderEnabled("lofree", false);
        rig.C.SetProviderEnabled("lofree", true);
        Assert.Equal(((int?)null, false, true, false), Shape(await rig.PollAt(360)));
        rig.T.Complete();
    }
}
