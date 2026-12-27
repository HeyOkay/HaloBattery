using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

// The Maxwell dongle has one input report slot shared by every app that talks to it: a fresh report is handed
// out once (len > 0) and reads as len 0 afterwards. Frames below are the owner's capture on the PC dongle 4B19
// with Audeze's own tray app (Audeze Overlay) running, headset on, Audeze app showing 100 % (first 24 bytes as
// captured, zero-padded to 62). Of four battery queries with 25 reads each: round 1 and 4 saw only len 0 reports,
// round 2 saw only the Overlay's own `83 2C` reply (len 10), round 3 got our answer at the first read.
public sealed class AudezeSharedDongleTests
{
    private static byte[] Frame(string hex) { var r = new byte[62]; Convert.FromHexString(hex.Replace(" ", "")).CopyTo(r, 0); return r; }
    // Round 2, reads 1-25 (read 1 still holds a 5D result behind len 0; read 20 is the Overlay's own reply).
    private static readonly string[] Round2 =
    [
        "07 00 80 05 5d 05 00 d6 0c 00 00 64 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 2c 00 00 05 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 24 00 00 02 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 0a 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 2c 00 00 05 05 5b 03 00 d6 0c 00 0b 00 0a 00",
    ];
    // Round 3, reads 1-3: our answer (len 16, 100 %), then len 0 reports.
    private static readonly string[] Round3 =
    [
        "07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
    ];
    // Round 1, a len 0 report whose leftovers still hold `d6 0c 00 00 64` (round 1 read 1).
    private const string Round1LenZero = "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00";
    // Rounds 1 and 4, reads 1-24: 25 reads each, ALL len 0, with leftovers the Overlay kept refreshing (it read every
    // fresh reply first). Not the stuck empty echo: the headset was on and answering the whole time.
    private static readonly string[] Round1 =
    [
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 2c 00 00 05 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 24 00 00 02 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
    ];
    private static readonly string[] Round4 =
    [
        "07 00 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 2c 00 00 05 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 24 00 00 02 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 01 09 22 00 00 ff 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 07 00 00 00 d6 0c 00 00 64 00 0b 00 0a 00",
        "07 00 80 05 5b 06 00 83 2c 00 0b 00 0a 00 d6 0c 00 00 64 00 0b 00 0a 00",
    ];
    // A truly empty echo (len 0, nothing but zeros from byte 3): the stuck dongle of 2.1.0/Python, and the golden
    // FakeDongle's stuck reply. No capture of it on the owner's dongle; the shape is the one Python pinned.
    private static byte[] EmptyEcho => Frame("07 00 80");
    // The Overlay's own `83 2C` parameter reply (round 2 read 20): fresh, but not a battery answer.
    private static byte[] OverlayReply => Frame(Round2[19]);

