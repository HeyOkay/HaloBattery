using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXCloudCoreTests
{
    [Theory]
    [InlineData(0, 5)] [InlineData(3328, 5)] [InlineData(3583, 5)] [InlineData(3584, 10)]
    [InlineData(3673, 10)] [InlineData(3674, 15)] [InlineData(3840, 70)] [InlineData(3854, 70)]
    [InlineData(3860, 75)] [InlineData(3939, 85)] [InlineData(3940, 90)] [InlineData(3960, 95)]
    [InlineData(3969, 95)] [InlineData(3970, 100)] [InlineData(9999, 100)]
    public void VoltageCurveUsesFloorStepsAndClampsAtBothEnds(int mv, int expected) => Assert.Equal(expected, HyperXCloudCoreProvider.VoltageToPercent(mv));
    [Theory]
    [InlineData(2499, 3, null, null)] [InlineData(2500, 3, 2500, false)] [InlineData(4500, 5, 4500, true)]
    [InlineData(4501, 3, null, null)] [InlineData(3441, 4, 3441, null)] [InlineData(3441, 255, 3441, null)]
    public void ParserUsesLittleEndianVoltageAndOnlyKnownChargeStates(int mv, byte state, int? expected, bool? charge)
    {
        var r = HyperXCloudCoreProvider.ParseResponse(CoreReply(mv, state)); if (expected is int value) Assert.Equal((value, charge), r); else Assert.Null(r);
        Assert.Null(HyperXCloudCoreProvider.ParseResponse(CoreReply(mv, state)[..12])); var wrong = CoreReply(mv, state); wrong[1] = 0; Assert.Null(HyperXCloudCoreProvider.ParseResponse(wrong));
    }
    [Fact]
    public async Task ShortLivedFeatureIsReadImmediatelyThenRetriedAfterTenMillisecondsWithoutInitialSleep()
    {
        var a = Info(0x173f, page: 0xff00); var f = new HyperXTestFixture([Open(a), Send(CoreRequest()), Feature(), Feature(CoreReply(3854)), Close()]);
        var r = await Provider(f).QueryAsync(a.Path); Assert.Equal((3854, (bool?)false), r); Assert.Equal(new double[] { 10 }, f.Clock.Delays); Assert.Equal(CoreRequest(), HyperXCloudCoreProvider.BatteryRequest()); f.Complete();
    }
    [Fact]
    public async Task MonotonicQuarterSecondWindowHasTwentyFiveFeaturePollsDespiteWallJumps()
    {
        var a = Info(0x173f); var s = new List<HyperXTestStep> { Open(a), Send(CoreRequest()) }; for (int i = 0; i < 25; i++) s.Add(Feature()); s.Add(Close());
        var f = new HyperXTestFixture(s); f.Clock.AfterDelay = () => f.Clock.WallOffset += 10000;
        Assert.Null(await Provider(f).QueryAsync(a.Path)); Assert.Equal(250, f.Clock.Milliseconds); Assert.Equal(25, f.Clock.Delays.Count); f.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(63, true)]
    public async Task OnlyNegativeFeatureWriteRefusesRead(int count, bool accepted)
    {
        var a = Info(0x173f); var s = new List<HyperXTestStep> { Open(a), Send(CoreRequest(), count) }; if (accepted) s.Add(Feature(CoreReply(3441))); s.Add(Close());
        var f = new HyperXTestFixture(s); var r = await Provider(f).QueryAsync(a.Path); if (accepted) Assert.NotNull(r); else Assert.Null(r); f.Complete();
    }
    [Fact]
    public async Task HistoryAveragesOnlyLastTwentyVoltagesAndSurvivesPhysicalAbsence()
    {
        var a = Info(0x173f, page: 0xff00); var s = new List<HyperXTestStep>();
        for (int i = 0; i < 21; i++) { s.Add(Enum(0x03f0, a)); CoreQuery(s, a, i == 0 ? 3328 : 3970); s.Add(Enum(0x0951)); }
        s.Add(Enum(0x03f0)); s.Add(Enum(0x0951));
        var f = new HyperXTestFixture(s); var p = Provider(f); Assert.Equal(5, Assert.Single(await p.PollAsync()).Level);
        for (int i = 1; i < 20; i++) { var r = Assert.Single(await p.PollAsync()); if (i == 19) Assert.Equal(85, r.Level); }
        Assert.Equal(100, Assert.Single(await p.PollAsync()).Level); Assert.Equal(Enumerable.Repeat(3970, 20), p.SnapshotHistory()["hyperx:173f"]);
        Assert.Empty(await p.PollAsync()); Assert.Equal(20, p.SnapshotHistory()["hyperx:173f"].Length); f.Complete();
    }
    [Theory]
    [InlineData(3, 5, false, true)] [InlineData(5, 10, true, true)] [InlineData(4, 5, false, true)]
    public async Task EveryChannelUpdatesMeanEvenWhenFirstOrChargingMergeKeepsEarlierReading(byte cableState, int expectedLevel, bool expectedCharge, bool expectedKnown)
    {
        var a = Info(0x173f, page: 0xff00, iface: 0); var b = Info(0x1740, "b", vid: 0x0951, page: 0xff00);
        var s = new List<HyperXTestStep> { Enum(0x03f0, a) }; CoreQuery(s, a, 3328); s.Add(Enum(0x0951, b)); CoreQuery(s, b, 3970, cableState, "b");
        var f = new HyperXTestFixture(s); var p = Provider(f); var r = Assert.Single(await p.PollAsync()); Assert.Equal(expectedLevel, r.Level); Assert.Equal(expectedCharge, r.Charging); Assert.Equal(expectedKnown, r.ChargingKnown);
        Assert.Equal(new[] { 3328, 3970 }, p.SnapshotHistory()["hyperx:173f"]); Assert.Equal("state.approx", r.UiMessage); Assert.Equal($"about {expectedLevel}%", r.Approx); f.Complete();
    }
    [Fact]
    public async Task UnknownChargeOnOnlyChannelIsNotClaimedAsOnBattery()
    {
        var a = Info(0x1740, vid: 0x0951, page: 0xff00); var s = new List<HyperXTestStep> { Enum(0x03f0), Enum(0x0951, a) }; CoreQuery(s, a, 3854, 4);
        var f = new HyperXTestFixture(s); var r = Assert.Single(await Provider(f).PollAsync()); Assert.False(r.Charging); Assert.False(r.ChargingKnown); Assert.Equal(70, r.Level); f.Complete();
    }
    [Fact]
    public async Task CancellationAfterHpAppendButDuringKingstonEnumerationRestoresActualHistoryMutation()
    {
        var a = Info(0x173f, page: 0xff00); var s = new List<HyperXTestStep> { Enum(0x03f0, a) }; CoreQuery(s, a, 3328); s.Add(Enum(0x0951));
        s.Add(Enum(0x03f0, a)); CoreQuery(s, a, 3970); s.Add(Enum(0x0951));
        var f = new HyperXTestFixture(s); var p = Provider(f); await p.PollAsync(); var before = p.SnapshotHistory(); using var cancel = new CancellationTokenSource(); f.AfterEnumerate = vid => { if (vid == 0x0951) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); EqualHistory(before, p.SnapshotHistory()); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalFeatureReadOrDisposeCancellationPublishesNothing(bool close)
    {
        var a = Info(0x173f); var s = new List<HyperXTestStep>(); CoreQuery(s, a, 3441); using var cancel = new CancellationTokenSource(); int index = s.Count - (close ? 1 : 2); s[index] = s[index] with { After = cancel.Cancel };
        var f = new HyperXTestFixture(s); var p = Provider(f); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.QueryAsync(a.Path, cancel.Token)); Assert.Empty(p.SnapshotHistory()); f.Complete();
    }
    private static HyperXCloudCoreProvider Provider(HyperXTestFixture f) => new(f, f.Clock, f, () => f.Clock.MonotonicSeconds);
    internal static void EqualHistory(IReadOnlyDictionary<string, int[]> before, IReadOnlyDictionary<string, int[]> after)
    { Assert.Equal(before.Keys.Order(), after.Keys.Order()); foreach (string key in before.Keys) Assert.Equal(before[key], after[key]); }
    [Fact]
    public async Task FeatureReadDisappearanceAbortsRatherThanRetryingAndAlwaysCloses()
    {
        var a = Info(0x173f); var f = new HyperXTestFixture([Open(a), Send(CoreRequest()), Feature() with { Failure = new IOException("gone") }, Close()]);
        Assert.Null(await Provider(f).QueryAsync(a.Path)); Assert.Empty(f.Clock.Delays); f.Complete();
    }
}
