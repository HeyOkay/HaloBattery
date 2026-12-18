using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Big-brand headsets ported from BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0, pinned at
// 1f964ae1) onto existing readers. Collection layouts and reply bytes come from BatteryHub's driver comments
// and its tests (tests/*_test.cpp at that commit); where a frame is rebuilt from BatteryHub's parser instead,
// the test says so. Every test polls the whole provider and checks that only the intended collection is written.
public sealed class BhHeadsetBrandsTests
{
    private static HidDeviceInfo Info(ushort vid, ushort pid, string path, ushort page, ushort usage, int iface, string? product = null) =>
        BhPortTransport.Info(vid, pid, path, page, usage, iface, product);
    private static byte[] Frame(int length, params byte[] head) { var frame = new byte[length]; head.CopyTo(frame, 0); return frame; }
    private static string Path(byte[] path) => Encoding.Latin1.GetString(path);

    // ---- ASTRO A50 X (astro.json) --------------------------------------------------------------------

    [Fact]
    public async Task AstroA50XReadsTheA50Gen5StatusOnItsFF32Collection()
    {
        // BatteryHub astro.cpp: interface 8, FF32:0074, 64-byte report 02; request 02 0C 03 00 06 0C,
        // reply 02 0C <len> 00 06 <handle> <percent> .. <charging>.
        var transport = new BhPortTransport(Info(0x046d, 0x0b0b, "consumer", 0x000c, 1, 0), Info(0x046d, 0x0b0b, "vendor", 0xff32, 0x74, 8));
        var device = transport.Device("vendor", [Frame(64, 2, 0x0c, 6, 0, 6, 0x0c, 80, 0, 1)]);
        var status = Assert.Single(await new GenericHidProtocolProvider("astro", transport, transport.Clock).PollAsync());
        Assert.Equal(("astro:0b0b", "Astro A50 X", 80, true, true), (status.Key, status.Name, status.Level, status.Charging, status.Online));
        Assert.Equal(["vendor"], transport.Opened);
        Assert.Equal(Frame(64, 2, 0x0c, 3, 0, 6, 0x0c), Assert.Single(device.Writes));
    }

    [Fact]
    public async Task AstroSiblingIdOrOtherCollectionGetsNoCommand()
    {
        var transport = new BhPortTransport(Info(0x046d, 0x0b0c, "sibling", 0xff32, 0x74, 8), Info(0x046d, 0x0b0b, "other", 0xff00, 1, 8));
        Assert.Empty(await new GenericHidProtocolProvider("astro", transport, transport.Clock).PollAsync());
        Assert.Empty(transport.Opened);
    }

    // ---- SteelSeries Arctis Nova Pro Wireless 225D / Nova Pro Omni 2290 -------------------------------

    [Fact]
    public async Task NovaProWireless225DReadsTheNovaProStatusAsApproximate()
    {
        // BatteryHub tests/steelseries_driver_test.cpp: 225D, interface 4 FFC0:0001, 06 B0 -> [6] = 4 of 8, [15] = 08.
        var transport = new BhPortTransport(Info(0x1038, 0x225d, "audio", 0x000c, 1, 0), Info(0x1038, 0x225d, "nova", 0xffc0, 1, 4));
        var reply = Frame(64, 6, 0xb0); reply[6] = 4; reply[15] = 8;
        var device = transport.Device("nova", [reply]);
        var status = Assert.Single(await new SteelSeriesProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("steelseries:225d", "Arctis Nova Pro Wireless", 50, false, "about 50%"), (status.Key, status.Name, status.Level, status.Charging, status.Approx));
        Assert.Equal(["nova"], transport.Opened);
        Assert.Equal(new byte[] { 6, 0xb0 }, Assert.Single(device.Writes));
    }

