using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #792: the 248A:5B2F receiver (Delux M800 Pro / original Ninjutso Sora / the reporter's Machenike
// M7 Pro) and its 248A:5B2E cable. The receiver layout is the reporter's own HID list; the feature
// and input lengths are the ones BatteryHub owner dumps show for the same receiver (FF00:0001 has a
// 33-byte feature report only). Replies are built from the field positions documented in
// docs/protocols.md, not captured bytes.
public sealed class Device792DeluxM800Tests
{
    private const ushort Vid = 0x248a, ReceiverPid = 0x5b2f, CablePid = 0x5b2e;
    private const string Status = "rx-if1-ff00", CableStatus = "cable-ff00";

    private sealed class Caps : IGenericHidReportCaps
    {
        public Dictionary<string, HidReportLengths> Lengths { get; } = new(StringComparer.Ordinal);
        public HidReportLengths? Get(byte[] path) => Lengths.GetValueOrDefault(Encoding.Latin1.GetString(path));
    }

    /// <summary>A feature-only collection: every SET_FEATURE is recorded, GET_FEATURE answers from the
    /// script with the sequence number of the request it follows; input/output I/O fails the test.</summary>
    private sealed class Dongle(Func<byte, byte[]?> answer) : IHidDevice
    {
        public List<byte[]> Sent { get; } = [];
        public List<(byte ReportId, int Length)> Gets { get; } = [];
        public byte[] Sequences => Sent.Select(s => s[4]).ToArray();
        public bool Disposed { get; private set; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { Sent.Add(report.ToArray()); return report.Length; }
        public byte[] GetFeatureReport(byte reportId, int length)
        {
            Gets.Add((reportId, length));
            var reply = Sent.Count == 0 ? null : answer(Sent[^1][4]);
            return reply is null ? [] : reply[..Math.Min(reply.Length, length)];
        }
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("output report written");
        public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException("input report read");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Disposed = true;
    }

    private sealed class Hid : IHidTransport
    {
        public List<HidDeviceInfo> Infos { get; } = [];
        public Dictionary<string, Dongle> Devices { get; } = new(StringComparer.Ordinal);
        public List<string> Opened { get; } = [];
        /// <summary>Return every entry whatever vendor id is asked for, so the reader's own id gate is tested.</summary>
        public bool AllVendors { get; set; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) =>
            Infos.Where(d => (AllVendors || vendorId == 0 || d.VendorId == vendorId) && (productId == 0 || d.ProductId == productId)).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            string key = Encoding.Latin1.GetString(path); Opened.Add(key);
            return Devices.TryGetValue(key, out var device) ? device : throw new IOException("no fake device at " + key);
        }
    }

    private static HidDeviceInfo Info(string path, ushort pid, ushort page, ushort usage, int iface, string product = "Wireless-Receiver", ushort vid = Vid) =>
        new(Encoding.Latin1.GetBytes(path), vid, pid, null, 0, "SSCYPL", product, page, usage, iface);

    /// <summary>The reporter's receiver: if0 0001:0002, if1 0001:0006 / 0001:0080 / 000c:0001 /
    /// ff00:0001 / 0001:0000 / 0001:0000, if2 ffef:0000.</summary>
    private static void AddReceiver(Hid hid, Caps caps, string product = "Wireless-Receiver", int feature = 33)
    {
        hid.Infos.AddRange([
            Info("rx-if0-0001-0002", ReceiverPid, 0x0001, 0x0002, 0, product),
            Info("rx-if1-0001-0006", ReceiverPid, 0x0001, 0x0006, 1, product),
            Info("rx-if1-0001-0080", ReceiverPid, 0x0001, 0x0080, 1, product),
            Info("rx-if1-000c-0001", ReceiverPid, 0x000c, 0x0001, 1, product),
            Info(Status, ReceiverPid, 0xff00, 0x0001, 1, product),
            Info("rx-if1-0001-0000a", ReceiverPid, 0x0001, 0x0000, 1, product),
            Info("rx-if1-0001-0000b", ReceiverPid, 0x0001, 0x0000, 1, product),
            Info("rx-if2-ffef-0000", ReceiverPid, 0xffef, 0x0000, 2, product),
        ]);
        caps.Lengths[Status] = new(0, 0, feature);
        caps.Lengths["rx-if2-ffef-0000"] = new(33, 0, 0);
        foreach (var d in hid.Infos.Where(d => d.ProductId == ReceiverPid))
        {
            string path = Encoding.Latin1.GetString(d.Path);
            caps.Lengths.TryAdd(path, new(8, 0, 0));
            hid.Devices.TryAdd(path, new Dongle(_ => throw new InvalidOperationException("wrong collection asked: " + path)));
        }
    }

