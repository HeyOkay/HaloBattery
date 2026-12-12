using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;

namespace HaloBattery.Tests;

/// <summary>Source/capture literals and independently authored scenarios for the final
/// Wave2 batch. Strict replay forbids extra probes/configuration writes and leaked handles.</summary>
public sealed class LinksRetentionTransportTests
{
    public static IEnumerable<object[]> Profiles => new object[][]
    {
        ["hyperx_alpha_wireless", 0x03f0, 0x098d], ["hyperx_cloud_flight", 0x0951, 0x1723],
        ["hyperx_ngenuity", 0x03f0, 0x0d97], ["jbl_hidv3", 0x0ecb, 0x2125],
        ["jbl_quantum350", 0x0ecb, 0x206b], ["nzxt", 0x1e71, 0x2101],
        ["urx", 0x36b0, 0x3002], ["vaxee", 0x3057, 0x2001]
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task AuthoritativeVidAbsenceAvoidsEveryNativeAndMetadataOperation(string name, int vid, int pid)
    {
        _ = vid; _ = pid;
        var native = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new GenericHidProtocolProvider(name, cache, reportCaps: caps).PollAsync());
        Assert.Empty(native.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
        Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(1, cache.AbsentSkips);
    }

    [Theory]
    [InlineData("hyperx_alpha_wireless", 0x03f0)]
    [InlineData("hyperx_cloud_flight", 0x0951)]
    [InlineData("hyperx_ngenuity", 0x03f0)]
    [InlineData("jbl_hidv3", 0x0ecb)]
    [InlineData("jbl_quantum350", 0x0ecb)]
    [InlineData("nzxt", 0x1e71)]
    [InlineData("urx", 0x36b0)]
    public async Task UnclaimedPidNeverOpensADataOrMetadataHandle(string name, int vid)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vid, 0).Returns([Info(vid, 0xffff, 0xff60, 0x61, 1, "URX Core75 Wireless")]);
        Assert.Empty(await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync());
        Assert.Single(hid.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData("hyperx_alpha_wireless", 0x03f0, 0x098d, 0xff43, 1, 3)]
    [InlineData("hyperx_alpha_wireless", 0x03f0, 0x098d, 0x000c, 1, 3)]
    [InlineData("hyperx_cloud_flight", 0x0951, 0x1723, 0xff53, 1, 3)]
    [InlineData("hyperx_cloud_flight", 0x0951, 0x1723, 0xff00, 0x303, 3)]
    [InlineData("hyperx_ngenuity", 0x03f0, 0x0d97, 0xff01, 1, 2)]
    [InlineData("jbl_hidv3", 0x0ecb, 0x2125, 0xff13, 1, 0)]
    [InlineData("jbl_quantum350", 0x0ecb, 0x206b, 1, 0, 2)]
    [InlineData("jbl_quantum350", 0x0ecb, 0x206b, 1, 1, 3)]
    [InlineData("nzxt", 0x1e71, 0x2101, 0xffca, 2, 1)]
    [InlineData("urx", 0x36b0, 0x3002, 0xff60, 0x61, 2)]
    [InlineData("vaxee", 0x3057, 0x2001, 0xff00, 0, 1)]
    public async Task UnsupportedCollectionDoesNotReceiveAQuery(string name, int vid, int pid, int page, int usage, int iface)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vid, 0).Returns([Info(vid, pid, page, usage, iface, "URX Core75 Wireless")]);
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        Assert.Single(hid.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
    }

    [Fact]
    public async Task AlphaWirelessRequestsLinkThenChargeThenLevelAndSkipsUnsolicitedSelectors()
    {
        var steps = Start(0x03f0, Alpha());
        foreach (var row in new[] { (Selector: (byte)3, Value: (byte)0), (Selector: (byte)12, Value: (byte)1), (Selector: (byte)11, Value: (byte)77) })
        {
            steps.Add(Send(false, AlphaRequest(row.Selector)));
            foreach (byte unsolicited in new byte[] { 0x25, 0x26, 0x23 }) steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, unsolicited, 99)));
            steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, row.Selector, row.Value)));
        }
        steps.Add(Close()); var test = new Replay(steps);
        var status = Assert.Single(await test.Provider("hyperx_alpha_wireless").PollAsync());
        Assert.Equal(77, status.Level); Assert.True(status.Charging); Assert.True(status.Online); test.Complete();
    }

    [Fact]
    public async Task AlphaWirelessDisconnectedLinkSendsNoChargeOrLevelRequest()
    {
        var steps = Start(0x03f0, Alpha()); steps.Add(Send(false, AlphaRequest(3)));
        steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 3, 1))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("hyperx_alpha_wireless").PollAsync());
        Assert.Null(status.Level); Assert.False(status.Online); Assert.False(status.Charging); test.Complete();
    }

    [Fact]
    public async Task AlphaWirelessSilentLinkEndsAfterTwoSecondsWithoutFurtherCommands()
    {
        var steps = Start(0x03f0, Alpha()); steps.Add(Send(false, AlphaRequest(3)));
        steps.AddRange(Enumerable.Range(0, 10).Select(_ => Read(64, 200))); steps.Add(Close());
        var test = new Replay(steps); Assert.False(Assert.Single(await test.Provider("hyperx_alpha_wireless").PollAsync()).Online);
        Assert.Equal(2000, test.Clock.Milliseconds); test.Complete();
    }

    [Fact]
    public async Task AlphaWirelessRefusedLinkWriteIsOmittedAndDoesNotRead()
    {
        var steps = Start(0x03f0, Alpha()); steps.Add(Send(false, AlphaRequest(3)) with { Result = -1 }); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider("hyperx_alpha_wireless").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task AlphaWirelessFailedChargeWriteStillAsksLevel()
    {
        var steps = Start(0x03f0, Alpha()); steps.Add(Send(false, AlphaRequest(3)));
        steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 3, 0)));
        steps.Add(Send(false, AlphaRequest(12)) with { Result = -1 });
        steps.Add(Send(false, AlphaRequest(11))); steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 11, 0))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("hyperx_alpha_wireless").PollAsync());
        Assert.Equal(0, status.Level); Assert.True(status.Online); Assert.False(status.Charging); test.Complete();
    }

    [Fact]
    public async Task AlphaWirelessChargingWithoutLevelStaysOnline()
    {
        var steps = Start(0x03f0, Alpha());
        steps.Add(Send(false, AlphaRequest(3))); steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 3, 0)));
        steps.Add(Send(false, AlphaRequest(12))); steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 12, 1)));
        steps.Add(Send(false, AlphaRequest(11))); steps.AddRange(Enumerable.Range(0, 10).Select(_ => Read(64, 200))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("hyperx_alpha_wireless").PollAsync());
        Assert.Null(status.Level); Assert.True(status.Charging); Assert.True(status.Online); test.Complete();
    }

    [Fact]
    public async Task Quantum610KeepsItsOwnKeyAndLastLevelNextToThe350()
    {
        // 652f8e25: one model table, one last value per product; the 610 is read on any interface-5 collection.
        var q350 = Info(0x0ecb, 0x206b, 1, 0, 3, "JBL Quantum350 Wireless", "q350");
        var q610 = Info(0x0ecb, 0x205c, 0xff13, 1, 5, "JBL Quantum 610 Wireless", "q610");
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0ecb, q350, q610), Open(q350, "a"), Feature(0x68, 2, [0x68, 1], "a"), Feature(0x49, 2, [0x49, 60], "a"), Close("a"),
            Open(q610, "b"), Feature(0x68, 2, [0x68, 1], "b"), Feature(0x49, 2, [0x49, 62], "b"), Close("b"),
            Enumerate(0x0ecb, q350, q610), Open(q350, "c"), Feature(0x68, 2, [0x68, 1], "c"), Feature(0x49, 2, [0x49, 55], "c"), Close("c"),
            Open(q610, "d"), Feature(0x68, 2, [0x68, 0], "d"), Close("d")
        };
        var test = new Replay(steps); var provider = test.Provider("jbl_quantum350");
        Assert.Equal(new[] { ("jbl:206b", (int?)60, true), ("jbl:205c", (int?)62, true) }, (await provider.PollAsync()).Select(status => (status.Key, status.Level, status.Online)));
        var second = await provider.PollAsync();
        Assert.Equal(new[] { ("jbl:206b", (int?)55, true), ("jbl:205c", (int?)62, false) }, second.Select(status => (status.Key, status.Level, status.Online)));
        Assert.Equal("JBL Quantum 610 Wireless", second[1].Name); Assert.False(second[1].ChargingKnown); test.Complete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(255)]
    public async Task Quantum350AnyValidLinkOtherThanOneSkipsBatteryAndDoesNotRetry(int link)
    {
        var steps = Start(0x0ecb, Quantum()); steps.Add(Feature(0x68, 2, [(byte)0x68, (byte)link])); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("jbl_quantum350").PollAsync());
        Assert.False(status.Online); Assert.Null(status.Level); Assert.False(status.ChargingKnown); test.Complete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task Quantum350InvalidLinkRetriesLinkBeforeAnyBatteryAndAcceptsBoundary(int level)
    {
        var steps = Start(0x0ecb, Quantum());
        steps.Add(Feature(0x68, 2, [0x49, 1])); steps.Add(Feature(0x68, 2, [0x68, 1]));
        steps.Add(Feature(0x49, 2, [0x49, (byte)level])); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("jbl_quantum350").PollAsync());
        Assert.Equal(level, status.Level); Assert.True(status.Online); Assert.False(status.ChargingKnown); test.Complete();
    }

    [Fact]
    public async Task Quantum350InvalidBatteryRetriesWholeLinkBatteryPair()
    {
        var steps = Start(0x0ecb, Quantum());
        steps.Add(Feature(0x68, 2, [0x68, 1])); steps.Add(Feature(0x49, 2, [0x49, 101]));
        steps.Add(Feature(0x68, 2, [0x68, 1])); steps.Add(Feature(0x49, 2, [0x49, 55])); steps.Add(Close());
        var test = new Replay(steps); Assert.Equal(55, Assert.Single(await test.Provider("jbl_quantum350").PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task Quantum350ReadExceptionRetriesAndClosedHandleRetainsOldLevelOfflineIndefinitely()
    {
        var steps = Start(0x0ecb, Quantum()); steps.Add(Feature(0x68, 2, [0x68, 1])); steps.Add(Feature(0x49, 2, [0x49, 60])); steps.Add(Close());
        steps.AddRange(Start(0x0ecb, Quantum())); steps.Add(Feature(0x68, 2, []) with { Failure = new IOException("gone") });
        steps.Add(Feature(0x68, 2, [0x68, 0])); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider("jbl_quantum350"); await provider.PollAsync(); test.Clock.Milliseconds += 900_000;
        var asleep = Assert.Single(await provider.PollAsync()); Assert.Equal(60, asleep.Level); Assert.False(asleep.Online); test.Complete();
    }

    [Theory]
    [InlineData(15, 3648, 5, false)]
    [InlineData(20, 3800, 55, false)]
    [InlineData(15, 3975, 100, false)]
    [InlineData(20, 0x100b, 100, false)]
    [InlineData(15, 0x100c, null, true)]
    public async Task FlightUsesBigEndianVoltageCurveAndChargingThresholdWithoutFabricatedLevel(int length, int mv, int? level, bool charging)
    {
        var info = Info(0x0951, 0x1723, 0xff90, 0x303, 3); var reply = new byte[length]; reply[3] = (byte)(mv >> 8); reply[4] = (byte)mv;
        var steps = Start(0x0951, info); steps.Add(Send(false, Packet(20, 0x21, 0xff, 5))); steps.Add(Read(20, 2000, reply)); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("hyperx_cloud_flight").PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.True(status.Online);
        Assert.Equal(charging ? "charging (level unavailable)" : "", status.Approx); test.Complete();
    }

    [Fact]
    public async Task NgenuityMissingLinkStillAsksBatteryWithTenMillisecondPacing()
    {
        var steps = Start(0x03f0, Ngenuity()); steps.Add(Send(false, Packet(64, 0x52, 1)));
        steps.AddRange(Enumerable.Range(0, 8).Select(_ => Read(64, 50)));
        steps.Add(Send(false, Packet(64, 0x50, 2))); steps.Add(Read(64, 50, Packet(64, 0x51, 2, 0, 2))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("hyperx_ngenuity").PollAsync());
        Assert.Equal(0, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown);
        Assert.Equal(new[] { 10d, 10d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task NgenuityExplicitFalseLinkSkipsBatteryAndRemovedPidClearsItsCache()
    {
        var info = Ngenuity(); var steps = Start(0x03f0, info); AddNgenuitySuccess(steps, 62, 3); steps.Add(Close());
        steps.Add(Enumerate(0x03f0)); steps.AddRange(Start(0x03f0, info));
        steps.Add(Send(false, Packet(64, 0x52, 1))); steps.Add(Read(64, 50, Packet(64, 0x53, 1, 0))); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider("hyperx_ngenuity");
        var first = Assert.Single(await provider.PollAsync()); Assert.False(first.ChargingKnown);
        Assert.Empty(await provider.PollAsync()); Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task NgenuityInterfaceTwoOutranksUsageOneAndAReadErrorAbortsRemainingChain()
    {
        var normal = Ngenuity() with { InterfaceNumber = 1, Path = Encoding.ASCII.GetBytes("usage-one") };
        var preferred = Ngenuity() with { Usage = 2, Path = Encoding.ASCII.GetBytes("interface-two") };
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, normal, preferred), Open(preferred), Send(false, Packet(64, 0x52, 1)), Read(64, 50) with { Failure = new IOException("removed") }, Close() };
        var test = new Replay(steps); Assert.Empty(await test.Provider("hyperx_ngenuity").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task NgenuityFreshOfflineCachePreservesChargingKnowledgeAndExpires()
    {
        var info = Ngenuity(); var steps = Start(0x03f0, info); AddNgenuitySuccess(steps, 70, 0xff); steps.Add(Close());
        for (int i = 0; i < 2; i++) { steps.AddRange(Start(0x03f0, info)); steps.Add(Send(false, Packet(64, 0x52, 1))); steps.Add(Read(64, 50, Packet(64, 0x53, 1, 0))); steps.Add(Close()); }
        var test = new Replay(steps); var provider = test.Provider("hyperx_ngenuity"); await provider.PollAsync();
        long saved = test.Clock.Milliseconds; test.Clock.Milliseconds = saved + 299_000;
        var asleep = Assert.Single(await provider.PollAsync()); Assert.Equal(70, asleep.Level); Assert.False(asleep.Online); Assert.False(asleep.ChargingKnown); Assert.True(asleep.WakeOnInput);
        test.Clock.Milliseconds = saved + 300_000; Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData("URX Core75 Wireless")]
    [InlineData(" urx core75 wireless ")]
    [InlineData("\tURX  Core75\tWireless\r\n")]
    public async Task UrxOnlyNormalizedExactCore75NameAuthorizesCapturedVIAGet(string product)
    {
        var steps = Start(0x36b0, Urx(product)); steps.Add(Send(false, Packet(33, 0, 8, 0, 7))); steps.Add(Read(33, 250, Packet(32, 8, 0, 7, 76))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("urx").PollAsync());
        Assert.Equal("urx:3002", status.Key); Assert.Equal(76, status.Level); Assert.False(status.ChargingKnown); test.Complete();
    }

    [Theory]
    [InlineData("EVO75 2.4G")]
    [InlineData("URX")]
    [InlineData("Core75")]
    [InlineData("URX Core65 Wireless")]
    [InlineData("Other Core75")]
    [InlineData("URX Core75 Wireless SE")]
    [InlineData("")]
    public async Task UrxSharedIdentityDoesNotAuthorizeUnknownOrPartialProduct(string product)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate(0x36b0, 0).Returns([Urx(product)]);
        Assert.Empty(await new GenericHidProtocolProvider("urx", hid, reportCaps: caps).PollAsync());
        Assert.Single(hid.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(32)]
    [InlineData(34)]
    public async Task UrxIncompleteCanonicalWriteDoesNotReadOrPublish(int count)
    {
        var steps = Start(0x36b0, Urx()); steps.Add(Send(false, Packet(33, 0, 8, 0, 7)) with { Result = count }); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("urx").PollAsync()); Assert.Null(status.Level); Assert.False(status.Online); test.Complete();
    }

    [Theory]
    [InlineData(32, 33)]
    [InlineData(33, 32)]
    [InlineData(32769, 33)]
    [InlineData(33, 32769)]
    public async Task UrxKnownCapsTooSmallOrTooLargeCannotAuthorizeADataOpen(int input, int output)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate(0x36b0, 0).Returns([Urx()]); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(input, output, 0));
        _ = await new GenericHidProtocolProvider("urx", hid, reportCaps: caps).PollAsync(); Assert.Single(hid.ReceivedCalls());
    }

    [Fact]
    public async Task UrxPaddedOutputRequiresFullCapsCountAndUsesCapsInputLength()
    {
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(65, 65, 0));
        var steps = Start(0x36b0, Urx()); steps.Add(Send(false, Packet(33, 0, 8, 0, 7)) with { Result = 65 }); steps.Add(Read(65, 250, Packet(65, 0, 8, 0, 7, 100))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("urx", caps).PollAsync()); Assert.Equal(100, status.Level); test.Complete();
    }

    [Fact]
    public async Task UrxPartialPaddedWriteNeverReads()
    {
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(65, 65, 0));
        var steps = Start(0x36b0, Urx()); steps.Add(Send(false, Packet(33, 0, 8, 0, 7)) with { Result = 33 }); steps.Add(Close());
        var test = new Replay(steps); Assert.Null(Assert.Single(await test.Provider("urx", caps).PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task JblHidV3UsesFeatureCapsAndLastValidNonchargingReplyInsteadOfFirst()
    {
        var a = Info(0x0ecb, 0x2125, 0xff12, 1, path: "a"); var b = a with { Path = Encoding.ASCII.GetBytes("b") };
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(64, 0, 64));
        var steps = new List<HidReplayStep> { Enumerate(0x0ecb, a, b) };
        foreach (var row in new[] { (a, "a", (byte)31), (b, "b", (byte)64) }) { steps.Add(Open(row.Item1, row.Item2)); steps.Add(Send(true, JblRequest(64), row.Item2)); steps.Add(Read(64, 250, JblReply(row.Item3), row.Item2)); steps.Add(Close(row.Item2)); }
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("jbl_hidv3", caps).PollAsync());
        Assert.Equal(64, status.Level); Assert.Equal("jbl", status.Source); test.Complete();
    }

    [Fact]
    public async Task JblHidV3UnknownFeatureCapsStillQueryWithTheRequestLength()
    {
        // jbl_hidv3.py (#687): length_at_least(d, "feature_report_byte_length", len(REQUEST)) lets an
        // unknown length through, and report_length(...) or len(REQUEST) sends the 11-byte request.
        var a = Info(0x0ecb, 0x2125, 0xff12, 1, path: "a");
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns((HidReportLengths?)null);
        var steps = new List<HidReplayStep> { Enumerate(0x0ecb, a), Open(a, "a"), Send(true, JblRequest(11), "a"), Read(64, 250, JblReply(64), "a"), Close("a") };
        var test = new Replay(steps); Assert.Equal(64, Assert.Single(await test.Provider("jbl_hidv3", caps).PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task JblHidV3KnownShortFeatureCapsCannotOpenDataHandle()
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(64, 0, 10));
        hid.Enumerate(0x0ecb, 0).Returns([Info(0x0ecb, 0x2125, 0xff12, 1)]);
        Assert.Empty(await new GenericHidProtocolProvider("jbl_hidv3", hid, reportCaps: caps).PollAsync()); Assert.Single(hid.ReceivedCalls());
    }

    [Fact]
    public async Task VaxeeCableFirstChargingWinsWithoutProbingDongleAndDuplicatePathIsOneCandidate()
    {
        var dongle = Vaxee(0x2001, "VXD02 4K Dongle", "dongle"); var cable = Vaxee(0x1008, " XE-S ", "cable");
        var steps = new List<HidReplayStep> { Enumerate(0x3057, dongle, cable, cable), Open(cable) }; AddVaxeePair(steps, 15, 7); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("vaxee").PollAsync());
        Assert.Equal("vaxee", status.Key); Assert.Equal("VAXEE XE-S", status.Name); Assert.Equal(75, status.Level); Assert.True(status.Charging);
        Assert.Equal(new[] { 100d, 100d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task VaxeeBatteryOutOfRangeStillAsksChargingThenRetriesWholePair()
    {
        var steps = Start(0x3057, Vaxee()); AddVaxeePair(steps, 21, 0); AddVaxeePair(steps, 20, 1); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider("vaxee").PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging); Assert.Equal(new[] { 100d, 100d, 300d, 100d, 100d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task VaxeeEachScalarTries64Then65WithoutResendingThatCommand()
    {
        var steps = Start(0x3057, Vaxee());
        foreach (var row in new[] { (Cmd: (byte)11, Value: (byte)0), (Cmd: (byte)16, Value: (byte)0) })
        {
            steps.Add(Send(true, VaxeeRequest(row.Cmd))); steps.Add(Feature(14, 64, [])); steps.Add(Feature(14, 65, Packet(65, 14, 0xa5, row.Cmd, 1, 1, row.Value)));
        }
        steps.Add(Close()); var test = new Replay(steps); Assert.Equal(0, Assert.Single(await test.Provider("vaxee").PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task VaxeeFreshCacheIsOfflineAndReceiverRemovalForgetsOldMouse()
    {
        var info = Vaxee(); var steps = Start(0x3057, info); AddVaxeePair(steps, 17, 1); steps.Add(Close());
        steps.AddRange(Start(0x3057, info)); AddSilentVaxee(steps); steps.Add(Close());
        steps.Add(Enumerate(0x3057)); steps.AddRange(Start(0x3057, info)); AddSilentVaxee(steps); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider("vaxee"); await provider.PollAsync();
        test.Clock.Milliseconds += 299_000; var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal(85, kept.Level); Assert.True(kept.Charging); Assert.False(kept.Online);
        Assert.Empty(await provider.PollAsync()); Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task NzxtBothIdsAreQueriedAndOfflineCacheIsLastSuccessfulPidNotSelectedFirstCharging()
    {
        var receiver = Nzxt(0x2101, "receiver"); var cable = Nzxt(0x2129, "cable");
        var steps = new List<HidReplayStep> { Enumerate(0x1e71, cable, receiver) };
        AddNzxt(steps, receiver, "receiver", Telemetry(55, true)); AddNzxt(steps, cable, "cable", Telemetry(84, false));
        steps.Add(Enumerate(0x1e71)); steps.Add(Enumerate(0x1e71));
        var test = new Replay(steps); var provider = test.Provider("nzxt");
        // Two 1 ms drains + two 1 ms immediate replies finish at an exactly representable Unix second.
        // Starting at zero would save 1000.004; 1300.004 - 1000.004 rounds below 300 in Python and C#.
        test.Clock.Milliseconds = 996;
        var live = Assert.Single(await provider.PollAsync()); Assert.Equal(55, live.Level); Assert.True(live.Charging);
        Assert.Equal(1000, test.Clock.Milliseconds);
        test.Clock.Milliseconds = 300_999; // 299.999 s after the last successful PID
        var asleep = Assert.Single(await provider.PollAsync()); Assert.Equal(84, asleep.Level); Assert.False(asleep.Charging); Assert.False(asleep.Online);
        test.Clock.Milliseconds = 301_000; // Exact 300 s age; the source condition is strictly less than 300
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task NzxtLimitsToTwoDeduplicatedCandidatesThenRemembersSuccessfulPath()
    {
        var a = Nzxt(0x2101, "a"); var b = Nzxt(0x2101, "b"); var c = Nzxt(0x2101, "c");
        var steps = new List<HidReplayStep> { Enumerate(0x1e71, a, a, b, c) };
        AddNzxt(steps, a, "a", null); AddNzxt(steps, b, "b", Telemetry(31, false));
        steps.Add(Enumerate(0x1e71, a, b, c)); AddNzxt(steps, b, "chosen", Telemetry(55, false));
        var test = new Replay(steps); var provider = test.Provider("nzxt");
        Assert.Equal(31, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task NzxtThreeDrainReadsPrecedeOneCapturedQueryAckSkipsDelayAndJunkCosts20ms()
    {
        var steps = Start(0x1e71, Nzxt());
        steps.AddRange(Enumerable.Range(0, 3).Select(_ => Read(64, 1, Telemetry(99, true))));
        steps.Add(Send(false, Packet(64, 0x4e, 2, 0x81, 0, 0xb0)));
        steps.Add(Read(64, 150, Packet(64, 0x4e, 0xe5))); steps.Add(Read(64, 150, Packet(64, 0x4e, 2, 0x90)));
        steps.Add(Read(64, 150, Telemetry(77, false))); steps.Add(Close());
        var test = new Replay(steps); Assert.Equal(77, Assert.Single(await test.Provider("nzxt").PollAsync()).Level);
        Assert.Equal(new[] { 20d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task CancelledQuantumBatteryReplyClosesAndCannotPopulateOfflineCache()
    {
        var steps = Start(0x0ecb, Quantum()); steps.Add(Feature(0x68, 2, [0x68, 1])); steps.Add(Feature(0x49, 2, [0x49, 88])); steps.Add(Close());
        steps.AddRange(Start(0x0ecb, Quantum())); steps.Add(Feature(0x68, 2, [0x68, 0])); steps.Add(Close());
        using var cancel = new CancellationTokenSource(); var test = new Replay(steps); int reads = 0;
        test.AfterRead = () => { if (++reads == 2) cancel.Cancel(); }; var provider = test.Provider("jbl_quantum350");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Null(Assert.Single(await provider.PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task CancelledAlphaLinkReadClosesBeforeIssuingLaterCommands()
    {
        var steps = Start(0x03f0, Alpha()); steps.Add(Send(false, AlphaRequest(3))); steps.Add(Read(64, 200, Packet(31, 0x21, 0xbb, 3, 0))); steps.Add(Close());
        using var cancel = new CancellationTokenSource(); var test = new Replay(steps) { AfterRead = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Provider("hyperx_alpha_wireless").PollAsync(cancel.Token)); test.Complete();
    }

    [Fact]
    public async Task UrxRejectedEvoCannotReuseCacheButOriginalCore75SilenceCan()
    {
        var info = Urx(); var steps = Start(0x36b0, info);
        steps.Add(Send(false, Packet(33, 0, 8, 0, 7))); steps.Add(Read(33, 250, Packet(32, 8, 0, 7, 76))); steps.Add(Close());
        steps.Add(Enumerate(0x36b0, Urx("EVO75 2.4G")));
        steps.AddRange(Start(0x36b0, info)); steps.Add(Send(false, Packet(33, 0, 8, 0, 7)));
        steps.AddRange(Enumerable.Range(0, 6).Select(_ => Read(33, 250))); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider("urx"); await provider.PollAsync();
        Assert.Empty(await provider.PollAsync()); var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(76, asleep.Level); Assert.False(asleep.Online); Assert.False(asleep.ChargingKnown); test.Complete();
    }

    [Theory]
    [InlineData(0x1234, 0x3002, 0xff60, 0x61, 1, "URX Core75 Wireless")]
    [InlineData(0x36b0, 0x3130, 0xff60, 0x61, 1, "URX Core75 Wireless")]
    [InlineData(0x36b0, 0x3002, 0xff00, 0x61, 1, "URX Core75 Wireless")]
    [InlineData(0x36b0, 0x3002, 0xff60, 0x60, 1, "URX Core75 Wireless")]
    [InlineData(0x36b0, 0x3002, 0xff60, 0x61, 2, "URX Core75 Wireless")]
    [InlineData(0x36b0, 0x3002, 0xff60, 0x61, 1, "EVO75 2.4G")]
    [InlineData(0x36b0, 0x3002, 0xff60, 0x61, 1, "URX Core75 Wireless SE")]
    public async Task UrxDirectQueryCannotBypassFullTargetSafetyGate(int vid, int pid, int page, int usage, int iface, string product)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        var provider = new GenericHidProtocolProvider("urx", hid, reportCaps: caps);
        Assert.Null(await provider.QueryAsync(Info(vid, pid, page, usage, iface, product)));
        Assert.Empty(hid.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
    }

    [Fact]
    public async Task UrxDirectQueryOfCapturedTargetUsesOnlyOneAuthorizedRequestWithoutEnumeration()
    {
        var steps = new List<HidReplayStep> { Open(Urx()), Send(false, Packet(33, 0, 8, 0, 7)), Read(33, 250, Packet(32, 8, 0, 7, 0)), Close() };
        var test = new Replay(steps); var parsed = await test.Provider("urx").QueryAsync(Urx());
        Assert.Equal(0, parsed?.Level); Assert.False(parsed?.ChargingKnown); test.Complete();
    }

    [Fact]
    public async Task VaxeeExpiryClearsCacheSoWallClockMovingBackCannotResurrectOldMouse()
    {
        var info = Vaxee(); var steps = Start(0x3057, info); AddVaxeePair(steps, 17, 0); steps.Add(Close());
        for (int i = 0; i < 2; i++) { steps.AddRange(Start(0x3057, info)); AddSilentVaxee(steps); steps.Add(Close()); }
        var test = new Replay(steps); var provider = test.Provider("vaxee"); await provider.PollAsync();
        long saved = test.Clock.Milliseconds; test.Clock.Milliseconds = saved + 299_300;
        Assert.Empty(await provider.PollAsync()); // four100ms querysettles +300ms retry => exact300s age
        test.Clock.Milliseconds = saved + 1000; Assert.Empty(await provider.PollAsync()); test.Complete();
    }
    private static HidDeviceInfo Info(int vid, int pid, int page, int usage, int iface = 0, string product = "fixture", string path = "fixture") => new(Encoding.ASCII.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    private static HidDeviceInfo Alpha() => Info(0x03f0, 0x098d, 0xff43, 0x202, 3);
    private static HidDeviceInfo Quantum() => Info(0x0ecb, 0x206b, 1, 0, 3);
    private static HidDeviceInfo Ngenuity() => Info(0x03f0, 0x0d97, 0xff00, 1, 2);
    private static HidDeviceInfo Urx(string product = "URX Core75 Wireless") => Info(0x36b0, 0x3002, 0xff60, 0x61, 1, product);
    private static HidDeviceInfo Vaxee(int pid = 0x2001, string product = "VXD02 4K Dongle", string path = "fixture") => Info(0x3057, pid, 0xff05, 0, 1, product, path);
    private static HidDeviceInfo Nzxt(int pid = 0x2101, string path = "fixture") => Info(0x1e71, pid, 0xffca, 1, 1, path: path);
    private static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    private static byte[] AlphaRequest(byte selector) => Packet(31, 0x21, 0xbb, selector);
    private static byte[] VaxeeRequest(byte command) => Packet(64, 14, 0xa5, command, 1, 1);
    private static byte[] JblRequest(int length) => Packet(length, 0x88, 0, 0xdd, 1, 0, 1, 0, 2, 0, 13, 0);
    private static byte[] JblReply(byte level) => Packet(64, 0x86, 0, 0xdd, 1, 0, 1, 0, 0, 0, 0, 0, 13, 0, 1, 0, level);
    private static byte[] Telemetry(byte level, bool charging) { var result = Packet(64, 0x4e, 2, 0x97); result[8] = 0x0f; result[9] = 0xfd; result[17] = level; result[22] = charging ? (byte)1 : (byte)0; return result; }
    private static void AddNgenuitySuccess(List<HidReplayStep> steps, byte level, byte charging) { steps.Add(Send(false, Packet(64, 0x52, 1))); steps.Add(Read(64, 50, Packet(64, 0x53, 1, 1))); steps.Add(Send(false, Packet(64, 0x50, 2))); steps.Add(Read(64, 50, Packet(64, 0x51, 2, level, charging))); }
    private static void AddVaxeePair(List<HidReplayStep> steps, byte level, byte charging) { steps.Add(Send(true, VaxeeRequest(11))); steps.Add(Feature(14, 64, Packet(64, 14, 0xa5, 11, 1, 1, level))); steps.Add(Send(true, VaxeeRequest(16))); steps.Add(Feature(14, 64, Packet(64, 14, 0xa5, 16, 1, 1, charging))); }
    private static void AddSilentVaxee(List<HidReplayStep> steps) { for (int i = 0; i < 2; i++) foreach (byte cmd in new byte[] { 11, 16 }) { steps.Add(Send(true, VaxeeRequest(cmd))); steps.Add(Feature(14, 64, [])); steps.Add(Feature(14, 65, [])); } }
    private static void AddNzxt(List<HidReplayStep> steps, HidDeviceInfo info, string id, byte[]? response)
    {
        steps.Add(Open(info, id)); steps.Add(Read(64, 1, id: id)); steps.Add(Send(false, Packet(64, 0x4e, 2, 0x81, 0, 0xb0), id));
        if (response is not null) steps.Add(Read(64, 150, response, id)); else steps.AddRange(Enumerable.Range(0, 10).Select(_ => Read(64, 150, id: id)));
        steps.Add(Close(id));
    }
    private static List<HidReplayStep> Start(ushort vid, HidDeviceInfo info) => [Enumerate(vid, info), Open(info)];
    private static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    private static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { Request = info.Path, DeviceId = id };
    private static HidReplayStep Send(bool feature, byte[] request, string id = "device") => new(feature ? HidReplayOperation.SendFeatureReport : HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    private static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    private static HidReplayStep Feature(byte reportId, int length, byte[] response, string id = "device") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, ReportId = reportId, Length = length, Response = response };
    private static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };

    private sealed class TestClock : IClock
    {
        public long Milliseconds { get; set; }
        public List<double> Delays { get; } = [];
        public double UnixSeconds => 1000 + Milliseconds / 1000d;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds; return ValueTask.CompletedTask; }
    }
    private sealed class Replay(IEnumerable<HidReplayStep> steps) : IHidTransport
    {
        private readonly MockHidTransport inner = new(steps);
        public TestClock Clock { get; } = new(); public Action? AfterRead { get; set; }
        public GenericHidProtocolProvider Provider(string name, IGenericHidReportCaps? caps = null) => new(name, this, Clock, caps, () => Clock.UnixSeconds);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new TimedDevice(inner.OpenPath(path), this);
        public void Complete() => inner.AssertComplete();
        private sealed class TimedDevice(IHidDevice device, Replay replay) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => device.Write(report);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) { var result = device.GetFeatureReport(reportId, length); replay.AfterRead?.Invoke(); return result; }
            public byte[] Read(int length, int timeoutMilliseconds) { var result = device.Read(length, timeoutMilliseconds); replay.Clock.Milliseconds += result.Length == 0 ? timeoutMilliseconds : 1; replay.AfterRead?.Invoke(); return result; }
            public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
            public HidReportLengths? GetReportLengths() => device.GetReportLengths();
            public void Dispose() => device.Dispose();
        }
    }
}




