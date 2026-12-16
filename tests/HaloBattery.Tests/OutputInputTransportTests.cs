using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;

namespace HaloBattery.Tests;

/// <summary>Independent source-derived I/O contracts. Requests and budgets below are
/// literal Python/capture facts, never produced from the JSON under test.</summary>
public sealed class OutputInputTransportTests
{
    public static IEnumerable<object[]> Profiles => new object[][]
    {
        ["alienware", 0x413c, 0x211d], ["astro", 0x046d, 0x0b1c],
        ["attackshark_r5", 0x373e, 0x0047], ["aula", 0x0c45, 0xfefc],
        ["coolermaster", 0x2516, 0x01b7], ["gs3075t", 0x0c45, 0xfefe],
        ["hyperx_alpha2", 0x03f0, 0x08be], ["logitech_g325", 0x046d, 0x0b21]
    };

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task AuthoritativeAbsentVidDoesNotEvenEnumerateHidApiOrReadCaps(string name, int vid, int pid)
    {
        _ = vid; _ = pid;
        var native = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new GenericHidProtocolProvider(name, cache, reportCaps: caps).PollAsync());
        Assert.Empty(native.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
        Assert.Equal(0, cache.NativeEnumerations);
        Assert.Equal(1, cache.AbsentSkips);
    }

    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task ForeignPidWithAConvincingProductNeverOpensAnyHandle(string name, int vid, int pid)
    {
        _ = pid;
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vid, 0).Returns([Info(vid, 0xffff, 0xff00, 1, product: "GS3075T Attack Shark R5 Ultra")]);
        Assert.Empty(await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync());
        Assert.Single(hid.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData("alienware", 0x413c, 0x211d, 0xff00, 1, 0, "Alienware")]
    [InlineData("alienware", 0x413c, 0x211d, 0xff00, 2, 1, "Alienware")]
    [InlineData("alienware", 0x413c, 0x211d, 0xff01, 1, 1, "Alienware")]
    [InlineData("astro", 0x046d, 0x0b1c, 0xff32, 1, 8, "Astro")]
    [InlineData("aula", 0x0c45, 0xfefc, 0xff80, 2, 0, "AULA")]
    [InlineData("coolermaster", 0x2516, 0x01b7, 0xff0a, 1, 2, "MM712")]
    [InlineData("coolermaster", 0x2516, 0x01b7, 0xff00, 1, 3, "MM712")]
    [InlineData("gs3075t", 0x0c45, 0xfefe, 0xff60, 0x61, 3, "ATTACKSHARK X66")]
    [InlineData("gs3075t", 0x0c45, 0xfefe, 0xff60, 0x61, 3, "")]
    [InlineData("gs3075t", 0x0c45, 0xfefe, 0xff60, 1, 3, "GS3075T")]
    // #726: the WEIKAV group asks only FF60:0061 of a 0C45:FEF9 receiver named NUT75.
    [InlineData("gs3075t", 0x0c45, 0xfef9, 0xff70, 0x71, 4, "NUT75 2.4G")]
    [InlineData("gs3075t", 0x0c45, 0xfef9, 0xff60, 0x61, 3, "OTHER 2.4G")]
    [InlineData("gs3075t", 0x0c45, 0xfef9, 0xff60, 0x61, 3, "MOX65 2.4G")]
    [InlineData("gs3075t", 0x0c45, 0xfefe, 0xff60, 0x61, 3, "NUT75 2.4G")]
    [InlineData("hyperx_alpha2", 0x03f0, 0x08be, 0xff13, 1, 0, "Wireless Controller")]
    [InlineData("hyperx_alpha2", 0x03f0, 0x0abe, 0xff13, 0xff00, 2, "Wireless Chat")]
    [InlineData("logitech_g325", 0x046d, 0x0b21, 0xffa0, 2, 3, "G325")]
    public async Task UnauthorizedCollectionOrSharedProductGetsNoCommand(string name, int vid, int pid, int page, int usage, int iface, string product)
    {
        var hid = Substitute.For<IHidTransport>();
        var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate((ushort)vid, 0).Returns([Info(vid, pid, page, usage, iface, product)]);
        _ = await new GenericHidProtocolProvider(name, hid, reportCaps: caps).PollAsync();
        Assert.Single(hid.ReceivedCalls());
        Assert.Empty(caps.ReceivedCalls());
    }

