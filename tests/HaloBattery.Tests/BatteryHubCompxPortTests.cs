using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// CompX-layout ids ported from BatteryHub 1.1.4 (krisgfx9/Wireless-Device-Battery-Monitor
// @ 1f964ae1, GPL-3.0; protocol reference only): src/drivers/chimera.cpp, kysona.cpp and
// vgn_table.inc / vgn_protocol.cpp. Every receiver is polled through the full provider with
// the layout BatteryHub documents: the FF02:0002 vendor collection on interface 1 (17-byte
// report 8). A standard mouse collection on interface 0 is added to each layout so the tests
// prove only the vendor collection is opened.
public sealed class BatteryHubCompxPortTests
{
    private static HidDeviceInfo Mouse(int vid, int pid) => Info(vid, pid, "mouse", page: 1, usage: 2, iface: 0);

    private static async Task<HaloBattery.Core.Abstractions.DeviceStatus> PollOne(int vid, int pid, byte[] reply, string? product = null)
    {
        var control = Info(vid, pid, product: product); var steps = new List<HidReplayStep>();
        Poll(steps, [Mouse(vid, pid), control], (v, sonix) => { if (v == vid && !sonix) Query(steps, control, reply); });
        var t = new PulsarTestTransport(steps); var status = Assert.Single(await t.Provider().PollAsync()); t.Complete(); return status;
    }

