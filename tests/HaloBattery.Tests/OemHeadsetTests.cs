using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// 2.4 GHz OEM headsets ported from BatteryHub @ 1f964ae1 (GPL-3.0; protocol reference only):
// XIBERIA K03S (xiberia.cpp, docs/xiberia-k03s.md), HECATE G5 Max (hecate_mojhon.cpp) and the
// ATK N9 V2 dongles (hub_5565_headsets.cpp). Every poll runs through the
// provider with each device's full collection layout from BatteryHub's comments, docs and tests,
// and asserts which collection paths were opened.
public sealed class OemHeadsetTests
{
    private static HidDeviceInfo Info(ushort vid, ushort pid, string path, ushort page, ushort usage, int iface = 0, string? product = null) =>
        new(Encoding.ASCII.GetBytes(path), vid, pid, null, 0, null, product, page, usage, iface);

    private static byte[] Frame(params int[] head) { var frame = new byte[64]; for (int i = 0; i < head.Length; i++) frame[i] = checked((byte)head[i]); return frame; }

    /// <summary>Input replies only after a write, like a real dongle; an empty read advances the clock by its timeout.</summary>
    private sealed class Dongle(BhFakeClock clock, params byte[][] replies) : IHidDevice
    {
        private readonly Queue<byte[]> replies = new(replies);
        public List<byte[]> Sent { get; } = [];
        public int Reads { get; private set; }
        public int Closes { get; private set; }
        public int Write(ReadOnlySpan<byte> report) { Sent.Add(report.ToArray()); return report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("no feature report is sourced");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("no feature report is sourced");
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            if (Sent.Count != 0) Reads++;
            if (Sent.Count != 0 && replies.Count != 0) { var next = replies.Dequeue(); Assert.True(next.Length <= length); return next; }
            clock.UnixSeconds += timeoutMilliseconds / 1000.0; return [];
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Closes++;
    }

    private sealed class Bus(params HidDeviceInfo[] infos) : IHidTransport
    {
        public HidDeviceInfo[] Infos { get; set; } = infos;
        public Dictionary<string, Dongle> Devices { get; } = new(StringComparer.Ordinal);
        public List<string> Opened { get; } = [];
        public List<ushort> Enumerated { get; } = [];
        public Exception? OpenFailure { get; init; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        { Enumerated.Add(vendorId); return Infos.Where(d => d.VendorId == vendorId).ToArray(); }
        public IHidDevice OpenPath(byte[] path)
        {
            string name = Encoding.ASCII.GetString(path); Opened.Add(name);
            if (OpenFailure is not null) throw OpenFailure;
            return Devices.TryGetValue(name, out var device) ? device : throw new IOException("unexpected path " + name);
        }
    }

    private sealed class Caps(Dictionary<string, HidReportLengths> lengths) : IGenericHidReportCaps
    { public HidReportLengths? Get(byte[] path) => lengths.GetValueOrDefault(Encoding.ASCII.GetString(path)); }

    // ---------------------------------------------------------------- XIBERIA K03S (36f9:c001)

    private const string K03S = "XIBERIA K03S Wireless 7.1";
    // docs/xiberia-k03s.md: interface 0, FF90:0001 64/64 battery collection; the receiver also has the
    // FF82:0001 vendor collection other XIBERIA readers use (headset_chips.cpp), which must stay closed.
    private static Bus K03SBus(BhFakeClock clock, string? product = K03S, params byte[][] replies)
    {
        var bus = new Bus(Info(0x36f9, 0xc001, "k03s-ff82", 0xff82, 1, 0, product), Info(0x36f9, 0xc001, "k03s-ff90", 0xff90, 1, 0, product),
            Info(0x36f9, 0xc001, "k03s-cc", 0x000c, 1, 3, product));
        bus.Devices["k03s-ff90"] = new Dongle(clock, replies);
        return bus;
    }

    [Fact]
    public async Task XiberiaK03SReadsTheCapturedDischargingFrame()
    {
        var clock = new BhFakeClock(); var bus = K03SBus(clock, K03S, Frame(0x55, 0x65, 0x2d, 0x02));   // docs: 55 65 2D 02 = 45 %, not charging
        var s = Assert.Single(await new XiberiaProvider(bus, clock).PollAsync());
        Assert.Equal(("xiberia:k03s:c001", K03S, (int?)45, false, true, true), (s.Key, s.Name, s.Level, s.Charging, s.Online, s.ChargingKnown));
        Assert.Equal(("headset", "xiberia", "2.4 GHz receiver"), (s.Kind, s.Source, s.Via));
        Assert.Equal(new[] { "k03s-ff90" }, bus.Opened);
        Assert.Equal(XiberiaProvider.MakeRequest(), Assert.Single(bus.Devices["k03s-ff90"].Sent));
        Assert.Equal(Frame(0x55, 0x65, 0x01), XiberiaProvider.MakeRequest());
        Assert.Equal(1, bus.Devices["k03s-ff90"].Closes);
    }

