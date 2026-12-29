using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;

namespace HaloBattery.Tests;

/// <summary>Source-derived Corsair capture contracts, independent of production builders.
/// Strict transcripts reject extra mode/login/configuration writes and leaked handles.</summary>
public sealed partial class CorsairTests
{
    [Fact]
    public async Task AuthoritativeCfgMgrVidAbsenceAvoidsEveryHidApiAndCapsCall()
    {
        var native = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        var presence = Substitute.For<IHidPresenceSource>(); presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new CorsairProvider(cache, reportCaps: caps).PollAsync());
        Assert.Empty(native.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(1, cache.AbsentSkips);
    }

    [Fact]
    public void RegistryAdmitsExactlyOneCorsairInstanceAtItsPythonPositionWithoutPolling()
    {
        var hid = Substitute.For<IHidTransport>(); var bluetooth = Substitute.For<IBluetoothSnapshotSource>(); var controllers = Substitute.For<IControllerSnapshotSource>();
        var providers = ProviderRegistry.Create(hid: hid, bluetooth: bluetooth, controllers: controllers, phones: () => throw new InvalidOperationException("must remain lazy"));
        // 168: #953 (EPOS GSA 70 reader) and #939 (ROCCAT Kone XP Air reader) each added one to 165, #866 (Perixx) one more.
        Assert.Equal(168, providers.Count); Assert.Single(providers.OfType<CorsairProvider>());
        Assert.Single(providers, provider => provider.Name == "corsair");
        var names = providers.Select(provider => provider.Name).ToArray(); int position = Array.IndexOf(names, "corsair");
        Assert.Equal("astro", names[position - 1]); Assert.Equal("kraken_v4", names[position + 1]);
        Assert.Empty(hid.ReceivedCalls()); Assert.Empty(bluetooth.ReceivedCalls()); Assert.Empty(controllers.ReceivedCalls());
    }