    private static void AddCable(Hid hid, Caps caps, string product = "USB Gaming Mouse")
    {
        hid.Infos.Add(Info("cable-if0-0001-0002", CablePid, 0x0001, 0x0002, 0, product));
        hid.Infos.Add(Info(CableStatus, CablePid, 0xff00, 0x0001, 1, product));
        caps.Lengths[CableStatus] = new(0, 0, 33);
        caps.Lengths["cable-if0-0001-0002"] = new(8, 0, 0);
        hid.Devices["cable-if0-0001-0002"] = new Dongle(_ => throw new InvalidOperationException("wrong cable collection asked"));
    }

    private static byte[] Reply(int percent = 80, byte state = 0, byte link = 1, string model = "M802", byte sensor = 0x3a,
        byte r0 = 0x0c, byte r2 = 0x20, int length = 33)
    {
        var r = new byte[length];
        r[0] = r0; r[1] = 0x01; r[2] = r2; r[6] = link;
        for (int i = 0; i < 4 && i < model.Length; i++) r[8 + i] = (byte)model[i];
        r[15] = sensor; r[18] = (byte)percent; r[19] = state;
        return r;
    }

    private static (Hid Hid, Caps Caps, BhPortClock Clock) Setup() => (new Hid(), new Caps(), new BhPortClock());

    private static DeluxM800Provider Provider(Hid hid, Caps caps, BhPortClock clock) => new(hid, clock, caps, nativeWriteErrorsAsNegative: false);

    private static Dongle Answer(Hid hid, string path, Func<byte, byte[]?> answer) { var d = new Dongle(answer); hid.Devices[path] = d; return d; }

    [Fact]
    public async Task ReporterLayoutAsksOnlyTheFeatureCollectionOnceAndReadsTheLevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var dongle = Answer(hid, Status, _ => Reply(80, 0, model: "M7PX", sensor: 0x3a));
        var provider = Provider(hid, caps, clock);

        var status = Assert.Single(await provider.PollAsync());

        Assert.Equal([Status], hid.Opened);
        var sent = Assert.Single(dongle.Sent);
        var expected = new byte[33]; expected[0] = 0x0c; expected[1] = 0x01; expected[2] = 0x20; expected[4] = 1;
        Assert.Equal(expected, sent);
        Assert.Equal([((byte)0x0c, 33)], dongle.Gets);
        Assert.True(dongle.Disposed);
        Assert.Equal("delux_m800:5b2f", status.Key);
        Assert.Equal("Wireless mouse (248A:5B2F receiver)", status.Name);
        Assert.Equal(80, status.Level);
        Assert.False(status.Charging); Assert.True(status.ChargingKnown); Assert.True(status.Online); Assert.False(status.Asleep);
        Assert.Equal("2.4 GHz receiver", status.Via); Assert.Equal("mouse", status.Kind); Assert.Equal("delux_m800", status.Source);
        Assert.Contains("  model='M7PX' sensor=0x3a link=1 percent=80 state=0", provider.Diagnostics);
        Assert.Contains(provider.Diagnostics, l => l.StartsWith("  reply seq=1: 0c 01 20 00 00 00 01 00 4d 37 50 58", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ChargingKeepsTheLevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(55, 1));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(55, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown); Assert.False(status.Full); Assert.True(status.Online);
    }

