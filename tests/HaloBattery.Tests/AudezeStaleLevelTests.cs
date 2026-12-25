using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

// Input report 07 is `07 <len> <route> <fragment>`: only `len` bytes after the header are new, a len 0
// report means "nothing new" whatever its other bytes say (HeadsetControl audeze_maxwell_device.hpp).
// The frames below are real captures (first 24 bytes as captured, the rest zero-padded to 62):
// - the owner's Maxwell on the PC dongle 4B19, headset on: a battery query answered once with len 16,
//   every other read len 0 still carrying that reply (it says 0x64 = 100 %);
// - the same dongle with the headset switched off (it re-enumerates as "Audeze Maxwell Dongle"): only
//   len 0 reports with the old 100 % result, byte 2 = 00 before any write, 80 after;
// - the PR #15 comment: a Maxwell on the Xbox dongle 4B18 stuck at 64 % (0x40), the leftover shape.
public sealed class AudezeStaleLevelTests
{
    private static byte[] Frame(string hex) { var r = new byte[62]; Convert.FromHexString(hex.Replace(" ", "")).CopyTo(r, 0); return r; }
    private static readonly string Pair100 = "05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 64 64 00 80 2c 01";
    private static byte[] OwnerLenZero => Frame("07 00 80 " + Pair100);
    private static byte[] OwnerLen16 => Frame("07 10 80 " + Pair100);
    private static byte[] HeadsetOffBeforeWrite => Frame("07 00 00 " + Pair100);
    private static byte[] HeadsetOffAfterWrite => Frame("07 00 80 " + Pair100);
    private static byte[] Stale64 => Frame("07 00 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 40");
    private static byte[] Fresh(byte level) => Frame($"07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 {level:x2}");
    private static byte[] Refused => Frame("07 07 80 05 5b 03 00 d6 0c 01 05 5d 05 00 d6 0c 00 00 40");

    [Fact]
    public void OwnersLenZeroReportWithLeftoversHasNoLevelAndTheLen16ReplyReads100()
    {
        Assert.Null(AudezeProvider.FindLevel(OwnerLenZero));
        Assert.Equal(new AudezeBatteryAnswer(100, null), AudezeProvider.ParseReport(OwnerLen16));
        Assert.Equal(100, AudezeProvider.NewestLevel([OwnerLen16, OwnerLenZero, OwnerLenZero]));
        Assert.Null(AudezeProvider.NewestLevel([OwnerLenZero, OwnerLenZero, OwnerLenZero]));
        Assert.Equal(100, AudezeProvider.NewestLevel([OwnerLenZero, OwnerLen16, OwnerLenZero]));
    }

    [Fact]
    public void ReportersStaleSixtyFourBehindALenZeroReportIsNoLevel()
    {
        Assert.Null(AudezeProvider.FindLevel(Stale64));
        Assert.Null(AudezeProvider.NewestLevel([Stale64, Stale64, Stale64]));
    }

