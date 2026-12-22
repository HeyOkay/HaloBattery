using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Scheduling;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

// Test build 3. Test build 2 in the tray on the owner's Maxwell (4B19) with Audeze HQ and Audeze Overlay open: always
// 99 %, but greyed for 15-45 s several times, because about one poll in two or three got no answer (the Overlay took
// it) and build 2 greyed the icon on the first miss; and no row for the first ~70 s, until the first answer. Now a
// miss keeps the last level live for 90 s (greyed after that, until 300 s), and with nothing to show yet the reader
// asks the coordinator for a re-check 5 s later, at most 3 times per serial until a reading or a relink.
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
    private static void AssertLive(DeviceStatus row, int level)
    {
        Assert.Equal("audeze:SN", row.Key); Assert.Equal("Audeze Maxwell", row.Name); Assert.Equal(level, row.Level); Assert.True(row.Online); Assert.False(row.Asleep);
        Assert.False(row.Charging); Assert.True(row.ChargingKnown); Assert.Equal("", row.UiMessage); Assert.Equal("", row.Approx);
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
        f.Clock.Milliseconds = 89_000; AssertLive(Assert.Single(await p.PollAsync()), 100);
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
        for (int miss = 1; miss <= 5; miss++) { f.Clock.Milliseconds = miss * 17_000; AssertLive(Assert.Single(await p.PollAsync()), 100); }
        f.Clock.Milliseconds = 102_000; AssertGreyed(Assert.Single(await p.PollAsync()), 100); f.Complete();
    }

    [Fact]
    public async Task AReadingRestartsTheGrace()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); Missed(s, a); Live(s, a); Missed(s, a); Missed(s, a);
        var (f, p) = Rig(s);
        AssertLive(Assert.Single(await p.PollAsync()), 100);
        f.Clock.Milliseconds = 60_000; AssertLive(Assert.Single(await p.PollAsync()), 100);
        f.Clock.Milliseconds = 80_000; AssertLive(Assert.Single(await p.PollAsync()), 100);
        // 160 s after the first reading, 80 s after the second: still live.
        f.Clock.Milliseconds = 160_000; AssertLive(Assert.Single(await p.PollAsync()), 100);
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
}