    [Fact]
    public async Task AlienwareUsesFeatureIdZeroThenExactlySixInputReadsAndCloses()
    {
        // providers/alienware.py: make_request, _ask; no output/configuration write.
        var info = Alienware();
        var script = Start(0x413c, info);
        script.Add(Send(true, Packet(65, 0x00, 0x0e, 0xa1)));
        script.AddRange(Enumerable.Range(0, 6).Select(_ => Read(65, 250)));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("alienware").PollAsync());
        Assert.Null(status.Level); Assert.False(status.Online);
        test.Complete();
    }

    [Fact]
    public async Task AlienwareRefusedFeatureWriteDoesNotReadAndAlwaysCloses()
    {
        var script = Start(0x413c, Alienware());
        script.Add(Send(true, Packet(65, 0x00, 0x0e, 0xa1)) with { Result = -1 });
        script.Add(Close());
        var test = new Replay(script);
        Assert.Null(Assert.Single(await test.Provider("alienware").PollAsync()).Level);
        test.Complete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public async Task AstroWritesCapturedCommandOnceSkipsOtherCommandsAndKeepsRealBoundary(int level)
    {
        var script = Start(0x046d, Astro());
        script.Add(Send(false, Packet(64, 2, 0x0c, 3, 0, 6, 0x0c)));
        script.Add(Read(64, 300, Packet(64, 2, 0x0c, 6, 0, 7, 0x0c, 99)));
        // Deliberately non-echoed handle and nonzero dock: Python checks neither handle nor length field.
        script.Add(Read(64, 300, Packet(64, 2, 0x0c, 6, 0, 6, 0xff, (byte)level, 99, 2)));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("astro").PollAsync());
        Assert.Equal(level, status.Level); Assert.True(status.Charging); Assert.True(status.Online);
        test.Complete();
    }

    [Fact]
    public async Task AstroFirstMatchingCommandWithBadHeaderEndsExchangeWithoutReadingLaterBattery()
    {
        // _query returns on byte4==cmd, before parse_battery validates header.
        var script = Start(0x046d, Astro());
        script.Add(Send(false, Packet(64, 2, 0x0c, 3, 0, 6, 0x0c)));
        script.Add(Read(64, 300, Packet(64, 0x99, 0x0c, 6, 0, 6, 0x0c, 75, 75, 1)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("astro").PollAsync());
        test.Complete();
    }

    [Fact]
    public async Task AstroSilenceIsEightReadsAndNoResend()
    {
        var script = Start(0x046d, Astro());
        script.Add(Send(false, Packet(64, 2, 0x0c, 3, 0, 6, 0x0c)));
        script.AddRange(Enumerable.Range(0, 8).Select(_ => Read(64, 300)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("astro").PollAsync());
        test.Complete();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(100, true)]
    public async Task Alpha2DrainsBeforeWritingRejectsConstant61FrameAndAcceptsBoundary(int level, bool charging)
    {
        var script = Start(0x03f0, Alpha2());
        script.Add(Read(64, 5, Packet(64, 0x51, 2, 42, 0, 0x1a, 0, 0x80))); // stale valid battery is discarded
        script.Add(Read(64, 5));
        script.Add(Send(false, Packet(64, 0x50, 2)));
        script.Add(Read(64, 150, Packet(64, 0x61, 2, 90, 0, 1, 0x14, 0)));
        script.Add(Read(64, 150, Packet(64, 0xff, 1)));
        script.Add(Read(64, 150, Packet(64, 0x51, 2, (byte)level, 0, 0x1a, 0, charging ? (byte)0x86 : (byte)0x06)));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("hyperx_alpha2").PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging);
        test.Complete();
    }

    [Fact]
    public async Task Alpha2ContinuousVendorFloodCannotPreventWriteAfterExactly64DrainReads()
    {
        // Source test_hyperx_alpha2.py: 100 keepalives then reply; only first64 are drained.
        var script = Start(0x03f0, Alpha2());
        var noise = Packet(64, 0xff, 1);
        script.AddRange(Enumerable.Range(0, 64).Select(_ => Read(64, 5, noise)));
        script.Add(Send(false, Packet(64, 0x50, 2)));
        script.AddRange(Enumerable.Range(0, 36).Select(_ => Read(64, 150, noise)));
        script.Add(Read(64, 150, Packet(64, 0x51, 2, 51, 0, 0x1a, 0, 0)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Equal(51, Assert.Single(await test.Provider("hyperx_alpha2").PollAsync()).Level);
        test.Complete();
    }

    [Fact]
    public async Task Alpha2NoReplyStopsAt1500msAfterWriteWithoutResending()
    {
        var script = Start(0x03f0, Alpha2());
        script.Add(Read(64, 5));
        script.Add(Send(false, Packet(64, 0x50, 2)));
        script.AddRange(Enumerable.Range(0, 10).Select(_ => Read(64, 150)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("hyperx_alpha2").PollAsync());
        Assert.Equal(1505, test.Clock.Milliseconds);
        test.Complete();
    }

    [Fact]
    public async Task G325AckCannotBecomeBatteryAndUnknownChargerPreservesRealLevel()
    {
        var script = Start(0x046d, G325());
        script.Add(Send(false, G325Request()));
        script.Add(Read(64, 1500, Packet(64, 0x50, 0x23, 3, 0, 3, 0x1a, 0, 0)));
        script.Add(Read(64, 1500, G325Reply(58, 0x7f)));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("logitech_g325").PollAsync());
        Assert.Equal(58, status.Level); Assert.False(status.Charging); Assert.False(status.ChargingKnown);
        Assert.Equal("logitech", status.Source); Assert.True(status.WakeOnInput);
        test.Complete();
    }

    [Fact]
    public async Task G325FourAckFramesExhaustReadBudgetAndCloseWithoutASecondRequest()
    {
        var script = Start(0x046d, G325());
        script.Add(Send(false, G325Request()));
        script.AddRange(Enumerable.Range(0, 4).Select(_ => Read(64, 1500, Packet(64, 0x50, 0x23, 3, 0, 3, 0x1a))));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("logitech_g325").PollAsync());
        Assert.Null(status.Level); Assert.False(status.Online); Assert.False(status.WakeOnInput);
        test.Complete();
    }

    [Fact]
    public async Task G325ReadErrorConsumesOneAttemptThenCanRecoverOnSameHandle()
    {
        var script = Start(0x046d, G325());
        script.Add(Send(false, G325Request()));
        script.Add(Read(64, 1500) with { Failure = new IOException("transient") });
        script.Add(Read(64, 1500, G325Reply(61, 2)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.True(Assert.Single(await test.Provider("logitech_g325").PollAsync()).Charging);
        test.Complete();
    }

    [Fact]
    public async Task G325PrefersInterfaceThreeButFallsBackToAnotherVendorCollection()
    {
        var other = G325() with { Path = Encoding.ASCII.GetBytes("other"), InterfaceNumber = 7 };
        var preferred = G325() with { Path = Encoding.ASCII.GetBytes("preferred") };
        var script = new List<HidReplayStep> { Enumerate(0x046d, other, preferred), Open(preferred, "first"), Send(false, G325Request(), "first") };
        script.AddRange(Enumerable.Range(0, 4).Select(_ => Read(64, 1500, id: "first")));
        script.Add(Close("first"));
        script.Add(Open(other, "second")); script.Add(Send(false, G325Request(), "second"));
        script.Add(Read(64, 1500, G325Reply(66, 0), "second")); script.Add(Close("second"));
        var test = new Replay(script);
        Assert.Equal(66, Assert.Single(await test.Provider("logitech_g325").PollAsync()).Level);
        test.Complete();
    }

    [Fact]
    public async Task AttackSharkOnlyWirelessPidGetsReadOnlyStatusCommandsInRankOrderIncludingRoot()
    {
        var root = Info(0x373e, 0x47, 0xffff, 0, 2, path: "root");
        var vendor = Info(0x373e, 0x47, 0xff00, 2, 9, path: "vendor");
        var usageOne = Info(0x373e, 0x47, 1, 1, 0, path: "usage-one");
        var wired = Info(0x373e, 0x46, 0xff00, 1, 0, path: "wired");
        var script = new List<HidReplayStep> { Enumerate(0x373e, root, usageOne, wired, vendor) };
        foreach (var pair in new[] { (vendor, "vendor"), (usageOne, "usage-one"), (root, "root") })
        {
            script.Add(Open(pair.Item1, pair.Item2));
            script.Add(new(HidReplayOperation.SetNonBlocking) { DeviceId = pair.Item2, NonBlocking = false });
            script.Add(Send(true, R5Request(), pair.Item2));
            script.Add(Feature(pair.Item2 == "root" ? Packet(65, 0, 0xa1, 0, 2, 2, 0, 0x83, 0, 91) : [], pair.Item2));
            if (pair.Item2 != "root") { script.Add(Send(true, R5Request(), pair.Item2)); script.Add(Feature([], pair.Item2)); }
            script.Add(Close(pair.Item2));
        }
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("attackshark_r5").PollAsync());
        Assert.Equal(91, status.Level); Assert.False(status.Charging);
        Assert.Equal(new[] { 50d, 50d, 50d, 50d, 50d }, test.Clock.Delays);
        test.Complete();
    }

    [Fact]
    public async Task AttackSharkStableRankTiesStopAfterFirstReplyAndNeverProbeLowerEndpoint()
    {
        var first = Info(0x373e, 0x47, 0xff00, 1, 1, path: "first");
        var tied = first with { Path = Encoding.ASCII.GetBytes("tied") };
        var script = new List<HidReplayStep> { Enumerate(0x373e, first, tied), Open(first) };
        script.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = false });
        script.Add(Send(true, R5Request())); script.Add(Feature(Packet(65, 0xa1, 0, 0, 2, 0, 0x83, 1, 0)));
        script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("attackshark_r5").PollAsync());
        Assert.Equal(0, status.Level); Assert.True(status.Charging); // source charge-first preference
        test.Complete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(0x18)]
    public async Task AulaFullAndIncrementalFramesHaveSameLevelAndReadTheChargingFlag(int frameType)
    {
        var info = Info(0x0c45, 0xfefc, 0xff80, 1, product: "  F87 Pro V2C  ");
        var response = Packet(33, 0, 0x55, 0x10, (byte)frameType); response[26] = 96; response[27] = 2;
        var script = Start(0x0c45, info);
        script.Add(Send(false, Packet(33, 0, 0xaa, 0x10))); script.Add(Read(33, 100, response)); script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("aula").PollAsync());
        // Byte 27 (block byte 18 after the report id) is the HFD charging flag per OpenMouse keyboard-protocol
        // src/aula/index.ts @53c81135 (facts only); before, no charging field was read and this frame showed
        // not charging.
        Assert.Equal(96, status.Level); Assert.True(status.Charging); Assert.Equal("F87 Pro V2C", status.Name);
        test.Complete();
    }

    [Fact]
    public async Task AulaSharedDeadlineRejectsZeroAndSendsOnlyOneQueryDuring1500msSilence()
    {
        var script = Start(0x0c45, Info(0x0c45, 0xfefc, 0xff80, 1));
        script.Add(Send(false, Packet(33, 0, 0xaa, 0x10)));
        var zero = Packet(33, 0, 0x55, 0x10); // level26==0
        script.Add(Read(33, 100, zero));
        script.AddRange(Enumerable.Range(0, 15).Select(_ => Read(33, 100)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("aula").PollAsync());
        test.Complete();
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    public async Task Gs3075tNormalizesOptionalInputIdAndAcceptsCaseInsensitiveProductMarker(int charge, bool charging)
    {
        var info = Info(0x0c45, 0xfefe, 0xff60, 0x61, 9, "  gAnSs gs3075t 2.4G  ");
        var reply = Packet(33, 0, 0x55, 0x10, 0x18); reply[26] = 77; reply[27] = (byte)charge;
        var script = Start(0x0c45, info);
        script[0] = Enumerate(0x0c45, info, info); // duplicate path must not issue another query
        script.Add(Send(false, Packet(33, 0, 0xaa, 0x10, 0x18)));
        // Python requests32 even on backends including a leading report id; use shortest valid28-byte form.
        script.Add(Read(32, 100, reply[..28])); script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("gs3075t").PollAsync());
        Assert.Equal(77, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal("gAnSs gs3075t 2.4G", status.Name);
        test.Complete();
    }

    // #726: WEIKAV NUT75 on its SONiX receiver 0C45:FEF9, from the reporter's diagnostics
    // (if=3 ff60:0061 and if=4 ff70:0071, product "NUT75 2.4G", manufacturer HFD). WEIKAV's
    // driver reads it with the GS3075T's GET_DEVICE_INFO packet: level byte 25, charging byte 26 == 1.
    // State 2 is charging for the GS3075T but not in WEIKAV's driver (SONIX_INFO_STEPS: f[26] === 1),
    // so the NUT75 shows it as a known "not charging" reading.
    [Theory]
    [InlineData("NUT75 2.4G", "WEIKAV NUT75", 0, false)]
    [InlineData("NUT75 2.4G", "WEIKAV NUT75", 1, true)]
    [InlineData("NUT75 2.4G", "WEIKAV NUT75", 2, false)]
    public async Task WeikavReceiverIsReadOnItsFf60CollectionUnderItsOwnKey(string product, string name, int charge, bool charging)
    {
        var battery = Info(0x0c45, 0xfef9, 0xff60, 0x61, 3, product, "if3");
        var other = Info(0x0c45, 0xfef9, 0xff70, 0x71, 4, product, "if4");
        var reply = Packet(33, 0, 0x55, 0x10, 0x18); reply[26] = 84; reply[27] = (byte)charge;
        var script = Start(0x0c45, battery);
        script[0] = Enumerate(0x0c45, other, battery);
        script.Add(Send(false, Packet(33, 0, 0xaa, 0x10, 0x18)));
        script.Add(Read(32, 100, reply[..32])); script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("gs3075t").PollAsync());
        Assert.Equal(("weikav:fef9", name, (int?)84, charging, true, "keyboard"), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Kind));
        test.Complete();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Gs3075tNeverResendsAfterSilenceOrRefusedWrite(bool refused)
    {
        var script = Start(0x0c45, Info(0x0c45, 0xfefe, 0xff60, 0x61, 3, "GS3075T 2.4G"));
        script.Add(Send(false, Packet(33, 0, 0xaa, 0x10, 0x18)) with { Result = refused ? -1 : 33 });
        if (!refused) script.AddRange(Enumerable.Range(0, 8).Select(_ => Read(32, 100)));
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("gs3075t").PollAsync());
        test.Complete();
    }

    [Fact]
    public async Task CoolerMasterUsesMetadataOutputLengthAndSharedDongleReplyIdentity()
    {
        var info = Cooler(0x01b7);
        var caps = Substitute.For<IGenericHidReportCaps>();
        caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(64, 64, 0));
        var script = Start(0x2516, info);
        script.Add(Send(false, Packet(64, 0, 0x46, 0x81, 0)));
        script.Add(Read(64, 250, CoolerReply(77, 1, 0, 0x70))); script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("coolermaster", caps).PollAsync());
        Assert.Equal("coolermaster:mm731", status.Key); Assert.Equal("Cooler Master MM731", status.Name);
        Assert.Equal("USB cable", status.Via); Assert.True(status.Charging);
        Assert.NotEmpty(caps.ReceivedCalls()); test.Complete();
    }

    [Fact]
    public async Task CoolerMasterMergeRetainsMaxLevelOrsChargingAndUsesChargingTransport()
    {
        var dongle = Cooler(0x01b7) with { Path = Encoding.ASCII.GetBytes("dongle") };
        var cable = Cooler(0x0169) with { Path = Encoding.ASCII.GetBytes("cable") };
        var script = new List<HidReplayStep> { Enumerate(0x2516, dongle, cable) };
        foreach (var row in new[] { (dongle, "dongle", CoolerReply(93, 0, 1, 0x50)), (cable, "cable", CoolerReply(61, 1, 0, 0)) })
        {
            script.Add(Open(row.Item1, row.Item2)); script.Add(Send(false, Packet(32, 0, 0x46, 0x81, 0), row.Item2));
            script.Add(Read(64, 250, row.Item3, row.Item2)); script.Add(Close(row.Item2));
        }
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("coolermaster").PollAsync());
        Assert.Equal("coolermaster:mm712", status.Key); Assert.Equal(93, status.Level);
        Assert.True(status.Charging); Assert.Equal("USB cable", status.Via);
        test.Complete();
    }

    [Fact]
    public async Task CoolerMasterSilenceHasTwoWritesWithIndependent500msReadWindows()
    {
        var script = Start(0x2516, Cooler(0x01b7));
        for (int attempt = 0; attempt < 2; attempt++)
        {
            script.Add(Send(false, Packet(32, 0, 0x46, 0x81, 0)));
            script.Add(Read(64, 250)); script.Add(Read(64, 250));
        }
        script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("coolermaster").PollAsync());
        Assert.Equal(1000, test.Clock.Milliseconds); test.Complete();
    }

    [Fact]
    public async Task CancelledLateAlienwareReplyClosesHandleAndCannotPopulateAsleepCache()
    {
        var script = Start(0x413c, Alienware());
        script.Add(Send(true, Packet(65, 0, 0x0e, 0xa1)));
        script.Add(Read(65, 250, Packet(65, 0x0e, 0xa1, 88, 4))); script.Add(Close());
        script.AddRange(Start(0x413c, Alienware())); script.Add(Send(true, Packet(65, 0, 0x0e, 0xa1)));
        script.AddRange(Enumerable.Range(0, 6).Select(_ => Read(65, 250))); script.Add(Close());
        using var cancel = new CancellationTokenSource();
        var test = new Replay(script); test.AfterRead = cancel.Cancel;
        var provider = test.Provider("alienware");
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token));
        test.AfterRead = null;
        var status = Assert.Single(await provider.PollAsync());
        Assert.Null(status.Level); Assert.False(status.Online);
        test.Complete();
    }

    [Fact]
    public async Task CancelledAlpha2DrainClosesBeforeWritingAnyCommand()
    {
        var script = Start(0x03f0, Alpha2());
        script.Add(Read(64, 5, Packet(64, 0xff, 1))); script.Add(Close());
        using var cancel = new CancellationTokenSource();
        var test = new Replay(script) { AfterRead = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Provider("hyperx_alpha2").PollAsync(cancel.Token));
        test.Complete();
    }

    [Fact]
    public async Task Batch1RedSquareStillWritesOnceWithoutDrainAndRetainsUnknownChargingOnSilence()
    {
        var info = Info(0x342d, 0xe411, 0xff60, 0x61, product: "RSQ_20055_2.4G");
        var request = Packet(33, 7, 5, 1, 1, 10, 7, 139);
        var script = Start(0x342d, info);
        script.Add(Send(false, request)); script.Add(Read(33, 120, Packet(33, 5, 161, 1, 10, 7, 139, 0, 0, 37))); script.Add(Close());
        script.AddRange(Start(0x342d, info)); script.Add(Send(false, request));
        script.AddRange(Enumerable.Range(0, 6).Select(_ => Read(33, 120))); script.Add(Close());
        var test = new Replay(script); var provider = test.Provider("redsquare");
        var live = Assert.Single(await provider.PollAsync()); Assert.Equal(37, live.Level); Assert.False(live.ChargingKnown);
        var asleep = Assert.Single(await provider.PollAsync()); Assert.Equal(37, asleep.Level); Assert.False(asleep.Online); Assert.False(asleep.ChargingKnown);
        test.Complete();
    }

    [Fact]
    public async Task AlienwareRetainsOnlyLevelWhileFreshAndExpiresAtStrict300SecondBoundary()
    {
        var script = Start(0x413c, Alienware());
        script.Add(Send(true, Packet(65, 0, 0x0e, 0xa1)));
        script.Add(Read(65, 250, Packet(65, 0, 0x0e, 0xa1, 37, 4))); script.Add(Close());
        for (int poll = 0; poll < 2; poll++)
        {
            script.AddRange(Start(0x413c, Alienware())); script.Add(Send(true, Packet(65, 0, 0x0e, 0xa1)));
            script.AddRange(Enumerable.Range(0, 6).Select(_ => Read(65, 250))); script.Add(Close());
        }
        var test = new Replay(script); var provider = test.Provider("alienware");
        var live = Assert.Single(await provider.PollAsync()); Assert.Equal(37, live.Level); Assert.True(live.Charging);
        long savedAt = test.Clock.Milliseconds;
        test.Clock.Milliseconds = savedAt + 298_499; // six250ms reads end at299999ms age
        var fresh = Assert.Single(await provider.PollAsync());
        Assert.Equal(37, fresh.Level); Assert.False(fresh.Charging); Assert.False(fresh.Online);
        test.Clock.Milliseconds = savedAt + 298_500;
        Assert.Null(Assert.Single(await provider.PollAsync()).Level);
        test.Complete();
    }

    [Fact]
    public async Task Alpha2DisappearingDuringDrainClosesWithoutWriting()
    {
        var script = Start(0x03f0, Alpha2());
        script.Add(Read(64, 5) with { Failure = new IOException("device disappeared") }); script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("hyperx_alpha2").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task AttackSharkFeatureReadErrorClosesAndDoesNotRetrySameEndpoint()
    {
        var info = Info(0x373e, 0x47, 0xffff, 0, 2);
        var script = Start(0x373e, info);
        script.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = false });
        script.Add(Send(true, R5Request())); script.Add(Feature([]) with { Failure = new IOException("gone") }); script.Add(Close());
        var test = new Replay(script);
        Assert.Empty(await test.Provider("attackshark_r5").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task CoolerMasterFailedFirstWriteMayRetryButDoesNotReadBeforeSecondWrite()
    {
        var script = Start(0x2516, Cooler(0x0167));
        script.Add(Send(false, Packet(32, 0, 0x46, 0x81, 0)) with { Failure = new IOException("transient") });
        script.Add(Send(false, Packet(32, 0, 0x46, 0x81, 0)));
        script.Add(Read(64, 250, CoolerReply(73, 0, 0, 0))); script.Add(Close());
        var test = new Replay(script);
        var status = Assert.Single(await test.Provider("coolermaster").PollAsync());
        Assert.Equal("coolermaster:mm731", status.Key); Assert.Equal(73, status.Level); test.Complete();
    }
    [Theory]
    [InlineData(3600)]
    [InlineData(-3600)]
    public async Task Alpha2DeadlineUsesMonotonicTimeDespiteWallClockJumpDuringEveryRead(int wallJumpSeconds)
    {
        var script = Start(0x03f0, Alpha2());
        script.Add(Read(64, 5)); script.Add(Send(false, Packet(64, 0x50, 2)));
        script.AddRange(Enumerable.Range(0, 10).Select(_ => Read(64, 150))); script.Add(Close());
        var test = new Replay(script);
        test.AfterRead = () => test.Clock.WallOffsetSeconds += wallJumpSeconds;
        var provider = test.Provider("hyperx_alpha2", monotonic: () => test.Clock.Milliseconds / 1000d);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(1505, test.Clock.Milliseconds); test.Complete();
    }
    private static HidDeviceInfo Info(int vid, int pid, int page, int usage, int iface = 0, string product = "fixture", string path = "fixture") =>
        new(Encoding.ASCII.GetBytes(path), (ushort)vid, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    private static HidDeviceInfo Alienware() => Info(0x413c, 0x211d, 0xff00, 1, 1);
    private static HidDeviceInfo Astro() => Info(0x046d, 0x0b1c, 0xff32, 0x74, 8);
    private static HidDeviceInfo Alpha2() => Info(0x03f0, 0x08be, 0xff13, 0xff00, 2);
    private static HidDeviceInfo G325() => Info(0x046d, 0x0b21, 0xffa0, 1, 3);
    private static HidDeviceInfo Cooler(int pid) => Info(0x2516, pid, 0xff0a, 1, 3);
    private static byte[] Packet(int length, params byte[] prefix) { var result = new byte[length]; prefix.CopyTo(result, 0); return result; }
    private static byte[] R5Request() => Packet(65, 0, 0, 0, 2, 2, 0, 0x83);
    private static byte[] G325Request() => Packet(64, 0x50, 0x23, 0x0b, 0, 3, 0x1a, 0, 3, 0, 7, 0x0a);
    private static byte[] G325Reply(byte level, byte charge) => Packet(64, 0x50, 0x23, 0x0b, 0, 3, 0x10, 0, 6, 0, 7, 0x0a, 0x31, level, charge);
    private static byte[] CoolerReply(byte level, byte charge, byte link, byte model) { var result = Packet(35, 0x47, 0x81, model); result[10] = level; result[11] = charge; result[12] = link; return result; }
    private static List<HidReplayStep> Start(ushort vid, HidDeviceInfo info) => [Enumerate(vid, info), Open(info)];
    private static HidReplayStep Enumerate(ushort vid, params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = infos };
    private static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { Request = info.Path, DeviceId = id };
    private static HidReplayStep Send(bool feature, byte[] request, string id = "device") => new(feature ? HidReplayOperation.SendFeatureReport : HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    private static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    private static HidReplayStep Feature(byte[] response, string id = "device") => new(HidReplayOperation.GetFeatureReport) { DeviceId = id, Length = 65, ReportId = 0, Response = response };
    private static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };

    private sealed class TestClock : IClock
    {
        public long Milliseconds { get; set; }
        public List<double> Delays { get; } = [];
        public double WallOffsetSeconds { get; set; }
        public double UnixSeconds => 1000 + Milliseconds / 1000d + WallOffsetSeconds;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested(); Delays.Add(delay.TotalMilliseconds); Milliseconds += (long)delay.TotalMilliseconds;
            return ValueTask.CompletedTask;
        }
    }

    /// <summary>Strict MockHidTransport adds only controlled elapsed time and a late-read cancellation seam.
    /// A timeout consumes its requested duration; immediate nonempty frames take 1 ms, so a flood does not
    /// falsely exhaust the source wall-clock deadline after ten reports.</summary>
    private sealed class Replay(IEnumerable<HidReplayStep> steps) : IHidTransport
    {
        private readonly MockHidTransport inner = new(steps);
        public TestClock Clock { get; } = new();
        public Action? AfterRead { get; set; }
        public GenericHidProtocolProvider Provider(string name, IGenericHidReportCaps? caps = null, Func<double>? monotonic = null) => new(name, this, Clock, caps, monotonic);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new TimedDevice(inner.OpenPath(path), this);
        public void Complete() => inner.AssertComplete();
        private sealed class TimedDevice(IHidDevice device, Replay replay) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => device.Write(report);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) { var result = device.GetFeatureReport(reportId, length); replay.AfterRead?.Invoke(); return result; }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                var result = device.Read(length, timeoutMilliseconds);
                replay.Clock.Milliseconds += result.Length == 0 ? timeoutMilliseconds : 1;
                replay.AfterRead?.Invoke(); return result;
            }
            public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
            public HidReportLengths? GetReportLengths() => device.GetReportLengths();
            public void Dispose() => device.Dispose();
        }
    }
}