    [Theory]
    [InlineData(0xffff, 4, 0xff42, 1)]
    [InlineData(0x1b7e, 4, 0xff42, 1)]
    [InlineData(0x2a08, 3, 0xff42, 1)]
    [InlineData(0x2a08, 4, 0xff42, 2)]
    [InlineData(0x2a08, 4, 0xff13, 1)]
    [InlineData(0x1b7f, 4, 0xff42, 2)]
    [InlineData(0x1ba6, 4, 0xff42, 2)]
    [InlineData(0x1bb5, 4, 0xff00, 1)]
    [InlineData(0x0a51, 3, 0xffc5, 2)]
    [InlineData(0x0a55, 3, 0xffc5, 2)]
    [InlineData(0x2b42, 1, 0xff42, 2)]
    [InlineData(0x2a1a, 4, 0xff42, 1)]
    [InlineData(0x2a1a, 3, 0xff42, 2)]
    [InlineData(0x2a1a, 3, 0xff13, 1)]
    // BatteryTray port: each new receiver only on its own interface (OpenLinkHub devices.go).
    [InlineData(0x2a0f, 3, 0xff42, 1)]
    [InlineData(0x2a03, 3, 0xff42, 1)]
    [InlineData(0x2a0c, 4, 0xff42, 1)]
    [InlineData(0x2a12, 4, 0xff42, 1)]
    [InlineData(0x2a05, 4, 0xff42, 1)]
    [InlineData(0x2a0c, 3, 0xff42, 2)]
    public async Task UnclaimedPidOrNoticeCollectionNeverReceivesARequest(int pid, int iface, int page, int usage)
    {
        var hid = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>();
        hid.Enumerate(0x1b1c, 0).Returns([Info(pid, iface, page, usage)]);
        Assert.Empty(await new CorsairProvider(hid, reportCaps: caps).PollAsync()); Assert.Single(hid.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
    }

    [Theory]
    [InlineData(0x2a08)]
    [InlineData(0x2a02)]
    [InlineData(0x0a97)]
    [InlineData(0x2a0f)]
    [InlineData(0x2a03)]
    [InlineData(0x2a0c, 3)]
    [InlineData(0x2a12, 3)]
    [InlineData(0x2a05, 3)]
    public async Task OrdinaryLegacyPollUsesOnlyFirmwareHeartbeatAndBatteryWithoutModeOrCaps(int pid, int iface = 4)
    {
        var info = Info(pid, iface); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(810))); steps.Add(Close());
        var caps = Substitute.For<IGenericHidReportCaps>(); var test = new Replay(steps); var result = Assert.Single(await test.Provider(caps).PollAsync());
        Assert.Equal(81, result.Level); Assert.False(result.Charging); Assert.True(result.Online);
        Assert.Equal(pid != 0x2a1a, result.ChargingKnown);
        Assert.Empty(caps.ReceivedCalls()); test.Complete();
    }

    // #783: the HS80 MAX v2 (interface 3) also asks property 0x10 after the level, on the same
    // handle (OpenLinkHub hs80maxV2W updateStats; states from its stats.go).
    [Theory]
    [InlineData(0, false, false)]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    [InlineData(3, true, true)]
    public async Task Hs80MaxV2AsksTheChargeStateAfterTheLevel(int state, bool charging, bool full)
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(840)));
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10))); steps.Add(Read(64, 500, LegacyReply((ushort)state))); steps.Add(Close());
        var caps = Substitute.For<IGenericHidReportCaps>(); var test = new Replay(steps); var r = Assert.Single(await test.Provider(caps).PollAsync());
        Assert.Equal((84, charging, full, true, true), (r.Level, r.Charging, r.Full, r.ChargingKnown, r.Online));
        Assert.Empty(caps.ReceivedCalls()); test.Complete();
    }

    [Fact]
    public async Task Hs80MaxV2KeepsTheLevelWithChargingUnknownWhenTheChargeAskGetsNoState()
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(840)));
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10)));
        steps.Add(Read(64, 500, LegacyReply(840))); steps.Add(Read(64, 500)); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((84, false, false), (r.Level, r.Charging, r.ChargingKnown)); test.Complete();
    }

    [Fact]
    public async Task Hs80MaxV2ChargeReadErrorKeepsTheLevel()
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(840)));
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10)) with { Failure = new IOException("removed") }); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((84, false), (r.Level, r.ChargingKnown)); test.Complete();
    }

    // The level ask on the first try got no reply (null) or a reply that isn't a level (raw 0), so the
    // provider asked again; the late answer to the first ask can still arrive.
    private static void AddRetriedLevel(List<HidReplayStep> steps, int? firstRaw, ushort raw)
    {
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, firstRaw is int f ? LegacyReply((ushort)f) : null));
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(raw)));
    }

    // Review on #805: with the level answered on the first ask no level answer is outstanding, so a
    // charge reply whose frame matches the level frame (raw level 1-3, state 1-3) is the state and is
    // taken. Raw level 1 with state 1 is a nearly empty headset that just started charging.
    [Theory]
    [InlineData(1, true, false)]
    [InlineData(2, false, false)]
    [InlineData(3, true, true)]
    public async Task Hs80MaxV2TakesAChargeStateMatchingALevelAnsweredOnTheFirstAsk(int value, bool charging, bool full)
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply((ushort)value)));
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10))); steps.Add(Read(64, 500, LegacyReply((ushort)value))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((0, charging, full, true), (r.Level, r.Charging, r.Full, r.ChargingKnown)); test.Complete();
    }

    // Review on #805: the 0x10 reply has the level reply's header and no property echo, so a late
    // level reply of raw 1-3 looks like a state. After a retried level ask, a repeat of the level frame
    // just read (here raw 2, a 0 % level) is skipped, and the next read supplies the state.
    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Hs80MaxV2SkipsALateRepeatOfALowLevelReplyAfterARetriedLevelAsk(int? firstRaw)
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps); AddRetriedLevel(steps, firstRaw, 2);
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10)));
        steps.Add(Read(64, 500, LegacyReply(2))); steps.Add(Read(64, 500, LegacyReply(1))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((0, true, false, true), (r.Level, r.Charging, r.Full, r.ChargingKnown)); test.Complete();
    }

    // The documented false negative: after a retried level ask, a real charge state equal to the raw
    // level (state 1 after raw 1) is skipped as a possible late level reply; with nothing after it,
    // charging is unknown for this poll.
    [Fact]
    public async Task Hs80MaxV2LeavesChargingUnknownWhenTheStateMatchesARetriedLevel()
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps); AddRetriedLevel(steps, null, 1);
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10)));
        steps.Add(Read(64, 500, LegacyReply(1))); steps.Add(Read(64, 500)); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((0, false, false), (r.Level, r.Charging, r.ChargingKnown)); test.Complete();
    }

    // The documented limit: after a retried level ask, a late level reply whose value differs from the
    // one just read (raw 1 after raw 3) can't be told from a charge reply, so this poll shows charging.
    [Fact]
    public async Task Hs80MaxV2TakesALateLowLevelReplyWithANewValueAsTheChargeState()
    {
        var info = Info(0x2a1a, 3); var steps = Start(info); AddLegacyHandshake(steps); AddRetriedLevel(steps, null, 3);
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 0x10))); steps.Add(Read(64, 500, LegacyReply(1))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((0, true, false, true), (r.Level, r.Charging, r.Full, r.ChargingKnown)); test.Complete();
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(3, 3)] [InlineData(4, null)] [InlineData(840, null)]
    public void LegacyChargeStateTakesOnlyTheFourStates(int raw, int? expected)
    {
        Assert.Equal(expected, CorsairProvider.ParseLegacyChargeState(LegacyReply((ushort)raw)));
        var refused = LegacyReply((ushort)raw); refused[3] = 5; Assert.Null(CorsairProvider.ParseLegacyChargeState(refused));
        Assert.False(CorsairProvider.HasLegacyCharge(0x0a97)); Assert.True(CorsairProvider.HasLegacyCharge(0x2a1a));
    }

    [Fact]
    public void LegacyChargeRepeatCheckComparesTheWholeSixByteLevelFrame()
    {
        Assert.True(CorsairProvider.RepeatsLevelReply(LegacyReply(2), LegacyReply(2)));
        Assert.False(CorsairProvider.RepeatsLevelReply(LegacyReply(1), LegacyReply(2)));
        Assert.False(CorsairProvider.RepeatsLevelReply(LegacyReply(2), LegacyReply(0x0102)));
        var other = LegacyReply(2); other[1] = 0; Assert.False(CorsairProvider.RepeatsLevelReply(other, LegacyReply(2)));
        Assert.False(CorsairProvider.RepeatsLevelReply(LegacyReply(2).AsSpan(0, 5), LegacyReply(2)));
    }

    [Fact]
    public async Task OrdinaryLegacySilenceStopsAfterThreeHandshakeWritesWithoutSoftwareFallback()
    {
        var steps = Start(Info(0x2a08));
        steps.Add(Send(Legacy(8, 19))); steps.Add(Send(Legacy(8, 18))); steps.Add(Read(64, 30));
        steps.Add(Send(Legacy(9, 18))); steps.Add(Read(64, 500)); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task LegacyNegativeWriteFallsBackFromExactly64BareTo65ZeroPrefixed()
    {
        var steps = Start(Info(0x2a08));
        foreach (byte cmd in new byte[] { 19, 18 }) { steps.Add(Send(Legacy(8, cmd)) with { Result = -1 }); steps.Add(Send(Legacy(8, cmd, true))); }
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 18)) with { Result = -1 }); steps.Add(Send(Legacy(9, 18, true)));
        steps.Add(Read(64, 500, [1])); steps.Add(Read(64, 30));
        steps.Add(Send(Legacy(9, 15)) with { Result = -1 }); steps.Add(Send(Legacy(9, 15, true)));
        steps.Add(Read(64, 500, LegacyReply(553))); steps.Add(Close());
        var test = new Replay(steps); Assert.Equal(55, Assert.Single(await test.Provider().PollAsync()).Level); test.Complete();
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LegacyWriteExceptionClosesWithoutTryingAnotherFramingOrChangingMode(bool opaqueCache)
    {
        var steps = Start(Info(0x2a08)); steps.Add(Send(Legacy(8, 19)) with { Failure = new IOException("removed") }); steps.Add(Close());
        var test = new Replay(steps); IHidTransport transport = test;
        if (opaqueCache)
        {
            var presence = Substitute.For<IHidPresenceSource>(); presence.InterfacePaths().Returns((IReadOnlySet<string>?)null);
            transport = new HidEnumerationCache(test, presence, test.Time);
        }
        var provider = new CorsairProvider(transport, test.Time, monotonicSeconds: () => test.Time.Milliseconds / 1000d);
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task LegacyThreeInvalidBatteryRepliesDoNotEscalateToSoftwareMode()
    {
        var steps = Start(Info(0x2a08)); AddLegacyHandshake(steps);
        foreach (ushort raw in new ushort[] { 0, 1001, 0xffff }) { steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(raw))); }
        steps.Add(Close()); var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(9, 0)]
    [InlineData(10, 1)]
    [InlineData(553, 55)]
    [InlineData(1000, 100)]
    [InlineData(1001, null)]
    [InlineData(65535, null)]
    public void LegacyParserKeepsItsActualTenthsBoundaries(int raw, int? expected)
    {
        Assert.Equal(expected, CorsairProvider.ParseLevel(LegacyReply((ushort)raw)));
    }

    [Fact]
    public void ShortAndGarbageLegacyBragiVoidAndHs80ReportsAreNotBatteryReadings()
    {
        for (int length = 0; length < 6; length++)
        {
            var bytes = Enumerable.Repeat((byte)0xff, length).ToArray();
            Assert.Null(CorsairProvider.ParseLevel(bytes)); Assert.Null(CorsairProvider.ParseBragi(bytes));
            Assert.Null(CorsairProvider.ParseVoid(bytes)); Assert.Null(CorsairProvider.ParseHs80UsbBattery(bytes));
        }
        Assert.Null(CorsairProvider.ParseLevel(Enumerable.Repeat((byte)0xff, 64).ToArray()));
        Assert.Null(CorsairProvider.ParseBragi(Enumerable.Repeat((byte)0xff, 65).ToArray()));
    }

    [Theory]
    [InlineData(0, 1, 0, false)]
    [InlineData(100, 1, 100, false)]
    [InlineData(0xb2, 1, 50, false)]
    [InlineData(50, 4, 50, true)]
    [InlineData(50, 5, 50, true)]
    [InlineData(50, 7, 50, false)]
    public async Task VoidEliteUsesOnlyC964AndMasksMicrophoneBit(int raw, int state, int level, bool charging)
    {
        var steps = Start(Info(0x0a55, 3, 0xffc5)); steps.Add(Send([0xc9, 0x64])); steps.Add(Read(64, 500, [0x64, 0, (byte)raw, 0xb1, (byte)state])); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal("corsair:void:0a55", status.Key); test.Complete();
    }

    [Fact]
    public async Task VoidEliteReceiver0a51UsesTheSameC964Exchange()
    {
        var steps = Start(Info(0x0a51, 3, 0xffc5)); steps.Add(Send([0xc9, 0x64])); steps.Add(Read(64, 500, [0x64, 0, 0x16, 0xb1, 1])); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(22, status.Level); Assert.False(status.Charging); Assert.Equal("corsair:void:0a51", status.Key); test.Complete();
    }

    [Fact]
    public async Task VoidElitePaddedFallbackKeepsSameReadOnlyCommandAfterShortShapeRefusal()
    {
        var steps = Start(Info(0x0a55, 3, 0xffc5)); steps.Add(Send([0xc9, 0x64]) with { Failure = new IOException("wrong output length") });
        steps.Add(Send(Packet(65, 0xc9, 0x64))); steps.Add(Read(64, 500, [0x64, 0, 75, 0xb1, 1])); steps.Add(Close());
        var test = new Replay(steps); Assert.Equal(75, Assert.Single(await test.Provider().PollAsync()).Level); test.Complete();
    }

    [Theory]
    [InlineData(8, 0, 0)]
    [InlineData(8, 0, 1000)]
    [InlineData(9, 1, 640)]
    public void Hs80ParserRequiresMatchingChannelCommandStatusAndAllowsRealZero(int target, int channel, int raw)
    {
        var good = Packet(64, 1, (byte)channel, 2, 0, (byte)raw, (byte)(raw >> 8));
        Assert.Equal(raw / 10, CorsairProvider.ParseHs80UsbBattery(good, target));
        good[3] = 1; Assert.Null(CorsairProvider.ParseHs80UsbBattery(good, target));
        good[3] = 0; good[2] = 19; Assert.Null(CorsairProvider.ParseHs80UsbBattery(good, target));
        good[2] = 2; good[1] ^= 1; Assert.Null(CorsairProvider.ParseHs80UsbBattery(good, target));
    }

    [Fact]
    public async Task Hs80PoweredUsbWinsWithoutQueryingReceiverOrCreatingTwin()
    {
        var usb = Info(0x0a69, 3, path: "usb"); var receiver = Info(0x0a6b, 3, path: "receiver");
        var steps = new List<HidReplayStep> { Enumerate(receiver, usb), Open(usb) }; AddHs80(steps, 8, 970); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal("corsair:hs80", status.Key); Assert.Equal(97, status.Level); Assert.True(status.Charging); test.Complete();
    }

    [Fact]
    public async Task Hs80PoweredOffCableIdentityIsChargingWithUnknownLevelAndNoHidOpen()
    {
        var steps = new List<HidReplayStep> { Enumerate(Info(0x0a6a, 0, 0xff58)) }; var test = new Replay(steps);
        var status = Assert.Single(await test.Provider().PollAsync()); Assert.Null(status.Level); Assert.True(status.Charging); Assert.True(status.Online); test.Complete();
    }

    [Fact]
    public async Task Hs80SilentUsbFallsBackToReceiverAndCablePresenceStillMeansCharging()
    {
        var usb = Info(0x0a69, 3, path: "usb"); var receiver = Info(0x0a6b, 3, path: "receiver");
        var steps = new List<HidReplayStep> { Enumerate(usb, receiver), Open(usb, "usb"), Read(64, 30, id: "usb"), Send(Packet(64, 2, 8, 2, 15), "usb") };
        steps.AddRange(Enumerable.Range(0, 3).Select(_ => Read(64, 500, id: "usb"))); steps.Add(Close("usb"));
        steps.Add(Open(receiver, "receiver")); AddHs80(steps, 9, 640, "receiver"); steps.Add(Close("receiver"));
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal(64, status.Level); Assert.True(status.Charging); test.Complete();
    }

    [Theory]
    [InlineData(0x1bb5, "08")]
    [InlineData(0x0a3d, "0809")]
    [InlineData(0x0a62, "0809")]
    [InlineData(0x0a3e, "0908")]
    [InlineData(0x0a64, "0908")]
    [InlineData(0x1b7f, "09")]
    [InlineData(0x0a3f, "0809")]
    [InlineData(0x0a41, "0809")]
    [InlineData(0x0a43, "0809")]
    [InlineData(0x0a42, "0908")]
    [InlineData(0x0a44, "0908")]
    public void BragiRoutesAreTheExactSourcedPerPidOrder(int pid, string hex)
    {
        Assert.Equal(Convert.FromHexString(hex).Select(value => (int)value), CorsairProvider.Routes(pid).Select(value => (int)value));
    }

    // #764: the reporter's 2B00 receiver lists FF42:0001 on interface 1 and FF42:0002 on interface 2,
    // with mouse/keyboard collections on 0, 3 and 4. Only FF42:0001 is opened; route 09 is asked the
    // level twice and then the charge property 10 (2 = on battery).
    // Multi-slot change (BatteryTray corsair.rs @0d0cb99): the confirmed slot-1 exchange is unchanged and still
    // comes first; after it, on the same handle, slot 1 is asked its product id (0x12, twice, first poll only) and
    // the receiver its linked-slot bitmap (0x36). Before, the handle closed right after the charge reply.
    [Fact]
    public async Task ScimitarEliteSeReceiverIsReadOnItsFf42Collection()
    {
        HidDeviceInfo[] infos =
        [
            Info(0x2b00, 0, 0x0001, 0x0002, "mouse"), Info(0x2b00, 1, 0xff42, 1, "bragi"), Info(0x2b00, 2, 0xff42, 2, "notice"),
            Info(0x2b00, 3, 0x0001, 0x0006, "kbd"), Info(0x2b00, 4, 0x000c, 0x0001, "consumer"),
        ];
        var steps = new List<HidReplayStep> { Enumerate(infos), Open(infos[1]), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(780)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply(781)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(2)) };
        Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        var test = new Replay(steps); var result = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("corsair:2b00", "Corsair Scimitar Elite Wireless SE", 78, false, "mouse"), (result.Key, result.Name, result.Level.GetValueOrDefault(), result.Charging, result.Kind));
        test.Complete();
    }

    // BatteryTray port: the new legacy receivers keep their own key and the OpenLinkHub name.
    [Theory]
    [InlineData(0x2a0f, 4, "Corsair HS80 Max Wireless")]
    [InlineData(0x2a03, 4, "Corsair Virtuoso Max Wireless")]
    [InlineData(0x2a0c, 3, "Corsair HS80 Max Wireless")]
    [InlineData(0x2a12, 3, "Corsair Void Max Wireless v2")]
    [InlineData(0x2a05, 3, "Corsair Void Max Wireless v2")]
    public async Task NewLegacyReceiversAreReadOnTheirOwnInterfaceUnderTheirOwnKey(int pid, int iface, string name)
    {
        var info = Info(pid, iface); var steps = Start(info); AddLegacyHandshake(steps);
        steps.Add(Send(Legacy(9, 15))); steps.Add(Read(64, 500, LegacyReply(560))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(($"corsair:{pid:x4}", name, 56, "headset"), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Kind)); test.Complete();
    }

    // BatteryTray port: the Virtuoso RGB Wireless on its cable (0A41) answers route 08 for itself with the
    // 64-byte 32-bit value frame (01 00 02 00 <value>), like the XT cable; route 09 is never needed.
    [Theory]
    [InlineData(0x0a41)]
    [InlineData(0x0a43)]
    public async Task VirtuosoCableAnswersRoute08ForItselfWithTheXtFrame(int pid)
    {
        static byte[] SelfReply(ushort raw) => Packet(64, 1, 0, 2, 0, (byte)raw, (byte)(raw >> 8));
        var info = Info(pid, 3); var steps = Start(info); steps.Add(Read(64, 30));
        steps.Add(Send(Packet(64, 2, 8, 2, 15))); steps.Add(Read(65, 500, SelfReply(740)));
        steps.Add(Send(Packet(64, 2, 8, 2, 15))); steps.Add(Read(65, 500, SelfReply(740)));
        steps.Add(Send(Packet(64, 2, 8, 2, 16))); steps.Add(Read(65, 500, SelfReply(1))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(($"corsair:{pid:x4}", "Corsair Virtuoso RGB Wireless", 74, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging)); test.Complete();
    }

    // BatteryTray port: the Virtuoso RGB Wireless receiver (0A42) relays to the headset on route 09 with the bare
    // 64-byte request; its own icon (no fold with a cable).
    [Theory]
    [InlineData(0x0a42)]
    [InlineData(0x0a44)]
    public async Task VirtuosoReceiverIsAskedOnRoute09UnderItsOwnKey(int pid)
    {
        var info = Info(pid, 3); var steps = Start(info); steps.Add(Read(64, 30));
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(610)));
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(610)));
        steps.Add(Send(Packet(64, 2, 9, 2, 16))); steps.Add(Read(65, 500, SeReply(2))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(($"corsair:{pid:x4}", "Corsair Virtuoso RGB Wireless", 61, false), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging)); test.Complete();
    }

    // BatteryTray port: 0A3F is a Virtuoso SE on its cable; like 0A3D it tries 08 first (the SE refuses it) and
    // reads the level on 09. Its own key, not the SE receiver's.
    [Fact]
    public async Task VirtuosoSeCable0A3FFallsBackToRoute09UnderItsOwnKey()
    {
        var info = Info(0x0a3f, 3); var steps = Start(info); steps.Add(Read(64, 30));
        steps.Add(Send(Packet(64, 2, 8, 2, 15))); steps.AddRange(Enumerable.Range(0, 12).Select(_ => Read(65, 500)));
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(880)));
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(880)));
        steps.Add(Send(Packet(64, 2, 9, 2, 16))); steps.Add(Read(65, 500, SeReply(1))); steps.Add(Close());
        var test = new Replay(steps); var r = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("corsair:0a3f", "Corsair Virtuoso RGB Wireless SE", 88, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging)); test.Complete();
    }

    // BatteryTray port: the second HS80 RGB receiver id 0A73 is asked like 0A6B (target 09), even while the cable
    // answers, and keeps its own key with charging unknown (no cable-presence fold).
    [Fact]
    public async Task Hs80Receiver0A73IsAlwaysAskedUnderItsOwnKey()
    {
        var usb = Info(0x0a69, 3, path: "usb"); var receiver = Info(0x0a73, 3, path: "receiver");
        var steps = new List<HidReplayStep> { Enumerate(usb, receiver), Open(usb, "usb") }; AddHs80(steps, 8, 970, "usb"); steps.Add(Close("usb"));
        steps.Add(Open(receiver, "receiver")); AddHs80(steps, 9, 450, "receiver"); steps.Add(Close("receiver"));
        var test = new Replay(steps); var statuses = await test.Provider().PollAsync();
        Assert.Equal(2, statuses.Count);
        var r = Assert.Single(statuses, s => s.Key == "corsair:0a73");
        Assert.Equal(("Corsair HS80 RGB Wireless", 45, false, false), (r.Name, r.Level.GetValueOrDefault(), r.Charging, r.ChargingKnown));
        Assert.Equal(97, Assert.Single(statuses, s => s.Key == "corsair:hs80").Level); test.Complete();
    }

    // BatteryTray corsair.rs @0d0cb99: a SLIPSTREAM receiver takes up to seven devices (target 08 + slot); 0x36 to
    // the receiver lists the linked slots, 0x12 gives each device's own product id. Before this change a 1BDC was
    // always "Corsair M75 Wireless" and only slot 1 was read; now slot 1 keeps its key but is named after the
    // device (an M65 here) and slot 2 gets an icon of its own, named after its product id (a K65 PLUS keyboard).
    [Fact]
    public async Task TwoDevicesOnOneSlipstreamReceiverAreReadAndNamedByTheirOwnProductIds()
    {
        var info = Info(0x1bdc, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 780, 781, 0x1bb5);
        Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        // Slot 2 answers once with its slot number and once with its address (0A): both are its answers.
        Ask(steps, 10, 0x0f, SlotReply(2, 500)); Ask(steps, 10, 0x0f, SlotReply(10, 505));
        Ask(steps, 10, 0x10, SlotReply(2, 1)); Ask(steps, 10, 0x10, SlotReply(2, 1));
        Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); steps.Add(Close());
        var test = new Replay(steps); var statuses = await test.Provider().PollAsync(); test.Complete();
        Assert.Equal(2, statuses.Count);
        Assert.Equal(("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", 78, false, "mouse"), (statuses[0].Key, statuses[0].Name, statuses[0].Level.GetValueOrDefault(), statuses[0].Charging, statuses[0].Kind));
        Assert.Equal(("corsair:1bdc:slot2", "Corsair K65 PLUS Wireless", 50, true, true, false, "keyboard"),
            (statuses[1].Key, statuses[1].Name, statuses[1].Level.GetValueOrDefault(), statuses[1].Charging, statuses[1].ChargingKnown, statuses[1].Full, statuses[1].Kind));
    }

    // A slot that answered at the last poll is asked once more even when the bitmap no longer lists it (the
    // bitmap can be the answer to iCUE's request); silent there, it gets no icon and is not asked again.
    // Slot 1's product id is re-read at every poll; one read that matches the last poll's id confirms it.
    [Fact]
    public async Task ASlotThatGoesSilentIsAskedOnceMoreThenForgotten()
    {
        var info = Info(0x1ba6, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 600, 600, 0x1bb5, charge: 2);
        Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, 420)); Ask(steps, 10, 0x0f, SlotReply(2, 420));
        Ask(steps, 10, 0x10, SlotReply(2, 2)); Ask(steps, 10, 0x10, SlotReply(2, 2));
        Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 590, 590, 0x1bb5, charge: 2, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); Ask(steps, 10, 0x0f, null); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 590, 590, 0x1bb5, charge: 2, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider();
        var first = await provider.PollAsync();
        Assert.Equal(new[] { ("corsair:m65", "Corsair M65 RGB Ultra Wireless", 60), ("corsair:1ba6:slot2", "Corsair M75 Air", 42) }, first.Select(s => (s.Key, s.Name, s.Level.GetValueOrDefault())));
        var second = Assert.Single(await provider.PollAsync()); Assert.Equal(("corsair:m65", 59), (second.Key, second.Level.GetValueOrDefault()));
        Assert.Equal("corsair:m65", Assert.Single(await provider.PollAsync()).Key);
        test.Complete();
    }

    // Unknown product ids: slot 1 keeps the receiver's name, another slot is a neutral "Corsair wireless device".
    // A slot whose levels don't agree, or that gives no product id, gets no icon. Without a bitmap answer and with
    // nothing remembered only slot 1 is asked, as before.
    [Fact]
    public async Task UnknownProductIdsGetNeutralNamesAndUnsettledOrAnonymousSlotsAreNotShown()
    {
        var info = Info(0x2b00, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 700, 700, 0x1234, charge: 2);
        Ask(steps, 8, 0x36, SlotReply(0, 0x1c));
        Ask(steps, 10, 0x0f, SlotReply(2, 300)); Ask(steps, 10, 0x0f, SlotReply(2, 300));
        Ask(steps, 10, 0x10, SlotReply(2, 9)); Ask(steps, 10, 0x10, SlotReply(2, 9)); Ask(steps, 10, 0x10, SlotReply(2, 9));
        Ask(steps, 10, 0x12, SlotReply(2, 0x4321)); Ask(steps, 10, 0x12, SlotReply(2, 0x4321));
        Ask(steps, 11, 0x0f, SlotReply(3, 300)); Ask(steps, 11, 0x0f, SlotReply(3, 700)); Ask(steps, 11, 0x0f, SlotReply(3, 300));
        Ask(steps, 12, 0x0f, SlotReply(4, 800)); Ask(steps, 12, 0x0f, SlotReply(4, 800));
        Ask(steps, 12, 0x10, null); Ask(steps, 12, 0x12, null); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 700, 700, 0x1234, charge: 2, asks: 1); Ask(steps, 8, 0x36, null); Ask(steps, 10, 0x0f, null); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 700, 700, 0x1234, charge: 2, asks: 1); Ask(steps, 8, 0x36, null); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider(); var statuses = await provider.PollAsync();
        Assert.Equal(new[] { ("corsair:2b00", "Corsair Scimitar Elite Wireless SE", "mouse", 70), ("corsair:2b00:slot2", "Corsair wireless device", "", 30) },
            statuses.Select(s => (s.Key, s.Name, s.Kind, s.Level.GetValueOrDefault())));
        Assert.False(statuses[1].ChargingKnown);
        Assert.Single(await provider.PollAsync()); Assert.Single(await provider.PollAsync()); test.Complete();
    }

    // Review (HeyOkay, PR #833): iCUE can put another device in a slot between two Halo polls, and the new one
    // answers its level like the old one did. Before, a slot that had answered kept the product id of its first
    // device until it went silent, so the keyboard below was still shown as the M75 Air mouse. Now the id is read at
    // every poll: one read matching the last poll's id confirms it, another id needs two agreeing reads, and a slot
    // whose new id doesn't settle gets no icon rather than the old device's name.
    [Fact]
    public async Task ADeviceSwappedIntoSlotTwoBetweenPollsIsNamedAfterItsOwnProductId()
    {
        var info = Info(0x1bdc, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 780, 780, 0x1bb5);
        Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, 420)); Ask(steps, 10, 0x0f, SlotReply(2, 420));
        Ask(steps, 10, 0x10, SlotReply(2, 2)); Ask(steps, 10, 0x10, SlotReply(2, 2));
        Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); steps.Add(Close());
        // Poll 2: slot 2 still answers, now from a K65 PLUS keyboard (no silent poll in between).
        steps.AddRange(Start(info)); AddHubSlot1(steps, 770, 770, 0x1bb5, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, 650)); Ask(steps, 10, 0x0f, SlotReply(2, 650));
        Ask(steps, 10, 0x10, SlotReply(2, 1)); Ask(steps, 10, 0x10, SlotReply(2, 1));
        Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); steps.Add(Close());
        // Poll 3: the same keyboard; one matching read confirms it.
        steps.AddRange(Start(info)); AddHubSlot1(steps, 770, 770, 0x1bb5, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, 640)); Ask(steps, 10, 0x0f, SlotReply(2, 640));
        Ask(steps, 10, 0x10, SlotReply(2, 1)); Ask(steps, 10, 0x10, SlotReply(2, 1));
        Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); steps.Add(Close());
        // Poll 4: the id doesn't settle (no two reads in a row agree, the first isn't the last poll's id).
        steps.AddRange(Start(info)); AddHubSlot1(steps, 770, 770, 0x1bb5, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, 630)); Ask(steps, 10, 0x0f, SlotReply(2, 630));
        Ask(steps, 10, 0x10, SlotReply(2, 2)); Ask(steps, 10, 0x10, SlotReply(2, 2));
        Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); Ask(steps, 10, 0x12, SlotReply(2, 0x1bf2)); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider();
        static (string, string, string, int, bool) Row(DeviceStatus s) => (s.Key, s.Name, s.Kind, s.Level.GetValueOrDefault(), s.Charging);
        Assert.Equal(new[] { ("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", "mouse", 78, false), ("corsair:1bdc:slot2", "Corsair M75 Air", "mouse", 42, false) },
            (await provider.PollAsync()).Select(Row));
        Assert.Equal(new[] { ("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", "mouse", 77, false), ("corsair:1bdc:slot2", "Corsair K65 PLUS Wireless", "keyboard", 65, true) },
            (await provider.PollAsync()).Select(Row));
        Assert.Equal(new[] { ("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", "mouse", 77, false), ("corsair:1bdc:slot2", "Corsair K65 PLUS Wireless", "keyboard", 64, true) },
            (await provider.PollAsync()).Select(Row));
        Assert.Equal(("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", "mouse", 77, false), Row(Assert.Single(await provider.PollAsync())));
        test.Complete();
    }

    // The same review, slot 1: its product id was asked on the first poll only. Swapped for a K65 PLUS keyboard
    // between two polls, slot 1 now keeps its key but takes the keyboard's name and kind at once; an id that
    // doesn't settle falls back to the receiver's own name, never the old device's.
    [Fact]
    public async Task ADeviceSwappedIntoSlotOneBetweenPollsIsNamedAfterItsOwnProductId()
    {
        var info = Info(0x1bdc, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 780, 780, 0x1bb5); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 650, 650, 0x2b10); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 640, 640, 0x2b10, asks: 1); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        steps.AddRange(Start(info)); AddHubSlot1(steps, 630, 630, null);
        Ask(steps, 9, 0x12, SlotReply(1, 0x1bb5)); Ask(steps, 9, 0x12, SlotReply(1, 0x2b10)); Ask(steps, 9, 0x12, SlotReply(1, 0x1bb5));
        Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider();
        static (string, string, string, int) Row(DeviceStatus s) => (s.Key, s.Name, s.Kind, s.Level.GetValueOrDefault());
        Assert.Equal(("corsair:1bdc", "Corsair M65 RGB Ultra Wireless", "mouse", 78), Row(Assert.Single(await provider.PollAsync())));
        Assert.Equal(("corsair:1bdc", "Corsair K65 PLUS Wireless", "keyboard", 65), Row(Assert.Single(await provider.PollAsync())));
        Assert.Equal(("corsair:1bdc", "Corsair K65 PLUS Wireless", "keyboard", 64), Row(Assert.Single(await provider.PollAsync())));
        Assert.Equal(("corsair:1bdc", "Corsair M75 Wireless", "mouse", 63), Row(Assert.Single(await provider.PollAsync())));
        test.Complete();
    }

    // BatteryTray corsair.rs @0d0cb99 (RECEIVERS): one-device receivers on the Dark Core RGB Pro SE's route-09
    // exchange; the AA-powered Katar Pro is never asked the charge property.
    [Theory]
    [InlineData(0x1b81, "Corsair Dark Core RGB Pro", "mouse", true)]
    [InlineData(0x1b65, "Corsair Harpoon RGB Wireless", "mouse", true)]
    [InlineData(0x1b66, "Corsair Ironclaw RGB Wireless", "mouse", true)]
    [InlineData(0x1b62, "Corsair K57 RGB Wireless", "keyboard", true)]
    [InlineData(0x1b94, "Corsair Katar Pro Wireless", "mouse", false)]
    public async Task OneDeviceReceiversReadSlotOneOnly(int pid, string name, string kind, bool charge)
    {
        var info = Info(pid, 1); var steps = Start(info);
        steps.AddRange(new[] { Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(640)), Send(Bragi(9, 15)), Read(65, 500, BragiReply(640)) });
        if (charge) { steps.Add(Send(Bragi(9, 16))); steps.Add(Read(65, 500, BragiReply(1))); }
        steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); test.Complete();
        Assert.Equal(($"corsair:{pid:x4}", name, 64, charge, kind), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging, status.Kind));
    }

    // BatteryTray corsair.rs @0d0cb99 (MODELS with a cable): the device on its cable answers target 08 as slot 0.
    // A flat 100 % there is a level only when the charge state is 3 (charged); state 1 is charging.
    [Theory]
    [InlineData(0x1bf1, "Corsair M75 Wireless", "mouse", 830, 1, 83, true, false)]
    [InlineData(0x2b04, "Corsair MAKR 75", "keyboard", 450, 2, 45, false, false)]
    [InlineData(0x1b4c, "Corsair Ironclaw RGB Wireless", "mouse", 1000, 3, 100, true, true)]
    [InlineData(0x1b4c, "Corsair Ironclaw RGB Wireless", "mouse", 1000, 2, null, false, false)]
    [InlineData(0x1b4c, "Corsair Ironclaw RGB Wireless", "mouse", 1000, 1, null, true, false)]
    public async Task DevicesOnTheirCableAnswerTargetZeroEight(int pid, string name, string kind, int raw, int state, int? level, bool charging, bool full)
    {
        var info = Info(pid, 1); var steps = Start(info);
        // A frame from slot 1 on the cable is not its answer.
        steps.Add(Read(64, 30)); steps.Add(Send(Bragi(8, 15))); steps.Add(Read(65, 500, SlotReply(1, 300))); steps.Add(Read(65, 500, SlotReply(0, (uint)raw)));
        Ask(steps, 8, 0x0f, SlotReply(8, (uint)raw)); Ask(steps, 8, 0x10, SlotReply(0, (uint)state)); Ask(steps, 8, 0x10, SlotReply(0, (uint)state)); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); test.Complete();
        Assert.Equal(($"corsair:{pid:x4}", name, kind, level, charging, true, full), (status.Key, status.Name, status.Kind, status.Level, status.Charging, status.ChargingKnown, status.Full));
    }

    // Review of #855 (#840's clash check with #833's slots): a slot frame names the slot, not the property, so a level
    // of 3 tenths followed by two late 3 frames would settle as "charged" and draw a secondary slot full. The charge
    // state equal to ANY level value read in the same exchange (also the first of two agreeing reads, 3 then 2) stays
    // unknown; a state that differs from them keeps its meaning.
    [Theory]
    [InlineData(3u, 3u, 3u, false, false, false)]
    [InlineData(2u, 2u, 2u, false, false, false)]
    [InlineData(3u, 2u, 3u, false, false, false)]
    [InlineData(3u, 3u, 1u, true, true, false)]
    [InlineData(500u, 500u, 3u, true, true, true)]
    public async Task SecondarySlotChargeAnswerEqualToALevelAnswerLeavesChargeUnknown(uint firstLevel, uint levelRaw, uint state, bool known, bool charging, bool full)
    {
        var info = Info(0x1bdc, 1, path: "hub"); var steps = Start(info); AddHubSlot1(steps, 780, 781, 0x1bb5);
        Ask(steps, 8, 0x36, SlotReply(0, 0x06));
        Ask(steps, 10, 0x0f, SlotReply(2, firstLevel)); Ask(steps, 10, 0x0f, SlotReply(2, levelRaw));
        Ask(steps, 10, 0x10, SlotReply(2, state)); Ask(steps, 10, 0x10, SlotReply(2, state));
        Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); Ask(steps, 10, 0x12, SlotReply(2, 0x2b10)); steps.Add(Close());
        var test = new Replay(steps); var statuses = await test.Provider().PollAsync(); test.Complete();
        var slot = Assert.Single(statuses, s => s.Key == "corsair:1bdc:slot2");
        Assert.Equal((Math.Max(1, (int)levelRaw / 10), charging, known, full), (slot.Level.GetValueOrDefault(), slot.Charging, slot.ChargingKnown, slot.Full));
    }

    // The same clash on a device on its own cable (target 08): level 2 tenths, then two late 2 frames.
    [Fact]
    public async Task CableChargeAnswerEqualToALevelAnswerLeavesChargeUnknown()
    {
        var info = Info(0x1bf1, 1); var steps = Start(info);
        Ask(steps, 8, 0x0f, SlotReply(0, 2)); Ask(steps, 8, 0x0f, SlotReply(0, 2));
        Ask(steps, 8, 0x10, SlotReply(0, 2)); Ask(steps, 8, 0x10, SlotReply(0, 2)); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); test.Complete();
        Assert.Equal(("corsair:1bf1", 1, false, false, false), (status.Key, status.Level.GetValueOrDefault(), status.Charging, status.ChargingKnown, status.Full));
    }

    [Fact]
    public async Task BragiConfirmationComparesDisplayedPercentAndClosesItsOnlyHandle()
    {
        var path = Encoding.ASCII.GetBytes("bragi"); var steps = new List<HidReplayStep> { Open(Info(0x1b7f, path: "bragi")), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(550)), Send(Bragi(9, 15)), Read(65, 500, BragiReply(559)), Close() };
        var test = new Replay(steps); var status = await test.Provider().QueryBragiAsync(path, 7, 0x1b7f);
        Assert.Equal(55, status?.Level); Assert.Null(status?.Charging); test.Complete();
    }

    [Fact]
    public async Task BragiDisagreeingConfirmedPercentIsRefusedWithoutAdditionalCommands()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1b7f)), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(550)), Send(Bragi(9, 15)), Read(65, 500, BragiReply(560)), Close() };
        var test = new Replay(steps); Assert.Null(await test.Provider().QueryBragiAsync(Info(0x1b7f).Path, 7, 0x1b7f)); test.Complete();
    }

    [Fact]
    public async Task BragiSilentConfirmationKeepsSingleReadingAfterThreeSecondWindow()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1b7f)), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(550)), Send(Bragi(9, 15)) };
        steps.AddRange(Enumerable.Range(0, 6).Select(_ => Read(65, 500))); steps.Add(Close());
        var test = new Replay(steps); Assert.Equal(55, (await test.Provider().QueryBragiAsync(Info(0x1b7f).Path, 7, 0x1b7f))?.Level); test.Complete();
    }

    [Theory]
    [InlineData("drain")]
    [InlineData("first-read")]
    [InlineData("second-read")]
    public async Task BragiReadFailuresAlwaysCloseWithoutModeWrites(string failure)
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1b7f)) };
        steps.Add(Read(64, 30) with { Failure = failure == "drain" ? new IOException("gone") : null });
        if (failure != "drain") { steps.Add(Send(Bragi(9, 15))); steps.Add(Read(65, 500, BragiReply(550)) with { Failure = failure == "first-read" ? new IOException("gone") : null }); }
        if (failure == "second-read") { steps.Add(Send(Bragi(9, 15))); steps.Add(Read(65, 500) with { Failure = new IOException("gone") }); }
        steps.Add(Close()); var test = new Replay(steps); Assert.Null(await test.Provider().QueryBragiAsync(Info(0x1b7f).Path, 7, 0x1b7f)); test.Complete();
    }

    [Fact]
    public async Task BragiFramedRefusalUsesOnlySourcedBareFallbackAndPositiveShortWriteIsAccepted()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1b7f)), Read(64, 30), Send(Bragi(9, 15)) with { Result = -1 }, Send(Packet(64, 9, 2, 15)) with { Result = 1 }, Read(65, 500, BragiReply(550)), Send(Bragi(9, 15)), Read(65, 500, BragiReply(550)), Close() };
        var test = new Replay(steps); Assert.Equal(55, (await test.Provider().QueryBragiAsync(Info(0x1b7f).Path, 7, 0x1b7f))?.Level); test.Complete();
    }

    [Fact]
    public async Task M65CableNeverTriesReceiverTargetAndBusyNoiseIsCappedAt96Reads()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1bb5)), Read(64, 30), Send(Bragi(8, 15)) };
        steps.AddRange(Enumerable.Range(0, 96).Select(_ => Read(65, 500, [0x99]))); steps.Add(Close());
        var test = new Replay(steps); Assert.Null(await test.Provider().QueryBragiAsync(Info(0x1bb5).Path, 7, 0x1bb5)); test.Complete();
    }

    [Fact]
    public async Task Virtuoso0A40RunsOnlyMeasuredBareFirmwareAndHeartbeatSessionBeforeProperties()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x0a40)), Read(64, 30) };
        foreach (var row in new[] { (Route: (byte)8, Prop: (byte)19), (Route: (byte)8, Prop: (byte)18), (Route: (byte)9, Prop: (byte)18) })
        { steps.Add(Send(Packet(64, 2, row.Route, 2, row.Prop))); steps.Add(Read(65, 500)); steps.Add(Read(65, 500)); }
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(960)));
        steps.Add(Send(Packet(64, 2, 9, 2, 15))); steps.Add(Read(65, 500, SeReply(960)));
        steps.Add(Send(Packet(64, 2, 9, 2, 16))); steps.Add(Read(65, 500, SeReply(2))); steps.Add(Close());
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x0a40).Path, 7, 0x0a40);
        Assert.Equal(96, got?.Level); Assert.False(got?.Charging); test.Complete();
    }

    // Charge state 3 (charged; ckb-next's Bragi enum, as OpenMouse mouse-protocol src/corsair/bragi.ts @fbb6b751
    // decodes it) used to be skipped like noise: the 3 s charge window ran out and the mouse showed no charging.
    // It now reads as charging, which WithPowerState turns into full at 100 % (and leaves as charging at 99 %).
    [Theory]
    [InlineData(1000, 100, true)]
    [InlineData(990, 99, false)]
    public async Task ScimitarEliteSeChargedStateShowsChargingAndFullAtOneHundred(int raw, int level, bool full)
    {
        HidDeviceInfo[] infos = [Info(0x2b00, 0, 0x0001, 0x0002, "mouse"), Info(0x2b00, 1, 0xff42, 1, "bragi"), Info(0x2b00, 2, 0xff42, 2, "notice")];
        var steps = new List<HidReplayStep> { Enumerate(infos), Open(infos[1]), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply((ushort)raw)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply((ushort)raw)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(3)) };
        // With #833 merged, slot 1 is then asked its product id (twice, first poll) and the receiver its slot bitmap.
        Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        var test = new Replay(steps); var result = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((level, true, true), (result.Level.GetValueOrDefault(), result.Charging, result.ChargingKnown));
        Assert.Equal(full, result.WithPowerState().Full);
        test.Complete();
    }

    // A Virtuoso SE receiver (a headset) answering 3 to the charge property stays "charging unknown": only
    // HeadsetControl's 1 = charging is sourced for it. The 3 ends the read at once instead of waiting out the window.
    [Fact]
    public async Task VirtuosoSeReceiverChargedStateStaysUnknown()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x0a3e)), Read(64, 30), Send(Packet(64, 2, 9, 2, 15)), Read(65, 500, SeReply(960)),
            Send(Packet(64, 2, 9, 2, 15)), Read(65, 500, SeReply(960)), Send(Packet(64, 2, 9, 2, 16)), Read(65, 500, SeReply(3)), Close() };
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x0a3e).Path, 7, 0x0a3e);
        Assert.Equal(96, got?.Level); Assert.Null(got?.Charging); test.Complete();
    }

    // Review of #840: the charge answer names no property, so two level answers of 3 tenths followed by a 3 in the
    // charge slot may be a late third level answer. It used to read as "charged" (1 % and charging); the level is
    // kept and charging is now left unknown.
    [Fact]
    public async Task LateLevelAnswerOfThreeTenthsInTheChargeSlotLeavesChargeUnknown()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x2b00)), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(3)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply(3)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(3)), Close() };
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x2b00).Path, 7, 0x2b00);
        Assert.Equal(0, got?.Level); Assert.Null(got?.Charging); test.Complete();
    }

    // The reviewer's scenario through the whole poll: the Scimitar Elite Wireless SE receiver row keeps the
    // near-empty level with charging NOT known (no charging, no Full), instead of charging.
    [Fact]
    public async Task ScimitarEliteSeLateThreeTenthsInTheChargeSlotKeepsTheLevelWithChargeUnknown()
    {
        HidDeviceInfo[] infos = [Info(0x2b00, 0, 0x0001, 0x0002, "mouse"), Info(0x2b00, 1, 0xff42, 1, "bragi"), Info(0x2b00, 2, 0xff42, 2, "notice")];
        var steps = new List<HidReplayStep> { Enumerate(infos), Open(infos[1]), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(3)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply(3)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(3)) };
        // With #833 merged, slot 1 is then asked its product id (twice, first poll) and the receiver its slot bitmap.
        Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 9, 0x12, SlotReply(1, 0x2b22)); Ask(steps, 8, 0x36, SlotReply(0, 0x02)); steps.Add(Close());
        var test = new Replay(steps); var result = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal((0, false, false), (result.Level.GetValueOrDefault(), result.Charging, result.ChargingKnown));
        Assert.False(result.WithPowerState().Full);
        test.Complete();
    }

    // A charge answer equal to EITHER level answer is ambiguous (charging unknown); a state that differs from both
    // level answers is a real state and keeps its meaning, also at a near-empty level (3 = charged, 1 = charging).
    [Theory]
    [InlineData(1, 1, 1, null)]
    [InlineData(2, 2, 2, null)]
    [InlineData(3, 5, 3, null)]
    [InlineData(5, 3, 3, null)]
    [InlineData(5, 5, 3, true)]
    [InlineData(2, 2, 1, true)]
    [InlineData(1, 1, 2, false)]
    public async Task BragiReceiverChargeAnswerEqualToALevelAnswerLeavesChargeUnknown(int firstRaw, int secondRaw, int charge, bool? charging)
    {
        var steps = new List<HidReplayStep> { Open(Info(0x2b00)), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply((ushort)firstRaw)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply((ushort)secondRaw)), Send(Bragi(9, 16)), Read(65, 500, BragiReply((ushort)charge)), Close() };
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x2b00).Path, 7, 0x2b00);
        Assert.Equal(0, got?.Level); Assert.Equal(charging, got?.Charging); test.Complete();
    }

    // Same ambiguity on the M65 cable (1 tenth, then a 1 in the charge slot): it used to read as charging.
    [Fact]
    public async Task M65CableChargeAnswerEqualToTheLevelAnswerLeavesChargeUnknown()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1bb5)), Read(64, 30), Send(Bragi(8, 15)), Read(65, 500, CableReply(1)),
            Send(Bragi(8, 15)), Read(65, 500, CableReply(1)), Send(Bragi(8, 16)), Read(65, 500, CableReply(1)), Close() };
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x1bb5).Path, 7, 0x1bb5);
        Assert.Equal(0, got?.Level); Assert.Null(got?.Charging); test.Complete();
    }

    // Same ambiguity on the Virtuoso RGB Wireless XT cable's 32-bit frame (0A62, route 8): a 1 after two level answers of 1 tenth
    // used to read as charging. A 1 after a 640-tenths level is still charging.
    [Theory]
    [InlineData(1, null)]
    [InlineData(640, true)]
    public async Task XtCableChargeAnswerEqualToTheLevelAnswerLeavesChargeUnknown(int levelRaw, bool? charging)
    {
        static byte[] Xt(int raw) => Packet(64, 1, 0, 2, 0, (byte)raw, (byte)(raw >> 8));
        var steps = new List<HidReplayStep> { Open(Info(0x0a62)), Read(64, 30), Send(Packet(64, 2, 8, 2, 15)), Read(65, 500, Xt(levelRaw)),
            Send(Packet(64, 2, 8, 2, 15)), Read(65, 500, Xt(levelRaw)), Send(Packet(64, 2, 8, 2, 16)), Read(65, 500, Xt(1)), Close() };
        var test = new Replay(steps); var got = await test.Provider().QueryBragiAsync(Info(0x0a62).Path, 7, 0x0a62);
        Assert.Equal(levelRaw / 10, got?.Level); Assert.Equal(charging, got?.Charging); test.Complete();
    }

    [Fact]
    public async Task M65CableReadingDeduplicatesAndSkipsReceiverEvenWhenReceiverEnumeratedFirst()
    {
        var receiver = Info(0x1ba6, path: "receiver"); var cable = Info(0x1bb5, path: "cable");
        var steps = new List<HidReplayStep> { Enumerate(receiver, cable), Open(cable), Read(64, 30), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 16)), Read(65, 500, CableReply(1)), Close() };
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal("corsair:m65", status.Key); Assert.Equal(83, status.Level); Assert.True(status.Charging); test.Complete();
    }

    [Fact]
    public async Task CancellationAfterFinalBragiChargeReadClosesAndDoesNotPublishOrCacheLateResult()
    {
        var info = Info(0x1bb5); var steps = Start(info);
        steps.AddRange(new[] { Read(64, 30), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 16)), Read(65, 500, CableReply(1)), Close(), Enumerate() });
        using var cancel = new CancellationTokenSource(); var test = new Replay(steps); int reads = 0;
        test.AfterRead = () => { if (++reads == 4) cancel.Cancel(); }; var provider = test.Provider();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0x2b42, 1, 513)]
    [InlineData(0x2b43, 0, 65)]
    public async Task SabreUsesOnlyBatteryThenChargeWithCorrectEndpointSizeAndPerRequestDrain(int pid, int endpoint, int size)
    {
        var steps = Start(Info(pid, 1)); AddSabre(steps, (byte)endpoint, size, 900, 1); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(90, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown);
        Assert.Equal(endpoint == 0 ? "USB cable" : "2.4 GHz receiver", status.Via); test.Complete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(9)]
    [InlineData(1001)]
    public async Task SabreInvalidBatteryNeverAsksChargeOrTriesModeLogin(int raw)
    {
        var steps = Start(Info(0x2b42, 1)); steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 15)));
        steps.Add(Read(513, 600, SabreReply(1, (ushort)raw))); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task SabreRefusedBatteryAckStopsWithoutChargeOrOtherCommands()
    {
        var steps = Start(Info(0x2b42, 1)); steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 15)));
        steps.Add(Read(513, 600, Packet(7, 1, 0, 1, 2, 6, 0, 0))); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Fact]
    public async Task SabreForeignEndpointAndCommandNoiseCannotBecomeChargeAck()
    {
        var steps = Start(Info(0x2b42, 1)); steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 15))); steps.Add(Read(513, 600, SabreReply(1, 900)));
        steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 16)));
        steps.Add(Read(513, 600, Packet(8, 0, 0, 4, 13, 0, 0, 0, 0)));
        steps.Add(Read(513, 600, Packet(8, 1, 0, 1, 0x1b, 0, 1, 0, 0)));
        steps.Add(Read(513, 600, Packet(8, 1, 0, 1, 2, 0, 2, 0, 0))); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal(90, status.Level); Assert.False(status.Charging); Assert.True(status.ChargingKnown); test.Complete();
    }

    [Fact]
    public async Task SabreBothIdsAreQueriedButCableWinsOneIconAndUnknownChargeUsesCablePresence()
    {
        var receiver = Info(0x2b42, 1, path: "receiver"); var cable = Info(0x2b43, 1, path: "cable");
        var steps = new List<HidReplayStep> { Enumerate(receiver, cable), Open(cable, "cable") }; AddSabre(steps, 0, 65, 970, 0, "cable"); steps.Add(Close("cable"));
        steps.Add(Open(receiver, "receiver")); AddSabre(steps, 1, 513, 900, 2, "receiver"); steps.Add(Close("receiver"));
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync()); Assert.Equal("corsair:sabre-v3", status.Key); Assert.Equal(97, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown); test.Complete();
    }

    [Fact]
    public async Task CancellationAfterFinalSabreReplyClosesWithoutPublishing()
    {
        var steps = Start(Info(0x2b42, 1)); AddSabre(steps, 1, 513, 900, 1); steps.Add(Close());
        using var cancel = new CancellationTokenSource(); var test = new Replay(steps); int reads = 0;
        test.AfterRead = () => { if (++reads == 4) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => test.Provider().PollAsync(cancel.Token)); test.Complete();
    }

    [Fact]
    public void PublicRequestBuildersMatchIndependentCaptureLiterals()
    {
        Assert.Equal(Packet(65, 0, 2, 9, 2, 15), CorsairProvider.MakeRequest(9, 2, 15));
        Assert.Equal(Packet(65, 0, 9, 2, 15), CorsairProvider.BragiRequest());
        Assert.Equal(Packet(64, 2, 9, 2, 15), CorsairProvider.BragiSeRequest());
        Assert.Equal(Packet(64, 2, 8, 2, 15), CorsairProvider.Hs80UsbRequest());
        Assert.Equal(new byte[] { 0xc9, 0x64 }, CorsairProvider.VoidRequest());
        Assert.Equal(Packet(513, 0, 1, 1, 1, 2, 15), CorsairProvider.SabreV3Frame(15));
    }

    [Fact]
    public async Task BragiFinalChargeReadErrorClosesAndDiscardsThePartialBatteryResult()
    {
        var steps = new List<HidReplayStep> { Open(Info(0x1bb5)), Read(64, 30), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 15)), Read(65, 500, CableReply(830)), Send(Bragi(8, 16)), Read(65, 500) with { Failure = new IOException("removed during final charge reply") }, Close() };
        var test = new Replay(steps); Assert.Null(await test.Provider().QueryBragiAsync(Info(0x1bb5).Path, 7, 0x1bb5)); test.Complete();
    }

    [Fact]
    public async Task SabreFinalChargeReadErrorClosesButPreservesTheConfirmedLevelWithUnknownCharging()
    {
        var steps = Start(Info(0x2b42, 1)); steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 15))); steps.Add(Read(513, 600, SabreReply(1, 900)));
        steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 513, 16))); steps.Add(Read(513, 600) with { Failure = new IOException("removed during final charge reply") }); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(90, status.Level); Assert.False(status.Charging); Assert.False(status.ChargingKnown); test.Complete();
    }
    [Theory]
    [InlineData(false, null)]
    [InlineData(false, "opaque native refusal with unrelated text")]
    [InlineData(true, "another message that must never select a branch")]
    public async Task NativeNegativeWriteReachesSourced65ByteFallbackWithoutErrorTextHeuristics(bool cached, string? error)
    {
        var info = Info(0x2a08); var steps = new List<HidReplayStep> { Open(info) };
        foreach (byte cmd in new byte[] { 19, 18 }) { steps.Add(Send(Legacy(8, cmd)) with { Result = -1 }); steps.Add(Send(Legacy(8, cmd, true))); }
        steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 18)) with { Result = -1 }); steps.Add(Send(Legacy(9, 18, true)));
        steps.Add(Read(64, 500, [1])); steps.Add(Read(64, 30));
        steps.Add(Send(Legacy(9, 15)) with { Result = -1 }); steps.Add(Send(Legacy(9, 15, true)));
        steps.Add(Read(64, 500, LegacyReply(810))); steps.Add(Close());
        var script = new MockHidTransport(steps); var api = new ScriptedNativeApi(script, error);
        IHidTransport transport = new HidApiNative(api);
        if (cached) transport = new HidEnumerationCache(transport, Substitute.For<IHidPresenceSource>());
        var caps = Substitute.For<IGenericHidReportCaps>();
        var provider = new CorsairProvider(transport, reportCaps: caps, nativeWriteErrorsAsNegative: cached ? true : null);
        var response = await provider.QueryLegacyAsync(info.Path);
        Assert.Equal(81, CorsairProvider.ParseLevel(response)); Assert.Equal(1, api.Closed); Assert.Equal(4, api.ErrorReads);
        Assert.Empty(caps.ReceivedCalls()); script.AssertComplete();
    }
    // #729: the CORSAIR SLIPSTREAM v2 WIRELESS USB Receiver 1B1C:2B1B, laid out as in the reporter's
    // diagnostics; only its ff42:0001 collection on interface 1 is opened.
    private static HidDeviceInfo[] Slipstream2(string prefix = "") =>
    [
        Info(0x2b1b, 0, 0x0001, 0x02, prefix + "if0"), Info(0x2b1b, 1, 0xff42, 0x01, prefix + "if1"), Info(0x2b1b, 2, 0xff42, 0x02, prefix + "if2"),
        Info(0x2b1b, 3, 0x000c, 0x01, prefix + "if3a"), Info(0x2b1b, 3, 0x0001, 0x06, prefix + "if3b"),
    ];
    private static void AddSlipAsk(List<HidReplayStep> steps, byte prop, byte[] reply)
    { steps.Add(Read(513, 30)); steps.Add(Send(Sabre(1, 65, prop))); steps.Add(Read(513, 600, reply)); }
    private static byte[] SlipReply(ushort value, byte status = 0) => Packet(7, 1, 0, 1, 2, status, (byte)value, (byte)(value >> 8));

    [Theory]
    [InlineData(0x2b0f, "Corsair VANGUARD 96 Wireless", "keyboard")]
    [InlineData(0x2b1c, "Corsair NIGHTSWORD V2 Wireless", "mouse")]
    [InlineData(0x2bff, "Corsair wireless device (Slipstream)", "")]
    public async Task SlipstreamV2ReceiverReadsBatteryChargeThenProductIdOnEndpointOne(int pid, string name, string kind)
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep> { Enumerate(d), Open(d[1]) };
        AddSlipAsk(steps, 15, SlipReply(850)); AddSlipAsk(steps, 16, SlipReply(2)); AddSlipAsk(steps, 0x12, SlipReply((ushort)pid)); steps.Add(Close());
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("corsair:2b1b", name, kind, (int?)85, false, true, "2.4 GHz receiver"), (status.Key, status.Name, status.Kind, status.Level, status.Charging, status.ChargingKnown, status.Via));
        test.Complete();
    }

    // #860 review: the receiver's product id names the model, not the keyboard. A VANGUARD 96 on the receiver
    // and a second one on its cable keep two icons: the cable is read, the receiver's keyboard is not called
    // charging because the other one is plugged in, and when the receiver then goes silent (its keyboard
    // asleep) the cable that was already there does not take its icon; nor after the receiver answers again.
    // #956 review: nor does that cable erase the receiver's last level just because it is the same model. The
    // receiver's 64 % stays greyed next to the cable's own live 99 %, stays greyed after that cable is unplugged,
    // and goes live when the receiver answers again (the cable plugged back in by then, still on its own icon).
    [Fact]
    public async Task TwoVanguard96sOneOnTheReceiverAndOneOnItsCableKeepTheirOwnIcons()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        void Receiver(byte[] level, byte[]? charge = null, bool withCable = true)
        {
            HidDeviceInfo[] all = withCable ? [.. cable, .. d] : d;
            steps.Add(Enumerate(all)); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, level);
            if (charge is not null) { AddSlipAsk(steps, 16, charge); AddSlipAsk(steps, 0x12, SlipReply(0x2b0f)); }
            steps.Add(Close());
        }
        void Cable(ushort level) { steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(level)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable")); }
        Receiver(SlipReply(640), SlipReply(0, 6)); Cable(1000);
        Receiver([]); Cable(990);
        Receiver(SlipReply(0), withCable: false);
        Receiver(SlipReply(630), SlipReply(2)); Cable(980);
        var test = new Replay(steps); var provider = test.Provider();
        var first = await provider.PollAsync();
        var wireless = Assert.Single(first, s => s.Key == "corsair:2b1b"); var wired = Assert.Single(first, s => s.Key == "corsair:2b0f");
        Assert.Equal(((int?)64, false, false), (wireless.Level, wireless.Charging, wireless.ChargingKnown));
        Assert.Equal(((int?)100, true, "USB cable"), (wired.Level, wired.Charging, wired.Via));
        var second = (await provider.PollAsync()).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal([("corsair:2b0f", "Corsair VANGUARD 96 Wireless", "keyboard", (int?)99, true, false, true, true, "USB cable"),
            ("corsair:2b1b", "Corsair VANGUARD 96 Wireless", "keyboard", (int?)64, false, true, false, false, "2.4 GHz receiver")], second.Select(Shape));
        Assert.Contains("  battery: no level from the receiver; keeping 64% greyed (last answered 0 min ago); a cable of that model is on its own icon, not taken as this keyboard", provider.Diagnostics);
        var unplugged = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", "Corsair VANGUARD 96 Wireless", "keyboard", (int?)64, false, true, false, false, "2.4 GHz receiver"), Shape(unplugged));
        var third = await provider.PollAsync();
        Assert.Equal(["corsair:2b0f", "corsair:2b1b"], third.Select(s => s.Key).Order());
        var back = Assert.Single(third, s => s.Key == "corsair:2b1b");
        Assert.Equal(((int?)63, true, false, false, true), (back.Level, back.Online, back.Asleep, back.Charging, back.ChargingKnown));
        Assert.Equal((int?)98, Assert.Single(third, s => s.Key == "corsair:2b0f").Level);
        test.Complete();
    }

    // The handoff claim ends for good once the receiver answers while the cable is still plugged in (then it
    // is another keyboard): both are shown, and the cable keeps its own icon when the receiver falls silent again.
    // #956 review: that second keyboard no longer erases the receiver's last level (40 %), which stays greyed beside it.
    [Fact]
    public async Task AReceiverAnsweringNextToAHandedOffCableEndsTheClaim()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        void Cable(ushort level) { steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(level)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable")); }
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close()); Cable(520);
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(400)); AddSlipAsk(steps, 16, SlipReply(2)); AddSlipAsk(steps, 0x12, SlipReply(0x2b0f)); steps.Add(Close()); Cable(530);
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close()); Cable(540);
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal(("corsair:2b1b", "USB cable"), (Assert.Single(await provider.PollAsync()) is var s2 ? (s2.Key, s2.Via) : default));
        Assert.Equal(["corsair:2b0f", "corsair:2b1b"], (await provider.PollAsync()).Select(s => s.Key).Order());
        Assert.Equal([("corsair:2b0f", (int?)54, true, false), ("corsair:2b1b", (int?)40, false, true)],
            (await provider.PollAsync()).Select(s => (s.Key, s.Level, s.Online, s.Asleep)).OrderBy(s => s.Key, StringComparer.Ordinal));
        test.Complete();
    }

    // A cable that shows up polls after the receiver last answered (its keyboard asleep meanwhile) is not the
    // handoff: it keeps its own icon. #956 review: its identity is uncertain (same model is not the same keyboard),
    // so the receiver's last level (18 %) stays greyed next to it.
    [Fact]
    public async Task ACableAppearingLongAfterTheReceiversLastAnswerKeepsItsOwnIcon()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddReporterReceiverPoll(steps, d);
        for (int i = 0; i < 2; i++) { steps.Add(Enumerate(d)); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close()); }
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close());
        steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(520)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable"));
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        await provider.PollAsync(); await provider.PollAsync();
        Assert.Equal([("corsair:2b0f", (int?)52, true, false), ("corsair:2b1b", (int?)18, false, true)],
            (await provider.PollAsync()).Select(s => (s.Key, s.Level, s.Online, s.Asleep)).OrderBy(s => s.Key, StringComparer.Ordinal));
        test.Complete();
    }

    // Two cables of the same model can't say which one left the receiver: neither takes its icon. #860 review:
    // each also keeps its own key (corsair:2b0f and corsair:2b0f:2, the second named "(2)"), so they can't
    // collapse into one device downstream, and the second keeps its key when the first is unplugged.
    // #956 review: neither erases the receiver's last level (18 %), which stays greyed on corsair:2b1b throughout.
    [Fact]
    public async Task TwoCablesOfTheSameModelAfterTheReceiverFallsSilentKeepTheirOwnIcons()
    {
        var d = Slipstream2(); var a = Vanguard96Cable("a"); var b = Vanguard96Cable("b"); var steps = new List<HidReplayStep>();
        void Cable(HidDeviceInfo[] cable, ushort level) { steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(level)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable")); }
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate([.. b, .. a, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, []); steps.Add(Close());
        Cable(a, 520); Cable(b, 330);
        steps.Add(Enumerate([.. b, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close()); Cable(b, 320);
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        var second = await provider.PollAsync();
        Assert.Equal([("corsair:2b0f", "Corsair VANGUARD 96 Wireless", 52), ("corsair:2b0f:2", "Corsair VANGUARD 96 Wireless (2)", 33),
            ("corsair:2b1b", "Corsair VANGUARD 96 Wireless", 18)],
            second.Select(s => (s.Key, s.Name, s.Level.GetValueOrDefault())).OrderBy(s => s.Key, StringComparer.Ordinal));
        Assert.False(Assert.Single(second, s => s.Key == "corsair:2b1b").Online);
        var third = await provider.PollAsync();
        Assert.Equal([("corsair:2b0f:2", 32, true), ("corsair:2b1b", 18, false)],
            third.Select(s => (s.Key, s.Level.GetValueOrDefault(), s.Online)).OrderBy(s => s.Key, StringComparer.Ordinal));
        test.Complete();
    }

    // #860 review: the claim belongs to the receiver it was taken from. That receiver is swapped for another one
    // (another HID path) between two polls while the cable stays, and the new one is silent too: the cable goes
    // back to its own icon and stays there.
    [Fact]
    public async Task AReceiverSwappedForAnotherSilentOneEndsTheClaim()
    {
        var d = Slipstream2(); var other = Slipstream2("r2"); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        void Cable(ushort level) { steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(level)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable")); }
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, []); steps.Add(Close()); Cable(520);
        for (int i = 0; i < 2; i++) { steps.Add(Enumerate([.. cable, .. other])); steps.Add(Open(other[1])); AddSlipAsk(steps, 15, SlipReply(0)); steps.Add(Close()); Cable((ushort)(530 + 10 * i)); }
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal(("corsair:2b0f", 53), Assert.Single(await provider.PollAsync()) is var s3 ? (s3.Key, s3.Level.GetValueOrDefault()) : default);
        Assert.Equal("corsair:2b0f", Assert.Single(await provider.PollAsync()).Key);
        test.Complete();
    }

    // #729 test build 1, the reporter's two Diagnostics: on the receiver `01 00 01 02 00 b4 00 00` (18 %),
    // charge `02`, product id `0f 2b`; with the keyboard's cable in, the VANGUARD 96 shows up as 2B0F
    // (ff42:0001 on interface 2, ff42:0002 on interface 3) and the receiver gives no battery reply.
    private static HidDeviceInfo[] Vanguard96Cable(string prefix = "kb") =>
    [
        Info(0x2b0f, 0, 0x0001, 0x02, prefix + "0"), Info(0x2b0f, 1, 0x0001, 0x06, prefix + "1"),
        Info(0x2b0f, 2, 0xff42, 0x01, prefix + "2"), Info(0x2b0f, 3, 0xff42, 0x02, prefix + "3"),
    ];
    private static byte[] CableFrame(byte prop, int size = 1025) => Packet(size, 0, 0, 1, 0, 2, prop);
    private static void AddCableAsk(List<HidReplayStep> steps, byte prop, byte[] reply, int size = 1025)
    { steps.Add(Read(513, 30, null, "cable")); steps.Add(Send(CableFrame(prop, size), "cable")); steps.Add(Read(513, 600, reply, "cable")); }
    private static byte[] CableSlipReply(ushort value, byte status = 0) => Packet(7, 0, 0, 1, 2, status, (byte)value, (byte)(value >> 8));
    private static void AddReporterReceiverPoll(List<HidReplayStep> steps, HidDeviceInfo[] d)
    {
        steps.Add(Enumerate(d)); steps.Add(Open(d[1]));
        AddSlipAsk(steps, 15, Packet(8, 1, 0, 1, 2, 0, 0xb4, 0)); AddSlipAsk(steps, 16, Packet(8, 1, 0, 1, 2, 0, 2, 0));
        AddSlipAsk(steps, 0x12, Packet(8, 1, 0, 1, 2, 0, 0x0f, 0x2b)); steps.Add(Close());
    }

    [Fact]
    public async Task Vanguard96OnItsCableKeepsTheReceiversIconWhenTheReceiverFallsSilent()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, []); steps.Add(Close());
        steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(520)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable"));
        var test = new Replay(steps); var provider = test.Provider();
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", "Corsair VANGUARD 96 Wireless", (int?)18, false, true, "2.4 GHz receiver"), (first.Key, first.Name, first.Level, first.Charging, first.ChargingKnown, first.Via));
        var second = Assert.Single(await provider.PollAsync());
        Assert.Equal(("corsair:2b1b", "Corsair VANGUARD 96 Wireless", "keyboard", (int?)52, true, true, "USB cable"), (second.Key, second.Name, second.Kind, second.Level, second.Charging, second.ChargingKnown, second.Via));
        Assert.Contains("  shown on the receiver's icon: the receiver went silent as this cable appeared, and it last named this device", provider.Diagnostics);
        test.Complete();
    }

    [Fact]
    public async Task Vanguard96OnItsCableWithoutAnEarlierReceiverAnswerHasItsOwnIcon()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, []); steps.Add(Close());
        steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(1000)); AddCableAsk(steps, 16, CableSlipReply(3)); steps.Add(Close("cable"));
        var test = new Replay(steps); var status = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("corsair:2b0f", (int?)100, false, true, "USB cable"), (status.Key, status.Level, status.Charging, status.ChargingKnown, status.Via));
        test.Complete();
    }

    [Fact]
    public async Task Vanguard96OnItsCableWithNoReceiverPluggedInHasItsOwnIconAndTheCollectionsReportSize()
    {
        var cable = Vanguard96Cable(); var steps = new List<HidReplayStep> { Enumerate(cable), Open(cable[2], "cable") };
        AddCableAsk(steps, 15, CableSlipReply(770), 65); AddCableAsk(steps, 16, CableSlipReply(0, 6), 65); steps.Add(Close("cable"));
        var caps = Substitute.For<IGenericHidReportCaps>(); caps.Get(Arg.Any<byte[]>()).Returns(new HidReportLengths(65, 65, 0));
        var test = new Replay(steps); var status = Assert.Single(await test.Provider(caps).PollAsync());
        Assert.Equal(("corsair:2b0f", (int?)77, false, false), (status.Key, status.Level, status.Charging, status.ChargingKnown));
        test.Complete();
    }

    [Fact]
    public async Task AReceiverAtAnotherPathForgetsWhichDeviceTheOldOneNamed()
    {
        var d = Slipstream2(); var other = d.Select(i => i with { Path = Encoding.ASCII.GetBytes("new-" + Encoding.ASCII.GetString(i.Path)) }).ToArray();
        var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate([.. cable, .. other])); steps.Add(Open(other[1])); AddSlipAsk(steps, 15, []); steps.Add(Close());
        steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(520)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable"));
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Single(await provider.PollAsync());
        Assert.Equal("corsair:2b0f", Assert.Single(await provider.PollAsync()).Key);
        test.Complete();
    }

    [Fact]
    public async Task AnUnpluggedReceiverForgetsWhichDeviceItNamedEvenWhenOneComesBackAtTheSamePath()
    {
        var d = Slipstream2(); var cable = Vanguard96Cable(); var steps = new List<HidReplayStep>();
        AddReporterReceiverPoll(steps, d);
        steps.Add(Enumerate(cable)); steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(530)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable"));
        steps.Add(Enumerate([.. cable, .. d])); steps.Add(Open(d[1])); AddSlipAsk(steps, 15, []); steps.Add(Close());
        steps.Add(Open(cable[2], "cable")); AddCableAsk(steps, 15, CableSlipReply(540)); AddCableAsk(steps, 16, CableSlipReply(1)); steps.Add(Close("cable"));
        var test = new Replay(steps); var provider = test.Provider();
        Assert.Equal("corsair:2b1b", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal("corsair:2b0f", Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal("corsair:2b0f", Assert.Single(await provider.PollAsync()).Key);
        test.Complete();
    }

    [Fact]
    public async Task ACableThatGivesNoValidLevelIsNotAskedForChargeAndShowsNothing()
    {
        var cable = Vanguard96Cable(); var steps = new List<HidReplayStep> { Enumerate(cable), Open(cable[2], "cable") };
        AddCableAsk(steps, 15, CableSlipReply(0)); steps.Add(Close("cable"));
        var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(1001, 0)]
    [InlineData(850, 6)]
    public async Task SlipstreamV2WithoutAValidBatteryAnswerAsksNothingElse(int raw, byte ack)
    {
        var d = Slipstream2(); var steps = new List<HidReplayStep> { Enumerate(d), Open(d[1]) };
        AddSlipAsk(steps, 15, SlipReply((ushort)raw, ack)); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider().PollAsync()); test.Complete();
    }

    private static HidDeviceInfo Info(int pid, int iface = 4, int page = 0xff42, int usage = 1, string path = "fixture") => new(Encoding.ASCII.GetBytes(path), 0x1b1c, (ushort)pid, null, 0, null, "Corsair fixture", (ushort)page, (ushort)usage, iface);
    private static byte[] Packet(int length, params byte[] prefix) { var bytes = new byte[length]; prefix.CopyTo(bytes, 0); return bytes; }
    private static byte[] Legacy(byte endpoint, byte command, bool reportId = false) => reportId ? Packet(65, 0, 2, endpoint, 2, command) : Packet(64, 2, endpoint, 2, command);
    private static byte[] LegacyReply(ushort raw) => Packet(64, 1, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] Bragi(byte route, byte prop) => Packet(65, 0, route, 2, prop);
    private static byte[] BragiReply(ushort raw) => Packet(64, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] CableReply(ushort raw) => Packet(64, 0, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] SlotReply(byte slot, uint value) => Packet(64, slot, 2, 0, (byte)value, (byte)(value >> 8), (byte)(value >> 16), (byte)(value >> 24));
    // One slot read: the drain, the request, and the answer (null: nothing within the 500 ms window).
    private static void Ask(List<HidReplayStep> steps, byte target, byte prop, byte[]? reply) { steps.Add(Read(64, 30)); steps.Add(Send(Bragi(target, prop))); steps.Add(Read(65, 500, reply)); }
    // asks: 2 for a new id (two agreeing reads), 1 when it matches the id slot 1 settled on at the last poll.
    private static void AddHubSlot1(List<HidReplayStep> steps, ushort level, ushort confirm, int? product, byte? charge = null, int asks = 2)
    {
        steps.AddRange(new[] { Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(level)), Send(Bragi(9, 15)), Read(65, 500, BragiReply(confirm)) });
        if (charge is byte state) { steps.Add(Send(Bragi(9, 16))); steps.Add(Read(65, 500, BragiReply(state))); }
        if (product is int pid) for (int i = 0; i < asks; i++) Ask(steps, 9, 0x12, SlotReply(1, (uint)pid));
    }
    private static byte[] SeReply(ushort raw) => Packet(64, 1, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] Sabre(byte endpoint, int size, byte prop) => Packet(size, 0, endpoint, 1, 1, 2, prop);
    private static byte[] SabreReply(byte endpoint, ushort raw) => Packet(7, endpoint, 0, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static void AddLegacyHandshake(List<HidReplayStep> steps) { steps.Add(Send(Legacy(8, 19))); steps.Add(Send(Legacy(8, 18))); steps.Add(Read(64, 30)); steps.Add(Send(Legacy(9, 18))); steps.Add(Read(64, 500, [1])); steps.Add(Read(64, 30)); }
    private static void AddHs80(List<HidReplayStep> steps, byte target, ushort raw, string id = "device") { steps.Add(Read(64, 30, id: id)); steps.Add(Send(Packet(64, 2, target, 2, 15), id)); steps.Add(Read(64, 500, Packet(64, 1, (byte)(target - 8), 2, 0, (byte)raw, (byte)(raw >> 8)), id)); }
    private static void AddSabre(List<HidReplayStep> steps, byte endpoint, int size, ushort raw, byte charging, string id = "device") { steps.Add(Read(513, 30, id: id)); steps.Add(Send(Sabre(endpoint, size, 15), id)); steps.Add(Read(513, 600, SabreReply(endpoint, raw), id)); steps.Add(Read(513, 30, id: id)); steps.Add(Send(Sabre(endpoint, size, 16), id)); steps.Add(Read(513, 600, Packet(6, endpoint, 0, 1, 2, 0, charging), id)); }
    private static List<HidReplayStep> Start(HidDeviceInfo info) => [Enumerate(info), Open(info)];
    private static HidReplayStep Enumerate(params HidDeviceInfo[] infos) => new(HidReplayOperation.Enumerate) { VendorId = 0x1b1c, Devices = infos };
    private static HidReplayStep Open(HidDeviceInfo info, string id = "device") => new(HidReplayOperation.OpenPath) { Request = info.Path, DeviceId = id };
    private static HidReplayStep Send(byte[] request, string id = "device") => new(HidReplayOperation.Write) { DeviceId = id, Request = request, Result = request.Length };
    private static HidReplayStep Read(int length, int timeout, byte[]? response = null, string id = "device") => new(HidReplayOperation.Read) { DeviceId = id, Length = length, TimeoutMilliseconds = timeout, Response = response ?? [] };
    private static HidReplayStep Close(string id = "device") => new(HidReplayOperation.Close) { DeviceId = id };

    /// <summary>Exercise the actual HidApiNative CheckResult/SafeHandle boundary. A raw -1 is
    /// converted into IOException there; the provider's explicit native capability restores
    /// Python's negative write-result semantics without changing the shared transport.</summary>
    private sealed class ScriptedNativeApi(MockHidTransport script, string? error) : IHidApi
    {
        private IHidDevice? opened;
        public int Closed { get; private set; }
        public int ErrorReads { get; private set; }
        public nint Enumerate(ushort vid, ushort pid) => throw new InvalidOperationException("A direct source query must not enumerate.");
        public void FreeEnumeration(nint head) => throw new InvalidOperationException("No enumeration was acquired.");
        public nint OpenPath(byte[] nulTerminatedPath)
        {
            Assert.Equal(0, nulTerminatedPath[^1]);
            opened = script.OpenPath(nulTerminatedPath[..^1]); return 123;
        }
        public void Close(nint handle) { Assert.Equal((nint)123, handle); Closed++; opened!.Dispose(); }
        public int Write(nint handle, byte[] report) => opened!.Write(report);
        public int ReadTimeout(nint handle, byte[] buffer, int milliseconds)
        {
            var reply = opened!.Read(buffer.Length, milliseconds); reply.CopyTo(buffer, 0); return reply.Length;
        }
        public string? Error(nint handle) { ErrorReads++; return error; }
        public int SendFeatureReport(nint handle, byte[] report) => throw new InvalidOperationException("No sourced feature write.");
        public int GetFeatureReport(nint handle, byte[] buffer) => throw new InvalidOperationException("No sourced feature read.");
        public int SetNonBlocking(nint handle, int value) => throw new InvalidOperationException("No sourced blocking-mode change.");
        public int? GetReportDescriptor(nint handle, byte[] buffer) => throw new InvalidOperationException("No sourced descriptor query.");
    }
    private sealed class Clock : IClock
    {
        public long Milliseconds { get; set; }
        public double UnixSeconds => 1000 + Milliseconds / 1000d;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Milliseconds += (long)delay.TotalMilliseconds; return ValueTask.CompletedTask; }
    }
    /// <summary>Source fake behavior: drain/available replies return immediately; an empty blocking
    /// reply consumes its requested timeout. The monotonic origin is zero, independently of wall time.</summary>
    private sealed class Replay(IEnumerable<HidReplayStep> steps) : IHidTransport
    {
        private readonly MockHidTransport inner = new(steps);
        public Clock Time { get; } = new(); public Action? AfterRead { get; set; }
        public CorsairProvider Provider(IGenericHidReportCaps? caps = null) => new(this, Time, caps, () => Time.Milliseconds / 1000d);
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new Device(inner.OpenPath(path), this);
        public void Complete() => inner.AssertComplete();
        private sealed class Device(IHidDevice device, Replay replay) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => device.Write(report);
            public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) => device.GetFeatureReport(reportId, length);
            public byte[] Read(int length, int timeoutMilliseconds) { var result = device.Read(length, timeoutMilliseconds); if (result.Length == 0 && timeoutMilliseconds != 30) replay.Time.Milliseconds += timeoutMilliseconds; replay.AfterRead?.Invoke(); return result; }
            public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
            public HidReportLengths? GetReportLengths() => device.GetReportLengths();
            public void Dispose() => device.Dispose();
        }
    }
}



