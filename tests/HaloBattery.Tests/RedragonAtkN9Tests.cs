using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_redragon_atk_n9.py (#604): independent wire fixtures from the pinned sources in the
// provider docs. No hardware or network: serial ports and HID handles are replaced.
public sealed class RedragonAtkN9Tests
{
    private static byte[] SerialReply(int command, int value)
    { var frame = new byte[64]; frame[0] = 4; frame[2] = (byte)command; frame[4] = (byte)value; return frame; }

    private sealed class FakePort(int connected = 1, int battery = 0xB2, bool fail = false) : IAtkN9SerialConnection
    {
        public readonly List<byte[]> Writes = [];
        public Func<int, byte[]>? ReadOverride;
        private byte[] data = [];
        public bool Closed;
        public void ResetInputBuffer() => data = [];
        public int Write(ReadOnlySpan<byte> request)
        {
            Writes.Add(request.ToArray());
            if (fail) throw new IOException("unplugged");
            int command = request[2];
            // Unrelated event followed by a reply split over several reads.
            data = [.. SerialReply(9, 1), .. SerialReply(command, command == 4 ? connected : battery)];
            return request.Length;
        }
        public byte[] Read(int count)
        {
            if (ReadOverride is not null) return ReadOverride(count);
            int take = Math.Min(Math.Min(count, 13), data.Length);
            var chunk = data[..take]; data = data[take..]; return chunk;
        }
        public void Dispose() => Closed = true;
    }
    private sealed class FakeSerial(IEnumerable<AtkN9SerialPort> ports, params FakePort[] opened) : IAtkN9SerialTransport
    {
        public IEnumerable<AtkN9SerialPort> PortList = ports;
        private readonly Queue<FakePort> queue = new(opened);
        public readonly List<(string Device, int Baud, int Read, int Write)> Opens = [];
        public IReadOnlyList<AtkN9SerialPort> Ports() => PortList.ToArray();
        public IAtkN9SerialConnection Open(string device, int baudRate, int readTimeoutMilliseconds, int writeTimeoutMilliseconds)
        { Opens.Add((device, baudRate, readTimeoutMilliseconds, writeTimeoutMilliseconds)); return queue.Dequeue(); }
    }
    private sealed class SequenceClock(params double[] values) : IClock
    {
        private readonly Queue<double> queue = new(values);
        public double UnixSeconds => queue.Count > 1 ? queue.Dequeue() : queue.Peek();
    }
    private static AtkN9SerialPort Unit(ushort pid = 0x11CB) => new("COM3", 0x373B, pid, "unit");

    private static async Task<(IReadOnlyList<DeviceStatus> Found, FakeSerial Serial)> Poll(FakePort port, ushort pid = 0x11CB)
    {
        var serial = new FakeSerial([Unit(pid)], port);
        return (await new AtkN9Provider(serial, new ReceiverClock()).PollAsync(), serial);
    }

    [Fact]
    public void RequestsAreOnlyGets()
    {
        Assert.Equal(new byte[] { 2, 0, 3 }.Concat(new byte[61]), AtkN9Provider.MakeRequest(3));
        Assert.Equal(new byte[] { 2, 0, 4 }.Concat(new byte[61]), AtkN9Provider.MakeRequest(4));
        Assert.Throws<ArgumentOutOfRangeException>(() => AtkN9Provider.MakeRequest(5));
    }

    [Theory]
    [InlineData(0, 0, false)] [InlineData(100, 100, false)] [InlineData(128, 0, true)] [InlineData(228, 100, true)] [InlineData(178, 50, true)]
    public void PowerBoundariesAndCharging(int value, int level, bool charging) =>
        Assert.Equal((level, charging), AtkN9Provider.ParsePower(SerialReply(3, value)));

    [Theory]
    [InlineData(101)] [InlineData(127)] [InlineData(229)] [InlineData(255)]
    public void PowerOutOfRangeIsRefused(int value) => Assert.Null(AtkN9Provider.ParsePower(SerialReply(3, value)));

    [Fact]
    public void RejectsShortGarbageWrongCommandAndLengths()
    {
        var frame = SerialReply(3, 50);
        foreach (var data in new byte[][] { [], frame[..5], new byte[64], [.. frame, (byte)'x'], SerialReply(4, 1), [3, .. frame[1..]], [64, .. frame[1..]] })
            Assert.Null(AtkN9Provider.ParsePower(data));
        Assert.Null(AtkN9Provider.ParseLink(SerialReply(4, 2)));
        Assert.True(AtkN9Provider.ParseLink(SerialReply(4, 1)));
        Assert.False(AtkN9Provider.ParseLink(SerialReply(4, 0)));
    }

    [Fact]
    public async Task PollFragmentedReplyAndEvents()
    {
        var port = new FakePort();
        var (found, serial) = await Poll(port);
        var s = Assert.Single(found);
        Assert.Equal((50, true, "headset", "atk_n9", "atk_n9:unit", "ATK N9 Pro"), (s.Level, s.Charging, s.Kind, s.Source, s.Key, s.Name));
        Assert.Equal(new[] { AtkN9Provider.MakeRequest(4), AtkN9Provider.MakeRequest(3) }, port.Writes);
        Assert.True(port.Closed);
        Assert.Equal(new[] { ("COM3", 9600, 100, 500) }, serial.Opens);
    }

    // BatteryHub atk_serial.cpp @ 1f964ae1: N9 Pro cable 373b:11ca, N9 Ultra receiver 373b:1204 and
    // cable 373b:1203 answer the same serial GETs. The frames are the ones this file already uses
    // (reply length 4, category 0, command, value in byte 4); 0x46 = 70 % on battery, the N9 Ultra's
    // 10 % steps; 0xB2 = 50 % charging.
    [Fact]
    public async Task ExtraModelsReadTheUltraAndTheCablesButNeverTheProReceiver()
    {
        AtkN9SerialPort Port(string device, ushort pid) => new(device, 0x373B, pid, device.ToLowerInvariant());
        var ultra = new FakePort(battery: 0x46); var proCable = new FakePort(); var ultraCable = new FakePort();
        var serial = new FakeSerial([Port("COM3", 0x11CB), Port("COM4", 0x1204), Port("COM5", 0x11CA), Port("COM6", 0x1203), Port("COM7", 0x1178)],
            ultra, proCable, ultraCable);
        var found = await new AtkN9Provider(serial, new ReceiverClock(), models: AtkN9Provider.ExtraModels).PollAsync();
        Assert.Equal(new[] { "COM4", "COM5", "COM6" }, serial.Opens.Select(o => o.Device));    // never COM3 (the N9 Pro receiver's own reader) or COM7
        Assert.Equal(new[]
        {
            ("atk_n9:1204:com4", "ATK N9 Ultra", (int?)70, false, "2.4 GHz receiver"),
            ("atk_n9:11ca:com5", "ATK N9 Pro", (int?)50, true, "USB cable"),
            ("atk_n9:1203:com6", "ATK N9 Ultra", (int?)50, true, "USB cable"),
        }, found.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Via)));
        Assert.All(found, s => Assert.Equal(("headset", "atk_n9", true), (s.Kind, s.Source, s.Online)));
        Assert.Equal(new[] { AtkN9Provider.MakeRequest(4), AtkN9Provider.MakeRequest(3) }, ultra.Writes);
        Assert.True(ultra.Closed && proCable.Closed && ultraCable.Closed);
    }

    // Review on #789: cable and receiver of one headset plugged in together. GETs 4 and 3 carry no
    // headset serial, so the two ports can't be tied to one headset: Halo keeps two icons rather
    // than guess, even when both ports report the same USB serial string ("n9") or none at all
    // (the key then falls back to the COM name). Without the product id in the ported keys, a
    // shared USB serial would give both readings one key that flips between 70 % and 50 %.
    [Theory]
    [InlineData("n9")] [InlineData("")]
    public async Task ProCableAndReceiverTogetherStayTwoIcons(string usbSerial)
    {
        AtkN9SerialPort[] ports = [new("COM3", 0x373B, 0x11CB, usbSerial), new("COM5", 0x373B, 0x11CA, usbSerial)];
        // The registry's two instances: the recorded N9 Pro receiver reader and the ported ids.
        var receiver = new FakePort(battery: 0x46); var cable = new FakePort(battery: 0xB2);
        var receiverSerial = new FakeSerial(ports, receiver); var cableSerial = new FakeSerial(ports, cable);
        var found = (await new AtkN9Provider(receiverSerial, new ReceiverClock()).PollAsync())
            .Concat(await new AtkN9Provider(cableSerial, new ReceiverClock(), models: AtkN9Provider.ExtraModels).PollAsync()).ToArray();
        string id = usbSerial == "" ? "COM3" : "n9", cableId = usbSerial == "" ? "COM5" : "n9";
        Assert.Equal(new[]
        {
            ("atk_n9:" + id, "ATK N9 Pro", (int?)70, false, ""),
            ("atk_n9:11ca:" + cableId, "ATK N9 Pro", (int?)50, true, "USB cable"),
        }, found.Select(s => (s.Key, s.Name, s.Level, s.Charging, s.Via ?? "")));
        Assert.Equal(new[] { "COM3" }, receiverSerial.Opens.Select(o => o.Device));
        Assert.Equal(new[] { "COM5" }, cableSerial.Opens.Select(o => o.Device));
    }

    [Fact]
    public async Task UltraCableAndReceiverWithOneUsbSerialStayTwoIcons()
    {
        var receiver = new FakePort(battery: 0x46); var cable = new FakePort(battery: 0xB2);
        var serial = new FakeSerial([new("COM4", 0x373B, 0x1204, "n9"), new("COM6", 0x373B, 0x1203, "n9")], receiver, cable);
        var found = await new AtkN9Provider(serial, new ReceiverClock(), models: AtkN9Provider.ExtraModels).PollAsync();
        Assert.Equal(new[]
        {
            ("atk_n9:1204:n9", (int?)70, "2.4 GHz receiver"),
            ("atk_n9:1203:n9", (int?)50, "USB cable"),
        }, found.Select(s => (s.Key, s.Level, s.Via)));
    }

    [Fact]
    public async Task ExtraModelWithTheHeadsetOffShowsNothing()
    {
        var port = new FakePort(connected: 0);
        var serial = new FakeSerial([new("COM4", 0x373B, 0x1204, "u")], port);
        Assert.Empty(await new AtkN9Provider(serial, new ReceiverClock(), models: AtkN9Provider.ExtraModels).PollAsync());
        Assert.Single(port.Writes); Assert.True(port.Closed);
    }

    [Theory]
    [InlineData(0x11CB, true)] [InlineData(0x11CA, true)] [InlineData(0x1204, true)] [InlineData(0x1203, true)] [InlineData(0x1178, false)]
    public void TransportOpensOnlyKnownN9SerialIds(int pid, bool opens)
    {
        var discovery = new FixedDiscovery([new("COM9", 0x373B, (ushort)pid, "x")]); int opened = 0;
        var transport = new AtkN9SerialTransport(discovery, (_, _, _, _) => { opened++; return new FakePort(); });
        if (opens) transport.Open("COM9", 9600, 100, 500).Dispose();
        else Assert.Throws<IOException>(() => transport.Open("COM9", 9600, 100, 500));
        Assert.Equal(opens ? 1 : 0, opened);
    }

    private sealed class FixedDiscovery(IReadOnlyList<AtkN9SerialPort> ports) : IAtkN9PortDiscovery
    { public IReadOnlyList<AtkN9SerialPort> Ports() => ports; }

    [Fact]
    public async Task OffDoesNotQueryBattery()
    {
        var port = new FakePort(connected: 0);
        var s = Assert.Single((await Poll(port)).Found);
        Assert.False(s.Online); Assert.Null(s.Level); Assert.False(s.ChargingKnown);
        Assert.Single(port.Writes);
    }

    [Fact]
    public async Task PowerCycleRecoversWithSameIdentity()
    {
        var serial = new FakeSerial([Unit()], new FakePort(), new FakePort(connected: 0), new FakePort(battery: 49));
        var provider = new AtkN9Provider(serial, new ReceiverClock());
        var readings = new List<DeviceStatus>();
        for (int i = 0; i < 3; i++) readings.Add(Assert.Single(await provider.PollAsync()));
        Assert.Equal(new[] { true, false, true }, readings.Select(s => s.Online));
        Assert.Equal(new int?[] { 50, null, 49 }, readings.Select(s => s.Level));
        Assert.Single(readings.Select(s => s.Key).Distinct());
        Assert.Equal(5, provider.RefreshInterval);
        serial.PortList = [];
        Assert.Empty(await provider.PollAsync());
        Assert.Null(provider.RefreshInterval);
    }

    [Fact]
    public async Task UnrelatedDeviceIsNeverOpened()
    {
        var (found, serial) = await Poll(new FakePort(), pid: 0x1204);
        Assert.Empty(found); Assert.Empty(serial.Opens);
    }

    [Fact]
    public async Task UnplugDuringQueryClosesPort()
    {
        var port = new FakePort(fail: true);
        Assert.Empty((await Poll(port)).Found);
        Assert.True(port.Closed);
    }

    [Fact]
    public void SilentPortHasBoundedDeadline()
    {
        var port = new FakePort { ReadOverride = _ => [] };
        Assert.Null(new AtkN9Provider(new FakeSerial([]), new SequenceClock(0, 0.1, 2)).Query(port, 3));
    }

    [Fact]
    public async Task UnavailableBackendReportsAndNeverListsPorts()
    {
        var provider = new AtkN9Provider(AtkN9SerialTransport.FromTransport(new ScriptedHidTransport()), new ReceiverClock());
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[ATK N9] serial transport is unavailable", provider.Diagnostics);
        Assert.Null(provider.RefreshInterval);
    }

    [Fact]
    public void InstanceIdSerialFollowsPyserial()
    {
        Assert.Equal(((ushort?)0x373B, (ushort?)0x11CB, "ABC123"), AtkN9WindowsPortDiscovery.ParseInstanceId(@"USB\VID_373B&PID_11CB\ABC123"));
        var composite = AtkN9WindowsPortDiscovery.ParseInstanceId(@"USB\VID_373B&PID_11CB&MI_00\6&2B3C4D&0&0000");
        Assert.Equal(((ushort?)0x373B, (ushort?)0x11CB), (composite.Vid, composite.Pid));
        Assert.False(AtkN9WindowsPortDiscovery.IsSerialNumber(composite.Serial));
        Assert.Equal(((ushort?)null, (ushort?)null, (string?)null), AtkN9WindowsPortDiscovery.ParseInstanceId(@"ACPI\PNP0501\1"));
    }

    // --- Redragon M916 Pro 4K on the Pulsar/Compx reader

    private sealed class Caps : IGenericHidReportCaps { public HidReportLengths? Get(byte[] path) => new(17, 17, 0); }
    private static HidDeviceInfo Redragon(string path, ushort pid = 0xF54F, ushort page = 0xFF02) => ScriptedHidTransport.Info(path, 0x3554, pid, page, 2);
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static byte[] PowerFrame(int level, int flag)
    { byte[] frame = [8, 4, 0, 0, 0, 2, (byte)level, (byte)flag, 0, 0, 0, 0, 0, 0, 0, 0, 0]; frame[16] = (byte)((0x55 - frame.Sum(b => b)) & 255); return frame; }

    [Fact]
    public async Task PowerCycleGreysCachedLevelAndRecovers()
    {
        var frame = Hex("08 04 00 00 00 02 37 00 0f 40 00 00 00 00 00 00 c1");
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Redragon("report8")) { Clock = clock };
        foreach (var reply in new[] { frame, null, frame }) hid.Next.Enqueue(reply is null ? new ScriptedHidDevice([], []) : new ScriptedHidDevice([], reply));
        var provider = new PulsarProvider(hid, clock, new Caps());
        var readings = new List<DeviceStatus>();
        for (int i = 0; i < 3; i++) readings.Add(Assert.Single(await provider.PollAsync()));
        Assert.Equal(new[] { true, false, true }, readings.Select(s => s.Online));
        Assert.Equal(new int?[] { 55, 55, 55 }, readings.Select(s => s.Level));
        Assert.True(readings[1].WakeOnInput);
        Assert.Single(readings.Select(s => s.Key).Distinct());
        Assert.Equal(15, provider.RefreshInterval);
        hid.Devices.Clear();
        Assert.Empty(await provider.PollAsync());
        Assert.Null(provider.RefreshInterval);
    }

    [Theory]
    [InlineData(0, 0, false)] [InlineData(1, 0, true)] [InlineData(100, 1, true)] [InlineData(101, 0, false)] [InlineData(50, 2, false)]
    public async Task BoundariesAndUnknownChargeAreNotInvented(int level, int flag, bool valid)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Redragon("report8")) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], PowerFrame(level, flag)));
        var found = await new PulsarProvider(hid, clock, new Caps()).PollAsync();
        Assert.Equal(valid, found.Count > 0);
        if (valid) Assert.Equal(level, found[0].Level);
    }

    [Theory]
    [InlineData(0xF54C)] [InlineData(0xF54F)] [InlineData(0xF55F)] [InlineData(0xF54E)] [InlineData(0xF54D)]
    public async Task OnlyDocumentedCollectionIsOpened(int pid)
    {
        // Reference WebHID payload 04 00 00 00 00 02 32 01 0f a0 ..., with report ID 08 and
        // checksum 65 (sum of the complete frame = 55 mod 256).
        var reply = Hex("08 04 00 00 00 02 32 01 0f a0 00 00 00 00 00 00 65");
        Assert.Equal(0x55, reply.Sum(b => b) & 255);
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Redragon("wrong", (ushort)pid, 0xFF04), Redragon("right", (ushort)pid)) { Clock = clock };
        var dev = new ScriptedHidDevice([], reply); hid.Next.Enqueue(dev);
        var found = await new PulsarProvider(hid, clock, new Caps()).PollAsync();
        Assert.Equal(new[] { "right" }, hid.Opened);
        Assert.Equal(new[] { new byte[] { 8, 4 }.Concat(new byte[14]).Append((byte)0x49).ToArray() }, dev.Writes);
        Assert.Equal((50, true), (found[0].Level, found[0].Charging));
        Assert.Equal(1, dev.Closed);
    }

    // #857: the reporter's cable 3554:F54D ("3-Mode Mouse") with its full layout. Only the interface-1
    // FF02:0002 collection is opened; the mouse gets the M916 Pro 4K cable name on its own key, and
    // a report-8 answer with the charge flag set shows charging.
    [Fact]
    public async Task TheSecondCableIdIsReadOnItsReport8CollectionOnly()
    {
        var clock = new ReceiverClock();
        HidDeviceInfo Col(string path, int iface, ushort page, ushort usage) =>
            ScriptedHidTransport.Info(path, 0x3554, 0xF54D, page, usage, iface, "3-Mode Mouse");
        var hid = new ScriptedHidTransport(
            Col("if0-mouse", 0, 0x0001, 0x0006), Col("if1-ff02", 1, 0xFF02, 0x0002), Col("if1-ff04", 1, 0xFF04, 0x0002),
            Col("if1-ff05", 1, 0xFF05, 0x0000), Col("if1-ff03", 1, 0xFF03, 0x0000), Col("if1-consumer", 1, 0x000C, 0x0001),
            Col("if1-system", 1, 0x0001, 0x0080), Col("if2-mouse", 2, 0x0001, 0x0002)) { Clock = clock };
        var dev = new ScriptedHidDevice([], PowerFrame(64, 1)); hid.Next.Enqueue(dev);
        var provider = new PulsarProvider(hid, clock, new Caps());
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(new[] { "if1-ff02" }, hid.Opened);
        Assert.Equal(("pulsar:3554f54d", "Redragon M916 Pro 4K (wired)", 64, true), (status.Key, status.Name, status.Level.GetValueOrDefault(), status.Charging));
        // The M916 Pro 4K rules apply to it too: its own 15 s refresh, and a charge flag outside 0/1
        // is not a reading.
        Assert.Equal(15, provider.RefreshInterval);
        hid.Next.Enqueue(new ScriptedHidDevice([], PowerFrame(64, 2)));
        var held = Assert.Single(await provider.PollAsync());
        Assert.False(held.Online);
    }

    [Fact]
    public async Task NoReport8CollectionMeansNoIo()
    {
        var hid = new ScriptedHidTransport(Redragon("wrong", 0xF54F, 0xFF04));
        Assert.Empty(await new PulsarProvider(hid, new ReceiverClock(), new Caps()).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
