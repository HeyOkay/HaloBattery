using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

public sealed class AttackSharkR11Tests
{
    [Theory]
    [InlineData(null, 17, true)] [InlineData(17, 65, true)] [InlineData(65, 17, false)] [InlineData(65, 65, true)]
    public void SelectorReadsCapsForEveryControlAndFallsBackOnlyToFirstControl(int? first, int? second, bool chooseFirst)
    {
        var a = R11(); var b = R11("b"); var other = R11("other", 0xff03, 2); var t = new CompxBatchOneTransport([]);
        if (first is int av) t.Caps.Set(a, output: av); if (second is int bv) t.Caps.Set(b, output: bv);
        var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); Assert.Equal(chooseFirst ? a : b, p.Pick([other, a, b]));
        Assert.Equal(2, t.Caps.Calls.Count); Assert.Null(p.Pick([other])); Assert.Equal(2, p.SnapshotState().Caps.Count); t.Complete();
    }
    [Fact]
    public async Task QueryDrainsOnlyFourStaleFramesThenAcceptsAtMostSixReadsWithTwentyMillisecondPauses()
    {
        var a = R11(); var bad = Power(99, false); bad[1] = 5; var steps = new List<HidReplayStep> { Open(a, "r11") };
        for (int i = 0; i < 4; i++) steps.Add(Read(Power(100, false), "r11", 17, 30)); steps.Add(Write());
        for (int i = 0; i < 6; i++) steps.Add(Read(bad, "r11", 17)); steps.Add(Close("r11"));
        var t = new CompxBatchOneTransport(steps); Assert.Null(await new AttackSharkR11Provider(t, t.Clock, t.Caps).QueryAsync(a.Path));
        Assert.Equal(6, t.Clock.Delays.Count); Assert.All(t.Clock.Delays, ms => Assert.Equal(20, ms)); t.Complete();
    }
    [Fact]
    public async Task FirstEmptyReplyStopsWithoutSixTimeoutsOrAnotherWrite()
    {
        var a = R11(); var steps = new List<HidReplayStep>(); R11Query(steps, a, null);
        var t = new CompxBatchOneTransport(steps); Assert.Null(await new AttackSharkR11Provider(t, t.Clock, t.Caps).QueryAsync(a.Path)); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task PrechargeIsBaselineMaximumNotMonotonicMaximumOfEveryChargingReadingAndUnplugResetsIt()
    {
        var a = R11(); var steps = new List<HidReplayStep>();
        foreach (var reply in new[] { Power(85, false), Power(90, true), Power(87, true), Power(40, false), Power(30, true) })
        { steps.Add(Enum(0x3554, a)); R11Query(steps, a, reply); }
        var t = new CompxBatchOneTransport(steps) { AdvanceReadTime = false }; var p = new AttackSharkR11Provider(t, t.Clock, t.Caps);
        Assert.Equal(85, Assert.Single(await p.PollAsync()).Level); Assert.Equal(90, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(87, Assert.Single(await p.PollAsync()).Level); Assert.Equal(85, p.SnapshotState().Precharge);
        Assert.Equal(40, Assert.Single(await p.PollAsync()).Level); Assert.Null(p.SnapshotState().Precharge);
        Assert.Equal(40, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Theory]
    [InlineData(300000, true)] [InlineData(300001, false)]
    public async Task SilentReadingUsesInclusiveThreeHundredSecondsAndThenDropsEntireChargingSession(int gap, bool retained)
    {
        var a = R11(); var steps = new List<HidReplayStep>();
        steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(100, false)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(95, true));
        steps.Add(Enum(0x3554, a)); R11Query(steps, a, null); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(20, true));
        var t = new CompxBatchOneTransport(steps) { AdvanceReadTime = false }; var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); await p.PollAsync(); await p.PollAsync();
        t.Clock.Milliseconds = gap; var silent = await p.PollAsync();
        if (retained) { var r = Assert.Single(silent); Assert.Equal(100, r.Level); Assert.False(r.Online); Assert.True(r.WakeOnInput); Assert.True(r.Charging); Assert.True(r.Asleep); }
        else { Assert.Empty(silent); Assert.Null(p.SnapshotState().Last); Assert.Null(p.SnapshotState().Precharge); }
        Assert.Equal(retained ? 100 : 20, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Theory]
    [InlineData(300000, 100)] [InlineData(310000, 100)] [InlineData(330000, 100)] [InlineData(330001, 20)]
    public async Task FreshReplyHasSeparateThreeHundredThirtySecondSessionTolerance(int gap, int expected)
    {
        var a = R11(); var steps = new List<HidReplayStep>();
        steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(100, false)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(95, true)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(20, true));
        var t = new CompxBatchOneTransport(steps) { AdvanceReadTime = false }; var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); await p.PollAsync(); await p.PollAsync();
        t.Clock.Milliseconds = gap; Assert.Equal(expected, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task RemovalClearsHoldButKeepsMetadataAndNewReceiverStartsAtItsActualLevel()
    {
        var a = R11(); var steps = new List<HidReplayStep>();
        steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(100, false)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(95, true)); steps.Add(Enum(0x3554)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(20, true));
        var t = new CompxBatchOneTransport(steps); var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); await p.PollAsync(); await p.PollAsync(); Assert.Empty(await p.PollAsync());
        Assert.Null(p.SnapshotState().Last); Assert.Null(p.SnapshotState().Precharge); Assert.Single(p.SnapshotState().Caps);
        Assert.Equal(20, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task TransientEnumerationErrorOmitsReadingWithoutDestroyingPriorSession()
    {
        var a = R11(); var steps = new List<HidReplayStep> { Enum(0x3554, a) }; R11Query(steps, a, Power(100, false)); steps.Add(Enum(0x3554) with { Failure = new IOException("enumerate") });
        var t = new CompxBatchOneTransport(steps); var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); await p.PollAsync(); var before = p.SnapshotState();
        Assert.Empty(await p.PollAsync()); EqualState(before, p.SnapshotState()); t.Complete();
    }
    [Fact]
    public async Task LateCancellationDuringFreshTimestampRollsBackNewPrechargeAndLastTuple()
    {
        var a = R11(); var steps = new List<HidReplayStep> { Enum(0x3554, a) }; R11Query(steps, a, Power(100, false)); steps.Add(Enum(0x3554, a)); R11Query(steps, a, Power(95, true));
        var t = new CompxBatchOneTransport(steps); var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); await p.PollAsync(); var before = p.SnapshotState();
        using var cancel = new CancellationTokenSource(); int times = 0; t.Clock.OnTimeRead = () => { if (++times == 2) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); EqualState(before, p.SnapshotState()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task QueryCancellationAtFinalReadOrCloseRejectsLateResult(bool close)
    {
        var a = R11(); var steps = new List<HidReplayStep>(); R11Query(steps, a, Power(85, true)); var t = new CompxBatchOneTransport(steps); using var cancel = new CancellationTokenSource(); int reads = 0;
        if (close) t.AfterClose = cancel.Cancel; else t.AfterRead = () => { if (++reads == 2) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AttackSharkR11Provider(t, t.Clock, t.Caps).QueryAsync(a.Path, cancel.Token)); t.Complete();
    }
    [Fact]
    public void CancelDuringEagerSecondControlMetadataQueryRollsBackBothCapsEntries()
    {
        var a = R11(); var b = R11("b"); var t = new CompxBatchOneTransport([]); var p = new AttackSharkR11Provider(t, t.Clock, t.Caps); using var cancel = new CancellationTokenSource(); int calls = 0;
        t.Caps.AfterGet = () => { if (++calls == 2) cancel.Cancel(); }; Assert.ThrowsAny<OperationCanceledException>(() => p.Pick([a, b], cancel.Token)); Assert.Empty(p.SnapshotState().Caps); t.Complete();
    }
    internal static void EqualState(AttackSharkR11Snapshot expected, AttackSharkR11Snapshot actual)
    { Assert.Equal(expected.Last, actual.Last); Assert.Equal(expected.Precharge, actual.Precharge); Assert.Equal(expected.Caps.OrderBy(r => r.Key), actual.Caps.OrderBy(r => r.Key)); }
    [Theory]
    [InlineData(0)] [InlineData(100)]
    public async Task FirstChargingReadingWithoutHistoryUsesItsOwnValidLevel(byte level)
    {
        var a = R11(); var steps = new List<HidReplayStep> { Enum(0x3554, a) }; R11Query(steps, a, Power(level, true));
        var t = new CompxBatchOneTransport(steps); var r = Assert.Single(await new AttackSharkR11Provider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(level, r.Level); Assert.True(r.Charging); Assert.True(r.Online); Assert.Equal("attackshark:fb44", r.Key); t.Complete();
    }
    [Fact]
    public async Task NeighborProductNeverQueriesMetadataOrOpens()
    {
        var t = new CompxBatchOneTransport([Enum(0x3554, R11() with { ProductId = 0xfb45 })]);
        Assert.Empty(await new AttackSharkR11Provider(t, t.Clock, t.Caps).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
}