    [Fact]
    public async Task XiberiaK03SChargingWithholdsTheLevelAndRejectsEchoes()
    {
        var clock = new BhFakeClock();
        // docs: on the charger 55 65 34 00 (52 / state 00): charging is shown, the 52 never is
        var bus = K03SBus(clock, K03S, Frame(0x55, 0x65, 0x34, 0x00));
        var provider = new XiberiaProvider(bus, clock);
        var unknown = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)null, true, true, "state.charging_level_unknown"), (unknown.Level, unknown.Charging, unknown.Online, unknown.UiMessage));
        bus.Devices["k03s-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 0x01, 0x00), Frame(0x55, 0x65, 0x00, 0x00), Frame(0x55, 0x65, 0x2d, 0x02));
        Assert.Equal(45, Assert.Single(await provider.PollAsync()).Level);     // two echoes skipped, then the reading
        bus.Devices["k03s-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 0x34, 0x00));
        var was = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)45, true, "state.charging_was", "charging (about 45% before it was plugged in)"), (was.Level, was.Charging, was.UiMessage, was.Approx));
        Assert.Equal(45, was.UiParams["level"]);
    }

    [Theory]
    [InlineData(0, 0)] [InlineData(1, 0)] [InlineData(45, 3)] [InlineData(100, 4)] [InlineData(0, 0x1a)] [InlineData(45, 9)] [InlineData(101, 2)]
    public void XiberiaK03SRefusesEchoesAndUnobservedStates(int level, int state)
    {
        Assert.Null(XiberiaProvider.ParseReply(Frame(0x55, 0x65, level, state)));
        Assert.Null(XiberiaProvider.ParseReply([0x55, 0x65, 45, 2]));            // only an exact 64-byte report
        Assert.Equal(((int?)0, false), XiberiaProvider.ParseReply(Frame(0x55, 0x65, 0, 2)));
        Assert.Equal(((int?)100, false), XiberiaProvider.ParseReply(Frame(0x55, 0x65, 100, 2)));
    }

    [Fact]
    public async Task XiberiaK03SSilenceKeepsTheLastLevelGreyedThenDropsIt()
    {
        var clock = new BhFakeClock(); var bus = K03SBus(clock, K03S, Frame(0x55, 0x65, 0x2d, 0x02));
        var provider = new XiberiaProvider(bus, clock);
        Assert.Equal(45, Assert.Single(await provider.PollAsync()).Level);
        bus.Devices["k03s-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 0x01, 0x00));          // only the echo: no fresh value
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)45, false, true, false, false), (held.Level, held.Online, held.Asleep, held.ChargingKnown, held.Charging));
        clock.UnixSeconds += 301;                                                             // past the five-minute hold
        bus.Devices["k03s-ff90"] = new Dongle(clock);
        Assert.Empty(await provider.PollAsync());
        bus.Devices["k03s-ff90"] = new Dongle(clock);
        Assert.Empty(await provider.PollAsync());                                             // forgotten: no greyed entry comes back
    }

    [Theory]
    [InlineData("XIBERIA S21 Wireless", 0xc001, 0xff90, 0)]       // other C001 products (S21 / K05S) are excluded
    [InlineData(null, 0xc001, 0xff90, 0)]
    [InlineData(K03S, 0xf016, 0xff90, 0)]                          // the F016 K03S variant is excluded
    [InlineData(K03S, 0xc001, 0xff82, 0)]                          // wrong collection
    [InlineData(K03S, 0xc001, 0xff90, 1)]                          // wrong interface
    public async Task XiberiaK03SGateNeverOpensOtherReceivers(string? product, int pid, int page, int iface)
    {
        var clock = new BhFakeClock();
        var bus = new Bus(Info(0x36f9, (ushort)pid, "x", (ushort)page, 1, iface, product));
        bus.Devices["x"] = new Dongle(clock, Frame(0x55, 0x65, 0x2d, 0x02));
        Assert.Empty(await new XiberiaProvider(bus, clock).PollAsync());
        Assert.Empty(bus.Opened);
    }

    [Fact]
    public async Task XiberiaK03SRefusesAKnownWrongReportLength()
    {
        var clock = new BhFakeClock(); var bus = K03SBus(clock, K03S, Frame(0x55, 0x65, 0x2d, 0x02));
        var caps = new Caps(new() { ["k03s-ff90"] = new HidReportLengths(65, 65, 0) });
        Assert.Empty(await new XiberiaProvider(bus, clock, caps).PollAsync());
        Assert.Empty(bus.Opened);
        caps = new Caps(new() { ["k03s-ff90"] = new HidReportLengths(64, 64, 0) });
        Assert.Equal(45, Assert.Single(await new XiberiaProvider(bus, clock, caps).PollAsync()).Level);
    }

    // ---------------------------------------------------------------- HECATE G5 Max (35bb:a211 cable, a00b receiver)

    // hecate_mojhon.cpp: vendor collection FF02:0002 with 64-byte reports on both ids; the receiver also
    // carries its audio/consumer collection, which must stay closed.
    private static HidDeviceInfo[] HecateReceiver() => [Info(0x35bb, 0xa00b, "rx-cc", 0x000c, 1, 3), Info(0x35bb, 0xa00b, "rx-ff02", 0xff02, 2, 4)];
    private static HidDeviceInfo[] HecateCable() => [Info(0x35bb, 0xa211, "cable-cc", 0x000c, 1, 3), Info(0x35bb, 0xa211, "cable-ff02", 0xff02, 2, 4)];

    [Fact]
    public async Task HecateReceiverAnswersTheD0StatusQuery()
    {
        // frame built from BatteryHub's parser: D0 35 BB 0A 00 01 <level> <charging>
        var clock = new BhFakeClock(); var bus = new Bus(HecateReceiver());
        bus.Devices["rx-ff02"] = new Dongle(clock, Frame(0xd0, 0x35, 0xbb, 0x01), Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 73, 0x00));
        var s = Assert.Single(await new HecateProvider(bus, clock).PollAsync());
        Assert.Equal(("hecate:g5max", "HECATE G5 Max", (int?)73, false, true, "2.4 GHz receiver"), (s.Key, s.Name, s.Level, s.Charging, s.Online, s.Via));
        Assert.Equal(("headset", "hecate"), (s.Kind, s.Source));
        Assert.Equal(new[] { "rx-ff02" }, bus.Opened);
        Assert.Equal(Frame(0xd0, 0x35, 0xbb, 0x01), Assert.Single(bus.Devices["rx-ff02"].Sent));
    }

    [Fact]
    public async Task HecateCableIsAskedFirstAndTheReceiverIsLeftAlone()
    {
        var clock = new BhFakeClock(); var bus = new Bus([.. HecateReceiver(), .. HecateCable()]);
        bus.Devices["cable-ff02"] = new Dongle(clock, Frame(0xe0, 0x35, 0xbb, 0x07, 0x00, 0x01, 88, 0x01));
        bus.Devices["rx-ff02"] = new Dongle(clock, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 10, 0x00));
        var s = Assert.Single(await new HecateProvider(bus, clock).PollAsync());
        Assert.Equal(("hecate:g5max", (int?)88, true, "USB cable"), (s.Key, s.Level, s.Charging, s.Via));
        Assert.Equal(new[] { "cable-ff02" }, bus.Opened);
        Assert.Equal(Frame(0xe0, 0x35, 0xbb, 0x01), Assert.Single(bus.Devices["cable-ff02"].Sent));
    }

    [Fact]
    public void HecateRepliesMustMatchTheirLink()
    {
        var cable = HecateProvider.Links[0]; var receiver = HecateProvider.Links[1];
        Assert.Null(HecateProvider.ParseReply(receiver, Frame(0xe0, 0x35, 0xbb, 0x07, 0x00, 0x01, 50, 0)));   // a cable frame on the receiver
        Assert.Null(HecateProvider.ParseReply(cable, Frame(0xe0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 50, 0)));      // wrong kind byte
        Assert.Null(HecateProvider.ParseReply(receiver, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 0, 0)));     // 0 % is not a reading
        Assert.Null(HecateProvider.ParseReply(receiver, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 101, 0)));
        Assert.Null(HecateProvider.ParseReply(receiver, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x02, 50, 0)));
        Assert.Null(HecateProvider.ParseReply(receiver, [0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 50]));             // truncated
        Assert.Equal((100, false), HecateProvider.ParseReply(receiver, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 100, 0)));
    }

    [Fact]
    public async Task HecateSilenceKeepsTheLastLevelGreyedForABoundedTime()
    {
        var clock = new BhFakeClock(); var bus = new Bus(HecateReceiver());
        bus.Devices["rx-ff02"] = new Dongle(clock, Frame(0xd0, 0x35, 0xbb, 0x0a, 0x00, 0x01, 61, 0x01));
        var provider = new HecateProvider(bus, clock);
        Assert.Equal(61, Assert.Single(await provider.PollAsync()).Level);
        bus.Devices["rx-ff02"] = new Dongle(clock);
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)61, false, false, true, false), (held.Level, held.Online, held.Charging, held.Asleep, held.ChargingKnown));
        clock.UnixSeconds += 301;                                                             // past the five-minute hold
        bus.Devices["rx-ff02"] = new Dongle(clock);
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task HecateOtherIdsAndCollectionsAreNeverOpened()
    {
        var clock = new BhFakeClock();
        // the G5M PRO mouse receiver (Pulsar/CompX reader) and the unread G2 headset dongle
        var bus = new Bus(Info(0x35bb, 0xd3fb, "mouse", 0xff02, 2), Info(0x35bb, 0xa009, "g2", 0xff02, 2), Info(0x35bb, 0xa00b, "rx-ff00", 0xff00, 1));
        Assert.Empty(await new HecateProvider(bus, clock).PollAsync());
        Assert.Empty(bus.Opened);
    }

    // ---------------------------------------------------------------- ATK N9 V2

    // hub_5565_headsets.cpp: the dongles show FF90:0001 (64/64) next to FF82:0001 (64/64); only FF90 is asked.
    private static HidDeviceInfo[] Blk(ushort vid, ushort pid, string name) =>
        [Info(vid, pid, name + "-ff82", 0xff82, 1, 3), Info(vid, pid, name + "-ff90", 0xff90, 1, 3), Info(vid, pid, name + "-cc", 0x000c, 1, 3)];

    [Theory]
    [InlineData(0x373b, 0x1262, "atk_n9v2:1262", "ATK N9 V2 Ultimate")]
    [InlineData(0x373b, 0x12d4, "atk_n9v2:12d4", "ATK N9 V2 PRO")]
    [InlineData(0x373b, 0x12d6, "atk_n9v2:12d6", "ATK N9 V2 Ultra")]
    public async Task N9V2FamilyReadsTheBlkFrameOnTheFf90CollectionOnly(int vid, int pid, string key, string name)
    {
        // 55 65 64 02 (100 %, on battery): the answer BatteryHub's hub_5565_headsets.cpp comment quotes for this
        // read (seen on a sibling dongle of the same file); for these ids the frame follows its documented layout
        var clock = new BhFakeClock(); var bus = new Bus(Blk((ushort)vid, (ushort)pid, "d"));
        bus.Devices["d-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 0x64, 0x02));
        var s = Assert.Single(await new AtkN9V2Provider(bus, clock).PollAsync());
        Assert.Equal((key, name, (int?)100, false, true, false), (s.Key, s.Name, s.Level, s.Charging, s.Online, s.Full));
        Assert.Equal(("headset", "atk_n9", "2.4 GHz receiver"), (s.Kind, s.Source, s.Via));
        Assert.Equal(new[] { "d-ff90" }, bus.Opened);
        Assert.Equal(Frame(0x55, 0x65, 0x01), Assert.Single(bus.Devices["d-ff90"].Sent));
        Assert.Equal(new ushort[] { 0x373b }, bus.Enumerated);
    }

    [Theory]
    [InlineData(40, 3, 40, true, false)]
    [InlineData(100, 4, 100, false, true)]
    [InlineData(0, 4, 100, false, true)]       // full with no level: 100
    [InlineData(0, 2, 0, false, false)]
    public void N9V2PowerStates(int level, int state, int expected, bool charging, bool full) =>
        Assert.Equal((false, expected, charging, full), AtkN9V2Provider.ParseReply(Frame(0x55, 0x65, level, state)));

    [Fact]
    public void N9V2OffGoneAndForeignFrames()
    {
        Assert.True(AtkN9V2Provider.ParseReply(Frame(0x55, 0x0a))!.Value.Off);
        Assert.True(AtkN9V2Provider.ParseReply(Frame(0x55, 0x65, 0, 0x1a))!.Value.Off);
        Assert.Null(AtkN9V2Provider.ParseReply(Frame(0x55, 0x65, 101, 2)));
        Assert.Null(AtkN9V2Provider.ParseReply(Frame(0x55, 0x65, 50, 9)));
        Assert.Null(AtkN9V2Provider.ParseReply(Frame(0x55, 0x65, 0x01, 0x00)));     // the request read back
        Assert.Null(AtkN9V2Provider.ParseReply(Frame(0x56, 0x65, 50, 2)));
        Assert.Null(AtkN9V2Provider.ParseReply([0x55, 0x65, 50]));
    }

    [Fact]
    public async Task N9V2DongleIsNotListedUntilItAnswers()
    {
        var clock = new BhFakeClock(); var bus = new Bus([.. Blk(0x373b, 0x1262, "a"), .. Blk(0x373b, 0x12d4, "b")]);
        bus.Devices["a-ff90"] = new Dongle(clock); bus.Devices["b-ff90"] = new Dongle(clock, Frame(0x55, 0x0a));
        Assert.Empty(await new AtkN9V2Provider(bus, clock).PollAsync());
        Assert.Equal(new[] { "a-ff90", "b-ff90" }, bus.Opened);
    }

    [Fact]
    public async Task N9V2OffShowsNothingAndSilenceHoldsForABoundedTime()
    {
        var clock = new BhFakeClock(); var bus = new Bus(Blk(0x373b, 0x1262, "n9"));
        bus.Devices["n9-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 57, 0x03));
        var provider = new AtkN9V2Provider(bus, clock);
        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)57, true), (live.Level, live.Charging));
        bus.Devices["n9-ff90"] = new Dongle(clock);
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)57, false, false, true), (held.Level, held.Online, held.Charging, held.Asleep));
        clock.UnixSeconds += 301;                                                             // past the five-minute hold
        bus.Devices["n9-ff90"] = new Dongle(clock);
        Assert.Empty(await provider.PollAsync());
        bus.Devices["n9-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 57, 0x02));
        Assert.Single(await provider.PollAsync());
        bus.Devices["n9-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 0, 0x1a));    // headset gone: nothing, no hold
        Assert.Empty(await provider.PollAsync());
        bus.Devices["n9-ff90"] = new Dongle(clock);
        Assert.Empty(await provider.PollAsync());
    }

    // BatteryHub's experimental VXE V1 (10d6:0016) and Havit H2039BG (10d6:b011) and the Actions 4801/4802
    // dongles are never written: on Actions 10d6 dongles report 55 on ff90 is a firmware-update trigger.
    [Theory]
    [InlineData(0x10d6, 0x0016)]
    [InlineData(0x10d6, 0xb011)]
    [InlineData(0x10d6, 0x4801)]
    [InlineData(0x10d6, 0x4802)]
    [InlineData(0x373b, 0x1263)]
    public async Task N9V2SiblingIdsAreNeverOpened(int vid, int pid)
    {
        var clock = new BhFakeClock(); var bus = new Bus(Blk((ushort)vid, (ushort)pid, "d"));
        bus.Devices["d-ff90"] = new Dongle(clock, Frame(0x55, 0x65, 50, 2));
        Assert.Empty(await new AtkN9V2Provider(bus, clock).PollAsync());
        Assert.Empty(bus.Opened);
    }

    // HidApiNative.OpenPath throws ArgumentException for a path it cannot use: an unusable device, not a failed poll.
    [Fact]
    public async Task AnInvalidPathIsAnUnusableDeviceForEveryReader()
    {
        var clock = new BhFakeClock(); var invalid = new ArgumentException("invalid device path");
        var k03s = new Bus(Info(0x36f9, 0xc001, "x", 0xff90, 1, 0, K03S)) { OpenFailure = invalid };
        var hecate = new Bus(HecateReceiver()) { OpenFailure = invalid };
        var n9 = new Bus(Blk(0x373b, 0x12d6, "n9")) { OpenFailure = invalid };
        foreach (var (bus, provider) in new (Bus, IDeviceProvider)[]
            { (k03s, new XiberiaProvider(k03s, clock)), (hecate, new HecateProvider(hecate, clock)), (n9, new AtkN9V2Provider(n9, clock)) })
        {
            Assert.Empty(await provider.PollAsync());
            Assert.Single(bus.Opened);
            Assert.Contains("  open: invalid device path", provider.Diagnostics);
        }
    }
}
