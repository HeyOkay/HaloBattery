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
// level until the next key press; online -> unchanged, next check after 8, 16, then 30 minutes; no answer -> unchanged,
// next try after 30 s. Real KeyboardActivityGate + PollingCoordinator on one injected monotonic clock; the replay script
// fails on any HID step it doesn't list, so a poll with only Poll + LofreeRemainingEnums proves nothing was sent.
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
    private static void Unplugged(List<HidReplayStep> s) { s.Add(Enum(0x388d)); LofreeRemainingEnums(s); }

    private sealed class Listener : IKeyboardActivityListener
    {
        public bool Start(Action<int, string> observe, CancellationToken token = default) => true;
        public void Close() { }
        public void Dispose() { }
    }

    private sealed class Rig : IDisposable
    {
        public readonly KeyboardTransactionsTransport T;
        public readonly KeyboardActivityGate Gate;
        public readonly LofreeProvider P;
        public readonly PollingCoordinator C;
        public PollSnapshot? Last;
        public Rig(List<HidReplayStep> s)
        {
            T = new KeyboardTransactionsTransport(s);
            double Now() => T.Clock.Milliseconds / 1000d;
            Gate = new KeyboardActivityGate(Now, new Listener());
            P = new LofreeProvider(T, T.Clock, T.Caps, hyzenActivity: Gate, monotonicSeconds: Now);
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
    public async Task NoAnswerChangesNothingAndTheNextCheckComesThirtySecondsLater()
    {
        var s = new List<HidReplayStep>();
        Idle(s); Ask(s, 83); Idle(s);
        NoAnswer(s);                // 340 s
        Idle(s);                    // 369 s: nothing sent
        Check(s, 0);                // 370 s
        using var rig = new Rig(s);
        await rig.ReadAt1(83);
        rig.At(100); rig.Type(); await rig.PollAsync();
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(340)));
        Assert.Contains("  idle 240 s: asked whether the keyboard is online -> no answer, next try in 30 s", rig.P.Diagnostics);
        Assert.Equal(((int?)83, false, true, false), Shape(await rig.PollAt(369)));
        Assert.Equal(((int?)83, false, false, true), Shape(await rig.PollAt(370)));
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