    [Theory]
    [InlineData(8, 2, 60, 60, true)]
    [InlineData(8, 0, 99, 100, false)]
    public async Task NovaProOmniReadsTheStatusBlockOnTheFFC0Collection(byte link, byte state, byte raw, int level, bool charging)
    {
        // BatteryHub steelseries_elite.cpp PollSteelSeriesOmni: 64-byte 01 B0 to FFC0:0001; reply [6] level
        // (99 = full), [14] 08 = linked, [15] 01 off / 02 charging. Frame built from that parser. Interface 3 also
        // carries an FF00 collection (HeadsetControl steelseries_arctis_nova_pro_omni.hpp); it is never written.
        var transport = new BhPortTransport(Info(0x1038, 0x2290, "ff00", 0xff00, 1, 3), Info(0x1038, 0x2290, "ffc0", 0xffc0, 1, 3));
        var reply = Frame(64, 1, 0xb0); reply[6] = raw; reply[14] = link; reply[15] = state;
        var device = transport.Device("ffc0", [reply]);
        var status = Assert.Single(await new SteelSeriesProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("steelseries:2290", "Arctis Nova Pro Omni", level, charging, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["ffc0"], transport.Opened);
        Assert.Equal(Frame(64, 1, 0xb0), Assert.Single(device.Writes));
    }

    [Theory]
    [InlineData(8, 1)]
    [InlineData(0, 0)]
    public async Task NovaProOmniHeadsetOffOrUnlinkedGivesNoStatus(byte link, byte state)
    {
        var transport = new BhPortTransport(Info(0x1038, 0x2290, "ffc0", 0xffc0, 1, 3));
        var reply = Frame(64, 1, 0xb0); reply[6] = 70; reply[14] = link; reply[15] = state;
        transport.Device("ffc0", [reply]);
        Assert.Empty(await new SteelSeriesProvider(transport, transport.Clock).PollAsync());
    }

    [Fact]
    public async Task NovaProOmni2270IsNotRead()
    {
        var transport = new BhPortTransport(Info(0x1038, 0x2270, "ffc0", 0xffc0, 1, 3));
        Assert.Empty(await new SteelSeriesProvider(transport, transport.Clock).PollAsync());
        Assert.Empty(transport.Opened);
    }

    // ---- Jabra Link 390 (2E51) and Evolve3 75 cable (2548) -------------------------------------------

    private static byte[] Gnp(byte source, byte seq, byte cls, byte op, params byte[] payload)
    {
        // BatteryHub tests/jabra_driver_test.cpp Frame(): 05 00 <src> <seq> C0|len <class> <op> <payload>.
        var frame = new byte[64]; frame[0] = 5; frame[2] = source; frame[3] = seq; frame[4] = (byte)(0xc0 | (6 + payload.Length)); frame[5] = cls; frame[6] = op;
        payload.CopyTo(frame, 7); return frame;
    }
    private static byte[] Name(string name) => [(byte)name.Length, .. Encoding.ASCII.GetBytes(name)];

    [Fact]
    public async Task Evolve3CableIsAskedAtAddress08OnTheUsage05Collection()
    {
        // BatteryHub jabra_driver_test: collections usage 01 and 05; the headset answers at 08 with [01][95].
        var transport = new BhPortTransport(Info(0x0b0e, 0x2548, "consumer", 0x000c, 1, 3), Info(0x0b0e, 0x2548, "col01", 0xff00, 1, 3), Info(0x0b0e, 0x2548, "col05", 0xff00, 5, 3));
        var device = transport.Device("col05", [Gnp(8, 0x20, 0x12, 2, 1, 95)]).Then(Gnp(8, 0x21, 2, 0, Name("Jabra Evolve3 75")));
        var status = Assert.Single(await new JabraProvider(transport).PollAsync());
        Assert.Equal(("jabra:2548", "Jabra Evolve3 75", 95, true), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(["col05"], transport.Opened);
        Assert.All(device.Writes, write => Assert.Equal(8, write[1]));
        Assert.Equal(new byte[] { 0x12, 2 }, device.Writes[0][5..7]);
    }

    [Fact]
    public async Task Link390On2E51IsAskedAtAddress04()
    {
        var transport = new BhPortTransport(Info(0x0b0e, 0x2e51, "link", 0xff00, 5, 3));
        var device = transport.Device("link", [Gnp(4, 0x20, 0x12, 2, 0, 60)]).Then(Gnp(4, 0x21, 2, 0, Name("Jabra Evolve2 65 Flex")));
        var status = Assert.Single(await new JabraProvider(transport).PollAsync());
        Assert.Equal(("jabra:2e51", "Jabra Evolve2 65 Flex", 60, false), (status.Key, status.Name, status.Level, status.Charging));
        Assert.All(device.Writes, write => Assert.Equal(4, write[1]));
    }

    [Fact]
    public async Task Link390HeadsetOffNakGivesNoStatusAndWrongUsageIsNotWritten()
    {
        var transport = new BhPortTransport(Info(0x0b0e, 0x2e51, "link", 0xff00, 5, 3), Info(0x0b0e, 0x2548, "other", 0xff00, 2, 3));
        transport.Device("link", [Gnp(4, 0x20, 0xfe, 0xf3)]);
        Assert.Empty(await new JabraProvider(transport).PollAsync());
        Assert.Equal(["link"], transport.Opened);
    }

    // ---- Corsair Void family ------------------------------------------------------------------------

    [Fact]
    public async Task VoidFamilyIdReadsC964OnFFC5AndUsesTheProductString()
    {
        // BatteryHub corsair.cpp PollVoid / HeadsetControl corsair_void_rich.hpp: C9 64 on FFC5:0001 interface 3,
        // reply 64 <..> <level | mic bit 7> B1 <status>; status 1-2 on battery, 4-5 charging, 0 offline.
        var transport = new BhPortTransport(Info(0x1b1c, 0x1b27, "ff00", 0xff00, 1, 0), Info(0x1b1c, 0x1b27, "ffc5", 0xffc5, 1, 3, "CORSAIR VOID PRO Wireless Gaming Headset"));
        var device = transport.Device("ffc5", [Frame(64, 0x64, 0, 0x80 | 72, 0xb1, 4)]);
        var status = Assert.Single(await new CorsairProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("corsair:void:1b27", "CORSAIR VOID PRO Wireless Gaming Headset", 72, true), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(["ffc5"], transport.Opened);
        Assert.Equal(new byte[] { 0xc9, 0x64 }, device.Writes[0]);
    }

    [Fact]
    public async Task VoidFamilyOfflineGivesNoStatusAndTheVendorIdAsProductIsNotRead()
    {
        var transport = new BhPortTransport(Info(0x1b1c, 0x0a14, "ffc5", 0xffc5, 1, 3), Info(0x1b1c, 0x1b1c, "bogus", 0xffc5, 1, 3));
        transport.Device("ffc5", [Frame(64, 0x64, 0, 50, 0xb1, 0)]);
        Assert.Empty(await new CorsairProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(["ffc5"], transport.Opened);
    }

    // ---- Logitech G522 LIGHTSPEED / ASTRO A20 X -----------------------------------------------------

    private static byte[] Centurion(params byte[] payload)
    {
        var frame = new byte[64]; frame[0] = 0x50; frame[1] = 0x23; frame[2] = (byte)(payload.Length + 1); payload.CopyTo(frame, 4); return frame;
    }

    [Theory]
    [InlineData(0x0b18, 3, "Logitech G522 LIGHTSPEED", 1, true)]
    [InlineData(0x0b35, 5, "Logitech ASTRO A20 X", 0, false)]
    [InlineData(0x0b18, 3, "Logitech G522 LIGHTSPEED", 3, true)]
    public async Task PrefixedCenturionHeadsetReadsBridgeFeatureAndBattery(int pid, int iface, string name, byte state, bool charging)
    {
        // BatteryHub logitech_centurion.cpp kModels (prefix 50 23) after HeadsetControl logitech_g522_lightspeed.hpp
        // (interface 3) / logitech_astro_a20x.hpp (interface 5), FFA0:0001. Replies built from BatteryHub's parser:
        // Root getFeature(0003) -> bridge 03; bridged getFeature(0104) -> index 02; battery -> [65][60][state].
        var transport = new BhPortTransport(Info(0x046d, (ushort)pid, "hidpp", 0xff43, 0x202, 2), Info(0x046d, (ushort)pid, "centurion", 0xffa0, 1, iface));
        var device = transport.Device("centurion", [Centurion(0, 1, 3, 0, 0)])
            .Then(Centurion(3, 0x11, 0, 0), Centurion(3, 0x10, 0, 6, 0, 0, 1, 2, 0, 3))
            .Then(Centurion(3, 0x10, 0, 6, 0, 2, 1, 65, 60, state));
        var status = Assert.Single(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(($"logitech-centurion:{pid:x4}", name, 65, charging, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["centurion"], transport.Opened);
        Assert.Equal(3, device.Writes.Count);
        Assert.Equal(Centurion(0, 1, 0, 3), device.Writes[0]);
        Assert.Equal(Centurion(3, 0x11, 0, 5, 0, 0, 1, 1, 4), device.Writes[1]);
        Assert.Equal(Centurion(3, 0x11, 0, 3, 0, 2, 1), device.Writes[2]);
    }

    [Fact]
    public async Task PrefixedCenturionHeadsetOffGivesNoStatusAndNeverTheProX2Fallback()
    {
        // The bridge event <bridge> 00 00 00 means the headset is disconnected.
        var transport = new BhPortTransport(Info(0x046d, 0x0b18, "centurion", 0xffa0, 1, 3));
        var device = transport.Device("centurion", [Centurion(0, 1, 3, 0, 0)]).Then(Centurion(3, 0, 0, 0));
        Assert.Empty(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(2, device.Writes.Count);
        Assert.DoesNotContain(device.Writes, write => write[0] == 0x51);
    }

    // ---- HyperX ids on existing readers ---------------------------------------------------------------

    private sealed class HxSession(HxFactory owner, string path) : IHyperXSession
    {
        private readonly Queue<byte[]> inbox = new();
        public int Write(ReadOnlySpan<byte> report)
        {
            var frame = report.ToArray(); owner.Writes.Add((path, frame));
            var (result, replies) = owner.Answer(path, frame); foreach (var reply in replies) inbox.Enqueue(reply); return result;
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature reports in these exchanges");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature reports in these exchanges");
        public byte[] GetInputReport(byte reportId, int length) { owner.InputReports.Add((path, reportId)); return []; }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            if (inbox.Count > 0) return inbox.Dequeue();
            if (owner.Clock is { } clock) clock.Now += timeoutMilliseconds / 1000.0;
            return [];
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public string Error() => "";
        public void Dispose() { }
    }
    private sealed class HxFactory(Func<string, byte[], (int, byte[][])> answer, BhPortClock? clock = null) : IHyperXSessionFactory
    {
        public BhPortClock? Clock { get; } = clock;
        public List<(string Path, byte[] Frame)> Writes { get; } = [];
        public List<(string Path, byte ReportId)> InputReports { get; } = [];
        public List<string> Opened { get; } = [];
        public (int, byte[][]) Answer(string path, byte[] frame) => answer(path, frame);
        public IHyperXSession Open(byte[] path) { Opened.Add(Path(path)); return new HxSession(this, Path(path)); }
    }

    [Fact]
    public async Task CloudStinger3AnswersTheCloud3SExchangeOnItsOutputCollection()
    {
        // BatteryHub hyperx.cpp Cloud3S: 0C 02 03 01 00 <cmd> on the 64/64-byte collection; 06 -> [6] %, 48 -> [6] state.
        var transport = new BhPortTransport(Info(0x03f0, 0x03c6, "ff13", 0xff13, 1, 3), Info(0x03f0, 0x03c6, "01c0", 0x01c0, 1, 3));
        var factory = new HxFactory((path, frame) => path != "01c0" ? (-1, []) : frame[5] == 6 ? (64, [Frame(64, 0x0c, 2, 3, 1, 0, 6, 77)]) : (64, [Frame(64, 0x0c, 2, 3, 1, 0, 0x48, 1)]));
        var status = Assert.Single(await new HyperXCloud3SProvider(transport, transport.Clock, factory).PollAsync());
        Assert.Equal(("hyperx:03c6", "HyperX Cloud Stinger 3 Wireless", 77, true), (status.Key, status.Name, status.Level, status.Charging));
        Assert.All(factory.Writes, write => Assert.Equal(0x0c, write.Frame[0]));
    }

    [Fact]
    public async Task CloudIICore069FReadsThe66ExchangeOnFF13()
    {
        // HaloBattery's Cloud II Core layout (FF13:0001); 66 89 -> [2..3] mV, [4] %; 66 8A -> [2] charging.
        var transport = new BhPortTransport(Info(0x03f0, 0x069f, "consumer", 0x000c, 1, 0), Info(0x03f0, 0x069f, "ff13", 0xff13, 1, 3));
        var factory = new HxFactory((path, frame) => frame[1] == 0x89 ? (62, [Frame(64, 0x66, 0x89, 0x0f, 0x3c, 64)]) : (62, [Frame(64, 0x66, 0x8a, 0)]));
        var status = Assert.Single(await new HyperXCloud3Provider(transport, transport.Clock, factory).PollAsync());
        Assert.Equal(("hyperx:069f", "HyperX Cloud II Core Wireless", 64, false), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(["ff13", "ff13"], factory.Opened);
    }

    [Fact]
    public async Task CloudFlightForPlayStationReadsTheCloudIIRequestOnFF90()
    {
        // BatteryHub hyperx.cpp Cloud2 (0C8C in the same table entry): 06 FF BB <cmd> on FF90:0303; 02 -> [7] %, 03 -> [4].
        // Level frame from esdedev/nogenuity's hid.log as quoted by BatteryHub (06 FF BB 02 00 0F 12 3E = 62 %).
        var transport = new BhPortTransport(Info(0x03f0, 0x0c8c, "ff90", 0xff90, 0x303, 3), Info(0x03f0, 0x0c8c, "ff13", 0xff13, 1, 3));
        var factory = new HxFactory((path, frame) => frame[3] == 2 ? (52, [Frame(20, 6, 0xff, 0xbb, 2, 0, 0x0f, 0x12, 0x3e)]) : (52, [Frame(20, 6, 0xff, 0xbb, 3, 1)]));
        var status = Assert.Single(await new HyperXProvider(transport, transport.Clock, factory).PollAsync());
        Assert.Equal(("hyperx:0c8c", "HyperX Cloud Flight (PlayStation)", 62, true), (status.Key, status.Name, status.Level, status.Charging));
        Assert.All(factory.Opened, path => Assert.Equal("ff90", path));
    }

    [Theory]
    [InlineData(0x16ea, false)]
    [InlineData(0x16eb, false)]
    [InlineData(0x1718, true)]
    public async Task KingstonFrameIsPrimedOnlyForTheCloudIIDongle(int pid, bool primed)
    {
        // BatteryHub hyperx.cpp Cloud2Kingston: the report-6 pre-read is for 1718 only; the Cloud Flight S
        // (16EA, FF13:0001 on interface 5, 62-byte reports, issue #348 there) gets the frame alone.
        var transport = new BhPortTransport(Info(0x0951, (ushort)pid, "ff13", 0xff13, 1, 5));
        var factory = new HxFactory((path, frame) => frame[15] == 2 ? (62, [Frame(64, 0x0b, 0, 0xbb, 2, 0, 0, 0, 58)]) : (62, [Frame(64, 0x0b, 0, 0xbb, 3, 0)]));
        var status = Assert.Single(await new HyperXProvider(transport, transport.Clock, factory).PollAsync());
        Assert.Equal((58, false), (status.Level, status.Charging));
        Assert.Equal(pid == 0x1718 ? "HyperX Cloud II Wireless" : "HyperX Cloud Flight S", status.Name);
        Assert.Equal(primed ? 2 : 0, factory.InputReports.Count);
        Assert.All(factory.Writes, write => Assert.Equal(new byte[] { 6, 0, 2, 0, 0x9a }, write.Frame[..5]));
    }

    // ---- Razer ---------------------------------------------------------------------------------------

    private static byte[] ChromaReply(byte command, byte value)
    {
        // BatteryHub tests/razer_barracuda_chroma_test.cpp Reply(): 02 02 60 00 00 00 05 00 80 80 <cmd> 01 01 <value>,
        // XOR of bytes 1..61 in byte 62.
        var r = new byte[64]; r[0] = 2; r[1] = 2; r[2] = 0x60; r[6] = 5; r[8] = 0x80; r[9] = 0x80; r[10] = command; r[11] = 1; r[12] = 1; r[13] = value;
        for (int i = 1; i < 62; i++) r[62] ^= r[i];
        return r;
    }
    private static HidDeviceInfo[] ChromaLayout() =>
    [
        Info(0x1532, 0x0574, "consumer", 0x000c, 1, 0, "Razer Barracuda X Chroma"),
        Info(0x1532, 0x0574, "ff00", 0xff00, 1, 3, "Razer Barracuda X Chroma"),
        Info(0x1532, 0x0574, "ff14", 0xff14, 1, 3, "Razer Barracuda X Chroma"),
    ];

    [Theory]
    [InlineData(72, 1, true, true)]
    [InlineData(0, 0, false, true)]
    [InlineData(100, 2, false, true)]
    public async Task BarracudaXChromaReadsBatteryAndChargingOnInterface3FF14(byte level, byte charge, bool charging, bool known)
    {
        var transport = new BhPortTransport(ChromaLayout());
        var device = transport.Device("ff14", [ChromaReply(0x2a, 1), ChromaReply(0x21, level)]).Then(ChromaReply(0x2a, charge));
        using var provider = new RazerProvider(transport, transport.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("Razer Barracuda X Chroma", (int?)level, charging, known), (status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["ff14"], transport.Opened);
        Assert.Equal(2, device.Writes.Count);
        Assert.Equal(BarracudaChromaProtocol.Frame(0x21), device.Writes[0]);
        Assert.Equal(new byte[] { 2, 0, 0x60, 0, 0, 0, 4, 0, 0, 0x80, 0x2a }, device.Writes[1][..11]);
        Assert.Empty(device.Features);
    }

    [Fact]
    public async Task BarracudaXChromaHeadsetOffOrBadRepliesGiveNoStatus()
    {
        var bad = ChromaReply(0x21, 70); bad[62] ^= 1;
        var wrongTarget = ChromaReply(0x21, 70); wrongTarget[9] = 0; wrongTarget[62] ^= 0x80;
        var noAck = ChromaReply(0x21, 70); noAck[11] = 0; noAck[62] ^= 1;
        foreach (var replies in new byte[][][] { [], [bad], [wrongTarget], [noAck], [ChromaReply(0x21, 101)] })
        {
            var transport = new BhPortTransport(ChromaLayout());
            var device = transport.Device("ff14", replies);
            using var provider = new RazerProvider(transport, transport.Clock);
            Assert.Empty(await provider.PollAsync());
            Assert.Single(device.Writes);
        }
    }

    [Fact]
    public async Task BarracudaXChromaWithoutTheInterface3VendorCollectionIsNotWritten()
    {
        var transport = new BhPortTransport(Info(0x1532, 0x0574, "ff14-if2", 0xff14, 1, 2, "Razer Barracuda X Chroma"), Info(0x1532, 0x0574, "ff14-u2", 0xff14, 2, 3, "Razer Barracuda X Chroma"));
        using var provider = new RazerProvider(transport, transport.Clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(transport.Opened);
    }

    private static byte[] V3Reply(byte command, byte value)
    {
        // The receivers' V3 reply shape (HaloBattery #292 capture, as in RazerMainAdapters.V3Frame).
        var frame = new byte[64]; frame[0] = 2; frame[1] = 2; frame[2] = 0x60; frame[6] = 5; frame[9] = 0x80; frame[10] = command; frame[11] = 1; frame[12] = 1; frame[13] = value;
        for (int i = 0; i < 62; i++) frame[62] ^= frame[i];
        return frame;
    }

    [Theory]
    [InlineData(0x0576, "Razer BlackShark V3 Pro")]
    [InlineData(0x0579, "Razer BlackShark V3")]
    public async Task BlackSharkV3CableTakesTheV3ExchangeOnFF14(int pid, string name)
    {
        // BatteryHub razer_headset.cpp: 0576 / 0579 are the V3 Pro / V3 USB cables, read on interface 5 like the
        // receivers; Halo writes only the receivers' ff14:0001 collection of that interface.
        var transport = new BhPortTransport(Info(0x1532, (ushort)pid, "consumer", 0x000c, 1, 5, "BlackShark V3"), Info(0x1532, (ushort)pid, "ff13", 0xff13, 1, 5, "BlackShark V3"), Info(0x1532, (ushort)pid, "ff14", 0xff14, 1, 5, "BlackShark V3"));
        var device = transport.Device("ff14", []).Then().Then(V3Reply(0x2a, 1)).Then(V3Reply(0x21, 88));
        using var provider = new RazerProvider(transport, transport.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(($"razer:{pid:x4}:", name, 88, true), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(["ff14"], transport.Opened);
        Assert.Equal(new byte[] { 2, 0x2a, 0x2a, 0x21 }, device.Writes.Select(frame => frame[10]));
    }

    [Fact]
    public async Task NariReadsThe2020StatusOnInterface5AsApproximate()
    {
        // BatteryHub razer_headset.cpp PollRazerAvneraHeadset(0x051C, .., interface 5): feature report FF on FF00:0001
        // (64 bytes); request FF 0A 00 FD 04 12 F1 02 05, reply FF 0F 05 FE 12 04 1F 08 05 .. [11] state [12..13] mV [14] %.
        var transport = new BhPortTransport(Info(0x1532, 0x051c, "if3", 0xff00, 1, 3, "Razer Nari"), Info(0x1532, 0x051c, "if5", 0xff00, 1, 5, "Razer Nari"));
        var reply = Frame(64, 0xff, 0x0f, 5, 0xfe, 0x12, 4, 0x1f, 8, 5, 0, 0, 1, 0x0e, 0xd8, 80);
        var device = transport.Device("if5", featureReplies: [reply]);
        using var provider = new RazerProvider(transport, transport.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("Razer Nari", 80, false, true, "about 80%"), (status.Name, status.Level, status.Charging, status.ChargingKnown, status.Approx));
        Assert.Equal(["if5"], transport.Opened);
        Assert.Equal(Frame(64, 0xff, 0x0a, 0, 0xfd, 4, 0x12, 0xf1, 2, 5), Assert.Single(device.Features));
        Assert.Empty(device.Writes);
    }

    [Fact]
    public async Task NariHeadsetOffGivesNoStatus()
    {
        var transport = new BhPortTransport(Info(0x1532, 0x051c, "if5", 0xff00, 1, 5, "Razer Nari"));
        transport.Device("if5", featureReplies: [Frame(64, 0xff, 0x0f, 5, 0xfe, 0x12, 4, 0x1f, 8, 5, 0, 0, 0, 0, 0, 0)]);
        using var provider = new RazerProvider(transport, transport.Clock);
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public void BlackSharkV2ProXboxReceiverIsAPaIdentity()
    {
        // BatteryHub razer_headset.cpp PollBlackSharkV2Pro2023: 0555 and 0A49 take the same PA exchange.
        Assert.True(BlacksharkProtocol.IsPrimaryPid(0x0a49));
        Assert.Equal("Razer BlackShark V2 Pro (Xbox)", RazerProvider.Known[0x0a49].Name);
        Assert.False(BlacksharkProtocol.IsPrimaryPid(0x0a4e));
    }

    // ---- HyperX Cloud Stinger Core Wireless (feature report FF) -----------------------------------------

    private static byte[] StingerReply(byte type, byte command, byte code, int mv)
    {
        // BatteryHub tests/hyperx_stinger_driver_test.cpp Reply(): FF <type> <command> .. [9] code, [11..12] mV.
        var r = new byte[64]; r[0] = 0xff; r[1] = type; r[2] = command; r[9] = code; r[11] = (byte)mv; r[12] = (byte)(mv >> 8); return r;
    }
    private static byte[] StingerLink(bool on) => StingerReply(1, 0, 0, on ? 1 : 0);
    private static byte[] StingerBattery(byte code = 3, int mv = 3954) => StingerReply(0x12, 5, code, mv);

    [Fact]
    public async Task StingerCoreDtsSkipsStaleRepliesAndMapsMillivoltsOnTheDischargeCurve()
    {
        // BatteryHub's first case: ten stale FF 01 00 link replies (byte 11 = 01 is used), then a stale reply and
        // FF 12 05 03 at 3954 mV = 80 % on the discharge curve. Two requests, twelve reads, no resend.
        var transport = new BhPortTransport(Info(0x03f0, 0x0a8e, "consumer", 0x000c, 1, 3), Info(0x03f0, 0x0a8e, "stinger", 0xff00, 1, 3), Info(0x03f0, 0x0a8e, "ffc0", 0xffc0, 1, 3));
        var device = transport.Device("stinger", featureReplies: [.. Enumerable.Repeat(StingerLink(true), 10), StingerLink(true), StingerBattery()]);
        var provider = new HyperXProvider(transport, transport.Clock, new HxFactory((_, _) => (-1, [])));
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("hyperx:0a8e", "HyperX Cloud Stinger Core Wireless DTS", 80, false, "about 80%"), (status.Key, status.Name, status.Level, status.Charging, status.Approx));
        Assert.Equal(["stinger"], transport.Opened);
        Assert.Equal(2, device.Features.Count); Assert.Equal(12, device.FeatureGets.Count);
        Assert.Equal(new byte[] { 0xff, 7, 0, 0xfd, 4, 0, 0, 2, 0x82, 3, 5, 0x29, 0x0f, 0, 0, 3, 0x68, 0x10, 0, 0 }, device.Features[0][..20]);
        Assert.Equal(new byte[] { 0xff, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1, 4, 0xf0, 0x0c }, device.Features[1][..12]);
        Assert.All(device.Features, feature => Assert.Equal(64, feature.Length));
    }

    [Theory]
    [InlineData(5, 4050, 80, true, false)]
    [InlineData(6, 4130, 100, true, true)]
    public async Task StingerCoreChargingAndFull(byte code, int mv, int level, bool charging, bool full)
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0a8e, "stinger", 0xff00, 1, 3));
        // BatteryHub's fake answers each request from its own queue: one stale link reply, then nothing (a short
        // read ends the link stage on the stale reply's byte 11), then the battery reply.
        transport.Device("stinger", featureReplies: [StingerLink(true), [], StingerBattery(code, mv)]);
        var status = Assert.Single(await new HyperXProvider(transport, transport.Clock, new HxFactory((_, _) => (-1, []))).PollAsync());
        Assert.Equal((level, charging, full), (status.Level, status.Charging, status.Full));
    }

    [Fact]
    public async Task StingerCoreKingstonReceiverSkipsBatteryFormLinkRepliesAndStaleBatteryReplies()
    {
        // BatteryHub's Kingston 170B case: link FF 12 05 (ignored) then FF 0C 05 .. [11] 01; battery stale FF 01 00,
        // then 3838 mV = 60 % on battery.
        var transport = new BhPortTransport(Info(0x0951, 0x170b, "stinger", 0xff00, 1, 3));
        var device = transport.Device("stinger", featureReplies: [StingerBattery(3, 3954), StingerReply(0x0c, 5, 3, 0x0e01), StingerReply(1, 0, 3, 0x0e01), StingerBattery(3, 3838)]);
        var status = Assert.Single(await new HyperXProvider(transport, transport.Clock, new HxFactory((_, _) => (-1, []))).PollAsync());
        Assert.Equal(("hyperx:170b", "HyperX Cloud Stinger Core Wireless", 60, false), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(4, device.FeatureGets.Count);
    }

    [Fact]
    public async Task StingerCoreHeadsetOffOrNoBatteryReplyGivesNoStatus()
    {
        var off = new BhPortTransport(Info(0x03f0, 0x0a93, "stinger", 0xff00, 1, 3));
        var offDevice = off.Device("stinger", featureReplies: Enumerable.Repeat(StingerLink(false), 10));
        Assert.Empty(await new HyperXProvider(off, off.Clock, new HxFactory((_, _) => (-1, []))).PollAsync());
        Assert.Single(offDevice.Features);
        foreach (var invalid in new[] { StingerReply(0x12, 6, 3, 3954), StingerReply(0x11, 5, 3, 3954), StingerBattery(0xff) })
        {
            var transport = new BhPortTransport(Info(0x0951, 0x1713, "stinger", 0xff00, 1, 3));
            transport.Device("stinger", featureReplies: [StingerLink(true), .. Enumerable.Repeat(invalid, 10)]);
            Assert.Empty(await new HyperXProvider(transport, transport.Clock, new HxFactory((_, _) => (-1, []))).PollAsync());
        }
    }

    [Fact]
    public async Task StingerCoreOtherCollectionsAndVendorsAreNotOpened()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0a8e, "consumer", 0x000c, 1, 3), Info(0x03f0, 0x0a8e, "ffc0", 0xffc0, 1, 3), Info(0x0951, 0x0a8e, "kingston", 0xff00, 1, 3), Info(0x03f0, 0x0591, "keyboard", 0xff00, 1, 3));
        Assert.Empty(await new HyperXProvider(transport, transport.Clock, new HxFactory((_, _) => (-1, []))).PollAsync());
        Assert.Empty(transport.Opened);
    }

    // ---- HyperX Cloud Stinger 2 Wireless (rate-limited) ------------------------------------------------

    private static HxFactory Stinger2(BhPortClock clock, Func<bool> answer, byte level = 70, byte state = 0) => new((path, frame) =>
    {
        if (!answer()) return (52, []);
        byte[] r = frame[3] switch { 1 => Frame(20, 6, 0xff, 0xbb, 1, 1), 2 => Frame(20, 6, 0xff, 0xbb, 2, 0, 0x0f, 0x12, level), _ => Frame(20, 6, 0xff, 0xbb, 3, state) };
        return (52, [r]);
    }, clock);

    [Fact]
    public async Task Stinger2IsAskedAtMostOnceAMinuteAndRepeatsItsLastReadingBetween()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, "ff90", 0xff90, 0x303, 0), Info(0x03f0, 0x0d93, "ff13", 0xff13, 1, 0));
        var factory = Stinger2(transport.Clock, () => true, 70, 1);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("hyperx:0d93", "HyperX Cloud Stinger 2 Wireless", 70, true, true), (first.Key, first.Name, first.Level, first.Charging, first.Online));
        Assert.Equal(new byte[] { 1, 2, 3 }, factory.Writes.Select(write => write.Frame[3]));
        Assert.All(factory.Opened, path => Assert.Equal("ff90", path));
        transport.Clock.Now += 30;
        Assert.Equal(first, Assert.Single(await provider.PollAsync()));
        Assert.Equal(3, factory.Writes.Count);
        transport.Clock.Now += 31;
        Assert.Single(await provider.PollAsync());
        Assert.Equal(6, factory.Writes.Count);
    }

    [Fact]
    public async Task TwoStingerReceiversHaveSeparateGatesAndStableKeys()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, "a", 0xff90, 0x303, 0), Info(0x03f0, 0x0d93, "b", 0xff90, 0x303, 0));
        var factory = Stinger2(transport.Clock, () => true);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        var first = await provider.PollAsync();
        Assert.Equal(2, first.Select(d => d.Key).Distinct().Count());
        Assert.Equal(["a", "b"], factory.Opened);
        transport.Infos.RemoveAt(0);
        Assert.Equal(first[1].Key, Assert.Single(await provider.PollAsync()).Key);
        Assert.Equal(2, factory.Opened.Count);
    }

