using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using HaloBattery.Tray.Notifications;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

// Test build 3. Test build 2 in the tray on the owner's Maxwell (4B19) with Audeze HQ and Audeze Overlay open: always
// 99 %, but greyed for 15-45 s several times, because about one poll in two or three got no answer (the Overlay took
// it) and build 2 greyed the icon on the first miss; and no row for the first ~70 s, until the first answer. Now a
// miss keeps the last level live for 90 s (greyed after that, until 300 s), and with nothing to show yet the reader
// asks the coordinator for a re-check 5 s later, at most 3 times per serial until a reading or a relink.
// PR #928 review: the live row within the grace is a held reading (Online, PollingPaused), so the coordinator leaves
// it out of FreshKeys and the tray never records it as a new battery sample; its charging state is the reading's own
// only while the same cable/receiver endpoints are present.
// Frames: the owner's capture with the Overlay running (probe_overlay.txt), first 24 bytes, zero-padded to 62.
public sealed class AudezeGraceTests
{
    private static byte[] Frame(string hex) { var r = new byte[62]; Convert.FromHexString(hex.Replace(" ", "")).CopyTo(r, 0); return r; }
    // Round 3, reads 1-3: our answer (len 16, 100 %), then len 0 reports.
    private static readonly string[] Answer =
    [
        "07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
    ];
    // Round 2, read 20: the Overlay's own `83 2C` reply (fresh, len 10), not a battery answer.
    private const string OverlayReply = "07 0a 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00";

