using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.SteelSeriesTestWire;

namespace HaloBattery.Tests;

public sealed class SteelSeriesTests
{
    [Fact]
    public async Task BothProvidersUseAuthoritativeCfgMgrAbsenceWithoutAnyHidApiCall()
    {
        var native = Substitute.For<IHidTransport>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new SteelSeriesProvider(cache).PollAsync()); Assert.Empty(await new SteelSeriesEliteProvider(cache).PollAsync());
        Assert.Empty(native.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(2, cache.AbsentSkips);
    }
    [Theory]
    [InlineData(SteelSeriesParser.Nova7, "B0030003", 0, false)]
    [InlineData(SteelSeriesParser.Nova7, "B0036401", 100, true)]
    [InlineData(SteelSeriesParser.Nova7, "B0036502", null, false)]
    [InlineData(SteelSeriesParser.Nova7, "B0026403", null, false)]
    [InlineData(SteelSeriesParser.Nova7, "B0036400", null, false)]
    [InlineData(SteelSeriesParser.Nova7, "01006302", null, false)]
    [InlineData(SteelSeriesParser.Nova7Discrete, "B0030003", 0, false)]
    [InlineData(SteelSeriesParser.Nova7Discrete, "B0030402", 100, true)]
    [InlineData(SteelSeriesParser.Nova7Discrete, "B0030503", null, false)]
    [InlineData(SteelSeriesParser.Nova5, "B000000001", 0, true)]
    [InlineData(SteelSeriesParser.Nova5, "B000006400", 100, false)]
    [InlineData(SteelSeriesParser.Nova5, "B000006501", null, false)]
    [InlineData(SteelSeriesParser.Nova5, "B002006401", null, false)]
    [InlineData(SteelSeriesParser.Arctis7Plus, "B0000000", 0, false)]
    [InlineData(SteelSeriesParser.Arctis7Plus, "B0000401", 100, true)]
    [InlineData(SteelSeriesParser.Arctis7Plus, "B0000501", null, false)]
    [InlineData(SteelSeriesParser.Arctis7Plus, "B0010401", null, false)]
    [InlineData(SteelSeriesParser.GameBuds, "B0000003036432", 50, false)]
    [InlineData(SteelSeriesParser.GameBuds, "B00000030000FF", 0, false)]
    [InlineData(SteelSeriesParser.GameBuds, "B000000003FF64", 100, false)]
    [InlineData(SteelSeriesParser.GameBuds, "B0000003033265", null, false)]
    [InlineData(SteelSeriesParser.GameBuds, "B0000000003232", null, false)]
    [InlineData(SteelSeriesParser.Rival3, "AA000000", 0, false)]
    [InlineData(SteelSeriesParser.Rival3, "00AA6400FF", 100, true)]
    [InlineData(SteelSeriesParser.Rival3, "AA650001", null, false)]
    [InlineData(SteelSeriesParser.Rival3, "320001", 50, true)]
    [InlineData(SteelSeriesParser.Rival3, "320002", null, false)]
    [InlineData(SteelSeriesParser.Aerox3, "D200", null, false)]
    [InlineData(SteelSeriesParser.Aerox3, "D201", 0, false)]
    [InlineData(SteelSeriesParser.Aerox3, "D215", 100, false)]
    [InlineData(SteelSeriesParser.Aerox3, "D216", 22, false)]
    [InlineData(SteelSeriesParser.Aerox3, "00D2E4", 100, true)]
    [InlineData(SteelSeriesParser.Aerox3, "D2E5", null, false)]
    [InlineData(SteelSeriesParser.Aerox3, "9250", null, false)]
    public void ParserFamiliesRespectSourceSpecificBoundsAndActiveBudSelection(SteelSeriesParser parser, string hex, int? level, bool charging)
    {
        var r = SteelSeriesProvider.Parse(parser, Convert.FromHexString(hex)); Assert.Equal((level, charging, level is not null), r);
        Assert.Equal(((int?)null, false, false), SteelSeriesProvider.Parse(parser, []));
        Assert.Equal(((int?)null, false, false), SteelSeriesProvider.Parse(parser, [0xff]));
    }
    [Fact]
    public async Task PickPrefersInterfaceThreeButRivalConfigurationOnInterfaceZeroIsAccepted()
    {
        var a = Info(0x1830, iface: 0); var b = Info(0x1830, iface: 3, path: "b");
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write(Packet(64, 0, 0xaa, 1)), Read([44, 0, 1], timeout: 100), Close()]);
        var p = new SteelSeriesProvider(t, t.Clock); Assert.Equal(b, p.Pick([a, b]));
        Assert.Null(p.Pick([a with { Usage = 2 }]));
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(44, r.Level); Assert.True(r.Charging); Assert.Equal("mouse", r.Kind); t.Complete();
    }
    [Fact]
    public async Task HeadsetWritesOnlyTwoSourceBytesAndSelectsB0AfterForeignReport()
    {
        var a = Info(0x22a1); var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write([0, 0xb0]), Read([1, 0, 99, 2], timeout: 100), Read([0xb0, 3, 0, 3], timeout: 100), Close(), Enum()]);
        var p = new SteelSeriesProvider(t, t.Clock); var r = Assert.Single(await p.PollAsync()); Assert.Equal(0, r.Level); Assert.False(r.Charging);
        Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotClassicPaths()); t.Complete();
    }
    [Fact]
    public async Task HeadsetReturnsFirstForeignReportAtOneSecondButParserRefusesIt()
    {
        var a = Info(0x22a1); var steps = new List<HidReplayStep> { Open(a), Write([0, 0xb0]), Read([1, 0, 99, 2], timeout: 100) };
        for (int i = 1; i < 10; i++) steps.Add(Read(timeout: 100)); steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var r = await new SteelSeriesProvider(t, t.Clock).ReadAsync(a.Path);
        Assert.Equal(new byte[] { 1, 0, 99, 2 }, r); Assert.Equal(1000, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public async Task AeroxUsesD2NotWired92AndGarbageEndsAttemptWhileEmptyUsesAllSixReads()
    {
        var a = Info(0x1858); var steps = new List<HidReplayStep> { Enum(a), Open(a), Write(Packet(64, 0, 0xd2)), Read([0x92, 0x64], timeout: 100), Write(Packet(64, 0, 0xd2)) };
        for (int i = 0; i < 6; i++) steps.Add(Read(timeout: 100));
        steps.Add(Write(Packet(64, 0, 0xd2))); steps.Add(Read([0, 0xd2, 0x95], timeout: 100)); steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var r = Assert.Single(await new SteelSeriesProvider(t, t.Clock).PollAsync());
        Assert.Equal(100, r.Level); Assert.True(r.Charging); t.Complete();
    }
    [Fact]
    public async Task MouseEchoIsTakenImmediatelyEvenWhenItsPayloadWillBeRejected()
    {
        var a = Info(0x1838); var t = new SteelSeriesTestTransport([Enum(a), Open(a), Write(Packet(64, 0, 0xd2)), Read([0xd2, 0xff], timeout: 100), Close()]);
        Assert.Empty(await new SteelSeriesProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RawWriteExceptionAbortsHeadsetButNegativeReturnIsIgnored(bool cached)
    {
        var a = Info(0x22a1); var script = new MockHidTransport([Open(a), Write([0, 0xb0]) with { Failure = new IOException("raw fake error") }, Close()]);
        IHidTransport transport = cached ? new HidEnumerationCache(script, Substitute.For<IHidPresenceSource>()) : script;
        Assert.Null(await new SteelSeriesProvider(transport).ReadAsync(a.Path)); script.AssertComplete();
    }
    [Fact]
    public async Task MouseWriteExceptionRetriesNextSourceAttemptAndReadErrorStopsWithoutAnotherWrite()
    {
        var a = Info(0x1830); var t = new SteelSeriesTestTransport([Open(a), Write(Packet(64, 0, 0xaa, 1)) with { Failure = new IOException() }, Write(Packet(64, 0, 0xaa, 1)), Read(timeout: 100) with { Failure = new IOException() }, Close()]);
        Assert.Null(await new SteelSeriesProvider(t, t.Clock).ReadMouseAsync(a.Path, SteelSeriesParser.Rival3)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task Classic2018SkipsBatteryWhenDisconnectedAndCapsOnlyItsDocumentedOverreport(bool connected)
    {
        var a = Info(0x12ad, iface: 5); var steps = new List<HidReplayStep> { Open(a), Write([6, 0x14]), Read([6, 0x14, connected ? (byte)3 : (byte)2, 0], timeout: 100) };
        if (connected) { steps.Add(Write([6, 0x18])); steps.Add(Read([6, 0x18, 255, 0], timeout: 100)); } steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var result = await new SteelSeriesProvider(t, t.Clock).RunExchangeAsync(a.Path, SteelSeriesClassicExchange.Arctis7_2018);
        Assert.True(result.Answered); Assert.Equal(connected ? 100 : (int?)null, result.Reading.Level); t.Complete();
    }
    [Theory]
    [InlineData(0, 0)] [InlineData(0x64, 0)] [InlineData(0x7f, 50)] [InlineData(0x9a, 100)] [InlineData(255, 100)]
    public async Task ArctisNineUsesDocumentedSaturatingRawScale(int raw, int expected)
    {
        var a = Info(0x12c2, iface: 0); var t = new SteelSeriesTestTransport([Open(a), Write([0, 0x20]), Read([0xaa, 1, 0, (byte)raw, 1], timeout: 100), Close()]);
        var r = await new SteelSeriesProvider(t, t.Clock).RunExchangeAsync(a.Path, SteelSeriesClassicExchange.Arctis9);
        Assert.Equal(((int?)expected, true, true), r.Reading); t.Complete();
    }
    [Theory]
    [InlineData(0, 0)] [InlineData(1, 12)] [InlineData(2, 25)] [InlineData(3, 37)] [InlineData(4, 50)]
    [InlineData(5, 62)] [InlineData(6, 75)] [InlineData(7, 87)] [InlineData(8, 100)] [InlineData(9, null)]
    public async Task NovaProNineStepsAndCoarseUiAreNotMisreadAsPercentage(int raw, int? expected)
    {
        var a = Info(0x12e0, iface: 4); var frame = new byte[16]; frame[6] = (byte)raw; frame[15] = 2;
        var t = new SteelSeriesTestTransport([Open(a), Write([6, 0xb0]), Read(frame, timeout: 100), Close()]);
        var p = new SteelSeriesProvider(t, t.Clock); var rows = await p.PollClassicAsync([a]);
        if (expected is int value) { var r = Assert.Single(rows); Assert.Equal(value, r.Level); Assert.True(r.Charging); Assert.Equal($"about {value}%", r.Approx); Assert.Equal("state.approx", r.UiMessage); Assert.Equal(value, r.UiParams["level"]); }
        else Assert.Empty(rows);
        Assert.Equal(a.Path, p.SnapshotClassicPaths()[0x12e0]); t.Complete();
    }
    [Fact]
    public async Task AcceptedOfflineClassicCollectionIsCachedAndSilentKnownPathDoesNotProbeOtherCollections()
    {
        var a = Info(0x12b3, page: 0xff43); var b = Info(0x12b3, page: 0xff43, path: "b");
        var steps = new List<HidReplayStep> { Open(a), Write([6, 0x12]), Read([6, 0x12, 1, 50], timeout: 100), Close(), Open(a), Write([6, 0x12]) };
        for (int i = 0; i < 10; i++) steps.Add(Read(timeout: 100)); steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesProvider(t, t.Clock);
        Assert.Empty(await p.PollClassicAsync([a, b])); Assert.Equal(a.Path, p.SnapshotClassicPaths()[0x12b3]);
        Assert.Empty(await p.PollClassicAsync([b, a])); Assert.Equal(a.Path, p.SnapshotClassicPaths()[0x12b3]); t.Complete();
    }
    [Fact]
    public async Task ProWirelessZeroReportIdFallbackOnlyWhenNothingAnsweredAndFramingIsNotCached()
    {
        var a = Info(0x1290, iface: 0); var steps = new List<HidReplayStep> { Open(a), Write(Packet(31, 0x41, 0xaa)) };
        for (int i = 0; i < 10; i++) steps.Add(Read(timeout: 100));
        steps.Add(Close()); steps.Add(Open(a)); steps.Add(Write(Packet(32, 0, 0x41, 0xaa))); steps.Add(Read([2], timeout: 100)); steps.Add(Close());
        steps.Add(Open(a)); steps.Add(Write(Packet(31, 0x41, 0xaa))); steps.Add(Read([4], timeout: 100));
        steps.Add(Write(Packet(31, 0x40, 0xaa))); steps.Add(Read([0], timeout: 100)); steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesProvider(t, t.Clock);
        Assert.Empty(await p.PollClassicAsync([a])); var r = Assert.Single(await p.PollClassicAsync([a]));
        Assert.Equal(0, r.Level); Assert.False(r.ChargingKnown); Assert.False(r.Charging); Assert.Equal("about 0%", r.Approx); t.Complete();
    }
    [Fact]
    public async Task ProWirelessAcceptedStatusPreventsFallbackEvenWhenBatteryReadFails()
    {
        var a = Info(0x1290, iface: 0); var t = new SteelSeriesTestTransport([Open(a), Write(Packet(31, 0x41, 0xaa)), Read([4], timeout: 100), Write(Packet(31, 0x40, 0xaa)), Read(timeout: 100) with { Failure = new IOException("gone") }, Close()]);
        var p = new SteelSeriesProvider(t, t.Clock); Assert.Empty(await p.PollClassicAsync([a])); Assert.Equal(a.Path, p.SnapshotClassicPaths()[0x1290]); t.Complete();
    }
    [Fact]
    public async Task CancelAfterClassicCloseRollsBackCacheAndNextPollCanChooseOtherPath()
    {
        var a = Info(0x12b3, page: 0xff43); var b = Info(0x12b3, page: 0xff43, path: "b"); using var cancel = new CancellationTokenSource();
        var t = new SteelSeriesTestTransport([Open(a), Write([6, 0x12]), Read([6, 0x12, 0, 50], timeout: 100), Close(), Open(b, "b"), Write([6, 0x12], id: "b"), Read([6, 0x12, 0, 65], "b", 100), Close("b")]);
        var p = new SteelSeriesProvider(t, t.Clock); t.AfterClose = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollClassicAsync([a, b], cancel.Token)); Assert.Empty(p.SnapshotClassicPaths());
        t.AfterClose = null; Assert.Equal(65, Assert.Single(await p.PollClassicAsync([b, a])).Level); t.Complete();
    }
    [Fact]
    public async Task MainDoesNotOpenEliteOrUnsupportedClassicCollection()
    {
        var t = new SteelSeriesTestTransport([Enum(Info(), Info(0x12b3, page: 0xffc0), Info(0x12e0, iface: 2), Info(0xffff))]);
        Assert.Empty(await new SteelSeriesProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Theory]
    [InlineData(SteelSeriesClassicExchange.Arctis1, 0, 0)]
    [InlineData(SteelSeriesClassicExchange.Arctis1, 100, 100)]
    [InlineData(SteelSeriesClassicExchange.Arctis1, 101, null)]
    [InlineData(SteelSeriesClassicExchange.Arctis7, 0, null)]
    [InlineData(SteelSeriesClassicExchange.Arctis7, 1, 1)]
    [InlineData(SteelSeriesClassicExchange.Arctis7, 100, 100)]
    [InlineData(SteelSeriesClassicExchange.Arctis7, 101, null)]
    public async Task OriginalArctisSevenZeroMeansOffWhileArctisOneAllowsEmptyBattery(SteelSeriesClassicExchange exchange, byte raw, int? expected)
    {
        bool one = exchange == SteelSeriesClassicExchange.Arctis1; var a = Info();
        byte[] response = one ? [6, 0x12, 0, raw] : [6, 0x18, raw, 0];
        var t = new SteelSeriesTestTransport([Open(a), Write(one ? [6, 0x12] : [6, 0x18]), Read(response, timeout: 100), Close()]);
        var r = await new SteelSeriesProvider(t, t.Clock).RunExchangeAsync(a.Path, exchange);
        Assert.True(r.Answered); Assert.Equal((expected, false, expected is not null), r.Reading); t.Complete();
    }
}