    [Fact]
    public async Task Stinger2FailedRoundsBackOffAndTheLastReadingDimsThenExpires()
    {
        bool answer = true;
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, "ff90", 0xff90, 0x303, 0));
        var factory = Stinger2(transport.Clock, () => answer);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Single(await provider.PollAsync()); double readAt = transport.Clock.Now;
        answer = false; transport.Clock.Now += 61;
        var dimmed = Assert.Single(await provider.PollAsync());
        Assert.Equal((70, false, true), (dimmed.Level, dimmed.Online, dimmed.Asleep));
        int writes = factory.Writes.Count;
        transport.Clock.Now += 60; // inside the 2-minute back-off: not asked
        Assert.True(Assert.Single(await provider.PollAsync()).Asleep);
        Assert.Equal(writes, factory.Writes.Count);
        transport.Clock.Now += 61; // back-off over: asked again, fails again (4 minutes now)
        Assert.Single(await provider.PollAsync());
        Assert.Equal(writes + 1, factory.Writes.Count);
        transport.Clock.Now = readAt + 301;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(writes + 1, factory.Writes.Count);
    }

    [Fact]
    public async Task Stinger2PluggedInWhileRunningSettlesFor15SecondsAndHeadsetOffGivesNoStatus()
    {
        var transport = new BhPortTransport();
        var factory = new HxFactory((path, frame) => (52, [Frame(20, 6, 0xff, 0xbb, frame[3], 0)]), transport.Clock);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Empty(await provider.PollAsync());
        transport.Infos.Add(Info(0x03f0, 0x0d93, "ff90", 0xff90, 0x303, 0));
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(factory.Writes);
        transport.Clock.Now += 16;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new byte[] { 1 }, factory.Writes.Select(write => write.Frame[3])); // link byte 00: headset off, nothing more asked
    }

    // Two Stinger 2 receivers: Windows HID paths whose device instance (without the collection field) differs.
    private const string Stinger2A = @"\\?\hid#vid_03f0&pid_0d93&mi_03&col02#8&1a2b3c4d&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Stinger2A2 = @"\\?\hid#vid_03f0&pid_0d93&mi_03&col03#8&1a2b3c4d&0&0002#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Stinger2B = @"\\?\hid#vid_03f0&pid_0d93&mi_03&col02#8&5e6f7a8b&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private const string Stinger2C = @"\\?\hid#vid_03f0&pid_0d93&mi_03&col02#8&9c0d1e2f&0&0001#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static HxFactory Stinger2ByPath(BhPortClock clock, Func<string, byte?> level) => new((path, frame) =>
    {
        if (level(path) is not { } value) return (52, []);
        byte[] r = frame[3] switch { 1 => Frame(20, 6, 0xff, 0xbb, 1, 1), 2 => Frame(20, 6, 0xff, 0xbb, 2, 0, 0x0f, 0x12, value), _ => Frame(20, 6, 0xff, 0xbb, 3, 0) };
        return (52, [r]);
    }, clock);

    [Fact]
    public async Task Stinger2SecondReceiverIsReadWhenTheFirstIsSilentAndEachHasItsOwnGate()
    {
        // Review on #788: only the first collection used to reach the gate, so a headset on a second receiver
        // stayed invisible while the first receiver gave no answer.
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, path => path == Stinger2B ? (byte)55 : null);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("hyperx:0d93:8&5e6f7a8b&0", "HyperX Cloud Stinger 2 Wireless", 55, true), (status.Key, status.Name, status.Level, status.Online));
        Assert.Equal([Stinger2A, Stinger2B], factory.Opened.Distinct());
        // A minute later the silent receiver is backing off (2 minutes) and is not asked; the other one is.
        transport.Clock.Now += 61; factory.Opened.Clear();
        Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal([Stinger2B], factory.Opened.Distinct());
    }

    [Fact]
    public async Task Stinger2TwoAnsweringReceiversGiveTwoKeysAndOneCollectionEachIsAsked()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2A2, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, path => path == Stinger2B ? (byte)55 : (byte)80);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        var statuses = await provider.PollAsync();
        Assert.Equal([("hyperx:0d93", 80), ("hyperx:0d93:8&5e6f7a8b&0", 55)], statuses.Select(s => (s.Key, s.Level ?? -1)).OrderBy(s => s.Key, StringComparer.Ordinal));
        Assert.DoesNotContain(Stinger2A2, factory.Opened); // the receiver's second collection is never asked
        Assert.Equal(6, factory.Writes.Count);
        // Between rounds both readings are repeated with the same keys, without asking.
        transport.Clock.Now += 30;
        Assert.Equal(statuses.Select(s => s.Key).Order(StringComparer.Ordinal), (await provider.PollAsync()).Select(s => s.Key).Order(StringComparer.Ordinal));
        Assert.Equal(6, factory.Writes.Count);
    }

    private static void UnplugStinger2(BhPortTransport transport, params string[] paths) =>
        transport.Infos.RemoveAll(info => paths.Any(path => info.Path.SequenceEqual(System.Text.Encoding.Latin1.GetBytes(path))));
    private static (string Key, int Level)[] Stinger2Keys(IEnumerable<DeviceStatus> statuses) =>
        [.. statuses.Select(s => (s.Key, s.Level ?? -1)).OrderBy(s => s.Key, StringComparer.Ordinal)];

    [Fact]
    public async Task Stinger2KeysStayWithTheirReceiverWhenTheOtherIsUnpluggedAndReplugged()
    {
        // Review on #788: the key used to follow the receiver's sort position, so with A unplugged B took A's plain
        // key (and A's settings and history). Two receivers, then one, then two again.
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2A2, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, path => path == Stinger2B ? (byte)55 : (byte)80);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Equal([("hyperx:0d93", 80), ("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        // A unplugged: B's repeated reading, and its next fresh one, keep B's own key.
        UnplugStinger2(transport, Stinger2A, Stinger2A2);
        transport.Clock.Now += 10;
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        transport.Clock.Now += 61; int writes = factory.Writes.Count;
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        Assert.Equal(writes + 3, factory.Writes.Count);
        // A plugged back in: it settles for 15 s, then takes its plain key again; B keeps its own.
        transport.Infos.Add(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3));
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        transport.Clock.Now += 16;
        Assert.Equal([("hyperx:0d93", 80), ("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
    }

    [Fact]
    public async Task Stinger2ReceiverPluggedInLaterGetsItsOwnKeyEvenWhenItSortsFirst()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, path => path == Stinger2B ? (byte)55 : (byte)80);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Equal([("hyperx:0d93", 55)], Stinger2Keys(await provider.PollAsync()));
        // A's instance sorts before B's, but B already holds the plain key and keeps it (A settles for 15 s first).
        transport.Infos.Add(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3));
        Assert.Equal([("hyperx:0d93", 55)], Stinger2Keys(await provider.PollAsync()));
        transport.Clock.Now += 16;
        Assert.Equal([("hyperx:0d93", 55), ("hyperx:0d93:8&1a2b3c4d&0", 80)], Stinger2Keys(await provider.PollAsync()));
        // And once a receiver has its own key, it keeps it when the plain-key holder is gone.
        UnplugStinger2(transport, Stinger2B);
        transport.Clock.Now += 61;
        Assert.Equal([("hyperx:0d93:8&1a2b3c4d&0", 80)], Stinger2Keys(await provider.PollAsync()));
    }

    [Fact]
    public async Task Stinger2NewReceiverAttachedWhileThePlainKeyHolderIsUnpluggedGetsItsOwnKey()
    {
        // Review on #788: with A on the plain key, B on its suffix and A unplugged, a newly attached C took A's plain
        // key (and A's settings and history), and A came back on a suffix. Replay A+B -> B -> B+C -> A+B+C.
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, path => path == Stinger2A ? (byte)80 : path == Stinger2B ? (byte)55 : (byte)33);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Equal([("hyperx:0d93", 80), ("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        UnplugStinger2(transport, Stinger2A);
        transport.Clock.Now += 61;
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        // C attached while A is away: after settling it is read on its own suffixed key, never on A's plain one.
        transport.Infos.Add(Info(0x03f0, 0x0d93, Stinger2C, 0xff90, 0x303, 3));
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55)], Stinger2Keys(await provider.PollAsync()));
        transport.Clock.Now += 16;
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55), ("hyperx:0d93:8&9c0d1e2f&0", 33)], Stinger2Keys(await provider.PollAsync()));
        // A returns: it gets its plain key back, and B and C keep theirs.
        transport.Infos.Add(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3));
        transport.Clock.Now += 61;
        Assert.Equal([("hyperx:0d93:8&5e6f7a8b&0", 55), ("hyperx:0d93:8&9c0d1e2f&0", 33)], Stinger2Keys(await provider.PollAsync()));
        transport.Clock.Now += 16;
        Assert.Equal([("hyperx:0d93", 80), ("hyperx:0d93:8&5e6f7a8b&0", 55), ("hyperx:0d93:8&9c0d1e2f&0", 33)], Stinger2Keys(await provider.PollAsync()));
    }

    [Fact]
    public async Task Stinger2LoneReceiverMovedToAnotherPortKeepsThePlainKey()
    {
        // Another USB port gives the same receiver a new instance; with no other receiver around it is still the plain key.
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2A, 0xff90, 0x303, 3));
        var factory = Stinger2ByPath(transport.Clock, _ => 64);
        var provider = new HyperXProvider(transport, transport.Clock, factory);
        Assert.Equal([("hyperx:0d93", 64)], Stinger2Keys(await provider.PollAsync()));
        UnplugStinger2(transport, Stinger2A);
        Assert.Empty(await provider.PollAsync());
        transport.Infos.Add(Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3));
        Assert.Empty(await provider.PollAsync()); // settling
        transport.Clock.Now += 16;
        Assert.Equal([("hyperx:0d93", 64)], Stinger2Keys(await provider.PollAsync()));
    }

    [Fact]
    public async Task Stinger2SingleReceiverKeepsThePlainKey()
    {
        var transport = new BhPortTransport(Info(0x03f0, 0x0d93, Stinger2B, 0xff90, 0x303, 3), Info(0x03f0, 0x0d93, Stinger2A2.Replace("8&1a2b3c4d", "8&5e6f7a8b"), 0xff13, 1, 3));
        var factory = Stinger2ByPath(transport.Clock, _ => 64);
        var status = Assert.Single(await new HyperXProvider(transport, transport.Clock, factory).PollAsync());
        Assert.Equal(("hyperx:0d93", 64), (status.Key, status.Level));
        Assert.Equal(HyperXProvider.Stinger2Receiver(System.Text.Encoding.Latin1.GetBytes(Stinger2A)), HyperXProvider.Stinger2Receiver(System.Text.Encoding.Latin1.GetBytes(Stinger2A2)));
        Assert.Equal("8&1a2b3c4d&0", HyperXProvider.Stinger2Receiver(System.Text.Encoding.Latin1.GetBytes(Stinger2A)));
    }

    // ---- Logitech G735 (report F2 on FF03) ------------------------------------------------------------

    private static readonly byte[] G735ReplyHeader = [0xf2, 0, 0, 0x0c, 0x1e, 0x82, 0x40, 0, 0, 0xf2, 0, 8, 0, 0, 0, 0];
    private static byte[] G735Reply(params byte[] message) { var r = new byte[271]; G735ReplyHeader.CopyTo(r, 0); message.CopyTo(r, 16); return r; }

    [Fact]
    public async Task G735ReadsTheBatteryFeatureThroughReportF2()
    {
        // BatteryHub tests/logitech_g735_driver_test.cpp, "as captured from the real headset (41 %, discharging)",
        // with a G HUB reply (software id 0D) in between that must be skipped.
        var transport = new BhPortTransport(Info(0x046d, 0x0ad8, "consumer", 0x000c, 1, 0), Info(0x046d, 0x0ad8, "f2", 0xff03, 1, 0));
        var device = transport.Device("f2", [G735Reply(0, 0x0d, 7), G735Reply(0, 0x0b, 2, 0, 3)]).Then(G735Reply(2, 0x0b, 0x29, 0x28, 0));
        var status = Assert.Single(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal(("logitech-centurion:0ad8", "Logitech G735", 41, false, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(["f2"], transport.Opened);
        Assert.Equal(2, device.Writes.Count);
        byte[] header = [0xf2, 1, 5, 0x1e, 0xfa, 0x82, 0x40, 0xce, 0, 0, 0, 0x20, 0, 0, 0, 0];
        Assert.Equal([.. header, 0, 0x0b, 1, 4], device.Writes[0][..20]);
        Assert.Equal([.. header, 2, 0x0b, 0], device.Writes[1][..19]);
        Assert.All(device.Writes, write => Assert.Equal(271, write.Length));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public async Task G735ChargingStates(byte state)
    {
        var transport = new BhPortTransport(Info(0x046d, 0x0ad8, "f2", 0xff03, 1, 0));
        transport.Device("f2", [G735Reply(0, 0x0b, 2)]).Then(G735Reply(2, 0x0b, 0x50, 0x50, state));
        var status = Assert.Single(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Equal((80, true), (status.Level, status.Charging));
    }

    [Fact]
    public async Task G735HeadsetOffGivesNoStatus()
    {
        var error = new BhPortTransport(Info(0x046d, 0x0ad8, "f2", 0xff03, 1, 0));
        var errorDevice = error.Device("f2", [G735Reply(0xff, 0, 0x0b, 5)]);
        Assert.Empty(await new LogitechCenturionProvider(error, error.Clock).PollAsync());
        Assert.Single(errorDevice.Writes);
        var silent = new BhPortTransport(Info(0x046d, 0x0ad8, "f2", 0xff03, 1, 0));
        silent.Device("f2");
        Assert.Empty(await new LogitechCenturionProvider(silent, silent.Clock).PollAsync());
        var implausible = new BhPortTransport(Info(0x046d, 0x0ad8, "f2", 0xff03, 1, 0));
        implausible.Device("f2", [G735Reply(0, 0x0b, 2)]).Then(G735Reply(2, 0x0b, 0xc8, 0, 0));
        Assert.Empty(await new LogitechCenturionProvider(implausible, implausible.Clock).PollAsync());
    }

    [Fact]
    public async Task G735OtherProductsAndCollectionsAreNotOpened()
    {
        var transport = new BhPortTransport(Info(0x046d, 0x0adf, "other-pid", 0xff03, 1, 0), Info(0x046d, 0x0ad8, "ff00", 0xff00, 1, 0), Info(0x046d, 0x0ad8, "usage2", 0xff03, 2, 0));
        Assert.Empty(await new LogitechCenturionProvider(transport, transport.Clock).PollAsync());
        Assert.Empty(transport.Opened);
    }

    // ---- Sony INZONE Buds (054C:0EC2) ----------------------------------------------------------------

    private static byte[] BudsReply(int tid, byte type, params byte[] payload)
    {
        // Built from BatteryHub's sony_inzone_protocol.h ParseEvent: report 02 <len> | 04 FF <len-3> 00 96 C3 14 04
        // <type> <tid lo> <tid hi> <payload> <sum of bytes 3..>.
        var packet = new List<byte> { 4, 0xff, (byte)(9 + payload.Length), 0, 0x96, 0xc3, 0x14, 4, type, (byte)tid, (byte)(tid >> 8) };
        packet.AddRange(payload); int sum = 0; for (int i = 3; i < packet.Count; i++) sum += packet[i]; packet.Add((byte)sum);
        var report = new byte[64]; report[0] = 2; report[1] = (byte)packet.Count; packet.CopyTo(report, 2); return report;
    }

    [Theory]
    [InlineData(0x10, 80, 65, 40, 65)]
    [InlineData(0xa0, 80, 0xff, 40, 80)]
    [InlineData(0x10, 0xff, 30, 0xff, 30)]
    public async Task InzoneBudsShowTheLowerBudThatIsOut(byte type, byte left, byte right, byte box, int level)
    {
        var transport = new BhPortTransport(Info(0x054c, 0x0ec2, "audio", 0x000c, 1, 0), Info(0x054c, 0x0ec2, "ff04", 0xff04, 1, 3));
        var device = transport.Device("ff04", [BudsReply(1, 0xa0, 0, 50, 0, 50, 0, 50), BudsReply(0x0102, type, 0, left, 0, right, 0, box)]);
        var status = Assert.Single(await new SonyInzoneProvider(transport, transport.Clock, new FakeInzoneSerial()).PollHidAsync());
        Assert.Equal(("sony_inzone_buds", "Sony INZONE Buds", level, true, false), (status.Key, status.Name, status.Level, status.Online, status.ChargingKnown));
        Assert.Equal(["ff04"], transport.Opened);
        Assert.Equal(SonyInzoneProvider.MakeHidReport(0x0102), Assert.Single(device.Writes));
    }

    [Fact]
    public async Task InzoneBudsBothInTheCaseOrBadChecksumGiveNoStatus()
    {
        var bad = BudsReply(0x0102, 0x10, 0, 80, 0, 80, 0, 40); bad[19] ^= 1;
        foreach (var replies in new byte[][][] { [], [bad], [BudsReply(0x0102, 0x10, 0, 0xff, 0, 0xff, 0, 40)] })
        {
            var transport = new BhPortTransport(Info(0x054c, 0x0ec2, "ff04", 0xff04, 1, 3));
            transport.Device("ff04", replies);
            Assert.Empty(await new SonyInzoneProvider(transport, transport.Clock, new FakeInzoneSerial()).PollHidAsync());
        }
        var other = new BhPortTransport(Info(0x054c, 0x0ec3, "sibling", 0xff04, 1, 3), Info(0x054c, 0x0ec2, "ff00", 0xff00, 1, 3));
        Assert.Empty(await new SonyInzoneProvider(other, other.Clock, new FakeInzoneSerial()).PollHidAsync());
        Assert.Empty(other.Opened);
    }

    private sealed class FakeInzoneSerial : ISonyInzoneSerialTransport
    {
        public bool Available => false;
        public IReadOnlyList<SonyInzonePort> Ports() => [];
        public ISonyInzoneSerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds) => throw new InvalidOperationException();
    }
}