    private static void Live(List<TurtleBeachTestStep> s, HidDeviceInfo a)
    { s.Add(Enum(a)); s.Add(Open(a)); s.Add(Write(AudezeBatteryPacket())); foreach (string hex in Answer) s.Add(Input(Frame(hex))); s.Add(Close()); }
    // A poll whose three battery queries each see 8 of the Overlay's replies and none of ours.
    private static void Missed(List<TurtleBeachTestStep> s, HidDeviceInfo a)
    { s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(OverlayReply))); } s.Add(Close()); }
    // A real answer: a new measurement.
    private static void AssertLive(DeviceStatus row, int level, bool charging = false)
    {
        Assert.Equal("audeze:SN", row.Key); Assert.Equal("Audeze Maxwell", row.Name); Assert.Equal(level, row.Level); Assert.True(row.Online); Assert.False(row.Asleep);
        Assert.False(row.PollingPaused); Assert.Equal(charging, row.Charging); Assert.True(row.ChargingKnown); Assert.Equal("", row.UiMessage); Assert.Equal("", row.Approx);
    }
    // The last reading within the grace: drawn live (Online), held (PollingPaused), never a measurement.
    private static void AssertHeldLive(DeviceStatus row, int level, bool charging = false, bool chargingKnown = true)
    {
        Assert.Equal("audeze:SN", row.Key); Assert.Equal("Audeze Maxwell", row.Name); Assert.Equal(level, row.Level); Assert.True(row.Online); Assert.False(row.Asleep);
        Assert.True(row.PollingPaused); Assert.False(row.PollingStale); Assert.Equal(charging, row.Charging); Assert.Equal(chargingKnown, row.ChargingKnown);
        Assert.Equal("", row.UiMessage); Assert.Equal("", row.Approx);
    }
    private static void AssertGreyed(DeviceStatus row, int level)
    { Assert.Equal("audeze:SN", row.Key); Assert.Equal(level, row.Level); Assert.False(row.Online); Assert.True(row.Asleep); Assert.False(row.ChargingKnown); }
    private static (AudezeTestTransport F, AudezeProvider P) Rig(List<TurtleBeachTestStep> s)
    { var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; return (f, new AudezeProvider(f, f.Clock, f)); }

    [Fact]
    public async Task AMissWithinTheGraceShowsTheLastLevelLiveAndGreyedAfterNinetySeconds()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); Missed(s, a); Missed(s, a); Missed(s, a); Missed(s, a);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 100);
        f.Clock.Milliseconds = 89_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 100);
        Assert.Contains("    no answer, showing the last level (89 s old, greyed after 90 s)", p.Diagnostics);
        // Something is shown, so no quick re-check.
        Assert.Null(p.RefreshInterval); Assert.False(p.Pending);
        f.Clock.Milliseconds = 90_000; AssertGreyed(Assert.Single(await p.PollAsync()), 100);
        Assert.Contains("    no answer, keeping the last level greyed (90 s old)", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("showing the last level", StringComparison.Ordinal));
        f.Clock.Milliseconds = 300_000; AssertGreyed(Assert.Single(await p.PollAsync()), 100);
        // Past the 300 s hold: no row, and now nothing to show, so a quick re-check.
        f.Clock.Milliseconds = 301_000; Assert.Empty(await p.PollAsync()); Assert.Equal(5, p.RefreshInterval); Assert.True(p.Pending);
        f.Complete();
    }

    [Fact]
    public async Task FiveMissesInARowAtTheTraysCadenceStayLive()
    {
        // The tray polls every 15 s from the end of the last poll on a 1 s tick: about every 17 s. Build 2's gaps
        // between answers with the Overlay open were up to ~54 s (three misses); the grace covers five.
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); for (int i = 0; i < 6; i++) Missed(s, a);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 100);
        for (int miss = 1; miss <= 5; miss++) { f.Clock.Milliseconds = miss * 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 100); }
        f.Clock.Milliseconds = 102_000; AssertGreyed(Assert.Single(await p.PollAsync()), 100); f.Complete();
    }

    [Fact]
    public async Task AReadingRestartsTheGrace()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); Missed(s, a); Live(s, a); Missed(s, a); Missed(s, a);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 100);
        f.Clock.Milliseconds = 60_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 100);
        f.Clock.Milliseconds = 80_000; AssertLive(Assert.Single(await p.PollAsync()), 100);
        // 160 s after the first reading, 80 s after the second: still live.
        f.Clock.Milliseconds = 160_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 100);
        Assert.Contains("    no answer, showing the last level (80 s old, greyed after 90 s)", p.Diagnostics);
        f.Clock.Milliseconds = 171_000; AssertGreyed(Assert.Single(await p.PollAsync()), 100); f.Complete();
    }

    [Fact]
    public async Task NoEarlierLevelAsksForAQuickRecheckAtMostThreeTimesUntilAReadingOrARelink()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>();
        for (int i = 0; i < 4; i++) Missed(s, a);
        Live(s, a); Missed(s, a);
        s.Add(Enum(Audeze(product: "Audeze Maxwell Dongle"))); Missed(s, a);
        var (f, p) = Rig(s);
        for (int n = 1; n <= 3; n++)
        {
            f.Clock.Milliseconds = (n - 1) * 5_000; Assert.Empty(await p.PollAsync());
            Assert.True(p.Pending); Assert.Equal(5, p.RefreshInterval); Assert.Contains($"    no reading yet, re-checking in 5 s ({n} of 3)", p.Diagnostics);
            Assert.Equal(n, p.SnapshotState().Rechecks["SN"]);
        }
        // The cap: back to the normal interval, so a headset that never answers can't make the reader spin.
        f.Clock.Milliseconds = 15_000; Assert.Empty(await p.PollAsync());
        Assert.False(p.Pending); Assert.Null(p.RefreshInterval); Assert.Contains("    no reading yet, 3 quick re-checks used: back to the normal interval", p.Diagnostics);
        // A reading resets the cap: once the 300 s hold has run out with nothing to show, it asks again from 1.
        f.Clock.Milliseconds = 30_000; AssertLive(Assert.Single(await p.PollAsync()), 100); Assert.Null(p.RefreshInterval); Assert.Empty(p.SnapshotState().Rechecks);
        f.Clock.Milliseconds = 331_000; Assert.Empty(await p.PollAsync()); Assert.Equal(5, p.RefreshInterval); Assert.Contains("    no reading yet, re-checking in 5 s (1 of 3)", p.Diagnostics);
        // Switched off: nothing to re-check, and the relink starts from 1 again.
        Assert.Empty(await p.PollAsync()); Assert.Null(p.RefreshInterval); Assert.False(p.Pending);
        Assert.Empty(await p.PollAsync()); Assert.Equal(5, p.RefreshInterval); Assert.Contains("    no reading yet, re-checking in 5 s (1 of 3)", p.Diagnostics);
        f.Complete();
    }

    private sealed class Time : TimeProvider
    {
        public long Milliseconds = 100_000;
        public override long TimestampFrequency => 1000;
        public override long GetTimestamp() => Milliseconds;
    }

    [Fact]
    public async Task TheCoordinatorRechecksFiveSecondsAfterAPollWithNothingToShowThenUsesTheInterval()
    {
        // Through the real scheduler with the tray's default 15 s interval: polls at 0, 5, 10 and 15 s (three quick
        // re-checks), then the next one only at the interval, 15 s after the last.
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); for (int i = 0; i < 4; i++) Missed(s, a); Live(s, a);
        var f = new AudezeTestTransport(s); var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        for (int poll = 0; poll < 4; poll++) { Assert.Empty((await runtime.PollOnceAsync()).Statuses); time.Milliseconds += 5_000; }
        // 20 s and 29.9 s: no poll (the script's one remaining poll answers 100, so a poll here would show it).
        Assert.Empty((await runtime.PollOnceAsync()).Statuses); time.Milliseconds += 9_900; Assert.Empty((await runtime.PollOnceAsync()).Statuses);
        time.Milliseconds += 100; Assert.Equal(100, Assert.Single((await runtime.PollOnceAsync()).Statuses).Level);
        f.Complete();
    }

    // One endpoint's part of a poll: the battery query answered with `level` (a real-shaped 5D result, then two len 0
    // reports), or three queries that each see 8 of the Overlay's replies and none of ours.
    private static void Answers(List<TurtleBeachTestStep> s, HidDeviceInfo a, byte level)
    { s.Add(Open(a)); s.Add(Write(AudezeBatteryPacket())); s.Add(Input(AudezeBattery(level))); s.Add(Input(Frame(Answer[1]))); s.Add(Input(Frame(Answer[2]))); s.Add(Close()); }
    private static void Misses(List<TurtleBeachTestStep> s, HidDeviceInfo a)
    { s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(OverlayReply))); } s.Add(Close()); }

    [Fact]
    public async Task TheCoordinatorPublishesOnlyRealAnswersAsFreshWhileTheGraceKeepsTheRowVisible()
    {
        // The review's scenario through the real scheduler (15 s interval, fake time): a real 64 % answer, five missed
        // polls 17 s apart, then a real 61 %. Only the two answers are fresh; the misses show 64 % live but held.
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Enum(a) }; Answers(s, a, 64);
        for (int i = 0; i < 5; i++) { s.Add(Enum(a)); Misses(s, a); }
        s.Add(Enum(a)); Answers(s, a, 61);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        var first = await runtime.PollOnceAsync();
        AssertLive(Assert.Single(first.Statuses), 64); Assert.Equal("audeze:SN", Assert.Single(first.FreshKeys));
        for (int miss = 1; miss <= 5; miss++)
        {
            time.Milliseconds += 17_000; f.Clock.Milliseconds += 17_000;
            var held = await runtime.PollOnceAsync();
            AssertHeldLive(Assert.Single(held.Statuses), 64); Assert.Empty(held.FreshKeys);
            Assert.Contains($"    no answer, showing the last level ({miss * 17} s old, greyed after 90 s)", provider.Diagnostics);
        }
        time.Milliseconds += 17_000; f.Clock.Milliseconds += 17_000;
        var next = await runtime.PollOnceAsync();
        AssertLive(Assert.Single(next.Statuses), 61); Assert.Equal("audeze:SN", Assert.Single(next.FreshKeys));
        f.Complete();
    }

    // The tray's notification calls for one snapshot (TrayApplication.Apply): every row is observed, only a fresh row
    // that is neither paused nor stale is processed, and the maintenance tick then flushes deferred alerts.
    private sealed class Tray : IUserNotificationState
    {
        public bool Game;
        public long Now = 20_000;
        public readonly List<BatteryNotification> Delivered = [];
        public readonly BatteryNotificationManager Manager;
        public Tray() => Manager = new(this, Delivered.Add, milliseconds: () => Now);
        public bool FullscreenAppRunning() => Game;
        public void Apply(PollSnapshot snapshot, NotificationOptions options)
        {
            var fresh = new List<DeviceStatus>();
            foreach (var reported in snapshot.Statuses)
            {
                var status = reported.WithPowerState();
                Manager.Observe(status);
                if (snapshot.FreshKeys.Contains(status.Key) && !status.PollingStale && !status.PollingPaused) fresh.Add(status);
            }
            foreach (var status in fresh) Manager.Process(status, options);
            Tick(options);
        }
        public void Tick(NotificationOptions options) { if (Manager.NeedsMaintenance) Manager.FlushHeld(options); }
    }

    private static async Task<DeviceStatus> PollInto(PollingCoordinator runtime, AudezeTestTransport f, Time time, Tray tray, NotificationOptions options)
    {
        time.Milliseconds += 17_000; f.Clock.Milliseconds += 17_000; tray.Now += 17_000;
        var snapshot = await runtime.PollOnceAsync();
        tray.Apply(snapshot, options);
        return Assert.Single(snapshot.Statuses);
    }

    [Fact]
    public async Task AFullDeferredInFullscreenSurvivesAMissWhenFullscreenEndsAndIsAnnouncedOnceAtTheNextAnswer()
    {
        // PR #928 review (deferred alerts), through the real scheduler: the cable answers 97 % then 100 % while a
        // fullscreen game runs, so Full is deferred; the next poll misses (100 % held live), the game ends before the
        // next answer, then the cable answers 100 % again. Exactly one Full, the original one, after that answer.
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle, cable) }; Answers(s, cable, 97);
        s.Add(Enum(dongle, cable)); Answers(s, cable, 100);
        s.Add(Enum(dongle, cable)); Misses(s, cable); Misses(s, dongle);
        s.Add(Enum(dongle, cable)); Answers(s, cable, 100);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        var tray = new Tray { Game = true }; var options = new NotificationOptions();
        var first = await runtime.PollOnceAsync(); tray.Apply(first, options); AssertLive(Assert.Single(first.Statuses), 97, charging: true);
        AssertLive(await PollInto(runtime, f, time, tray, options), 100, charging: true);
        Assert.Empty(tray.Delivered); Assert.Equal(1, tray.Manager.HeldCount);
        AssertHeldLive(await PollInto(runtime, f, time, tray, options), 100, charging: true, chargingKnown: true);
        tray.Game = false; tray.Now += 1_000; tray.Tick(options);
        // The held 100 % emits nothing itself, and the confirmed Full is kept for the next real answer.
        Assert.Empty(tray.Delivered); Assert.Equal(1, tray.Manager.HeldCount);
        AssertLive(await PollInto(runtime, f, time, tray, options), 100, charging: true);
        var full = Assert.Single(tray.Delivered);
        Assert.Equal("full", full.Kind); Assert.Equal("Full", full.Toast!.EventKind); Assert.Equal(100, full.Toast.BatteryPercent);
        tray.Now += 1_000; tray.Tick(options);
        Assert.Single(tray.Delivered); Assert.False(tray.Manager.NeedsMaintenance);
        f.Complete();
    }

    [Theory]
    [InlineData(14, "Low")]
    [InlineData(4, "Critical")]
    public async Task AWarningDeferredInFullscreenSurvivesAMissWhenFullscreenEndsAndIsShownOnceAtTheNextAnswer(byte level, string kind)
    {
        // The same for the warnings and their delivered latches: deferred at a real answer, the game ends during a miss,
        // shown once at the next real answer (checked against it: still on battery and at or below the threshold).
        var a = Audeze();
        var s = new List<TurtleBeachTestStep> { Enum(a) }; Answers(s, a, level);
        s.Add(Enum(a)); Misses(s, a);
        s.Add(Enum(a)); Answers(s, a, level);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        var tray = new Tray { Game = true }; var options = new NotificationOptions();
        var first = await runtime.PollOnceAsync(); tray.Apply(first, options); AssertLive(Assert.Single(first.Statuses), level);
        Assert.Empty(tray.Delivered); Assert.Equal(1, tray.Manager.HeldCount);
        AssertHeldLive(await PollInto(runtime, f, time, tray, options), level);
        tray.Game = false; tray.Now += 1_000; tray.Tick(options);
        Assert.Empty(tray.Delivered); Assert.Equal(1, tray.Manager.HeldCount);
        AssertLive(await PollInto(runtime, f, time, tray, options), level);
        var warning = Assert.Single(tray.Delivered).Toast!;
        Assert.Equal(kind, warning.EventKind); Assert.Equal(level, warning.BatteryPercent);
        Assert.False(tray.Manager.NeedsMaintenance);
        f.Complete();
    }

    [Fact]
    public async Task AWarningKeptThroughAMissIsCancelledWhenTheNextAnswerIsCharging()
    {
        // The kept warning is checked against the next real answer, not shown blindly: the cable answers charging.
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle) }; Answers(s, dongle, 14);
        s.Add(Enum(dongle)); Misses(s, dongle);
        s.Add(Enum(dongle, cable)); Answers(s, cable, 15);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        var tray = new Tray { Game = true }; var options = new NotificationOptions(ChargingStarted: false);
        var first = await runtime.PollOnceAsync(); tray.Apply(first, options); AssertLive(Assert.Single(first.Statuses), 14);
        AssertHeldLive(await PollInto(runtime, f, time, tray, options), 14);
        tray.Game = false; tray.Now += 1_000; tray.Tick(options);
        Assert.Equal(1, tray.Manager.HeldCount);
        AssertLive(await PollInto(runtime, f, time, tray, options), 15, charging: true);
        tray.Now += 1_000; tray.Tick(options);
        Assert.Empty(tray.Delivered); Assert.False(tray.Manager.NeedsMaintenance);
        f.Complete();
    }

    [Theory]
    [InlineData(14, "Low")]
    [InlineData(4, "Critical")]
    public async Task AWarningDeferredInFullscreenIsDroppedWhenTheGameEndsAfterTheGraceGreyedTheRowAndShownAtTheNextAnswer(byte level, string kind)
    {
        // A true disconnect for the notifications: six misses 17 s apart grey the row (offline, asleep) at 102 s. The
        // game ends while it is greyed, so the warning deferred at the first answer is dropped (no alert from a reading
        // taken before the headset went quiet), and the next real answer at the same level shows it once.
        var a = Audeze();
        var s = new List<TurtleBeachTestStep> { Enum(a) }; Answers(s, a, level);
        for (int i = 0; i < 6; i++) { s.Add(Enum(a)); Misses(s, a); }
        s.Add(Enum(a)); Answers(s, a, level);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var provider = new AudezeProvider(f, f.Clock, f); var time = new Time();
        using var runtime = new PollingCoordinator([new PollRegistration(provider, TimeSpan.FromSeconds(15))], time);
        var tray = new Tray { Game = true }; var options = new NotificationOptions();
        var first = await runtime.PollOnceAsync(); tray.Apply(first, options); AssertLive(Assert.Single(first.Statuses), level);
        for (int miss = 1; miss <= 5; miss++) AssertHeldLive(await PollInto(runtime, f, time, tray, options), level);
        AssertGreyed(await PollInto(runtime, f, time, tray, options), level);
        tray.Game = false; tray.Now += 1_000; tray.Tick(options);
        Assert.Empty(tray.Delivered); Assert.Equal(0, tray.Manager.HeldCount);
        AssertLive(await PollInto(runtime, f, time, tray, options), level);
        var warning = Assert.Single(tray.Delivered).Toast!;
        Assert.Equal(kind, warning.EventKind); Assert.Equal(level, warning.BatteryPercent);
        f.Complete();
    }

    [Fact]
    public async Task ACablePluggedInDuringTheGraceMakesChargingUnknownUntilTheCableAnswers()
    {
        // A receiver reading (on battery), then the cable appears and both endpoints miss: the held 64 % is shown with
        // charging unknown, not as charging because the cable that missed is present. The cable's answer is charging.
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle) }; Answers(s, dongle, 64);
        s.Add(Enum(dongle, cable)); Misses(s, cable); Misses(s, dongle);
        s.Add(Enum(dongle, cable)); Answers(s, cable, 66);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 64);
        f.Clock.Milliseconds = 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 64, charging: false, chargingKnown: false);
        Assert.Contains("    no answer, showing the last level (17 s old, greyed after 90 s); charging unknown, the cable or receiver changed since that reading", p.Diagnostics);
        f.Clock.Milliseconds = 34_000; AssertLive(Assert.Single(await p.PollAsync()), 66, charging: true);
        f.Complete();
    }

    [Fact]
    public async Task ACableUnpluggedDuringTheGraceMakesChargingUnknownNotOnBattery()
    {
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle, cable) }; Answers(s, cable, 85);
        s.Add(Enum(dongle)); Misses(s, dongle);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 85, charging: true);
        f.Clock.Milliseconds = 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 85, charging: false, chargingKnown: false);
        f.Complete();
    }

    [Fact]
    public async Task TheSameCableAndReceiverDuringTheGraceKeepTheReadingsCharging()
    {
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle, cable) }; Answers(s, cable, 85);
        s.Add(Enum(dongle, cable)); Misses(s, cable); Misses(s, dongle);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 85, charging: true);
        f.Clock.Milliseconds = 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 85, charging: true, chargingKnown: true);
        Assert.Contains("    no answer, showing the last level (17 s old, greyed after 90 s)", p.Diagnostics);
        f.Complete();
    }

    [Fact]
    public async Task AnotherMaxwellAppearingDuringTheGraceLeavesTheHeldChargingStateKnown()
    {
        // Only this headset's own endpoints (same serial) count: a second Maxwell's dongle plugged in is no handoff.
        var dongle = Audeze(); var other = Audeze("b") with { SerialNumber = "SN2" };
        var s = new List<TurtleBeachTestStep> { Enum(dongle) }; Answers(s, dongle, 64);
        s.Add(Enum(dongle, other)); Misses(s, dongle); Misses(s, other);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 64);
        f.Clock.Milliseconds = 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 64, charging: false, chargingKnown: true);
        f.Complete();
    }

    [Fact]
    public async Task ChargingDuringTheGraceComesFromTheEndpointThatAnsweredNotTheOneThatMissed()
    {
        // Both endpoints present throughout; the receiver gave the reading while the cable missed. In the next poll
        // both miss and the cable is asked first: the held row stays on battery (the receiver's reading), never
        // charging because the first endpoint that missed is the cable.
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a);
        var s = new List<TurtleBeachTestStep> { Enum(dongle, cable) }; Misses(s, cable); Answers(s, dongle, 64);
        s.Add(Enum(dongle, cable)); Misses(s, cable); Misses(s, dongle);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 64);
        f.Clock.Milliseconds = 17_000; AssertHeldLive(Assert.Single(await p.PollAsync()), 64, charging: false, chargingKnown: true);
        f.Complete();
    }
}