    [Fact]
    public async Task HeadsetSwitchedOffDongleRepeatingOnlyLenZeroLeftoversGivesNoLevel()
    {
        Assert.Null(AudezeProvider.FindLevel(HeadsetOffBeforeWrite)); Assert.Null(AudezeProvider.FindLevel(HeadsetOffAfterWrite));
        // Read directly (the poll itself skips a dongle named "... Dongle" before writing): the battery query sent
        // 3 times with 8 reads of leftovers each and still nothing - never the old 100 %. Test build 2 (second fix):
        // len 0 reports WITH leftovers are not the stuck empty echo, so no 20-packet sequence and no stuck flag.
        var a = Audeze(); var s = new List<TurtleBeachTestStep>{ Open(a) };
        for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(send == 0 && i == 0 ? HeadsetOffBeforeWrite : HeadsetOffAfterWrite)); }
        s.Add(Close());
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)null, (bool?)null), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.False(p.SnapshotState().LastEchoOnly); Assert.False(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]);
        Assert.Contains(p.Diagnostics, l => l.Contains("no battery result in 24 frames, last reply: len=0 07 00 80 05 5b", StringComparison.Ordinal));
        Assert.Contains("    only len 0 replies with leftovers (another app may have read the answer first)", p.Diagnostics); f.Complete();
        var off = Audeze(product: "Audeze Maxwell Dongle"); var g = new AudezeTestTransport([Enum(off)]); Assert.Empty(await new AudezeProvider(g, g.Clock, g).PollAsync()); g.Complete();
    }

    [Fact]
    public async Task RefusedQueryWithALeftoverResultBeyondTheLengthIsNoLevelAndSaysRefused()
    {
        Assert.Equal(new AudezeBatteryAnswer(null, 1), AudezeProvider.ParseReport(Refused));
        var a = Audeze(); var f = new AudezeTestTransport([Open(a), Write(AudezeBatteryPacket()), Input(Refused), Input(), Input(), Close()]); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)null, (bool?)null), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Contains("    battery query refused, status 01", p.Diagnostics); Assert.Contains("    no battery result in 1 frames, last reply: len=7 07 07 80 05 5b 03 00 d6 0c 01 05 5d 05 00 d6 0c 00 00 40 00 00 00 00 00", p.Diagnostics);
        Assert.False(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]); Assert.False(p.SnapshotState().LastEchoOnly); Assert.Equal(3, f.Clock.Delays.Count); f.Complete();
    }

    [Fact]
    public async Task FreshResultAfterLenZeroReportsInTheSamePollIsTheLevel()
    {
        var a = Audeze(); var f = new AudezeTestTransport([Open(a), Write(AudezeBatteryPacket()), Input(Stale64), Input(Stale64), Input(Stale64), Input(Stale64), Input(Fresh(55)), Close()]); var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(((int?)55, (bool?)false), await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")));
        Assert.Contains("    level from reply: len=16 07 10 80 05 5b 03 00 d6 0c 00 05 5d 05 00 d6 0c 00 00 37 00 00 00 00 00", p.Diagnostics);
        Assert.Equal(new double[] { 60, 60, 60, 60, 60 }, f.Clock.Delays); f.Complete();
    }

    [Theory]
    [InlineData("07 09 80 05 5d 05 00 d6 0c 00 00 c8", 100)]   // percent above 100 is clamped
    [InlineData("07 09 80 05 5d 05 00 d6 0c 00 00 ff", 100)]
    [InlineData("07 09 80 05 5d 05 00 d6 0c 00 00 64", 100)]
    [InlineData("07 09 80 05 5d 05 00 d6 0c 00 00 00", 0)]
    public void ResultPercentIsClampedToOneHundred(string hex, int expected) => Assert.Equal(expected, AudezeProvider.FindLevel(Frame(hex)));

    [Theory]
    [InlineData("07 07 80 05 5b 03 00 d6 0c 00")]                  // response status 00 alone: the result is still to come
    [InlineData("07 09 80 05 5b 05 00 d6 0c 00 00 40")]            // a 5B response shaped like the result is not one
    [InlineData("07 09 80 05 5c 05 00 d6 0c 00 00 40")]            // nor is a 5C notification
    [InlineData("07 09 80 05 5d 05 00 d6 0d 00 00 40")]            // another command's result
    [InlineData("07 08 80 05 5d 05 00 d6 0c 00 00 40")]            // the result cut off by the length
    [InlineData("07 05 80 05 5d 05 00 d6 0c 00 00 40")]            // a truncated message is ignored
    [InlineData("07 3b 80 05 5d ff 7f d6 0c 00 00 40")]            // a body length past the report end
    [InlineData("07 ff 80")]                                       // a length beyond the bytes received
    public void OnlyACompleteBatteryResultInTheFragmentIsALevel(string hex)
    {
        var answer = AudezeProvider.ParseReport(Frame(hex)); Assert.Null(answer.Level); Assert.Null(answer.Refused);
        Assert.Null(AudezeProvider.ParseReport(Convert.FromHexString(hex.Replace(" ", ""))).Level);
    }

    [Fact]
    public void ResultAfterAnotherMessageInTheSameFragmentIsFound()
    {
        Assert.Equal(42, AudezeProvider.FindLevel(Frame("07 13 80 05 5b 06 00 01 09 22 00 00 ff 05 5d 05 00 d6 0c 00 00 2a")));
        Assert.Equal(42, AudezeProvider.FindLevel(Frame("07 0a 80 00 05 5d 05 00 d6 0c 00 00 2a")));
    }

    [Fact]
    public void OnlyTrulyEmptyEchoesAreEmptyEchoesNotLenZeroReportsWithLeftovers()
    {
        // Test build 2 (second fix) restores the 2.1.0/Python signature: len 0 AND zeros from byte 3. Build 1 counted
        // any len 0 report, so Audeze Overlay taking every fresh reply (len 0 with leftovers) looked stuck.
        var empty = Frame("07 00 80");
        Assert.True(AudezeProvider.IsEmptyEcho(empty)); Assert.False(AudezeProvider.IsEmptyEcho(Stale64)); Assert.False(AudezeProvider.IsEmptyEcho(Frame("07 05 80")));
        Assert.True(AudezeProvider.EchoOnly([empty, empty, empty, empty, Frame("07 00 00")]));
        Assert.False(AudezeProvider.EchoOnly([Stale64, Stale64, Stale64, Stale64, Stale64]));
        Assert.False(AudezeProvider.EchoOnly([empty, empty, empty, empty, Stale64]));
        Assert.False(AudezeProvider.EchoOnly([empty, empty, empty, empty, Frame("07 07 80 05 5b 03 00 d6 0c 01")]));
    }

    [Fact]
    public async Task FreshSixtyFourThenOnlyLenZeroLeftoversNeverShowsSixtyFourAsLiveAgain()
    {
        var a = Audeze(pid: 0x4b18); var s = new List<TurtleBeachTestStep> { Enum(a), Open(a), Write(AudezeBatteryPacket()), Input(Fresh(0x40)), Input(Stale64), Input(Stale64), Close() };
        // Second and third poll: the battery query sent 3 times, 8 reads of leftovers each. Leftovers are not the
        // stuck empty echo, so no 20-packet sequence, the battery query stays, and no stuck hint.
        for (int poll = 0; poll < 2; poll++) { s.Add(Enum(a)); s.Add(Open(a)); for (int send = 0; send < 3; send++) { s.Add(Write(AudezeBatteryPacket())); for (int i = 0; i < 8; i++) s.Add(Input(Stale64)); } s.Add(Close()); }
        var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var p = new AudezeProvider(f, f.Clock, f);
        Assert.Equal(64, Assert.Single(await p.PollAsync()).Level);
        // The last reading greyed (offline, asleep), never the leftover 64 as a live level. Test build 3 (rewritten):
        // the polls run after the 90 s grace, within which the real 64 would still be shown live (AudezeGraceTests).
        for (int poll = 0; poll < 2; poll++) { f.Clock.Milliseconds = 91_000 + poll * 15_000; var kept = Assert.Single(await p.PollAsync()); Assert.Equal(64, kept.Level); Assert.False(kept.Online); Assert.True(kept.Asleep); Assert.Equal("", kept.UiMessage); }
        f.Complete();
    }
}