    [Theory]
    // chimera.cpp: Chimera V2, "--dump shows 3554:F512 on FF02:0002 17/17/0" (hardware-tested there).
    [InlineData(0x3554, 0xf512, "Chimera V2 (2.4 GHz)")]
    // kysona.cpp: VXE Dragonfly R1 receiver (#69), HECATE G5M PRO dongle, HATOR Quasar 3 receivers.
    [InlineData(0x3554, 0xf58e, "VXE Dragonfly R1 (2.4 GHz)")]
    [InlineData(0x35bb, 0xd3fb, "HECATE mouse (2.4 GHz)")]
    [InlineData(0x379a, 0x3328, "HATOR Quasar 3 PRO")]
    [InlineData(0x379a, 0x0cec, "HATOR Quasar 3 Ultra")]
    [InlineData(0x379a, 0x3319, "HATOR Quasar 3 Ultima")]
    // vgn_table.inc: VGN "Da" family receivers (FF02, usage 2, report id 8, receiver = true).
    [InlineData(0x3554, 0xf503, "VGN mouse (2.4 GHz)")]
    [InlineData(0x3554, 0xf50b, "VGN mouse (2.4 GHz)")]
    [InlineData(0x3554, 0xfb3e, "VGN Y2 Ultra (2.4 GHz)")]
    [InlineData(0x3554, 0xfb49, "VGN mouse (USB receiver)")]
    [InlineData(0x3554, 0xfb4a, "VGN UFO Pro (2.4 GHz)")]
    [InlineData(0x3554, 0xfb4b, "VGN UFO Ultra (2.4 GHz)")]
    [InlineData(0x3554, 0xfb50, "VGN F1 SE (2.4 GHz)")]
    [InlineData(0x3554, 0xfb52, "VGN Y2 Master (2.4 GHz)")]
    [InlineData(0x3554, 0xfb54, "VGN Y2 Pro Max (2.4 GHz)")]
    [InlineData(0x3554, 0xfb56, "VGN F2 Master (2.4 GHz)")]
    [InlineData(0x3554, 0xfb58, "VGN mouse (USB receiver)")]
    [InlineData(0x391d, 0x102d, "VGN Dragonfly F2 MasterGT (2.4 GHz)")]
    [InlineData(0x391d, 0x1039, "VGN Dragonfly 3 MINI SE+ (2.4 GHz)")]
    [InlineData(0x391d, 0x1a05, "VGN mouse (USB receiver)")]
    [InlineData(0x391d, 0x1a1a, "VGN Dragonfly 3 MasterGT (2.4 GHz)")]
    [InlineData(0x391d, 0x1a2f, "VGN Dragonfly Y2 V2 MasterGT (2.4 GHz)")]
    [InlineData(0x391d, 0x1a30, "VGN Dragonfly F2 Turbo (2.4 GHz)")]
    [InlineData(0x391d, 0x1a31, "VGN Dragonfly F2 Turbo+ (2.4 GHz)")]
    [InlineData(0x391d, 0x1a32, "VGN Dragonfly F1 V2 SE+ (2.4 GHz)")]
    public async Task PortedReceiverIsReadOnlyOnItsControlCollection(int vid, int pid, string name)
    {
        // chimera.cpp's reply layout: [08 04 00 00 00 status percent charging mv_hi mv_lo ..],
        // status 02, with the 0x55 checksum in byte 16.
        var r = await PollOne(vid, pid, Power(64, 1, 3950));
        Assert.Equal(($"pulsar:{vid:x4}{pid:x4}", name, (int?)64, true, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
    }

    [Fact]
    public async Task VgnDaReplyFromBatteryHubsTestFrameIsReadWithTheCompxChecksum()
    {
        // tests/vgn_protocol_test.cpp Da frame: 08 04 00 00 00 00 57 00 0F 8C (87 %, not charging,
        // 3980 mV). BatteryHub's decoder ignores the trailing byte; Halo keeps the CompX 0x55
        // checksum check, so the same bytes are framed here as a 17-byte report with it.
        byte[] frame = Packet(17, 0x08, 0x04, 0, 0, 0, 0, 87, 0, 0x0f, 0x8c); frame[16] = (byte)((0x55 - frame[..16].Sum(b => b)) & 255);
        var r = await PollOne(0x391d, 0x1a1a, frame);
        Assert.Equal((87, false), (r.Level, r.Charging));
    }

    [Fact]
    public async Task VgnDaReplyWithoutAValidChecksumIsNotShown()
    {
        var control = Info(0x3554, 0xfb52); var steps = new List<HidReplayStep>();
        byte[] frame = Packet(17, 0x08, 0x04, 0, 0, 0, 0, 87, 0, 0x0f, 0x8c);
        // The bad frame is skipped like any other event; the next read is empty and ends the query.
        Poll(steps, [control], (v, sonix) => { if (v == 0x3554 && !sonix) steps.AddRange([Open(control), Read(timeout: 30), Write(PowerRequest()), Read(reply: frame), Read(), Close()]); });
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }

    [Theory]
    // Siblings that are not in any table: a VGN cable id (vgn_table.inc receiver = false), the
    // other HATOR ids (Rongyuan receivers per kysona.cpp) and a neighbouring Chimera id.
    [InlineData(0x3554, 0xfb3d)] [InlineData(0x391d, 0x1a33)] [InlineData(0x379a, 0x1804)] [InlineData(0x3554, 0xf513)]
    public async Task UnlistedSiblingIdIsNeverOpened(int vid, int pid)
    {
        var steps = new List<HidReplayStep>(); Poll(steps, [Mouse(vid, pid), Info(vid, pid)]);
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }

    // kysona.cpp IsIoMouseFb40 and tests/kysona_fb40_test.cpp: the IO Aurora Pro receiver lists
    // FF02:0002 (17-byte input/output) and FF04:0002 (8-byte feature only) on interface 1.
    private static (HidDeviceInfo Control, HidDeviceInfo Feature) Fb40(string product = "IO Aurora Pro 8K Receiver") =>
        (Info(0x3554, 0xfb40, "hid#vid_3554&pid_fb40&mi_01&col01#7&abc&0&0000#{hid}", product: product),
         Info(0x3554, 0xfb40, "hid#vid_3554&pid_fb40&mi_01&col02#7&abc&0&0001#{hid}", page: 0xff04, usage: 2, product: product));

    private static void Layout(PulsarTestTransport t, HidDeviceInfo control, HidDeviceInfo feature, HidReportLengths controlLengths, HidReportLengths featureLengths)
    { t.Caps.Lengths[Convert.ToHexString(control.Path)] = controlLengths; t.Caps.Lengths[Convert.ToHexString(feature.Path)] = featureLengths; }

    [Theory]
    [InlineData("IO Aurora Pro 8K Receiver", "IO Aurora Pro (8K receiver)")]
    [InlineData("2.4G Wireless Receiver", "IO mouse (8K receiver)")]
    public async Task IoFb40MouseLayoutIsReadAndNamedOnlyFromTheAuroraProProductString(string product, string name)
    {
        var (control, feature) = Fb40(product); var steps = new List<HidReplayStep>();
        Poll(steps, [Mouse(0x3554, 0xfb40), control, feature], (v, sonix) => { if (v == 0x3554 && !sonix) Query(steps, control, Power(73), id: "ctl"); });
        var t = new PulsarTestTransport(steps); Layout(t, control, feature, new(17, 17, 0), new(0, 0, 8));
        var r = Assert.Single(await t.Provider().PollAsync()); t.Complete();
        Assert.Equal(("pulsar:3554fb40", name, (int?)73, false, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Kind));
    }

    [Theory]
    [InlineData(20, 20, 8, true)]    // BY keyboard receiver: 20-byte FF02 reports
    [InlineData(17, 17, 16, true)]   // feature collection of another size
    [InlineData(17, 17, 8, false)]   // no FF04:0002 collection at all
    public async Task IoFb40KeyboardOrUnknownLayoutGetsNoFrame(int input, int output, int feature, bool withFeature)
    {
        var (control, featureInfo) = Fb40("2.4G Wireless Receiver"); var steps = new List<HidReplayStep>();
        HidDeviceInfo[] infos = withFeature ? [control, featureInfo] : [control];
        Poll(steps, infos);
        var t = new PulsarTestTransport(steps); Layout(t, control, featureInfo, new(input, output, 0), new(0, 0, feature));
        var p = t.Provider(); Assert.Empty(await p.PollAsync()); t.Complete();
        Assert.Contains(p.Diagnostics, line => line.Contains("not the IO mouse receiver layout", StringComparison.Ordinal));
    }

    // atk_bitmouse.cpp: the VXE R1 NK on its USB-C cable (373B:124C) answers the NANO dongle's
    // NearLink frames (command 07 level, 0F charging, target 01) on FF05:0001 and reports under
    // the dongle's key; the cable is asked first.
    [Fact]
    public async Task VxeR1NkCableIsReadFirstUnderTheNanoDongleKeyAndUnplugRestoresTheDongleName()
    {
        var cable = Info(0x373b, 0x124c, "cable", page: 0xff05, usage: 1); var dongle = Info(0x373b, 0x1216, "dongle", page: 0xff05, usage: 1);
        var steps = new List<HidReplayStep>();
        Poll(steps, [Mouse(0x373b, 0x124c), cable, dongle], (v, sonix) => { if (v == 0x373b && !sonix) { BitQuery(steps, cable, 77, 1, "cable"); BitQuery(steps, dongle, 60, 0, "dongle"); } });
        Poll(steps, [dongle], (v, sonix) => { if (v == 0x373b && !sonix) steps.AddRange([Open(dongle, "dongle"), Read(64, 30, id: "dongle"), Write(BitRequest(), "dongle"), .. Enumerable.Repeat(Read(64, 100, id: "dongle"), 7), Close("dongle")]); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        var wired = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:373b1216", "VXE R1 NK (wired)", (int?)77, true), (wired.Key, wired.Name, wired.Level, wired.Charging));
        Assert.Contains("    already read on its cable this poll; not used", p.Diagnostics);
        var grey = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal(("pulsar:373b1216", "ATK VXE NK mouse (2.4 GHz)", (int?)77, false, false), (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online));
    }

    [Fact]
    public async Task IoFb40CannotBorrowAFeatureCollectionFromAnotherReceiver()
    {
        var (control, feature) = Fb40();
        feature = feature with { Path = "hid#vid_3554&pid_fb40&mi_01&col02#7&def&0&0001#{hid}"u8.ToArray() };
        var steps = new List<HidReplayStep>();
        Poll(steps, [control, feature]);
        var t = new PulsarTestTransport(steps);
        Layout(t, control, feature, new(17, 17, 0), new(0, 0, 8));
        Assert.Empty(await t.Provider().PollAsync());
        t.Complete();
    }

    [Fact]
    public async Task IoFb40OpensOnlyTheControlThatPassedLayoutChecks()
    {
        var (control, feature) = Fb40();
        var steps = new List<HidReplayStep>();
        Poll(steps, [Info(0x3554, 0xfb40, "other", iface: 2), control, feature],
            (v, sonix) => { if (v == 0x3554 && !sonix) Query(steps, control, Power(73), id: "ctl"); });
        var t = new PulsarTestTransport(steps);
        Layout(t, control, feature, new(17, 17, 0), new(0, 0, 8));
        Assert.Equal(73, Assert.Single(await t.Provider().PollAsync()).Level);
        t.Complete();
    }

    [Fact]
    public async Task IoFb40WithUnknownReportLengthsGetsNoFrame()
    {
        var (control, feature) = Fb40(); var steps = new List<HidReplayStep>(); Poll(steps, [control, feature]);
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }
}
