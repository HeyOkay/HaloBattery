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
    public async Task UnknownFeatureLengthOnAGenericPageDoesNotEnableAnyCommand()
    {
        // Python 8155812b (#687 review) changed this: an unknown length is now tried, but only
        // on a vendor usage page; a generic page with no known length is still never written.
        var cmd = Info(0xfa7c, page: 0x0001); var t = new CompxBatchOneTransport([Enum(0x25a7, cmd)]);
        Assert.Empty(await new FantechProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
    [Fact]
    public void CommandCandidatesPutVerifiedLengthsBeforeUnknownVendorCollectionsAndNeverAKnownZero()
    {
        // test_device_wdbm_fantech.CommandCollectionTests
        var unknown = Info(0xfa7c, "a", 0xff02); var verified = Info(0xfa7c, "b", 0xff02);
        Assert.Equal(new[] { verified, unknown }, FantechProvider.CommandCandidates([unknown, verified], d => d == verified ? 17 : null));
        var generic = Info(0xfa7c, "a", 0x0001); var vendor = Info(0xfa7c, "b", 0xff02); var none = Info(0xfa7c, "c", 0xff02); var shortOne = Info(0xfa7c, "d", 0xff02);
        Assert.Equal(new[] { vendor }, FantechProvider.CommandCandidates([generic, vendor, none, shortOne], d => d == none ? 0 : d == shortOne ? 16 : null));
        Assert.Empty(FantechProvider.CommandCandidates([], _ => 17));
    }
    [Fact]
    public async Task AFailingFirstCandidateDoesNotStopTheNext()
    {
        var first = Info(0xfa7c, "a", 0xff02); var second = Info(0xfa7c, "b", 0xff02);
        // the verified first collection refuses the request; the second, whose length is
        // unknown but which is on a vendor page, is tried next and answers on its feature report.
        // Since 831e1aee (#687) its unknown input length also makes it an input reader on both tries.
        var steps = new List<HidReplayStep> { Enum(0x25a7, first, second), Open(first, "first"), Open(second, "rep"), Feature("first", result: -1), Close("rep"), Close("first"),
            Open(second, "cmd"), Feature(), Read(id: "cmd"), FeatureRead(Fantech(64)), Close("cmd") };
        var t = new CompxBatchOneTransport(steps); t.Caps.Set(first, feature: 17); t.Clock.TimeProbeStepMilliseconds = 250;
        var r = await new FantechProvider(t, t.Clock, t.Caps).PollAsync(); t.Complete();
        Assert.Equal(new[] { ("fantech:fa7c", (int?)64) }, r.Select(s => (s.Key, s.Level)));
    }
    [Theory]
    [InlineData("VGN F1", "VGN F1")] [InlineData("2.4G Wireless Receiver", "Fantech Helios Go XD5")] [InlineData("  VGN F1  ", "VGN F1")]
    public async Task TheVgnF1ReceiverIsNamedFromItsProductString(string product, string expected)
    {
        var cmd = Info(0xfa7c) with { Product = product }; var t = new CompxBatchOneTransport([Enum(0x25a7, cmd), Open(cmd, "cmd"), Feature(), Read(Fantech(64), "cmd"), Close("cmd")]);
        t.Caps.Set(cmd, input: 6, feature: 17);
        var r = Assert.Single(await new FantechProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Equal(("fantech:fa7c", expected), (r.Key, r.Name)); t.Complete();
    }
    [Fact]
    public void AVgnAndAFantechReceiverTogetherKeepTheGenericNameButABlankStringSaysNothing()
    {
        var vgn = Info(0xfa7c, "vgn") with { Product = "VGN F1" }; var fantech = Info(0xfa7c, "fantech") with { Product = "Fantech" };
        Assert.Null(FantechProvider.OwnName([vgn, fantech])); Assert.Null(FantechProvider.OwnName([fantech, vgn]));
        Assert.Equal("VGN F1", FantechProvider.OwnName([Info(0xfa7c, "blank") with { Product = "" }, Info(0xfa7c, "null") with { Product = null }, vgn]));
        Assert.Null(FantechProvider.OwnName([])); Assert.Null(FantechProvider.OwnName([fantech]));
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
    [Fact]
    public async Task AnUnknownInputLengthIsStillReadButAKnownZeroIsNot()
    {
        // 831e1aee (#687): hidlist.length_at_least - a failed Windows lookup is unknown, not zero
        var cmd = Info(0xfa7c); var rep = Info(0xfa7c, "rep");
        var t = new CompxBatchOneTransport([Open(cmd, "cmd"), Open(rep, "rep"), Feature(), Read(Fantech(50), "rep"), Close("rep"), Close("cmd")]);
        t.Caps.Set(cmd, feature: 17);   // rep: no caps answer at all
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