    [Fact]
    public async Task FullShowsOneHundredChargingAndFull()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(97, 2));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging); Assert.True(status.Full); Assert.True(status.Online);
    }

    [Fact]
    public async Task ChargingWithoutALinkedLevelShowsChargingWithNoNumber()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(0, 1, link: 0));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Null(status.Level); Assert.True(status.Charging); Assert.Equal("state.charging_level_unknown", status.UiMessage);
    }

    // #792: the reporter's Machenike M7 Pro, from his two Diagnostics files (2.1.0 test build 2).
    private static byte[] ReporterReply(string hex)
    {
        var r = new byte[33];
        Convert.FromHexString(hex.Replace(" ", "")).CopyTo(r, 0);
        return r;
    }

    [Fact]
    public async Task TheReportersM7ProOnBatteryReadsFiftyThreeAsMachenikeM7Pro()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => ReporterReply("0c 01 20 00 03 01 10 00 4d 32 36 33 27 01 00 95 36 ff 35 00"));
        var provider = Provider(hid, caps, clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal("Machenike M7 Pro", status.Name); Assert.Equal("delux_m800:5b2f", status.Key);
        Assert.Equal(53, status.Level); Assert.False(status.Charging); Assert.True(status.ChargingKnown); Assert.False(status.Full);
        Assert.Contains("  model='M263' sensor=0x95 link=16 percent=53 state=0", provider.Diagnostics);
    }

    [Fact]
    public async Task TheReportersM7ProChargingAtOneHundredShowsChargingWithNoNumber()
    {
        // his file while charging: 100 at state 1 (not full) a minute after reading 53 on battery
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => ReporterReply("0c 01 20 00 02 01 10 00 4d 32 36 33 27 01 00 95 36 ff 64 01"));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal("Machenike M7 Pro", status.Name);
        Assert.Null(status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown); Assert.False(status.Full);
        Assert.Equal("state.charging_level_unknown", status.UiMessage);
    }

    [Fact]
    public async Task NinetyNineWhileChargingIsStillALevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(99, 1));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(99, status.Level); Assert.True(status.Charging); Assert.False(status.Full);
    }

    [Fact]
    public async Task AnUndocumentedStateKeepsTheLevelWithChargingUnknown()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(61, 3));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(61, status.Level); Assert.False(status.Charging); Assert.False(status.ChargingKnown);
    }

    [Fact]
    public async Task NoLinkOnTheFirstReceiverAnswerAsksOnceMoreWithTheNextSequence()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var dongle = Answer(hid, Status, seq => seq == 1 ? Reply(0, 0, link: 0) : Reply(64, 0, link: 1));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(new byte[] { 1, 2 }, dongle.Sequences);
        Assert.Equal(64, status.Level);
    }

    [Fact]
    public async Task AnInvalidSecondAnswerKeepsTheFirst()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        // [6] = 0 but a level: the mouse counts as linked; the second answer is not a status frame
        var dongle = Answer(hid, Status, seq => seq == 1 ? Reply(50, 0, link: 0) : Reply(70, r2: 0x21));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(new byte[] { 1, 2 }, dongle.Sequences);
        Assert.Equal(50, status.Level);
    }

    [Fact]
    public async Task ALinkWithoutALevelIsNoReading()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var dongle = Answer(hid, Status, _ => Reply(0, 0, link: 1));
        Assert.Empty(await Provider(hid, caps, clock).PollAsync());
        Assert.Single(dongle.Sent);
    }

    [Fact]
    public async Task TheSequenceNumberGrowsOnEveryRequestAcrossPolls()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var dongle = Answer(hid, Status, seq => seq == 2 ? Reply(0, 0, link: 0) : Reply(80));
        var provider = Provider(hid, caps, clock);
        for (int i = 0; i < 3; i++) Assert.Single(await provider.PollAsync());
        // poll 1: seq 1; poll 2: seq 2 had no link, so seq 3 was asked; poll 3: seq 4
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, dongle.Sequences);
    }

    [Theory]
    [InlineData("Wireless-Receiver", "M802", "Delux M800 Pro")]
    [InlineData("Ninjutso Sora", "M802", "Ninjutso Sora")]
    [InlineData("NINJUTSO SORA Receiver", "XY12", "Ninjutso Sora")]
    [InlineData("Wireless-Receiver", "M263", "Machenike M7 Pro")]
    [InlineData("Wireless-Receiver", "M7P1", "Wireless mouse (248A:5B2F receiver)")]
    [InlineData("Wireless-Receiver", "m263", "Wireless mouse (248A:5B2F receiver)")]
    [InlineData("Wireless-Receiver", "m802", "Wireless mouse (248A:5B2F receiver)")]
    public async Task TheNameComesFromTheProductStringThenTheModelCode(string product, string model, string name)
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, product);
        Answer(hid, Status, _ => Reply(80, model: model));
        Assert.Equal(name, Assert.Single(await Provider(hid, caps, clock).PollAsync()).Name);
    }

    [Fact]
    public async Task TheCableWinsOverTheReceiverOnOneIcon()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps); AddCable(hid, caps);
        var cable = Answer(hid, CableStatus, _ => Reply(72, 1, link: 0));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal([CableStatus], hid.Opened);
        Assert.Equal(new byte[] { 1 }, cable.Sequences);   // no second ask on the cable
        Assert.Equal("delux_m800:5b2f", status.Key);
        Assert.Equal(72, status.Level); Assert.True(status.Charging); Assert.Equal("USB cable", status.Via);
        Assert.Equal("Delux M800 Pro", status.Name);
    }

    [Fact]
    public async Task AnUnlinkedCableLeavesTheReceiverToAnswer()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps); AddCable(hid, caps);
        var cable = Answer(hid, CableStatus, _ => Reply(0, 0, link: 0));
        var receiver = Answer(hid, Status, _ => Reply(44));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal([CableStatus, Status], hid.Opened);
        Assert.Equal(new byte[] { 1 }, cable.Sequences);
        Assert.Equal(new byte[] { 2 }, receiver.Sequences);
        Assert.Equal(44, status.Level); Assert.Equal("2.4 GHz receiver", status.Via); Assert.Equal("delux_m800:5b2f", status.Key);
    }

    [Fact]
    public async Task TheReceiversSoraNameCarriesOverToTheCable()
    {
        // M802 is the M800 Pro the Sora is built on: no contradiction, one icon, and the receiver (which would
        // throw if asked) is not asked while the cable answers
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddCable(hid, caps, "USB Gaming Mouse");
        Answer(hid, CableStatus, _ => Reply(90, 1, model: "M802"));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(("Ninjutso Sora", "delux_m800:5b2f", (int?)90), (status.Name, status.Key, status.Level));
        Assert.Equal([CableStatus], hid.Opened);
    }

    // Review on #838: the name comes from the endpoint that answered, and a cable whose own answer contradicts the sole
    // receiver's product string (an M7 Pro's M263 next to a Sora receiver) is another mouse: it gets its own icon and
    // the receiver is still asked, so a live Sora on the receiver neither disappears nor lends the M7 Pro its key.
    [Fact]
    public async Task AWiredM7ProNextToALiveSoraReceiverShowsBothMiceOnTheirOwnKeys()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddCable(hid, caps, "USB Gaming Mouse");
        var cable = Answer(hid, CableStatus, _ => Reply(64, 0, model: "M263"));
        var sora = Answer(hid, Status, _ => Reply(80, 0, model: "M802"));
        var statuses = await Provider(hid, caps, clock).PollAsync();
        Assert.Equal(2, statuses.Count);
        Assert.Equal(("delux_m800:5b2e", "Machenike M7 Pro", (int?)64, "USB cable", true), (statuses[0].Key, statuses[0].Name, statuses[0].Level, statuses[0].Via, statuses[0].Online));
        Assert.Equal(("delux_m800:5b2f", "Ninjutso Sora", (int?)80, "2.4 GHz receiver", true), (statuses[1].Key, statuses[1].Name, statuses[1].Level, statuses[1].Via, statuses[1].Online));
        Assert.Equal([CableStatus, Status], hid.Opened);
        Assert.Equal(new byte[] { 1 }, cable.Sequences); Assert.Equal(new byte[] { 2 }, sora.Sequences);
    }

    [Fact]
    public async Task AWiredM7ProThatGoesQuietKeepsItsOwnGreyedIconNextToTheSora()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddCable(hid, caps, "USB Gaming Mouse");
        bool m7Awake = true;
        Answer(hid, CableStatus, _ => m7Awake ? Reply(64, 0, model: "M263") : Reply(0, 0, link: 0));
        Answer(hid, Status, _ => Reply(80, 0, model: "M802"));
        var provider = Provider(hid, caps, clock);
        Assert.Equal(["delux_m800:5b2e=64", "delux_m800:5b2f=80"], (await provider.PollAsync()).Select(s => $"{s.Key}={s.Level}"));

        // the cable answers with no mouse linked: its last level stays greyed on its own key, the Sora stays live
        m7Awake = false; clock.Now = 299;
        var quiet = await provider.PollAsync();
        Assert.Equal(2, quiet.Count);
        Assert.Equal(("delux_m800:5b2e", "Machenike M7 Pro", (int?)64, false, true), (quiet[0].Key, quiet[0].Name, quiet[0].Level, quiet[0].Online, quiet[0].Asleep));
        Assert.Equal(("delux_m800:5b2f", "Ninjutso Sora", (int?)80, true), (quiet[1].Key, quiet[1].Name, quiet[1].Level, quiet[1].Online));

        // the cable is unplugged: its held level goes, and it is not shown again when it comes back silent
        var cableInfos = hid.Infos.Where(d => d.ProductId == CablePid).ToList();
        foreach (var d in cableInfos) hid.Infos.Remove(d);
        Assert.Equal(["delux_m800:5b2f=80"], (await provider.PollAsync()).Select(s => $"{s.Key}={s.Level}"));
        hid.Infos.AddRange(cableInfos);
        Assert.Equal(["delux_m800:5b2f=80"], (await provider.PollAsync()).Select(s => $"{s.Key}={s.Level}"));
    }

    [Fact]
    public async Task TheReportersWiredM7ProOnHisOwnReceiverKeepsTheReceiverKeyAndName()
    {
        // his receiver names no mouse (Wireless-Receiver), so his M263 on the cable is the receiver's mouse: one icon
        // on delux_m800:5b2f, and the receiver (which would throw if asked) is not asked while the cable answers
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps); AddCable(hid, caps, "USB Gaming Mouse");
        Answer(hid, CableStatus, _ => ReporterReply("0c 01 20 00 03 01 10 00 4d 32 36 33 27 01 00 95 36 ff 35 00"));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(("delux_m800:5b2f", "Machenike M7 Pro", (int?)53, "USB cable"), (status.Key, status.Name, status.Level, status.Via));
        Assert.Equal([CableStatus], hid.Opened);
    }

    [Theory]
    [InlineData("Machenike M7 Pro", "Ninjutso Sora", true)]
    [InlineData("Machenike M7 Pro", "NINJUTSO SORA Receiver", true)]
    [InlineData("Machenike M7 Pro", "Wireless-Receiver", false)]
    [InlineData("Machenike M7 Pro", null, false)]
    [InlineData("Delux M800 Pro", "Ninjutso Sora", false)]
    [InlineData("Ninjutso Sora", "Ninjutso Sora", false)]
    [InlineData("Wireless mouse (248A:5B2F receiver)", "Ninjutso Sora", false)]
    public void OnlyAKnownOtherMouseContradictsASoraReceiver(string cableName, string? receiverProduct, bool contradicts) =>
        Assert.Equal(contradicts, DeluxM800Provider.Contradicts(cableName, receiverProduct));

    [Fact]
    public async Task ACableWithAnUnknownCodeTakesTheSoleSoraReceiversName()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddCable(hid, caps, "USB Gaming Mouse");
        Answer(hid, CableStatus, _ => Reply(58, 0, model: "ABCD"));
        Assert.Equal("Ninjutso Sora", Assert.Single(await Provider(hid, caps, clock).PollAsync()).Name);
    }

    /// <summary>A receiver's FF00:0001 status collection under its own path (one receiver per path in these tests).</summary>
    private static void AddStatus(Hid hid, Caps caps, string path, string product, ushort pid = ReceiverPid)
    {
        hid.Infos.Add(Info(path, pid, 0xff00, 0x0001, 1, product));
        caps.Lengths[path] = new(0, 0, 33);
    }

    private const string SecondStatus = "rx2-if1-ff00";

    [Fact]
    public async Task TheSecondReceiverAnsweringKeepsItsOwnName()
    {
        // the Sora's receiver is listed first and has no mouse linked; the M7 Pro's receiver answers M263
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddStatus(hid, caps, SecondStatus, "Wireless-Receiver");
        var sora = Answer(hid, Status, _ => Reply(0, 0, link: 0));
        Answer(hid, SecondStatus, _ => Reply(47, 0, model: "M263"));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(new byte[] { 1, 2 }, sora.Sequences);
        Assert.Equal("Machenike M7 Pro", status.Name); Assert.Equal(47, status.Level);
        Assert.Equal("delux_m800:5b2f:rx2-if1-ff00", status.Key);
    }

    [Fact]
    public async Task TwoReceiversWithAMouseEachShowTwoIconsAndHoldThemApart()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddStatus(hid, caps, SecondStatus, "Wireless-Receiver");
        bool secondAwake = true;
        Answer(hid, Status, _ => Reply(80, 0, model: "M802"));
        Answer(hid, SecondStatus, _ => secondAwake ? Reply(40, 1, model: "M263") : Reply(0, 0, link: 0));
        var provider = Provider(hid, caps, clock);

        var both = await provider.PollAsync();
        Assert.Equal(2, both.Count);
        Assert.Equal(("delux_m800:5b2f", "Ninjutso Sora", (int?)80, false), (both[0].Key, both[0].Name, both[0].Level, both[0].Charging));
        Assert.Equal(("delux_m800:5b2f:rx2-if1-ff00", "Machenike M7 Pro", (int?)40, true), (both[1].Key, both[1].Name, both[1].Level, both[1].Charging));

        // the second mouse goes to sleep: its own reading is held greyed, the first stays live
        secondAwake = false; clock.Now = 299;
        var held = await provider.PollAsync();
        Assert.Equal(2, held.Count);
        Assert.Equal(("delux_m800:5b2f", (int?)80, true), (held[0].Key, held[0].Level, held[0].Online));
        Assert.Equal(("delux_m800:5b2f:rx2-if1-ff00", "Machenike M7 Pro", (int?)40, false, true), (held[1].Key, held[1].Name, held[1].Level, held[1].Online, held[1].Asleep));

        clock.Now = 301;
        Assert.Equal("delux_m800:5b2f", Assert.Single(await provider.PollAsync()).Key);
    }

    [Fact]
    public async Task AnUnpluggedSecondReceiverForgetsItsHeldLevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddStatus(hid, caps, SecondStatus, "Wireless-Receiver");
        bool secondAwake = true;
        Answer(hid, Status, _ => Reply(80));
        Answer(hid, SecondStatus, _ => secondAwake ? Reply(40, model: "M263") : Reply(0, 0, link: 0));
        var provider = Provider(hid, caps, clock);
        Assert.Equal(2, (await provider.PollAsync()).Count);
        var second = hid.Infos.Single(d => Encoding.Latin1.GetString(d.Path) == SecondStatus);
        hid.Infos.Remove(second);
        Assert.Equal("delux_m800:5b2f", Assert.Single(await provider.PollAsync()).Key);
        // back, but silent: the level it had before it was unplugged is not shown again
        hid.Infos.Add(second); secondAwake = false;
        Assert.Equal("delux_m800:5b2f", Assert.Single(await provider.PollAsync()).Key);
    }

    [Fact]
    public async Task ReceiverKeysFollowTheReceiverNotItsPlaceInTheList()
    {
        var (hid, caps, clock) = Setup();
        foreach (var (path, level) in new[] { ("rxA", 61), ("rxB", 62), ("rx0", 63) }) { AddStatus(hid, caps, path, "Wireless-Receiver"); Answer(hid, path, _ => Reply(level)); }
        var all = hid.Infos.ToList();
        var provider = Provider(hid, caps, clock);
        async Task<string[]> Poll(params string[] present)
        {
            hid.Infos.Clear(); hid.Infos.AddRange(all.Where(d => present.Contains(Encoding.Latin1.GetString(d.Path))));
            return (await provider.PollAsync()).Select(s => $"{s.Key}={s.Level}").ToArray();
        }
        Assert.Equal(["delux_m800:5b2f=61", "delux_m800:5b2f:rxb=62"], await Poll("rxA", "rxB"));
        // A unplugged: B keeps its own key instead of taking over A's settings and history
        Assert.Equal(["delux_m800:5b2f:rxb=62"], await Poll("rxB"));
        // a new receiver while A is away gets its own key too, though it sorts first
        Assert.Equal(["delux_m800:5b2f:rx0=63", "delux_m800:5b2f:rxb=62"], await Poll("rxB", "rx0"));
        Assert.Equal(["delux_m800:5b2f:rx0=63", "delux_m800:5b2f=61", "delux_m800:5b2f:rxb=62"], await Poll("rxA", "rxB", "rx0"));
    }

    [Fact]
    public async Task ALoneReceiverMovedToAnotherPortKeepsThePlainKey()
    {
        var (hid, caps, clock) = Setup();
        AddStatus(hid, caps, "rxA", "Wireless-Receiver"); Answer(hid, "rxA", _ => Reply(70));
        var provider = Provider(hid, caps, clock);
        Assert.Equal("delux_m800:5b2f", Assert.Single(await provider.PollAsync()).Key);
        hid.Infos.Clear(); AddStatus(hid, caps, "rxZ", "Wireless-Receiver"); Answer(hid, "rxZ", _ => Reply(69));
        Assert.Equal("delux_m800:5b2f", Assert.Single(await provider.PollAsync()).Key);
    }

    [Fact]
    public async Task ACableNextToTwoReceiversGetsItsOwnIconAndNoBorrowedName()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, "Ninjutso Sora"); AddStatus(hid, caps, SecondStatus, "Wireless-Receiver"); AddCable(hid, caps);
        Answer(hid, CableStatus, _ => Reply(72, 1, model: "M802"));
        Answer(hid, Status, _ => Reply(0, 0, link: 0));
        Answer(hid, SecondStatus, _ => Reply(33, 0, model: "M263"));
        var statuses = await Provider(hid, caps, clock).PollAsync();
        Assert.Equal(["delux_m800:5b2e", "delux_m800:5b2f:rx2-if1-ff00"], statuses.Select(s => s.Key));
        // nothing ties the cable to the Sora's receiver, so the cable's own M802 names it
        Assert.Equal(("Delux M800 Pro", (int?)72, "USB cable"), (statuses[0].Name, statuses[0].Level, statuses[0].Via));
        Assert.Equal(("Machenike M7 Pro", (int?)33), (statuses[1].Name, statuses[1].Level));
        Assert.Equal([CableStatus, Status, SecondStatus], hid.Opened);
    }

    [Fact]
    public async Task OneReceiverWithTwoStatusCollectionsIsStillOneReceiver()
    {
        // Windows paths: both collections sit on interface 1 of one receiver, so they share its device instance
        const string first = @"\\?\hid#vid_248a&pid_5b2f&mi_01&col04#7&2a3b4c5d&0&0003#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        const string second = @"\\?\hid#vid_248a&pid_5b2f&mi_01&col05#7&2a3b4c5d&0&0004#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        var (hid, caps, clock) = Setup(); AddStatus(hid, caps, first, "Ninjutso Sora"); AddStatus(hid, caps, second, "Ninjutso Sora");
        AddCable(hid, caps, "USB Gaming Mouse");
        Answer(hid, CableStatus, _ => Reply(0, 0, link: 0));
        Answer(hid, first, _ => Reply(52, 0, model: "XY12"));
        Answer(hid, second, _ => throw new InvalidOperationException("the receiver already answered"));
        var provider = Provider(hid, caps, clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("delux_m800:5b2f", "Ninjutso Sora", (int?)52), (status.Key, status.Name, status.Level));
        // the cable answers next: one receiver, so the Sora name carries over to the shared icon
        Answer(hid, CableStatus, _ => Reply(53, 1, model: "ABCD"));
        status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("delux_m800:5b2f", "Ninjutso Sora", "USB cable"), (status.Key, status.Name, status.Via));
    }

    [Fact]
    public async Task TheCableAloneIsReadWithItsOwnName()
    {
        var (hid, caps, clock) = Setup(); AddCable(hid, caps, "Ninjutso Sora");
        Answer(hid, CableStatus, _ => Reply(33, 1, model: "ABCD"));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal("Ninjutso Sora", status.Name); Assert.Equal(33, status.Level); Assert.Equal("delux_m800:5b2f", status.Key);
    }

    public static TheoryData<string, byte[]> Malformed => new()
    {
        { "wrong report id", Reply(80, r0: 0x0b) },
        { "wrong echo", Reply(80, r2: 0x21) },
        { "percent above 100", Reply(101) },
        { "short frame", Reply(80)[..19] },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task AMalformedReplyIsRejected(string why, byte[] reply)
    {
        _ = why;
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        // link 1 in every frame, so no second ask is involved
        Answer(hid, Status, _ => reply);
        Assert.Empty(await Provider(hid, caps, clock).PollAsync());
    }

    [Fact]
    public async Task AFrameAtTheShortestLengthIsAccepted()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, Status, _ => Reply(100)[..20]);
        Assert.Equal(100, Assert.Single(await Provider(hid, caps, clock).PollAsync()).Level);
    }

    [Fact]
    public async Task ALongerFeatureReportIsAskedAtItsOwnLength()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, feature: 65);
        var dongle = Answer(hid, Status, _ => Reply(80, length: 65));
        Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(65, Assert.Single(dongle.Sent).Length);
        Assert.Equal([((byte)0x0c, 65)], dongle.Gets);
    }

    [Fact]
    public async Task OtherIdsAndCollectionsAreNeverOpened()
    {
        var (hid, caps, clock) = Setup();
        // the reporter's receiver, but its FF00:0001 collection says an 8-byte feature report
        AddReceiver(hid, caps, feature: 8);
        // collections on the right ids with a long enough feature report, one usage page and one usage off
        foreach (var (path, pid, page, usage) in new (string, ushort, ushort, ushort)[] { ("rx-ff01-0001", ReceiverPid, 0xff01, 0x0001), ("cable-ff00-0002", CablePid, 0xff00, 0x0002) })
        {
            hid.Infos.Add(Info(path, pid, page, usage, 1));
            caps.Lengths[path] = new(0, 0, 33);
        }
        // other 248A receivers Halo reads elsewhere, a sibling id, and 5B2F under another vendor id
        foreach (var (vid, pid) in new (ushort, ushort)[] { (Vid, 0x5d2e), (Vid, 0xfa02), (Vid, 0xff30), (Vid, 0xff4c), (Vid, 0x5b2d), (Vid, 0x5b30), (0x249a, ReceiverPid), (0x248b, CablePid) })
        {
            string path = $"other-{vid:x4}-{pid:x4}";
            hid.Infos.Add(Info(path, pid, 0xff00, 0x0001, 1, vid: vid));
            caps.Lengths[path] = new(0, 0, 33);
        }
        hid.AllVendors = true;
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AnUnknownFeatureLengthIsTriedAt33Bytes()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        caps.Lengths.Remove(Status);
        var dongle = Answer(hid, Status, _ => Reply(80));
        Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(33, Assert.Single(dongle.Sent).Length);
    }

    [Fact]
    public async Task ASilentMouseKeepsItsLastLevelGreyedForFiveMinutes()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        bool awake = true;
        Answer(hid, Status, _ => awake ? Reply(80, model: "M802") : Reply(0, 0, link: 0));
        var provider = Provider(hid, caps, clock);
        Assert.Equal(80, Assert.Single(await provider.PollAsync()).Level);

        awake = false; clock.Now = 299;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal("delux_m800:5b2f", held.Key); Assert.Equal("Delux M800 Pro", held.Name);
        Assert.Equal(80, held.Level); Assert.False(held.Online); Assert.True(held.Asleep); Assert.False(held.Charging); Assert.False(held.ChargingKnown);

        clock.Now = 301;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task UnpluggingTheReceiverForgetsTheHeldLevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        bool awake = true;
        Answer(hid, Status, _ => awake ? Reply(80) : Reply(0, 0, link: 0));
        var provider = Provider(hid, caps, clock);
        Assert.Single(await provider.PollAsync());
        var infos = hid.Infos.ToList(); hid.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
        hid.Infos.AddRange(infos); awake = false;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public void TheProviderIsRegisteredUnderItsOwnFamily()
    {
        var providers = HaloBattery.Core.Providers.ProviderRegistry.Create(hid: new Hid());
        Assert.Single(providers.OfType<DeluxM800Provider>());
        Assert.Contains("delux_m800", HaloBattery.Core.Presentation.SettingsParityCatalog.FamilyNames);
    }
}
