using System.Collections.Concurrent;
using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

/// <summary>Headset ids and the Barracuda X notification reading ported from qu1ncky/BatteryTray
/// (src/providers/headset.rs, devices/usb_headsets.rs, devices/centurion.rs, devices/razer_audio.rs, barracuda.rs
/// @0d0cb99, MIT; facts only). None of these is tested on hardware.</summary>
public sealed class BtHeadsetsTests
{
    // ---- SteelSeries Arctis 9, later revision (12C4) -------------------------------------------------------------

    [Fact]
    public async Task Arctis9Revision12C4IsReadWithTheArctis9ExchangeOnInterface0()
    {
        var transport = new BhPortTransport(Info(0x1038, 0x12c4, "if0", 0xff00, 1, 0), Info(0x1038, 0x12c4, "if1", 0xff00, 1, 1));
        var device = transport.Device("if0", [[0xaa, 1, 0, 0x8a, 1]]);
        var status = Assert.Single(await new SteelSeriesProvider(transport, transport.Clock).PollAsync());
        // (0x8a - 0x64) * 100 / 54 = 70; byte 4 = 1 charging.
        Assert.Equal(("steelseries:12c4", "Arctis 9", 70, true), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging));
        Assert.Equal(["if0"], transport.Opened);
        Assert.Equal(new byte[] { 0, 0x20 }, device.Writes[0]);
    }

    // ---- Jabra: the other Link 390 / Evolve2 65 Flex / Evolve3 75 variants --------------------------------------

    private static byte[] Gnp(byte source, byte seq, byte cls, byte op, params byte[] payload)
    {
        var frame = new byte[64]; frame[0] = 5; frame[2] = source; frame[3] = seq; frame[4] = (byte)(0xc0 | (6 + payload.Length)); frame[5] = cls; frame[6] = op;
        payload.CopyTo(frame, 7); return frame;
    }

    [Theory]
    [InlineData(0x2e50, 5, 4, "Jabra headset (Jabra Link 390)")]
    [InlineData(0x2e56, 5, 4, "Jabra headset (Jabra Link 390)")]
    [InlineData(0x2517, 1, 8, "Jabra Evolve2 65 Flex")]
    [InlineData(0x2518, 1, 8, "Jabra Evolve2 65 Flex")]
    [InlineData(0x2519, 1, 8, "Jabra Evolve2 65 Flex")]
    [InlineData(0x2546, 5, 8, "Jabra Evolve3 75")]
    [InlineData(0x2547, 5, 8, "Jabra Evolve3 75")]
    public async Task JabraVariantsAreAskedAtTheirGnpAddress(int pid, int usage, int address, string name)
    {
        var transport = new BhPortTransport(Info(0x0b0e, (ushort)pid, "consumer", 0x000c, 1, 3), Info(0x0b0e, (ushort)pid, "gnp", 0xff00, (ushort)usage, 3));
        // The name read answers with an empty name, so the table's name is shown.
        var device = transport.Device("gnp", [Gnp((byte)address, 0x20, 0x12, 2, 0, 64)]).Then(Gnp((byte)address, 0x21, 2, 0, 0));
        var status = Assert.Single(await new JabraProvider(transport).PollAsync());
        Assert.Equal(($"jabra:{pid:x4}", name, 64, false), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging));
        Assert.Equal(["gnp"], transport.Opened);
        Assert.All(device.Writes, write => Assert.Equal(address, write[1]));
    }

    // ---- HyperX: Cloud Flight 0951:1749 and 03F0:0E90, Cloud Alpha Wireless 0951:1743 / 1765 ---------------------

    private static byte[] FlightReply(int millivolts) { var r = new byte[20]; r[0] = 0x21; r[1] = 0xff; r[2] = 5; r[3] = (byte)(millivolts >> 8); r[4] = (byte)millivolts; return r; }

    [Theory]
    [InlineData("hyperx_cloud_flight", 0x0951, 0x1749)]
    [InlineData("hyperx_cloud_flight_hp", 0x03f0, 0x0e90)]
    public async Task CloudFlightIdsUseTheVoltageExchange(string definition, int vid, int pid)
    {
        var transport = new BhPortTransport(Info((ushort)vid, (ushort)pid, "flight", 0xff53, 0x0303, 3));
        var device = transport.Device("flight", [FlightReply(3900)]);
        var status = Assert.Single(await new GenericHidProtocolProvider(definition, transport).PollAsync());
        Assert.Equal(($"hyperx:{pid:x4}", "HyperX Cloud Flight Wireless", 82, false), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging));
        Assert.Equal("hyperx_cloud_flight", status.Source);
        Assert.Equal(new byte[] { 0x21, 0xff, 5 }, device.Writes[0][..3]);
        Assert.Equal([(ushort)vid], transport.Enumerated);
    }

    [Theory]
    [InlineData(0x1743)]
    [InlineData(0x1765)]
    public async Task CloudAlphaKingstonIdsUseTheLinkChargeBatteryExchanges(int pid)
    {
        var transport = new BhPortTransport(Info(0x0951, (ushort)pid, "alpha", 0xff43, 0x0202, 0));
        var device = transport.Device("alpha", [[0x21, 0xbb, 3, 2]]).Then([0x21, 0xbb, 0x0c, 1]).Then([0x21, 0xbb, 0x0b, 57]);
        var status = Assert.Single(await new GenericHidProtocolProvider("hyperx_alpha_kingston", transport).PollAsync());
        Assert.Equal(($"hyperx:{pid:x4}", "HyperX Cloud Alpha Wireless", 57, true), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging));
        Assert.Equal("hyperx_alpha_wireless", status.Source);
        Assert.Equal([0x03, 0x0c, 0x0b], device.Writes.Select(write => (int)write[2]));
        Assert.Equal([(ushort)0x0951], transport.Enumerated);
    }

    [Fact]
    public void SiblingDefinitionsCopyTheExchangesUnchangedAndLeaveTheOriginalVendorsAlone()
    {
        var flight = GenericHidDefinitions.Get("hyperx_cloud_flight"); var hp = GenericHidDefinitions.Get("hyperx_cloud_flight_hp");
        var alpha = GenericHidDefinitions.Get("hyperx_alpha_wireless"); var kingston = GenericHidDefinitions.Get("hyperx_alpha_kingston");
        Assert.Equal([0x0951], flight.VendorIds); Assert.Equal([0x03f0], hp.VendorIds);
        Assert.Equal([0x03f0], alpha.VendorIds); Assert.Equal([0x0951], kingston.VendorIds);
        Assert.Equal(("hyperx_cloud_flight", "hyperx_alpha_wireless"), (hp.ProviderName, kingston.ProviderName));
        var folder = Path.Combine(ProviderContractTests.FindRepository(), "src", "HaloBattery.Core", "Providers", "Definitions");
        System.Text.Json.Nodes.JsonNode Load(string name) => System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(folder, name + ".json")))!;
        var (f, h, a, k) = (Load("hyperx_cloud_flight"), Load("hyperx_cloud_flight_hp"), Load("hyperx_alpha_wireless"), Load("hyperx_alpha_kingston"));
        foreach (var part in new[] { "exchanges", "parsers", "curves" }) Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(f[part], h[part]), part);
        foreach (var part in new[] { "exchanges", "parsers" }) Assert.True(System.Text.Json.Nodes.JsonNode.DeepEquals(a[part], k[part]), part);
    }

    // ---- FIFINE HT6 (3142:00C3) -------------------------------------------------------------------------------

    private static BhPortTransport Ht6(out BhPortDevice device, params byte[][] replies)
    {
        var transport = new BhPortTransport(Info(0x3142, 0x00c3, "ff82", 0xff82, 1, 3), Info(0x3142, 0x00c3, "ff90", 0xff90, 1, 3), Info(0x3142, 0x00c4, "other", 0xff90, 1, 3));
        device = transport.Device("ff90", replies); return transport;
    }

    [Theory]
    [InlineData(2, false, false)]
    [InlineData(3, true, false)]
    [InlineData(4, true, true)]
    public async Task FifineHt6TakesTheX9StatusRequestAndMHubStates(byte state, bool charging, bool full)
    {
        var transport = Ht6(out var device, [0x55, 0x65, 77, state]);
        var status = Assert.Single(await new FifineHt6Provider(transport, transport.Clock).PollAsync());
        Assert.Equal(("fifine:3142:00c3", "FIFINE HT6", 77, charging, full, true, "mchose_v9"), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging, status.Full, status.ChargingKnown, status.Source));
        Assert.Equal(["ff90"], transport.Opened); Assert.Equal([(ushort)0x3142], transport.Enumerated);
        var request = new byte[64]; request[0] = 0x55; request[1] = 0x65; request[2] = 1; Assert.Equal(request, Assert.Single(device.Writes));
    }

    [Fact]
    public async Task FifineHt6WaitsThroughOtherReportsAndUnknownStatuses()
    {
        var transport = Ht6(out _, [0x55, 0x0a, 0, 0], [0x55, 0x65, 50, 0x01], [0x55, 0x65, 0, 0], [0x55, 0x65, 63, 2]);
        Assert.Equal(63, Assert.Single(await new FifineHt6Provider(transport, transport.Clock).PollAsync()).Level);
    }

    [Fact]
    public async Task FifineHt6LostHeadsetKeepsTheLastLevelGreyedFor300Seconds()
    {
        var transport = Ht6(out var device, [0x55, 0x65, 77, 2]);
        var provider = new FifineHt6Provider(transport, transport.Clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        device.Then([0x55, 0x65, 0, 0x1a]); transport.Clock.Now += 100;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal((77, false, true, false), (held.Level.GetValueOrDefault(), held.Online, held.Asleep, held.ChargingKnown));
        device.Then([0x55, 0x65, 0, 0x1a]); transport.Clock.Now += 250;
        Assert.Empty(await provider.PollAsync());
        // Lost from the start: nothing to show.
        var fresh = Ht6(out _, [0x55, 0x65, 0, 0x1a]);
        Assert.Empty(await new FifineHt6Provider(fresh, fresh.Clock).PollAsync());
    }

    // ---- ASTRO A20 X on its cable (046D:0B2E) -----------------------------------------------------------------

    private static byte[] Centurion(params byte[] payload) { var r = new byte[64]; r[0] = 0x50; r[1] = 0x23; r[2] = (byte)(payload.Length + 1); payload.CopyTo(r, 4); return r; }

    [Theory]
    [InlineData(0, false)]
    [InlineData(2, true)]
    public async Task AstroA20XCableAsksTheBatteryFeatureDirectlyWithoutABridge(byte state, bool charging)
    {
        var transport = new BhPortTransport(Info(0x046d, 0x0b2e, "cable", 0xffa0, 1, 3), Info(0x046d, 0x0b2e, "consumer", 0x000c, 1, 3));
        var device = transport.Device("cable", [Centurion(0, 1, 6, 0, 0)]).Then(Centurion(6, 1, 64, 0, state));
        var status = Assert.Single(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("logitech-centurion:0b2e", "Logitech ASTRO A20 X", "USB cable", 64, charging, true), (status.Key, status.Name, status.Via, status.Level.GetValueOrDefault(), status.Charging, status.ChargingKnown));
        Assert.Equal(["cable"], transport.Opened);
        Assert.Equal(2, device.Writes.Count);
        Assert.Equal(new byte[] { 0x50, 0x23, 5, 0, 0, 1, 1, 4 }, device.Writes[0][..8]);
        Assert.Equal(new byte[] { 0x50, 0x23, 3, 0, 6, 1, 0 }, device.Writes[1][..7]);
    }

    [Fact]
    public async Task AstroA20XCableWithoutTheBatteryFeatureOrWithARefusalGivesNoStatus()
    {
        var missing = new BhPortTransport(Info(0x046d, 0x0b2e, "cable", 0xffa0, 1, 3));
        var device = missing.Device("cable", [Centurion(0, 1, 0, 0, 0)]);
        Assert.Empty(await new LogitechCenturionProvider(missing, missing.Clock).PollAsync()); Assert.Single(device.Writes);
        var refused = new BhPortTransport(Info(0x046d, 0x0b2e, "cable", 0xffa0, 1, 3));
        refused.Device("cable", [Centurion(0, 1, 6, 0, 0)]).Then(Centurion(0xff, 6, 1, 5));
        var provider = new LogitechCenturionProvider(refused, refused.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains(provider.Diagnostics, line => line.Contains("the battery feature refused the read", StringComparison.Ordinal));
    }

    [Fact]
    public async Task AstroA20XTransmitterAndCableAreBothAskedAndKeepTheirOwnKeys()
    {
        var transport = new BhPortTransport(Info(0x046d, 0x0b35, "transmitter", 0xffa0, 1, 3), Info(0x046d, 0x0b2e, "cable", 0xffa0, 1, 3));
        // Transmitter: bridge at 3, then the headset (away while it is on the cable) does not answer.
        transport.Device("transmitter", [Centurion(0, 1, 3, 0, 0)]).Then(Centurion(3, 0, 0, 0));
        transport.Device("cable", [Centurion(0, 1, 6, 0, 0)]).Then(Centurion(6, 1, 90, 0, 1));
        var status = Assert.Single(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("logitech-centurion:0b2e", 90, true), (status.Key, status.Level.GetValueOrDefault(), status.Charging));
        Assert.Equal(["transmitter", "cable"], transport.Opened);
    }

    // ---- Razer Kraken V4 Pro (0568 / 0567) and Kraken Kitty V3 Pro (0588 / 0587) ---------------------------------

    private static HidDeviceInfo Razer(ushort pid, string path, ushort page) => Info(0x1532, pid, path, page, 1, 3);

    [Theory]
    [InlineData(0x0568, 0xff00, 0x80, "Razer Kraken V4 Pro", "2.4 GHz receiver")]
    [InlineData(0x0567, 0xff14, 0x00, "Razer Kraken V4 Pro", "USB cable")]
    [InlineData(0x0588, 0xff14, 0x80, "Razer Kraken Kitty V3 Pro", "2.4 GHz receiver")]
    [InlineData(0x0587, 0xff00, 0x00, "Razer Kraken Kitty V3 Pro", "USB cable")]
    public async Task KrakenExtraModelsUseTheKrakenGetsOnTheirOwnKey(int pid, int page, int domain, string name, string via)
    {
        var transport = new BhPortTransport(Razer((ushort)pid, "ff13", 0xff13), Razer((ushort)pid, "vendor", (ushort)page));
        var device = transport.Device("vendor", [Golden.RazerMtkV3XKrakenAdapters.Reply(0, domain, 0x21, 66)]).Then(Golden.RazerMtkV3XKrakenAdapters.Reply(1, domain, 0x2a, 1));
        var status = Assert.Single(await new KrakenV4Provider(transport, transport.Clock).PollAsync());
        Assert.Equal(($"kraken_v4:{pid:x4}", name, via, 66, true, true), (status.Key, status.Name, status.Via, status.Level.GetValueOrDefault(), status.Charging, status.ChargingKnown));
        Assert.Equal(["vendor"], transport.Opened);
        Assert.Equal(new[] { domain, domain }, device.Writes.Select(write => (int)write[9]));
        Assert.Equal([0.02], transport.Clock.Delays);
    }

    [Fact]
    public async Task KrakenV4ProCableWithoutAChargingAnswerLeavesChargingUnknown()
    {
        var transport = new BhPortTransport(Razer(0x0567, "vendor", 0xff14));
        transport.Device("vendor", [Golden.RazerMtkV3XKrakenAdapters.Reply(0, 0, 0x21, 92)]).Then();
        var status = Assert.Single(await new KrakenV4Provider(transport, transport.Clock).PollAsync());
        Assert.Equal((92, false, false), (status.Level.GetValueOrDefault(), status.Charging, status.ChargingKnown));
    }

    [Fact]
    public async Task KrakenV4ProHubAndCableAreBothAskedAndTheHubWithoutItsHeadsetGivesNothing()
    {
        var transport = new BhPortTransport(Razer(0x0567, "cable", 0xff14), Razer(0x0568, "hub", 0xff00));
        transport.Device("cable", [Golden.RazerMtkV3XKrakenAdapters.Reply(0, 0, 0x21, 92)]).Then(Golden.RazerMtkV3XKrakenAdapters.Reply(1, 0, 0x2a, 1));
        transport.Device("hub", [Golden.RazerMtkV3XKrakenAdapters.Reply(2, 0x80, 0x21, 255)]);
        var status = Assert.Single(await new KrakenV4Provider(transport, transport.Clock).PollAsync());
        Assert.Equal("kraken_v4:0567", status.Key);
        Assert.Equal(["cable", "hub"], transport.Opened);
    }

    [Fact]
    public async Task KrakenExtraModelsNeverTouchOtherCollectionsAndTheBlackSharkReaderIgnoresThem()
    {
        var transport = new BhPortTransport(Razer(0x0568, "ff13", 0xff13), Razer(0x0588, "c", 0x000c));
        Assert.Empty(await new KrakenV4Provider(transport, transport.Clock).PollAsync());
        var blackshark = new BhPortTransport(Razer(0x0568, "vendor", 0xff00), Razer(0x0567, "cable", 0xff14));
        Assert.Empty(await new BlackSharkMtkProvider(blackshark, blackshark.Clock).PollAsync());
        Assert.Empty(transport.Opened); Assert.Empty(blackshark.Opened);
    }

    [Fact]
    public async Task KrakenExtraModelSilentKeepsItsLevelGreyedFor180Seconds()
    {
        var transport = new BhPortTransport(Razer(0x0588, "vendor", 0xff14));
        var device = transport.Device("vendor", [Golden.RazerMtkV3XKrakenAdapters.Reply(0, 0x80, 0x21, 40)]).Then(Golden.RazerMtkV3XKrakenAdapters.Reply(1, 0x80, 0x2a, 0));
        var provider = new KrakenV4Provider(transport, transport.Clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        device.Then(); transport.Clock.Now += 10;
        var held = Assert.Single(await provider.PollAsync()); Assert.Equal((40, false), (held.Level.GetValueOrDefault(), held.Online));
        device.Then(); transport.Clock.Now += 200;
        Assert.Empty(await provider.PollAsync());
    }
}

/// <summary>The Barracuda X (0552) notification reading: the headset's own level and charger state, heard on a second
/// read-only handle, win over the voltage estimate.</summary>
public sealed class BarracudaXNotificationTests
{
    // A RACE notification frame: 50 49, type 08, five bytes, payload length 4 (LE), payload [id 02 01 value].
    private static byte[] Notification(byte id, byte value) => [0x50, 0x49, 0x08, 0, 0, 0, 0, 0, 0x04, 0x00, id, 0x02, 0x01, value];
    private static byte[] Report(params byte[][] frames)
    {
        var body = frames.SelectMany(frame => frame).ToArray(); var report = new byte[64];
        report[0] = 1; report[1] = 0x80; report[2] = (byte)body.Length; body.CopyTo(report, 3); return report;
    }

    [Fact]
    public void NotificationsAreTakenFromMacronixReportsOnly()
    {
        Assert.Equal(new[] { ((byte)0x21, (byte)92), ((byte)0x2a, (byte)1) }, BarracudaXHeard.Notifications(Report(Notification(0x21, 92), Notification(0x2a, 1))));
        // An answer frame (type 01 / 00) is not a notification, and a frame longer than the report is cut off.
        Assert.Empty(BarracudaXHeard.Notifications(Golden.RazerBarracudaAdapters.XReply(6, 3, mv: 3975)));
        var cut = Report(Notification(0x21, 40)); cut[2] = 12; Assert.Empty(BarracudaXHeard.Notifications(cut));
        // Not 02 01 after the id, or the YS-Tech framing: not taken.
        var odd = Notification(0x21, 40); odd[11] = 3; Assert.Empty(BarracudaXHeard.Notifications(Report(odd)));
        odd = Notification(0x21, 40); odd[12] = 2; Assert.Empty(BarracudaXHeard.Notifications(Report(odd)));
        var answer = Notification(0x21, 40); answer[2] = 1; Assert.Empty(BarracudaXHeard.Notifications(Report(answer)));
        var ysTech = Report(Notification(0x21, 40)); ysTech[0] = 2; Assert.Empty(BarracudaXHeard.Notifications(ysTech));
        var noMarker = Report(Notification(0x21, 40)); noMarker[1] = 0; Assert.Empty(BarracudaXHeard.Notifications(noMarker));
    }

    [Fact]
    public void LinkEventsForgetTheLevelAndTheChargerAndOutOfRangeValuesAreIgnored()
    {
        // HeyOkay's review on PR #832: after a link reset the old level is no longer known, so it must not keep
        // overriding the poll's estimate. Both link values (01 back, 00 lost) forget it.
        var heard = new BarracudaXHeard();
        Assert.True(heard.Process(Report(Notification(0x21, 80), Notification(0x2a, 1))));
        Assert.Equal(((int?)80, (bool?)true, 2), heard.Snapshot());
        Assert.True(heard.Process(Report(Notification(0x20, 1))));
        Assert.Equal(((int?)null, (bool?)null, 3), heard.Snapshot());
        Assert.False(heard.Process(Report(Notification(0x21, 101), Notification(0x2a, 2), Notification(0x20, 2), Notification(0x55, 1))));
        Assert.Equal(((int?)null, (bool?)null, 3), heard.Snapshot());
        Assert.True(heard.Process(Report(Notification(0x2a, 0))));
        Assert.Equal(((int?)null, (bool?)false, 4), heard.Snapshot());
        Assert.True(heard.Process(Report(Notification(0x21, 70))));
        Assert.Equal(((int?)70, (bool?)false, 5), heard.Snapshot());
        Assert.True(heard.Process(Report(Notification(0x20, 0))));
        Assert.Equal(((int?)null, (bool?)null, 6), heard.Snapshot());
        // A new level in the same report right after the link event counts.
        Assert.True(heard.Process(Report(Notification(0x20, 1), Notification(0x21, 64))));
        Assert.Equal(((int?)64, (bool?)null, 8), heard.Snapshot());
    }

    private static readonly int[] ChargingVoltages = [4130, 4100, 4140, 4105, 4135, 4102, 4138];

    [Theory]
    [InlineData(false, 92, true)]
    [InlineData(true, 80, false)]
    public async Task TheHeadsetsOwnLevelAndChargerWinOverTheVoltageEstimate(bool listen, int level, bool charging)
    {
        // Old behaviour (no listener): the voltage samples say 92 % and charging. New: the headset said 80 % and
        // charger off, which wins while the listener keeps running.
        var fixture = new Golden.RazerBarracudaAdapters.Fixture(true); var transport = new ListenTransport(fixture);
        double mono = 0; var provider = new BarracudaXProvider(transport, fixture.Clock, new(), listen, () => mono);
        var events = listen ? transport.QueueListener(Report(Notification(0x21, 80), Notification(0x2a, 0))) : null;
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal((72, false), (first.Level.GetValueOrDefault(), first.Charging));
        if (events is not null) { events.Release(); await Until(() => events.Served == 1 && events.ReadsStarted >= 2); }
        fixture.Script(ChargingVoltages, 10);
        var second = Assert.Single(await provider.PollAsync());
        Assert.Equal((level, charging, true), (second.Level.GetValueOrDefault(), second.Charging, second.Online));
        Assert.Equal(listen ? 1 : 0, transport.ListenerOpens);
        Assert.Equal(listen ? 1 : 0, provider.Diagnostics.Count(line => line.Contains("the headset's own level 80% (voltage estimate 92%)", StringComparison.Ordinal)));
        fixture.Entries = []; Assert.Empty(await provider.PollAsync());
        if (events is not null) await Until(() => events.Disposed);
        Assert.All(transport.Listeners, device => Assert.Empty(device.Writes));
    }

    [Fact]
    public async Task AfterALinkResetThePollsEstimateShowsUntilTheHeadsetReportsANewLevel()
    {
        // HeyOkay's case (PR #832 review): the headset said 25 %, lost the link, charged away from the receiver and came
        // back without a new 21 event, while the receiver stayed attached and the same listener kept running.
        var fixture = new Golden.RazerBarracudaAdapters.Fixture(true); var transport = new ListenTransport(fixture);
        double mono = 0; var provider = new BarracudaXProvider(transport, fixture.Clock, new(), true, () => mono);
        var events = transport.QueueListener(Report(Notification(0x21, 25), Notification(0x2a, 0))); events.Release();
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        await provider.PollAsync(); await Heard(events, 1);
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray(), 10);
        var linked = Assert.Single(await provider.PollAsync());
        Assert.Equal((25, false, true), (linked.Level.GetValueOrDefault(), linked.Charging, linked.Online));

        // Link lost; the dongle stays, the poll gets no answer: the greyed row keeps the 25 % it showed.
        events.Push(Report(Notification(0x20, 0))); await Heard(events, 2);
        fixture.Replies = new();
        var away = Assert.Single(await provider.PollAsync());
        Assert.Equal((25, false), (away.Level.GetValueOrDefault(), away.Online));

        // Back on the link with no new 21: the poll's estimate (92 %, charging) shows, not the old 25 %.
        events.Push(Report(Notification(0x20, 1))); await Heard(events, 3);
        fixture.Script(ChargingVoltages, 19);
        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal((92, true, true), (back.Level.GetValueOrDefault(), back.Charging, back.Online));
        Assert.Contains(provider.Diagnostics, line => line.Contains("level none yet, charger unknown", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("the headset's own level", StringComparison.Ordinal));

        // The first new 21 (and its 2A) wins over the estimate again (72 %, not charging).
        events.Push(Report(Notification(0x21, 95), Notification(0x2a, 1))); await Heard(events, 4);
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray(), 28);
        var reported = Assert.Single(await provider.PollAsync());
        Assert.Equal((95, true, true), (reported.Level.GetValueOrDefault(), reported.Charging, reported.Online));
        Assert.Equal(1, transport.ListenerOpens);
        fixture.Entries = []; Assert.Empty(await provider.PollAsync()); await Until(() => events.Disposed);
    }

    /// <summary>Waits until the listener has been handed <paramref name="served"/> reports and has started the read
    /// after the last one, so that report has been taken.</summary>
    private static async Task Heard(ListenDevice events, int served)
    {
        await Until(() => events.Served == served); var started = events.ReadsStarted;
        await Until(() => events.ReadsStarted > started);
    }

    [Fact]
    public async Task TheListenerStopsAfterTheLeaseAndANewOneStartsEmpty()
    {
        var fixture = new Golden.RazerBarracudaAdapters.Fixture(true); var transport = new ListenTransport(fixture);
        double mono = 0; var provider = new BarracudaXProvider(transport, fixture.Clock, new(), true, () => Volatile.Read(ref mono));
        var events = transport.QueueListener(Report(Notification(0x21, 80))); events.Release();
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        await provider.PollAsync(); await Until(() => events.Served == 1 && events.ReadsStarted >= 2);
        Volatile.Write(ref mono, 899);
        await Task.Delay(50); Assert.False(events.Disposed);
        Volatile.Write(ref mono, 901);
        await Until(() => events.Disposed);
        // The next poll opens a fresh listener; nothing heard yet, so the voltage estimate is shown again.
        var next = transport.QueueListener(); next.Release();
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray(), 10);
        Assert.Equal(72, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(2, transport.ListenerOpens);
        fixture.Entries = []; await provider.PollAsync(); await Until(() => next.Disposed);
    }

    [Fact]
    public async Task AListenerReadErrorDropsWhatItHeard()
    {
        var fixture = new Golden.RazerBarracudaAdapters.Fixture(true); var transport = new ListenTransport(fixture);
        double mono = 0; var provider = new BarracudaXProvider(transport, fixture.Clock, new(), true, () => mono);
        var events = transport.QueueListener(Report(Notification(0x21, 80))); events.Release();
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray());
        await provider.PollAsync(); await Until(() => events.Served == 1 && events.ReadsStarted >= 2);
        events.Fail = true; await Until(() => events.Disposed);
        var next = transport.QueueListener(); next.Release();
        fixture.Script(Enumerable.Repeat(3975, 7).ToArray(), 10);
        Assert.Equal(72, Assert.Single(await provider.PollAsync()).Level);
        Assert.Contains(provider.Diagnostics, line => line.Contains("listener stopped", StringComparison.Ordinal));
        fixture.Entries = []; await provider.PollAsync(); await Until(() => next.Disposed);
    }

    private static async Task Until(Func<bool> condition)
    {
        for (int i = 0; i < 500 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition());
    }

    /// <summary>The golden Barracuda X fixture for the poll's own handle; the listener's handle (always opened first,
    /// on the polling thread) comes from a thread-safe fake queued by the test.</summary>
    private sealed class ListenTransport(Golden.RazerBarracudaAdapters.Fixture inner) : IHidTransport
    {
        private readonly Queue<ListenDevice> pending = new();
        public List<ListenDevice> Listeners { get; } = [];
        public int ListenerOpens { get; private set; }
        public ListenDevice QueueListener(params byte[][] reports) { var device = new ListenDevice(reports); pending.Enqueue(device); Listeners.Add(device); return device; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => inner.Enumerate(vendorId, productId);
        // The provider opens a (re)started listener's handle before its own exchange; a test queues a listener
        // device only right before the poll that starts one.
        public IHidDevice OpenPath(byte[] path)
        {
            if (pending.Count > 0) { ListenerOpens++; return pending.Dequeue(); }
            return inner.OpenPath(path);
        }
    }

    private sealed class ListenDevice(byte[][] reports) : IHidDevice
    {
        private readonly ConcurrentQueue<byte[]> queue = new(reports);
        private readonly ManualResetEventSlim gate = new(false);
        private int served, started;
        public volatile bool Disposed, Fail;
        public List<byte[]> Writes { get; } = [];
        public int Served => Volatile.Read(ref served);
        public int ReadsStarted => Volatile.Read(ref started);
        public void Release() => gate.Set();
        public void Push(byte[] report) => queue.Enqueue(report);
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Assert.Equal((64, 500), (length, timeoutMilliseconds)); Interlocked.Increment(ref started);
            if (Fail) throw new IOException("device removed");
            if (!gate.Wait(20)) return [];
            if (queue.TryDequeue(out var report)) { Interlocked.Increment(ref served); return report; }
            Thread.Sleep(5); return [];
        }
        public int Write(ReadOnlySpan<byte> report) { lock (Writes) Writes.Add(report.ToArray()); return report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("The listener never writes.");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("The listener never asks.");
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Not used.");
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Disposed = true;
    }
}