    private static void Live(List<TurtleBeachTestStep> s, HidDeviceInfo a)
    { s.Add(Enum(a)); s.Add(Open(a)); s.Add(Write(AudezeBatteryPacket())); foreach (string hex in Round3) s.Add(Input(Frame(hex))); s.Add(Close()); }
    // A poll whose three battery queries each see 8 reports from the Overlay and none of ours.
    private static void OthersOnly(List<TurtleBeachTestStep> s, HidDeviceInfo a)
    { s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(OverlayReply)); } s.Add(Close()); }
    private static void AssertHeld(DeviceStatus row, int level)
    { Assert.Equal("audeze:SN", row.Key); Assert.Equal("Audeze Maxwell", row.Name); Assert.Equal(level, row.Level); Assert.False(row.Online); Assert.True(row.Asleep); Assert.False(row.Charging); }
    // Test build 3: within 90 s of the last reading a miss shows the last level live (AudezeGraceTests), as a held
    // reading (PollingPaused), never a new measurement.
    private static void AssertGrace(DeviceStatus row, int level)
    { Assert.Equal("audeze:SN", row.Key); Assert.Equal("Audeze Maxwell", row.Name); Assert.Equal(level, row.Level); Assert.True(row.Online); Assert.True(row.PollingPaused); Assert.False(row.Asleep); Assert.False(row.Charging); Assert.True(row.ChargingKnown); }

    [Fact]
    public void FreshReportsAreLenAboveZeroWhateverTheirLeftovers()
    {
        Assert.True(AudezeProvider.HasNewBytes(OverlayReply)); Assert.True(AudezeProvider.HasNewBytes(Frame(Round3[0])));
        Assert.False(AudezeProvider.HasNewBytes(Frame(Round2[0]))); Assert.False(AudezeProvider.HasNewBytes(Frame(Round1LenZero)));
        Assert.Null(AudezeProvider.FindLevel(OverlayReply)); Assert.Null(AudezeProvider.FindLevel(Frame(Round2[0]))); Assert.Null(AudezeProvider.FindLevel(Frame(Round1LenZero)));
    }

    [Fact]
    public async Task RoundTwoSequenceWithTheOverlaysReplyThenAResendGetsOurAnswer()
    {
        // First send: round 2 reads 13-20 (len 0, then the Overlay's `83 2C` reply); no answer in 8 reads, so the
        // query goes out again and round 3's answer arrives at the first read.
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Open(a), Write(AudezeBatteryPacket()) };
        foreach (string hex in Round2[12..20]) s.Add(Input(Frame(hex)));
        s.Add(Write(AudezeBatteryPacket())); foreach (string hex in Round3) s.Add(Input(Frame(hex))); s.Add(Close());
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)100, (bool?)false), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Contains("    battery: 2 sends, 11 reads", p.Diagnostics); Assert.DoesNotContain(p.Diagnostics, l => l.Contains("other replies", StringComparison.Ordinal));
        Assert.Equal(11, f.Clock.Delays.Count); Assert.False(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]); f.Complete();
    }

    [Fact]
    public async Task NoAnswerToThreeSendsButOtherRepliesKeepsTheLastLevelAndTheBatteryQuery()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a);
        // Second poll: round 2 as captured (reads 1-24 over three sends): only the Overlay's reply is fresh.
        s.Add(Enum(a)); s.Add(Open(a));
        for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(Round2[send * 8 + i]))); }
        s.Add(Close());
        // Third poll: still the battery query (not the 20-packet sequence), answered this time.
        Live(s, a);
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        var live = Assert.Single(await p.PollAsync()); Assert.Equal(100, live.Level); Assert.True(live.Online);
        // Test build 3 (rewritten): 1 s after the reading, the miss shows the last level live (build 2 greyed it).
        AssertGrace(Assert.Single(await p.PollAsync()), 100);
        Assert.Contains("    battery: 3 sends, 24 reads", p.Diagnostics);
        Assert.Contains("    other replies seen (another app may be using the headset)", p.Diagnostics);
        Assert.Contains("    no answer, showing the last level (1 s old, greyed after 90 s)", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("20-packet", StringComparison.Ordinal));
        Assert.False(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]);
        live = Assert.Single(await p.PollAsync()); Assert.Equal(100, live.Level); Assert.True(live.Online); f.Complete();
    }

    [Fact]
    public async Task TheHoldEndsThreeHundredSecondsAfterTheLastGoodReading()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); OthersOnly(s, a); OthersOnly(s, a);
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        f.Clock.Milliseconds = 299_000; AssertHeld(Assert.Single(await p.PollAsync()), 100);
        Assert.Contains("    no answer, keeping the last level greyed (299 s old)", p.Diagnostics);
        f.Clock.Milliseconds = 301_000; Assert.Empty(await p.PollAsync());
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("keeping the last level", StringComparison.Ordinal)); f.Complete();
    }

    [Fact]
    public async Task HeadsetSwitchedOffDuringTheGraceShowsNoRowAndEndsTheHold()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a); OthersOnly(s, a);
        s.Add(Enum(Audeze(product: "Audeze Maxwell Dongle")));
        // Back on, still no answer: the hold ended with the switch-off, so no row.
        OthersOnly(s, a);
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        // Test build 3 (rewritten): the miss is within the grace, so live; switching off still clears it at once.
        AssertGrace(Assert.Single(await p.PollAsync()), 100);
        Assert.Empty(await p.PollAsync());
        Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Held); f.Complete();
    }

    [Fact]
    public async Task OverlayRoundsOfLenZeroLeftoversKeepTheLastLevelNeverTheStuckHint()
    {
        // Rounds 1 and 4 as captured (all len 0, leftovers refreshed by the Overlay), two polls in a row after a
        // good reading: the last level both times, no stuck hint, no 20-packet sequence, the battery query next poll.
        // Test build 3 (rewritten): within the grace that level is live (build 2 greyed it).
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a);
        foreach (var round in new[] { Round1, Round4 })
        { s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(round[send * 8 + i]))); } s.Add(Close()); }
        Live(s, a);
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        for (int poll = 0; poll < 2; poll++)
        {
            var row = Assert.Single(await p.PollAsync()); AssertGrace(row, 100); Assert.Equal("", row.UiMessage);
            Assert.Contains("    battery: 3 sends, 24 reads", p.Diagnostics);
            Assert.Contains("    only len 0 replies with leftovers (another app may have read the answer first)", p.Diagnostics);
            Assert.DoesNotContain(p.Diagnostics, l => l.Contains("20-packet", StringComparison.Ordinal) || l.Contains("stuck", StringComparison.Ordinal) || l.Contains("empty echo", StringComparison.Ordinal));
            var state = p.SnapshotState(); Assert.False(state.ShortUseless[(a.ProductId, "SN")]); Assert.False(state.LastEchoOnly); Assert.Equal(0, state.EchoPolls[(a.ProductId, "SN")]);
        }
        var live = Assert.Single(await p.PollAsync()); Assert.Equal(100, live.Level); Assert.True(live.Online); f.Complete();
    }

    [Fact]
    public async Task OverlayRoundsOfLenZeroLeftoversWithNoEarlierLevelShowNothingAndKeepTheBatteryQuery()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>();
        foreach (var round in new[] { Round1, Round4 })
        { s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(round[send * 8 + i]))); } s.Add(Close()); }
        Live(s, a);
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync());
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level); f.Complete();
    }

    [Fact]
    public async Task TrulyEmptyEchoesForEverySendAreTheStuckPath()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Enum(a), Open(a) };
        for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(EmptyEcho)); }
        void Full() { foreach (var request in AudezeFullPackets()) { s.Add(Write(request)); s.Add(Input(EmptyEcho)); } s.Add(Input(EmptyEcho)); s.Add(Input(EmptyEcho)); }
        Full(); s.Add(Close());
        // The dongle passed nothing at all: next poll skips the battery query, and the stuck hint shows.
        s.Add(Enum(a)); s.Add(Open(a)); Full(); s.Add(Close());
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Empty(await p.PollAsync());
        // Nothing to show, but the dongle passed nothing: no quick re-check, so the stuck hint keeps its two polls at the
        // normal interval.
        Assert.Null(p.RefreshInterval); Assert.False(p.Pending); Assert.DoesNotContain(p.Diagnostics, l => l.Contains("re-check", StringComparison.Ordinal));
        Assert.Contains("    battery: 3 sends, 24 reads", p.Diagnostics); Assert.Contains("    the battery query alone gave no answer, sending the full 20-packet sequence", p.Diagnostics);
        Assert.DoesNotContain(p.Diagnostics, l => l.Contains("other replies", StringComparison.Ordinal) || l.Contains("leftovers", StringComparison.Ordinal));
        Assert.True(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]); Assert.True(p.SnapshotState().LastEchoOnly);
        var hint = Assert.Single(await p.PollAsync()); Assert.Null(hint.Level); Assert.Equal("state.audeze_stuck", hint.UiMessage); f.Complete();
    }

    [Fact]
    public async Task TheStuckHintWinsOverTheGrace()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); Live(s, a);
        void Full() { foreach (var request in AudezeFullPackets()) { s.Add(Write(request)); s.Add(Input(EmptyEcho)); } s.Add(Input(EmptyEcho)); s.Add(Input(EmptyEcho)); }
        s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(EmptyEcho)); } Full(); s.Add(Close());
        s.Add(Enum(a)); s.Add(Open(a)); Full(); s.Add(Close());
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level);
        // Test build 3 (rewritten): one stuck poll within the grace shows the last level live; the second shows the hint.
        AssertGrace(Assert.Single(await p.PollAsync()), 100);
        Assert.Equal("state.audeze_stuck", Assert.Single(await p.PollAsync()).UiMessage); f.Complete();
    }

    [Fact]
    public async Task AnotherAppsFreshBatteryResultCountsAsTheLevel()
    {
        // A 5D result with no 5B of ours in front (another app asked): the shape the Overlay received in round 2
        // (read 1 still holds it behind len 0), here handed out fresh with len 9.
        var other = Frame("07 09 80 05 5d 05 00 d6 0c 00 00 64 0a 05 5b 03 00 d6 0c 00 0b 00 0a 00");
        Assert.Equal(new AudezeBatteryAnswer(100, null), AudezeProvider.ParseReport(other));
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Open(a), Write(AudezeBatteryPacket()), Input(Frame(Round2[1])), Input(Frame(Round2[2])), Input(other), Close() };
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)100, (bool?)false), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Contains("    battery: 1 send, 3 reads", p.Diagnostics); f.Complete();
    }

    [Fact]
    public async Task TheWorstCaseIsThreeQueriesAndABoundedNumberOfReads()
    {
        // Fresh replies that are never ours: 3 sends x 8 reads, no 20-packet sequence.
        var a = Audeze(); List<TurtleBeachTestStep> s = [Open(a)]; for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(OverlayReply)); } s.Add(Close());
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)null, (bool?)null), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Equal(24, f.Clock.Delays.Count); Assert.All(f.Clock.Delays, d => Assert.Equal(60, d)); f.Complete();
        // Nothing passed at all (the stuck state, truly empty echoes): the same 3 x 8, then the 20-packet sequence's 22 reads.
        s = [Open(a)];
        for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(EmptyEcho)); }
        foreach (var request in AudezeFullPackets()) { s.Add(Write(request)); s.Add(Input(EmptyEcho)); } s.Add(Input(EmptyEcho)); s.Add(Input(EmptyEcho)); s.Add(Close());
        var g = new AudezeTestTransport(s); var q = new AudezeProvider(g, g.Clock, g);
        Assert.Equal(((int?)null, (bool?)null), await q.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Equal(46, g.Clock.Delays.Count); g.Complete();
        // Len 0 leftovers only (Overlay round 1): the 3 x 8 alone.
        s = [Open(a)]; for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Frame(Round1[send * 8 + i]))); } s.Add(Close());
        var h = new AudezeTestTransport(s); var r = new AudezeProvider(h, h.Clock, h);
        Assert.Equal(((int?)null, (bool?)null), await r.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Equal(24, h.Clock.Delays.Count); h.Complete();
    }

    [Fact]
    public async Task AReadWithNoReportEndsTheQueryWithoutAResend()
    {
        // No report at all (the collection stopped answering) is not another app taking the answer: no resend.
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Open(a), Write(AudezeBatteryPacket()), Input(OverlayReply), Input(), Input(), Close() };
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)null, (bool?)null), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Contains("    battery: 1 send, 3 reads", p.Diagnostics); f.Complete();
    }
}
