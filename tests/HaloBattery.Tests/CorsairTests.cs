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
public sealed class CorsairTests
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
        Assert.Equal(153, providers.Count); Assert.Single(providers.OfType<CorsairProvider>());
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
    public void BragiRoutesAreTheExactSourcedPerPidOrder(int pid, string hex)
    {
        Assert.Equal(Convert.FromHexString(hex).Select(value => (int)value), CorsairProvider.Routes(pid).Select(value => (int)value));
    }

    // #764: the reporter's 2B00 receiver lists FF42:0001 on interface 1 and FF42:0002 on interface 2,
    // with mouse/keyboard collections on 0, 3 and 4. Only FF42:0001 is opened; route 09 is asked the
    // level twice and then the charge property 10 (2 = on battery).
    [Fact]
    public async Task ScimitarEliteSeReceiverIsReadOnItsFf42Collection()
    {
        HidDeviceInfo[] infos =
        [
            Info(0x2b00, 0, 0x0001, 0x0002, "mouse"), Info(0x2b00, 1, 0xff42, 1, "bragi"), Info(0x2b00, 2, 0xff42, 2, "notice"),
            Info(0x2b00, 3, 0x0001, 0x0006, "kbd"), Info(0x2b00, 4, 0x000c, 0x0001, "consumer"),
        ];
        var steps = new List<HidReplayStep> { Enumerate(infos), Open(infos[1]), Read(64, 30), Send(Bragi(9, 15)), Read(65, 500, BragiReply(780)),
            Send(Bragi(9, 15)), Read(65, 500, BragiReply(781)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(2)), Close() };
        var test = new Replay(steps); var result = Assert.Single(await test.Provider().PollAsync());
        Assert.Equal(("corsair:2b00", "Corsair Scimitar Elite Wireless SE", 78, false, "mouse"), (result.Key, result.Name, result.Level.GetValueOrDefault(), result.Charging, result.Kind));
        test.Complete();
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
            Send(Bragi(9, 15)), Read(65, 500, BragiReply((ushort)raw)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(3)), Close() };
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
            Send(Bragi(9, 15)), Read(65, 500, BragiReply(3)), Send(Bragi(9, 16)), Read(65, 500, BragiReply(3)), Close() };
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
    private static HidDeviceInfo Info(int pid, int iface = 4, int page = 0xff42, int usage = 1, string path = "fixture") => new(Encoding.ASCII.GetBytes(path), 0x1b1c, (ushort)pid, null, 0, null, "Corsair fixture", (ushort)page, (ushort)usage, iface);
    private static byte[] Packet(int length, params byte[] prefix) { var bytes = new byte[length]; prefix.CopyTo(bytes, 0); return bytes; }
    private static byte[] Legacy(byte endpoint, byte command, bool reportId = false) => reportId ? Packet(65, 0, 2, endpoint, 2, command) : Packet(64, 2, endpoint, 2, command);
    private static byte[] LegacyReply(ushort raw) => Packet(64, 1, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] Bragi(byte route, byte prop) => Packet(65, 0, route, 2, prop);
    private static byte[] BragiReply(ushort raw) => Packet(64, 1, 2, 0, (byte)raw, (byte)(raw >> 8));
    private static byte[] CableReply(ushort raw) => Packet(64, 0, 2, 0, (byte)raw, (byte)(raw >> 8));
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



