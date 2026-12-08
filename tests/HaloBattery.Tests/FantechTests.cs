using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

public sealed class FantechTests
{
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public void ThreeLayoutsAreAcceptedWithChecksumAsMetadataRatherThanRequirement(int layout)
    {
        Assert.Equal((64, true, true), FantechProvider.ParseReply(Fantech(64, 1, layout)));
        Assert.Equal((64, true, false), FantechProvider.ParseReply(Fantech(64, 1, layout, false)));
        Assert.Equal(Request(), FantechProvider.BuildRequest());
        if (layout == 0) Assert.Equal((64, true, false), FantechProvider.ParseReply(Fantech(64, 1)[..7]));
    }
    [Theory]
    [InlineData(0, false, null)] [InlineData(1, false, 1)] [InlineData(100, false, 100)] [InlineData(101, false, null)]
    [InlineData(1, true, 10)] [InlineData(10, true, 100)] [InlineData(11, true, null)] [InlineData(100, true, null)]
    public void PercentAndTenthsHaveDistinctOneToOneHundredRanges(byte raw, bool tenths, int? expected)
    {
        var r = FantechProvider.ParseReply(Fantech(raw), tenths); if (expected is int value) Assert.Equal(value, r?.Level); else Assert.Null(r);
    }
    [Fact]
    public void ChargeAboveOneAndMissingPayloadAreRefusedButModernHeaderIsNotGuessed()
    {
        Assert.Null(FantechProvider.ParseReply(Fantech(64, 2))); Assert.Null(FantechProvider.ParseReply([])); Assert.Null(FantechProvider.ParseReply([4, 0, 0, 0, 64, 1]));
        var r = Fantech(64, 1, 2); r[0] = 0xff; SumFrame(r); Assert.Equal((64, true, true), FantechProvider.ParseReply(r));
    }
    [Theory]
    [InlineData(0xfa7b, 72, 72, "USB cable")] [InlineData(0xfa7c, 64, 64, "2.4 GHz receiver")]
    [InlineData(0xfa7e, 8, 80, "2.4 GHz receiver")]
    public async Task ThreeKnownPidsUseFirstFeatureCapableCollectionWithoutInterfaceOrUsageFilter(int pid, byte raw, int expected, string via)
    {
        var small = Info(pid, "small", 0xc, 1, 7); var cmd = Info(pid, "cmd", 1, 0, 9); var t = new CompxBatchOneTransport([Enum(0x25a7, small, cmd), Open(cmd, "cmd"), Feature(), Read(Fantech(raw), "cmd"), Close("cmd")]);
        t.Caps.Set(small, input: 5, feature: 16); t.Caps.Set(cmd, input: 6, feature: 17);
        var r = Assert.Single(await new FantechProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(($"fantech:{pid:x4}", expected, via, "mouse"), (r.Key, r.Level, r.Via, r.Kind)); t.Complete();
    }
    [Theory]
    [InlineData(0xfa07)] [InlineData(0xfa08)] [InlineData(0xffff)]
    public async Task OtherFamilyIdsNeverQueryCapsOrOpen(int pid)
    {
        var a = Info(pid); var t = new CompxBatchOneTransport([Enum(0x25a7, a)]); t.Caps.Set(a, input: 65, feature: 17);
        Assert.Empty(await new FantechProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task UnknownFeatureLengthDoesNotEnableAnyCommand()
    {
        var cmd = Info(0xfa7c); var t = new CompxBatchOneTransport([Enum(0x25a7, cmd)]);
        Assert.Empty(await new FantechProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task CommandUsedAsReaderIsOpenedAndClosedOnlyOnceAndGoodFirstInputStopsOtherReads()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(40), "cmd"), Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, input: 6, feature: 17); t.Caps.Set(rep, input: 6);
        Assert.Equal((40, false, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); t.Complete();
    }
    [Fact]
    public async Task LaterChecksumVerifiedInputReplacesEarlierUncheckedCandidate()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(40, check: false), "cmd"), Read(Fantech(60, 1), "rep"), Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, input: 6, feature: 17); t.Caps.Set(rep, input: 6);
        Assert.Equal((60, true, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); t.Complete();
    }
    [Fact]
    public async Task FirstUncheckedInputWinsOtherUncheckedAndPreventsFeatureFallback()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(40, check: false), "cmd"), Read(Fantech(60, 1, check: false), "rep"), Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, input: 6, feature: 17); t.Caps.Set(rep, input: 6);
        Assert.Equal((40, false, false), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); Assert.Equal(500, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public async Task WithNoInputReadersTheSourceWindowEndsThenControlFeatureIsRead()
    {
        var cmd = Info(0xfa7c); var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Feature(), FeatureRead(Fantech(70, 1)), Close("cmd")]);
        t.Caps.Set(cmd, feature: 17); t.Clock.TimeProbeStepMilliseconds = 250;
        Assert.Equal((70, true, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd], false)); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task EmptyInputForFiveHundredMillisecondsFallsBackToFeatureOnCommandHandle()
    {
        var cmd = Info(0xfa7c); var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Feature(), Read(id: "cmd"), Read(id: "cmd"), FeatureRead(Fantech(70)), Close("cmd")]);
        t.Caps.Set(cmd, input: 6, feature: 17);
        Assert.Equal((70, false, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd], false)); t.Complete();
    }
    [Fact]
    public async Task InputReadersCloseBeforeCommandWhenCommandIsNotAReader()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(50), "rep"), Close("rep"), Close("cmd")]);
        t.Caps.Set(cmd, feature: 17); t.Caps.Set(rep, input: 6);
        Assert.Equal((50, false, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); t.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)]
    public async Task FeatureNegativeAbortsWhileZeroStillAllowsInput(int count, bool accepted)
    {
        var cmd = Info(0xfa7c); var steps = new List<HidReplayStep> { Open(cmd, "cmd"), Feature(result: count) };
        if (accepted) steps.Add(Read(Fantech(50), "cmd")); steps.Add(Close("cmd")); var t = new CompxBatchOneTransport(steps); t.Caps.Set(cmd, input: 6, feature: 17);
        var r = await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd], false); if (accepted) Assert.Equal((50, false, true), r); else Assert.Null(r); t.Complete();
    }
    [Fact]
    public async Task FailedSecondaryOpenIsSkippedAndFeatureFallbackStillUsesOwnedCommand()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep") with { Failure = new IOException("gone") }, Feature(), FeatureRead(Fantech(70)), Close("cmd")]);
        t.Caps.Set(cmd, feature: 17); t.Caps.Set(rep, input: 6); t.Clock.TimeProbeStepMilliseconds = 250;
        Assert.Equal((70, false, true), await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalReadOrFinalCloseCancellationRetiresAllHandlesAndRestoresMetadata(bool close)
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(50), "cmd"), Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, input: 6, feature: 17); t.Caps.Set(rep, input: 6); using var cancel = new CancellationTokenSource(); int closed = 0;
        if (close) t.AfterClose = () => { if (++closed == 2) cancel.Cancel(); }; else t.AfterRead = cancel.Cancel;
        var p = new FantechProvider(t, t.Clock, t.Caps); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.ReadAsync(cmd, [cmd, rep], false, cancel.Token));
        Assert.Empty(p.SnapshotCaps()); t.Complete();
    }
    [Fact]
    public async Task ReadErrorAfterUncheckedCandidateAbortsWithoutFeatureFallbackAndClosesAll()
    {
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(40, check: false), "cmd"), Read(id: "rep") with { Failure = new IOException("gone") }, Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, input: 6, feature: 17); t.Caps.Set(rep, input: 6);
        Assert.Null(await new FantechProvider(t, t.Clock, t.Caps).ReadAsync(cmd, [cmd, rep], false)); t.Complete();
    }
}
