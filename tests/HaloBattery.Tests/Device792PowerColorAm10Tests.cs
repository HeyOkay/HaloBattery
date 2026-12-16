using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// #792: the PowerColor ALPHYN AM10 on its 2DBF:5036 receiver ("PowerColor MD10 Wireless Receiver").
// The collection layout is the reporter's own Diagnostics HID list; the two battery replies are the
// exact frames from the reporter's USB captures of PowerColor Keystone (100 % on battery, 100 %
// charging). Every other frame here is built from the byte positions in docs/protocols.md.
public sealed class Device792PowerColorAm10Tests
{
    private const ushort Vid = 0x2dbf, Pid = 0x5036;
    private const string Status = "rx-if2-ff00-0001", Product = "PowerColor MD10 Wireless Receiver";
    private const string OnBattery = "c0 0a 09 00 00 64 00 00 32 10", Charging = "c0 0a 09 00 00 64 01 00 dd 0f";

    private sealed class Caps : IGenericHidReportCaps
    {
        public Dictionary<string, HidReportLengths> Lengths { get; } = new(StringComparer.Ordinal);
        public HidReportLengths? Get(byte[] path) => Lengths.GetValueOrDefault(Encoding.Latin1.GetString(path));
    }

    /// <summary>An interrupt collection: <see cref="Pending"/> holds the input already queued, every
    /// write queues the frames the script answers it with. Feature I/O fails the test.</summary>
    private sealed class Receiver(BhPortClock clock, Func<int, IEnumerable<byte[]>>? answer = null) : IHidDevice
    {
        public Queue<byte[]> Pending { get; } = new();
        public List<byte[]> Sent { get; } = [];
        public List<(int Length, int Timeout, bool AfterWrite)> Reads { get; } = [];
        /// <summary>Returned by every read once the queue is empty (a receiver that never stops talking).</summary>
        public byte[]? Endless { get; set; }
        /// <summary>Seconds the fake clock moves on every read.</summary>
        public double SecondsPerRead { get; set; }
        public bool Disposed { get; private set; }
        public Exception? WriteError { get; set; }
        public int Write(ReadOnlySpan<byte> report)
        {
            if (WriteError is { } error) throw error;
            Sent.Add(report.ToArray());
            foreach (var frame in answer?.Invoke(Sent.Count) ?? []) Pending.Enqueue(frame);
            return report.Length;
        }
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Reads.Add((length, timeoutMilliseconds, Sent.Count > 0)); clock.Now += SecondsPerRead;
            var frame = Pending.Count > 0 ? Pending.Dequeue() : Endless ?? [];
            return frame[..Math.Min(frame.Length, length)];
        }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("feature report sent");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("feature report read");
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Disposed = true;
    }

    /// <summary>Any I/O on a collection the reader must not use fails the test.</summary>
    private sealed class Forbidden(string path) : IHidDevice
    {
        private InvalidOperationException Wrong() => new("wrong collection used: " + path);
        public int Write(ReadOnlySpan<byte> report) => throw Wrong();
        public byte[] Read(int length, int timeoutMilliseconds) => throw Wrong();
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw Wrong();
        public byte[] GetFeatureReport(byte reportId, int length) => throw Wrong();
        public void SetNonBlocking(bool nonBlocking) => throw Wrong();
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw Wrong();
        public HidReportLengths? GetReportLengths() => throw Wrong();
        public void Dispose() { }
    }

    private sealed class Hid : IHidTransport
    {
        public List<HidDeviceInfo> Infos { get; } = [];
        public Dictionary<string, IHidDevice> Devices { get; } = new(StringComparer.Ordinal);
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

    private static HidDeviceInfo Info(string path, ushort page, ushort usage, int iface, ushort pid = Pid, ushort vid = Vid) =>
        new(Encoding.Latin1.GetBytes(path), vid, pid, null, 0, "PowerColor", Product, page, usage, iface);

    /// <summary>The reporter's receiver: if0 0001:0002, if1 0001:0006 and 000c:0001, if2 ff00:0001
    /// (64-byte input and output reports, no report ids: 65 bytes to Windows).</summary>
    private static void AddReceiver(Hid hid, Caps caps, int output = 65)
    {
        hid.Infos.AddRange([
            Info("rx-if0-0001-0002", 0x0001, 0x0002, 0),
            Info("rx-if1-0001-0006", 0x0001, 0x0006, 1),
            Info("rx-if1-000c-0001", 0x000c, 0x0001, 1),
            Info(Status, 0xff00, 0x0001, 2),
        ]);
        caps.Lengths[Status] = new(65, output, 0);
        foreach (var d in hid.Infos)
        {
            string path = Encoding.Latin1.GetString(d.Path);
            caps.Lengths.TryAdd(path, new(8, 0, 0));
            hid.Devices.TryAdd(path, new Forbidden(path));
        }
    }

    /// <summary>A 64-byte input frame: the given bytes, zero-filled.</summary>
    private static byte[] Frame(string hex)
    {
        var frame = new byte[64];
        Convert.FromHexString(hex.Replace(" ", "")).CopyTo(frame, 0);
        return frame;
    }

    private static byte[] Battery(int level, int charging = 0) => Frame($"c0 0a 09 00 00 {level:x2} {charging:x2} 00 32 10");

    private static (Hid Hid, Caps Caps, BhPortClock Clock) Setup() => (new Hid(), new Caps(), new BhPortClock());

    private static PowerColorAm10Provider Provider(Hid hid, Caps caps, BhPortClock clock) => new(hid, clock, caps, nativeWriteErrorsAsNegative: false);

    /// <summary>The receiver answers every write with the given frames.</summary>
    private static Receiver Answer(Hid hid, BhPortClock clock, params byte[][] frames)
    {
        var receiver = new Receiver(clock, _ => frames); hid.Devices[Status] = receiver; return receiver;
    }

    [Fact]
    public async Task TheReportersCaptureOnBatteryReadsOneHundredNotCharging()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock, Frame(OnBattery));
        var provider = Provider(hid, caps, clock);

        var status = Assert.Single(await provider.PollAsync());

        Assert.Equal([Status], hid.Opened);
        var sent = Assert.Single(receiver.Sent);
        var expected = new byte[65]; expected[1] = 0xc0; expected[2] = 0x0a;
        Assert.Equal(expected, sent);
        Assert.True(receiver.Disposed);
        Assert.Equal("powercolor_am10:5036", status.Key);
        Assert.Equal("PowerColor ALPHYN AM10", status.Name);
        Assert.Equal(100, status.Level);
        Assert.False(status.Charging); Assert.True(status.ChargingKnown); Assert.True(status.Online); Assert.False(status.Asleep);
        Assert.Equal("2.4 GHz receiver", status.Via); Assert.Equal("mouse", status.Kind); Assert.Equal("powercolor_am10", status.Source);
        Assert.Equal(new[]
        {
            "[PowerColor AM10] pid=5036 iface=2 product='PowerColor MD10 Wireless Receiver' output=65",
            "  drained 0 stale report(s)",
            "  sent c0 0a",
            "  reply: c0 0a 09 00 00 64 00 00 32 10 00 00",
            "  level=100 charging=0 voltage=4146 (probably mV)",
            "  -> powercolor_am10:5036: PowerColor ALPHYN AM10, 100",
        }, provider.Diagnostics);
    }

    [Fact]
    public async Task TheReportersCaptureWhileChargingReadsOneHundredCharging()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, Frame(Charging));
        var provider = Provider(hid, caps, clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging); Assert.True(status.ChargingKnown); Assert.True(status.Online);
        Assert.Contains("  level=100 charging=1 voltage=4061 (probably mV)", provider.Diagnostics);
        Assert.Contains("  -> powercolor_am10:5036: PowerColor ALPHYN AM10, 100, charging", provider.Diagnostics);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(37)]
    [InlineData(99)]
    public async Task OtherLevelsAreReadFromByteFive(int level)
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, Battery(level));
        Assert.Equal(level, Assert.Single(await Provider(hid, caps, clock).PollAsync()).Level);
    }

    [Fact]
    public async Task AStaleFrameIsDrainedBeforeTheRequest()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock, Frame(OnBattery));
        receiver.Pending.Enqueue(Battery(50, 1));   // an unsolicited c0 0a frame from earlier
        var provider = Provider(hid, caps, clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(100, status.Level); Assert.False(status.Charging);
        Assert.Equal(new (int, int, bool)[] { (64, 10, false), (64, 10, false), (64, 100, true) }, receiver.Reads);
        Assert.Contains("  drained 1 stale report(s)", provider.Diagnostics);
        Assert.DoesNotContain(provider.Diagnostics, l => l.StartsWith("  reply: c0 0a 09 00 00 32", StringComparison.Ordinal));
    }

    [Fact]
    public async Task DrainingAndWaitingAreBoundedWhenTheReceiverNeverStopsTalking()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock);
        receiver.Endless = Frame("c0 83 01 02");
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Single(receiver.Sent);
        Assert.Equal(4, receiver.Reads.Count(r => !r.AfterWrite));
        Assert.Equal(10, receiver.Reads.Count(r => r.AfterWrite));
        Assert.Contains("  drained 4 stale report(s)", provider.Diagnostics);
        Assert.Contains("  no c0 0a reply within 1000 ms", provider.Diagnostics);
        Assert.Equal(10, provider.Diagnostics.Count(l => l == "  reply: c0 83 01 02 00 00 00 00 00 00 00 00"));
    }

    [Fact]
    public async Task TheReplyWaitEndsAfterAboutASecond()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock);
        receiver.SecondsPerRead = 0.25;
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        // drain: one empty read; after the write: reads at 0, 0.25, 0.5 and 0.75 s
        Assert.Equal(1, receiver.Reads.Count(r => !r.AfterWrite));
        Assert.Equal(4, receiver.Reads.Count(r => r.AfterWrite));
    }

    [Fact]
    public async Task AnUnrelatedFrameBeforeTheReplyIsSkipped()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock, Frame("c0 06 02 01"), Frame("c0 0a 01 05"), Frame(Charging));
        var provider = Provider(hid, caps, clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(100, status.Level); Assert.True(status.Charging);
        Assert.Contains("  reply: c0 06 02 01 00 00 00 00 00 00 00 00", provider.Diagnostics);
        Assert.Contains("  reply: c0 0a 01 05 00 00 00 00 00 00 00 00", provider.Diagnostics);
        Assert.Contains("  reply: c0 0a 09 00 00 64 01 00 dd 0f 00 00", provider.Diagnostics);
        Assert.Equal(3, receiver.Reads.Count(r => r.AfterWrite));
    }

    [Fact]
    public async Task NoReplyIsNoStatus()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock);
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Single(receiver.Sent);
        Assert.Equal(new[]
        {
            "[PowerColor AM10] pid=5036 iface=2 product='PowerColor MD10 Wireless Receiver' output=65",
            "  drained 0 stale report(s)",
            "  sent c0 0a",
            "  no c0 0a reply within 1000 ms",
        }, provider.Diagnostics);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    [InlineData(255)]
    public async Task ALevelByteOfZeroOrAboveOneHundredIsNoReading(int level)
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, Battery(level));
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains($"  level byte {level} is not a level (mouse asleep or off?)", provider.Diagnostics);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(0xff)]
    public async Task AnUnknownChargingValueKeepsTheLevelWithChargingUnknown(int charging)
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, Battery(80, charging));
        var status = Assert.Single(await Provider(hid, caps, clock).PollAsync());
        Assert.Equal(80, status.Level); Assert.False(status.Charging); Assert.False(status.ChargingKnown);
    }

    public static TheoryData<string, byte[]> Malformed => new()
    {
        { "wrong marker", Frame("c1 0a 09 00 00 64 00 00 32 10") },
        { "wrong command", Frame("c0 0b 09 00 00 64 00 00 32 10") },
        { "wrong payload length", Frame("c0 0a 08 00 00 64 00 00 32 10") },
        { "short frame", Frame(OnBattery)[..9] },
    };

    [Theory]
    [MemberData(nameof(Malformed))]
    public async Task AFrameThatIsNotTheBatteryReplyIsIgnored(string why, byte[] reply)
    {
        _ = why;
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, reply);
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  no c0 0a reply within 1000 ms", provider.Diagnostics);
    }

    [Fact]
    public async Task AFrameOfTenBytesIsEnough()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        Answer(hid, clock, Frame(OnBattery)[..10]);
        Assert.Equal(100, Assert.Single(await Provider(hid, caps, clock).PollAsync()).Level);
    }

    [Fact]
    public async Task ARefusedWriteIsNoStatus()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var receiver = Answer(hid, clock, Frame(OnBattery));
        receiver.WriteError = new IOException("write failed");
        var provider = new PowerColorAm10Provider(hid, clock, caps, nativeWriteErrorsAsNegative: true);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  write c0 0a: refused", provider.Diagnostics);
        Assert.DoesNotContain(receiver.Reads, r => r.AfterWrite);
    }

    [Fact]
    public async Task AnUnknownOutputLengthIsTried()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        caps.Lengths.Remove(Status);
        Answer(hid, clock, Frame(OnBattery));
        var provider = Provider(hid, caps, clock);
        Assert.Equal(100, Assert.Single(await provider.PollAsync()).Level);
        Assert.Contains("[PowerColor AM10] pid=5036 iface=2 product='PowerColor MD10 Wireless Receiver' output=unknown", provider.Diagnostics);
    }

    [Theory]
    [InlineData(64)]
    [InlineData(33)]
    [InlineData(129)]
    [InlineData(0)]
    public async Task AnotherOutputLengthIsNeverOpened(int output)
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps, output);
        Answer(hid, clock, Frame(OnBattery));
        Assert.Empty(await Provider(hid, caps, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task OtherIdsInterfacesAndCollectionsAreNeverOpened()
    {
        var (hid, caps, clock) = Setup();
        // the vendor collection everywhere except where it belongs: wrong interface, wrong usage
        // page or usage, a sibling product id and 5036 under another vendor id
        foreach (var (path, vid, pid, page, usage, iface) in new (string, ushort, ushort, ushort, ushort, int)[]
        {
            ("ff00-0001-if1", Vid, Pid, 0xff00, 0x0001, 1),
            ("ff00-0001-if0", Vid, Pid, 0xff00, 0x0001, 0),
            ("ff00-0001-if3", Vid, Pid, 0xff00, 0x0001, 3),
            ("ff01-0001-if2", Vid, Pid, 0xff01, 0x0001, 2),
            ("ff00-0002-if2", Vid, Pid, 0xff00, 0x0002, 2),
            ("pid-5035", Vid, 0x5035, 0xff00, 0x0001, 2),
            ("pid-5037", Vid, 0x5037, 0xff00, 0x0001, 2),
            ("vid-2dbe", 0x2dbe, Pid, 0xff00, 0x0001, 2),
            ("vid-2dc0", 0x2dc0, Pid, 0xff00, 0x0001, 2),
        })
        {
            hid.Infos.Add(Info(path, page, usage, iface, pid, vid));
            caps.Lengths[path] = new(65, 65, 0);
            hid.Devices[path] = new Forbidden(path);
        }
        hid.AllVendors = true;
        var provider = Provider(hid, caps, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Empty(provider.Diagnostics);
    }

    [Fact]
    public async Task TheVendorCollectionOnAnotherInterfaceIsSkippedNextToTheRealOne()
    {
        var (hid, caps, clock) = Setup();
        hid.Infos.Add(Info("ff00-0001-if1", 0xff00, 0x0001, 1));
        caps.Lengths["ff00-0001-if1"] = new(65, 65, 0);
        hid.Devices["ff00-0001-if1"] = new Forbidden("ff00-0001-if1");
        AddReceiver(hid, caps);
        Answer(hid, clock, Frame(OnBattery));
        Assert.Equal(100, Assert.Single(await Provider(hid, caps, clock).PollAsync()).Level);
        Assert.Equal([Status], hid.Opened);
    }

    [Fact]
    public async Task ASilentMouseKeepsItsLastLevelGreyedForFiveMinutes()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        bool awake = true;
        hid.Devices[Status] = new Receiver(clock, _ => awake ? [Frame(Charging)] : []);
        var provider = Provider(hid, caps, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Charging);

        awake = false; clock.Now = 299;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal("powercolor_am10:5036", held.Key); Assert.Equal("PowerColor ALPHYN AM10", held.Name);
        Assert.Equal(100, held.Level); Assert.False(held.Online); Assert.True(held.Asleep); Assert.True(held.WakeOnInput);
        Assert.False(held.Charging); Assert.False(held.ChargingKnown);
        Assert.Equal("2.4 GHz receiver", held.Via); Assert.Equal("mouse", held.Kind);

        clock.Now = 301;
        Assert.Empty(await provider.PollAsync());
    }

    // #792, the reporter's fourth Diagnostics (cable plugged into the PC, 90 % a moment earlier): the
    // receiver answered c0 0a with a short 03 frame, not the 09 battery frame. It carries no level, so
    // the last one stays greyed, as for a silent mouse, and the next battery frame shows it again.
    [Fact]
    public async Task TheShortFrameSeenWhileChargingFromThePcKeepsTheLastLevelGreyed()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        var reply = Battery(90, 1);
        hid.Devices[Status] = new Receiver(clock, _ => [reply]);
        var provider = Provider(hid, caps, clock);
        var first = Assert.Single(await provider.PollAsync()); Assert.Equal((90, true), (first.Level.GetValueOrDefault(), first.Charging));
        reply = Frame("c0 0a 03 00 ec fa 0a"); clock.Now = 15;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal((90, false, true), (held.Level.GetValueOrDefault(), held.Online, held.Asleep));
        Assert.Contains(provider.Diagnostics, line => line.Contains("reply: c0 0a 03 00 ec fa 0a", StringComparison.Ordinal));
        reply = Battery(91, 1); clock.Now = 30;
        var back = Assert.Single(await provider.PollAsync());
        Assert.Equal((91, true, true), (back.Level.GetValueOrDefault(), back.Online, back.Charging));
    }

    [Fact]
    public async Task AZeroLevelAfterAReadingIsHeldLikeSleep()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        bool awake = true;
        hid.Devices[Status] = new Receiver(clock, _ => [awake ? Battery(64) : Battery(0)]);
        var provider = Provider(hid, caps, clock);
        Assert.Equal(64, Assert.Single(await provider.PollAsync()).Level);
        awake = false; clock.Now = 120;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal(64, held.Level); Assert.True(held.Asleep); Assert.False(held.Online);
    }

    [Fact]
    public async Task UnpluggingTheReceiverForgetsTheHeldLevel()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        bool awake = true;
        hid.Devices[Status] = new Receiver(clock, _ => awake ? [Frame(OnBattery)] : []);
        var provider = Provider(hid, caps, clock);
        Assert.Single(await provider.PollAsync());
        var infos = hid.Infos.ToList(); hid.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
        hid.Infos.AddRange(infos); awake = false;
        Assert.Empty(await provider.PollAsync());
    }

    // #861 review: receiver A gives a level and is replaced by receiver B before the next poll, with no empty
    // poll in between. B is silent: A's level is not shown for it. When B then reads, its own level is held.
    [Fact]
    public async Task AnotherReceiverInPlaceOfTheOneThatGaveTheLevelDoesNotShowIt()
    {
        var (hid, caps, clock) = Setup(); AddReceiver(hid, caps);
        hid.Devices[Status] = new Receiver(clock, _ => [Battery(64)]);
        var provider = Provider(hid, caps, clock);
        Assert.Equal(64, Assert.Single(await provider.PollAsync()).Level);

        const string Other = "rx2-if2-ff00-0001"; bool awake = false;
        hid.Infos.Clear(); hid.Infos.Add(Info(Other, 0xff00, 0x0001, 2)); caps.Lengths[Other] = new(65, 65, 0);
        hid.Devices[Other] = new Receiver(clock, _ => awake ? [Battery(37)] : []);
        clock.Now = 15;
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  the receiver that gave the held level is gone: held level dropped", provider.Diagnostics);

        awake = true; clock.Now = 30;
        Assert.Equal(37, Assert.Single(await provider.PollAsync()).Level);
        awake = false; clock.Now = 45;
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal((37, true), (held.Level.GetValueOrDefault(), held.Asleep));
    }

    [Fact]
    public void TheProviderIsRegisteredUnderItsOwnFamily()
    {
        var providers = HaloBattery.Core.Providers.ProviderRegistry.Create(hid: new Hid());
        Assert.Single(providers.OfType<PowerColorAm10Provider>());
        var names = providers.Select(p => p.Name).ToArray();
        Assert.Equal("delux_m800", names[Array.IndexOf(names, "powercolor_am10") - 1]);
        Assert.Contains("powercolor_am10", HaloBattery.Core.Presentation.SettingsParityCatalog.FamilyNames);
    }
}
