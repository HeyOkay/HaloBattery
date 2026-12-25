using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.AudioLinkTestWire;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

public sealed class AudezeTests
{
    // C# honours the fragment length and clamps like HeadsetControl (Python skipped a value above 100 and
    // searched the bare marker anywhere in the report; AudezeStaleLevelTests pins why).
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, 100)]
    public void ResultIsReadFromTheValidFragmentAndNewestFrameWins(byte level, int expected)
    {
        Assert.Equal(expected, AudezeProvider.FindLevel(AudezeBattery(level))); Assert.Null(AudezeProvider.FindLevel([0xd6, 12, 0, 0, 80])); Assert.Null(AudezeProvider.FindLevel([7, 0])); Assert.Equal(79, AudezeProvider.NewestLevel([AudezeBattery(80), AudezeBattery(79), [7, 0]]));
    }
    [Fact]
    public void FullSourceSequenceIncludingSeventhZeroByteAndAllPaddingMatchesIndependentLiteralTable()
    {
        Assert.Equal(AudezeBatteryPacket(), AudezeProvider.Packet(AudezeProvider.BatteryQuery)); var actual = AudezeProvider.Requests.Select(packet => AudezeProvider.Packet(packet)).ToArray(); var literal = AudezeFullPackets(); Assert.Equal(20, actual.Length); for (int n = 0; n < 20; n++) Assert.Equal(literal[n], actual[n]); Assert.Equal(0, actual[6][2]);
    }
    [Fact]
    public async Task SingleBatteryOutputAndActualControlInputUseSameHandleWithThreeSixtyMillisecondWaits()
    {
        var a = Audeze(); var steps = new List<TurtleBeachTestStep>(); AudezeShort(steps, a, 85); var f = new AudezeTestTransport(steps); var got = await new AudezeProvider(f, f.Clock, f).ReadBatteryAsync(a.Path, (a.ProductId, "SN")); Assert.Equal(((int?)85, (bool?)false), got); Assert.Equal(new double[] { 60, 60, 60 }, f.Clock.Delays); f.Complete();
    }
    [Fact]
    public async Task EmptyShortFallsBackButFullSequenceStopsAfterThreeInitialUnansweredPackets()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Open(a), Write(AudezeBatteryPacket()), Input(), Input(), Input() }; foreach (var request in AudezeFullPackets().Take(3)) { s.Add(Write(request)); s.Add(Input()); } s.Add(Close()); var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f); var got = await p.ReadBatteryAsync(a.Path, (a.ProductId, "SN")); Assert.Null(got.Level); Assert.True(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]); Assert.Equal(6, f.Clock.Delays.Count); f.Complete();
    }
    [Fact]
    public async Task TwoEchoOnlyPollsShowSourceHintThenRecoveryClearsItAndRestoresShortQuery()
    {
        var a = Audeze(pid: 0x4b18); var s = new List<TurtleBeachTestStep> { Enum(a) }; AudezeEcho(s, a, true); s.Add(Enum(a)); AudezeEcho(s, a, false); s.Add(Enum(a));
        s.Add(Open(a)); foreach (var request in AudezeFullPackets()) { s.Add(Write(request)); s.Add(Input(AudezeBattery(80))); } s.Add(Input()); s.Add(Input()); s.Add(Close()); s.Add(Enum(a)); AudezeShort(s, a, 81);
        var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f); Assert.Empty(await p.PollAsync()); var hint = Assert.Single(await p.PollAsync()); Assert.Equal("state.audeze_stuck", hint.UiMessage); Assert.True(hint.Online); Assert.Null(hint.Level); Assert.Equal(80, Assert.Single(await p.PollAsync()).Level); Assert.False(p.SnapshotState().ShortUseless[(a.ProductId, "SN")]); Assert.Equal(81, Assert.Single(await p.PollAsync()).Level); Assert.Equal(0, p.SnapshotState().EchoPolls[(a.ProductId, "SN")]); f.Complete();
    }
    [Fact]
    public async Task ZeroIsPendingStrictlyBeforeNinetySecondsAndRemovalStartsNewGracePeriod()
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep>(); for (int n = 0; n < 3; n++) { s.Add(Enum(a)); AudezeShort(s, a, 0); } s.Add(Enum()); s.Add(Enum(a)); AudezeShort(s, a, 0); var f = new AudezeTestTransport(s); f.Clock.AdvanceDelays = false; var p = new AudezeProvider(f, f.Clock, f);
        Assert.Null(Assert.Single(await p.PollAsync()).Level); Assert.True(p.Pending); f.Clock.Milliseconds = 89999; Assert.Equal("state.pending", Assert.Single(await p.PollAsync()).UiMessage); f.Clock.Milliseconds = 90000; Assert.Equal(0, Assert.Single(await p.PollAsync()).Level); Assert.False(p.Pending); Assert.Empty(await p.PollAsync()); Assert.Null(Assert.Single(await p.PollAsync()).Level); Assert.True(p.Pending); f.Complete();
    }
    [Theory]
    [InlineData("Audeze Maxwell Dongle")] [InlineData(" Audeze Maxwell XBOX Dongle ")] [InlineData("\u001cAudeze Maxwell XBOX Dongle\u001f")]
    public async Task UnlinkedProductSkipsEveryWriteAndControlRead(string product)
    {
        var a = Audeze(product: product); var f = new AudezeTestTransport([Enum(a)]); Assert.Empty(await new AudezeProvider(f, f.Clock, f).PollAsync()); f.Complete();
    }
    [Fact]
    public async Task CableWinsSharedSerialRegardlessEnumerationOrderAndItsAnswerIsCharging()
    {
        var dongle = Audeze(); var cable = Audeze("c", 0x4b1a); var s = new List<TurtleBeachTestStep> { Enum(dongle, cable) }; AudezeShort(s, cable, 85); var f = new AudezeTestTransport(s); var row = Assert.Single(await new AudezeProvider(f, f.Clock, f).PollAsync()); Assert.Equal("audeze:SN", row.Key); Assert.Equal(85, row.Level); Assert.True(row.Charging); f.Complete();
    }
    [Theory]
    [InlineData(0x4b1e, 0xff13, 1, 0)] [InlineData(0x4b29, 0xff13, 1, 5)] [InlineData(0x4b19, 0xc, 1, 0)] [InlineData(0x4b19, 0xff13, 2, 0)]
    public async Task OnlyKnownExactVendorCollectionIsWrittenButMaxwellTwoInterfaceFiveIsAllowed(int pid, int page, int usage, int iface)
    {
        var a = Audeze(pid: pid) with { UsagePage = (ushort)page, Usage = (ushort)usage, InterfaceNumber = iface }; var s = new List<TurtleBeachTestStep> { Enum(a) }; bool query = pid == 0x4b29; if (query) AudezeShort(s, a, 85); var f = new AudezeTestTransport(s); var rows = await new AudezeProvider(f, f.Clock, f).PollAsync(); if (query) Assert.Equal(85, Assert.Single(rows).Level); else if (pid == 0x4b1e) Assert.Empty(rows); else { var row = Assert.Single(rows); Assert.Null(row.Level); Assert.True(row.Online); } f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterControlReadOrCloseRejectsLateResultAndRestoresAllProviderState(bool close)
    {
        var a = Audeze(); var s = new List<TurtleBeachTestStep> { Enum(a) }; AudezeShort(s, a, 85); s.Add(Enum(a)); using var c = new CancellationTokenSource(); var next = new List<TurtleBeachTestStep>(); AudezeShort(next, a, 0); if (close) next[^1] = next[^1] with { After = c.Cancel }; else { next[2] = next[2] with { After = c.Cancel }; next.RemoveRange(3, 2); } s.AddRange(next); var f = new AudezeTestTransport(s); var p = new AudezeProvider(f, f.Clock, f); await p.PollAsync(); var old = p.SnapshotState(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); var current = p.SnapshotState(); Assert.Equal(old.ShortUseless, current.ShortUseless); Assert.Equal(old.EchoPolls, current.EchoPolls); Assert.Equal(old.UpSince, current.UpSince); Assert.Equal(old.LastEchoOnly, current.LastEchoOnly); Assert.Equal(old.Pending, current.Pending); Assert.Equal(old.DownLogged.Order(), current.DownLogged.Order()); Assert.Equal(old.Held, current.Held); Assert.Single(current.Held); f.Complete();
    }
}
