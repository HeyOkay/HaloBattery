using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Host.Surfaces;
using HaloBattery.Tests.Golden;
using HaloBattery.Tray.Shell;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

// #952 review: a Hyzen reading held through the five-minute wait is shown but is not a new battery sample, and the
// Raw Input listener plus the held level and activity follow the Lofree type's on/off state and the receiver's presence.
public sealed class LofreeHyzenLifecycleTests
{
    private const string Key = "lofree:0025";
    private static readonly HidDeviceInfo Keys = Info(0x388d, 0x25, "k", page: 1, usage: 6, iface: 0, product: "HYZEN67@Lofree");
    private static readonly HidDeviceInfo Vendor = Info(0x388d, 0x25, "a", page: 0xff1c, usage: 0x92, iface: 1, product: "HYZEN67@Lofree");
    private static void Poll(List<HidReplayStep> s) => s.Add(Enum(0x388d, Keys, Vendor));
    private static void Unplugged(List<HidReplayStep> s) { s.Add(Enum(0x388d)); LofreeRemainingEnums(s); }
    // #943 test build 7: an idle poll with nothing held now asks once per session (provider created, receiver plugged back
    // in, type turned on again) without typing. These tests used to pin "nothing sent" there; that question is now one that
    // cannot be sent (the receiver does not open): nothing written, the same row (no level, paused), no wake retries.
    private static void StartNotSent(List<HidReplayStep> s) => s.Add(Open(Vendor) with { Failure = new IOException("injected: the receiver could not be opened") });
    private const string StartLine = "  asked once at start (no level yet) -> the question could not be sent, waiting for typing";
    private static void Ask(List<HidReplayStep> s, byte level) { s.Add(Open(Vendor)); Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close()); }

    private sealed class Listener : IKeyboardActivityListener
    {
        public int Starts;
        public bool Running;
        public bool Start(Action<int, string> observe, CancellationToken token = default) { token.ThrowIfCancellationRequested(); Starts++; Running = true; return true; }
        public void Close() => Running = false;
        public void Dispose() => Running = false;
    }

    private sealed class Rig : IDisposable
    {
        public readonly KeyboardTransactionsTransport T;
        public readonly Listener Listener = new();
        public readonly KeyboardActivityGate Gate;
        public readonly LofreeProvider P;
        public readonly PollingCoordinator C;
        public Rig(List<HidReplayStep> s)
        {
            T = new KeyboardTransactionsTransport(s);
            double Now() => T.Clock.Milliseconds / 1000d;
            Gate = new KeyboardActivityGate(Now, Listener);
            P = new LofreeProvider(T, T.Clock, T.Caps, hyzenActivity: Gate, monotonicSeconds: Now);
            C = new PollingCoordinator([new(P)]);
        }
        public void Type() => Gate.Observe(1, "k");
        public async Task<DeviceStatus?> PollAsync() => (await C.PollOnceAsync(force: true)).Statuses.SingleOrDefault(status => status.Key == Key);
        public void Dispose() { C.Dispose(); P.Dispose(); Gate.Dispose(); }
    }

    [Fact]
    public async Task AHeldReadingIsShownButOnlyRealAnswersAreFreshSamples()
    {
        // Real read -> typing again inside the five-minute wait (held reading) -> real read after 300 s, through the
        // real PollingCoordinator: only the two answers are in FreshKeys and pass the tray's history/notification gate.
        var s = new List<HidReplayStep>();
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);
        Poll(s); LofreeRemainingEnums(s);
        Poll(s); Ask(s, 82); LofreeRemainingEnums(s);
        var activity = new MchoseFakeActivity();
        var t = new KeyboardTransactionsTransport(s);
        using var p = new LofreeProvider(t, t.Clock, t.Caps, hyzenActivity: activity);
        using var c = new PollingCoordinator([new(p)]);

        var first = await c.PollOnceAsync(force: true);
        var read = Assert.Single(first.Statuses);
        Assert.Equal(((int?)83, true, false, false, false), (read.Level, read.Online, read.PollingPaused, read.Charging, read.ChargingKnown));
        Assert.Contains(Key, first.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(first, read));

        t.Clock.Milliseconds += 120_000;
        var second = await c.PollOnceAsync(force: true);
        var held = Assert.Single(second.Statuses);
        Assert.Equal(((int?)83, true, true, false, false), (held.Level, held.Online, held.PollingPaused, held.Charging, held.ChargingKnown));
        Assert.DoesNotContain(Key, second.FreshKeys);
        Assert.False(TrayApplication.IsNewSample(second, held));

        t.Clock.Milliseconds += 185_000;
        var third = await c.PollOnceAsync(force: true);
        var again = Assert.Single(third.Statuses);
        Assert.Equal(((int?)82, true, false, false, false), (again.Level, again.Online, again.PollingPaused, again.Charging, again.ChargingKnown));
        Assert.Contains(Key, third.FreshKeys);
        Assert.True(TrayApplication.IsNewSample(third, again));
        t.Complete();
    }

    [Fact]
    public async Task OneRingKeepsTheLowestChargeKeyboardThroughIdleAndWakeNextToAnOnlineMouse()
    {
        // #952 review: real Hyzen rows from the real PollingCoordinator, plus an online mouse at 60 %, fed to the
        // widget's selection the way TaskbarWidget.Update gets them (TrayApplication.WidgetDevices = the tray's raw
        // statuses). Typed: read 15 % -> idle: held 15 % with Online=false, PollingPaused=true -> typing inside the
        // 5-minute wait: held, Online=true -> typing after 300 s: read 14 %. One Ring picks the keyboard every time,
        // All mode keeps both saved slots, and no wake replays the arrival.
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // before any typing: the start-up question, not sent: paused, no level
        Poll(s); Ask(s, 15); LofreeRemainingEnums(s);
        Poll(s); LofreeRemainingEnums(s);
        Poll(s); LofreeRemainingEnums(s);
        Poll(s); Ask(s, 14); LofreeRemainingEnums(s);
        using var rig = new Rig(s);
        var mouse = new DeviceStatus("mouse", "Mouse", 60, Kind: "mouse");
        string[] saved = ["mouse", Key];
        var motion = new WidgetMotion();
        DeviceStatus[]? shown = null;
        async Task<DeviceStatus> Step(int? level, bool online, bool paused)
        {
            var row = (await rig.PollAsync())!;
            Assert.Equal((level, online, paused), (row.Level, row.Online, row.PollingPaused));
            DeviceStatus[] widget = [mouse, row];
            var ring = WidgetLayout.Order(widget, null);
            Assert.Equal([Key, "mouse"], ring.Select(d => d.Key));
            Assert.Equal(level, ring[0].Level);
            Assert.Equal(saved, WidgetLayout.Order(widget, saved).Select(d => d.Key));
            if (shown is not null) Assert.False(motion.ObserveDevices(rig.T.Clock.Milliseconds, shown, ring, 2, false, true));
            shown = ring;
            return row;
        }

        var first = (await rig.PollAsync())!;
        Assert.Equal(((int?)null, false, true), (first.Level, first.Online, first.PollingPaused));
        Assert.Equal(["mouse"], WidgetLayout.Order([mouse, first], null).Select(d => d.Key));   // no level yet: not picked
        rig.Type();
        await Step(15, true, false);
        rig.T.Clock.Milliseconds += 20_000;
        await Step(15, false, true);                    // asleep: held, paused, still the One Ring device
        rig.T.Clock.Milliseconds += 10_000; rig.Type();
        await Step(15, true, true);                     // typing again inside the wait: held, not asked
        rig.T.Clock.Milliseconds += 300_000; rig.Type();
        await Step(14, true, false);                    // fresh answer after the wait
        Assert.False(motion.Arriving);
        Assert.Null(motion.PreviewOrder);
        rig.T.Complete();
    }

    [Fact]
    public async Task TurningTheTypeOffAfterAPollClosesTheListenerAndTurningItOnStartsWithNoActivityOrLevel()
    {
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // idle: the start-up question, not sent
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);   // typed: asked
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // turned off and on again: a new session's start-up question, no level
        using var rig = new Rig(s);
        Assert.Null((await rig.PollAsync())!.Level);
        Assert.True(rig.Listener.Running);
        rig.Type();
        Assert.Equal(83, (await rig.PollAsync())!.Level);
        rig.Type();                                     // still typing when the type is turned off

        Assert.Equal(1, rig.C.SetProviderEnabled("lofree", false));
        Assert.False(rig.Listener.Running);             // closed between polls, not only at the next poll
        Assert.Empty(rig.Gate.Paths);
        Assert.Null(rig.Gate.LastActivity);
        Assert.Null(rig.Gate.NextWake);

        rig.C.SetProviderEnabled("lofree", true);
        var back = await rig.PollAsync();               // inside the old 10 s typing window and 300 s hold
        Assert.Equal(((int?)null, false, true), (back!.Level, back.Online, back.PollingPaused));
        // #943 test build 7: the question here is the new session's start-up question, not one the old typing started.
        Assert.Contains(StartLine, rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("woken by a key press", StringComparison.Ordinal));
        Assert.True(rig.Listener.Running);              // the receiver is present again: listening again
        rig.T.Complete();
    }

    [Fact]
    public async Task UnpluggingWhileTheTypeIsOffLeavesNothingBehind()
    {
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);
        Unplugged(s);                                   // turned on again with the receiver gone
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // plugged back in: the start-up question, no level
        using var rig = new Rig(s);
        await rig.PollAsync(); rig.Type();
        Assert.Equal(83, (await rig.PollAsync())!.Level);
        rig.Type();
        rig.C.SetProviderEnabled("lofree", false);
        Assert.False(rig.Listener.Running);
        int starts = rig.Listener.Starts;

        rig.C.SetProviderEnabled("lofree", true);
        Assert.Null(await rig.PollAsync());
        Assert.Equal((starts, false), (rig.Listener.Starts, rig.Listener.Running));   // never listened while it was gone
        Assert.Empty(rig.Gate.Paths);

        var replugged = await rig.PollAsync();
        Assert.Equal(((int?)null, false, true), (replugged!.Level, replugged.Online, replugged.PollingPaused));
        rig.T.Complete();
    }

    [Fact]
    public async Task ARemovedReceiverForgetsItsPathsAndActivitySoTheSamePathPluggedBackInIsNotAsked()
    {
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);
        Unplugged(s);
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // same paths, seconds after the last key: only the start-up question
        using var rig = new Rig(s);
        await rig.PollAsync(); rig.Type();
        Assert.Equal(83, (await rig.PollAsync())!.Level);
        Assert.NotNull(rig.Gate.NextWake);
        rig.Type();

        Assert.Null(await rig.PollAsync());
        Assert.False(rig.Listener.Running);
        Assert.Empty(rig.Gate.Paths);
        Assert.Null(rig.Gate.LastActivity);
        Assert.Null(rig.Gate.NextWake);

        var replugged = await rig.PollAsync();
        Assert.Equal(((int?)null, false, true), (replugged!.Level, replugged.Online, replugged.PollingPaused));
        // #943 test build 7: the question here is the new session's start-up question, not one the forgotten key started.
        Assert.Contains(StartLine, rig.P.Diagnostics);
        Assert.DoesNotContain(rig.P.Diagnostics, line => line.Contains("woken by a key press", StringComparison.Ordinal));
        rig.T.Complete();
    }

    [Fact]
    public async Task ATurnOffBeforeAPollInFlightStartsTheListenerStillLeavesItClosed()
    {
        // TurnedOff closes the listener, then the poll already in flight configures and starts it again; the
        // poll's own end must close it, or it stays open while the type is off. #943 test build 7: the poll in flight also
        // asks its start-up question (not sendable here), as it would have asked for typing before.
        var s = new List<HidReplayStep>();
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);
        var t = new KeyboardTransactionsTransport(s);
        double Now() => t.Clock.Milliseconds / 1000d;
        var listener = new Listener();
        using var gate = new KeyboardActivityGate(Now, listener);
        using var p = new LofreeProvider(t, t.Clock, t.Caps, hyzenActivity: gate, monotonicSeconds: Now);
        bool once = true;
        t.AfterEnumerate = vid => { if (vid == 0x388d && once) { once = false; p.TurnedOff(); } };
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(((int?)null, true), (status.Level, status.PollingPaused));
        Assert.Equal(1, listener.Starts);               // the poll did start it after the turn-off ...
        Assert.False(listener.Running);                 // ... and closed it again when it ended
        Assert.Empty(gate.Paths);
        t.Complete();
    }

    [Fact]
    public async Task AnAnswerThatRacesATurnOffIsNotKept()
    {
        var s = new List<HidReplayStep>();
        Poll(s); Ask(s, 83); LofreeRemainingEnums(s);
        Poll(s); StartNotSent(s); LofreeRemainingEnums(s);  // turned on again: a new session's start-up question (#943 test build 7)
        var t = new KeyboardTransactionsTransport(s);
        double Now() => t.Clock.Milliseconds / 1000d;
        var listener = new Listener();
        using var gate = new KeyboardActivityGate(Now, listener);
        using var p = new LofreeProvider(t, t.Clock, t.Caps, hyzenActivity: gate, monotonicSeconds: Now);
        bool once = true;
        t.AfterOpen = () => { if (once) { once = false; p.TurnedOff(); } };
        gate.Configure(new[] { "k", "a" }); gate.Observe(1, "k");
        await p.PollAsync();                            // asked; the type is turned off mid-question
        Assert.False(listener.Running);
        Assert.Null(gate.LastActivity);
        t.AfterOpen = null;
        var next = Assert.Single(await p.PollAsync());  // turned on again: the 83 % that raced the turn-off is gone
        Assert.Equal(((int?)null, false, true), (next.Level, next.Online, next.PollingPaused));
        t.Complete();
    }
}
