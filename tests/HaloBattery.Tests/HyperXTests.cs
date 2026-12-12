using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXTests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)] [InlineData(255, null)]
    public void BothDialectBatteryRangesIncludeZeroAndOneHundred(byte raw, int? expected)
    {
        Assert.Equal(expected, HyperXProvider.ParseLevel(Cloud2Reply(raw)));
        Assert.Equal(expected, HyperXProvider.ParseKingstonLevel(KingstonReply(raw)));
        Assert.Null(HyperXProvider.ParseLevel(Cloud2Reply(raw)[..7])); Assert.Null(HyperXProvider.ParseKingstonLevel(KingstonReply(raw)[..7]));
    }
    [Theory]
    [InlineData(0, false, false)] [InlineData(1, true, true)] [InlineData(2, false, true)] [InlineData(3, false, null)] [InlineData(255, false, null)]
    public void FullyChargedMeansCableOnlyForKingstonDialect(byte raw, bool hp, bool? kingston)
    { Assert.Equal(hp, HyperXProvider.ParseCharging(Cloud2Reply(command: 3, state: raw))); Assert.Equal(kingston, HyperXProvider.ParseKingstonCharging(KingstonReply(command: 3, state: raw))); }
    [Fact]
    public void SourceFramesAndKingstonEchoGuardsAreExact()
    {
        Assert.Equal(Cloud2Request(2), HyperXProvider.MakeRequest(2)); Assert.Equal(KingstonRequest(3), HyperXProvider.KingstonRequest(3));
        var r = KingstonReply(); Assert.Equal(r, HyperXProvider.ParseKingstonReply(r, 2));
        foreach (int i in new[] { 0, 2, 3 }) { var changed = r.ToArray(); changed[i] ^= 0x40; Assert.Null(HyperXProvider.ParseKingstonReply(changed, 2)); }
        Assert.Null(HyperXProvider.ParseKingstonReply(r[..7], 2)); Assert.Null(HyperXProvider.ParseLevel(Cloud2Reply(command: 3)));
    }
    [Theory]
    [InlineData(0)] [InlineData(3)]
    public async Task HpDialectUsesExactVendorUsageOnAnyInterfaceAndSeparateLevelAndChargeOpens(int iface)
    {
        var a = Info(0x0696, page: 0xff90, usage: 0x303, iface: iface); var wrong = a with { Path = "wrong"u8.ToArray(), UsagePage = 0xff00 };
        var s = new List<HyperXTestStep> { Enum(0x03f0, wrong, a) }; Cloud2Query(s, a, 2, Cloud2Reply(0)); Cloud2Query(s, a, 3, Cloud2Reply(command: 3, state: 1)); s.Add(Enum(0x0951));
        var f = new HyperXTestFixture(s); var r = Assert.Single(await new HyperXProvider(f, f.Clock, f).PollAsync());
        Assert.Equal(("hyperx:0696", 0, true, "hyperx"), (r.Key, r.Level, r.Charging, r.Source)); Assert.Equal(new double[] { 100, 100 }, f.Clock.Delays); f.Complete();
    }
    [Fact]
    public async Task KingstonPreparesControlInputBeforeEveryWriteAndIgnoresPrepareError()
    {
        var a = Info(0x1718, vid: 0x0951, usage: 2); var b = a with { Path = "b"u8.ToArray(), Usage = 1 };
        var s = new List<HyperXTestStep> { Enum(0x03f0), Enum(0x0951, a, b), Open(b), Input() with { Failure = new IOException("prepare") }, Write(KingstonRequest(2)), Read(64, 1000, KingstonReply(80)), Close() };
        KingstonQuery(s, b, 3, KingstonReply(command: 3, state: 2)); var f = new HyperXTestFixture(s);
        var r = Assert.Single(await new HyperXProvider(f, f.Clock, f).PollAsync()); Assert.Equal((80, true), (r.Level, r.Charging)); Assert.Equal("hyperx:1718", r.Key); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RejectedOutputAbortsWithoutPauseOrInterruptRead(bool kingston)
    {
        var a = Info(0x1718); var s = new List<HyperXTestStep> { Open(a) }; if (kingston) s.Add(Input()); s.Add(Write(kingston ? KingstonRequest(2) : Cloud2Request(2), -1)); s.Add(Close());
        var f = new HyperXTestFixture(s); var p = new HyperXProvider(f, f.Clock, f); Assert.Null(kingston ? await p.QueryKingstonAsync(a.Path, 2) : await p.QueryAsync(a.Path, 2)); Assert.Empty(f.Clock.Delays); f.Complete();
    }
    [Fact]
    public async Task KingstonWithoutControlInputCapabilityNeverWritesOrSubstitutesFeatureRead()
    {
        var a = Info(0x1718); var f = new HyperXTestFixture([Open(a) with { CanInput = false }, Close()]);
        Assert.Null(await new HyperXProvider(f, f.Clock, f).QueryKingstonAsync(a.Path, 2)); f.Complete();
    }
    [Fact]
    public async Task BatteryFailureSkipsChargingAndUnapprovedPidOrPageIsNeverOpened()
    {
        var a = Info(0x0696, page: 0xff90, usage: 0x303); var bad = a with { ProductId = 0xffff, Path = "bad"u8.ToArray() };
        var s = new List<HyperXTestStep> { Enum(0x03f0, a, bad) }; Cloud2Query(s, a, 2, Cloud2Reply(101)); s.Add(Enum(0x0951, Info(0x1718, page: 0xc, vid: 0x0951)));
        var f = new HyperXTestFixture(s); Assert.Empty(await new HyperXProvider(f, f.Clock, f).PollAsync()); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterFinalReadOrDisposeRejectsKingstonAnswer(bool close)
    {
        var a = Info(0x1718); using var cancel = new CancellationTokenSource(); var s = new List<HyperXTestStep>(); KingstonQuery(s, a, 2, KingstonReply()); int index = s.Count - (close ? 1 : 2); s[index] = s[index] with { After = cancel.Cancel };
        var f = new HyperXTestFixture(s); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HyperXProvider(f, f.Clock, f).QueryKingstonAsync(a.Path, 2, cancel.Token)); f.Complete();
    }
    [Fact]
    public async Task HpReadDisappearanceClosesHandleWithoutRetryOrChargingRequest()
    {
        var a = Info(0x0696); var f = new HyperXTestFixture([Open(a), Write(Cloud2Request(2)), Read(20, 1000) with { Failure = new IOException("removed") }, Close()]);
        Assert.Null(await new HyperXProvider(f, f.Clock, f).QueryAsync(a.Path, 2)); f.Complete();
    }
}
