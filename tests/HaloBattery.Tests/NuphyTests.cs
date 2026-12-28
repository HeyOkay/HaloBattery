using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// tests/test_nuphy.py (Python #575) plus edge cases required by AGENTS.md.
public sealed class NuphyTests
{
    private static readonly byte[] DocumentedFrame = [0x55, 0x05, 0x00, 0x21, 0x01, 0x20, 0x00, 0x00];

    private static byte[] Wh80Reply(int level, bool charging = false)
    {
        var body = new byte[64];
        new byte[] { 0xaa, 0x05, 0x00, 0x00, 0x01, 0x20, 0x00, 0x00 }.CopyTo(body, 0);
        body[8] = (byte)(level | (charging ? 0x80 : 0));
        body[3] = (byte)(body.Skip(4).Sum(b => b) & 0xff);
        return body;
    }

    [Fact]
    public void RequestIsTheDocumentedFrame()
    {
        var request = NuphyProvider.MakeWh80Request();
        Assert.Equal(DocumentedFrame, request[1..9]);
        Assert.Equal(65, request.Length);
        Assert.Equal(0, request[0]);
    }

    [Fact]
    public void ReplyParsesLevelAndCharging()
    {
        Assert.Equal((100, true), NuphyProvider.ParseWh80(Wh80Reply(100, true)));
        Assert.Equal((73, false), NuphyProvider.ParseWh80(Wh80Reply(73, false)));
    }

    [Fact]
    public void BadChecksumIsRejected()
    {
        var reply = Wh80Reply(73); reply[3] ^= 0xff;
        Assert.Null(NuphyProvider.ParseWh80(reply));
    }

    [Fact]
    public async Task PollReadsTheCable()
    {
        var t = new BhPortTransport(Info(0x19f5, NuphyProvider.Wh80ProductId, "path-a011-1-0001", 0x0001, 0x0000, 1));
        var dev = t.Device("path-a011-1-0001", [Wh80Reply(80, true)]);
        var found = Assert.Single(await new NuphyProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false).PollAsync());
        Assert.Equal(("NuPhy WH80", 80, true), (found.Name, found.Level!.Value, found.Charging));
        Assert.Equal(("nuphy:wh80", "keyboard", "nuphy"), (found.Key, found.Kind, found.Source));
        Assert.Equal(DocumentedFrame, dev.Writes[0][1..9]);
        Assert.True(dev.Disposed);
    }

    // #940: the 2.4 GHz receiver 19f5:2620 (Kick75 IO, Node 100) answers the WH80 query itself
    // with status 0xff (`aa 05 ff 21 01 20 00 00 ..`) and never forwards a battery level, so it is
    // never opened or written. The collections are the reporter's Diagnostics layout; a WH80 cable
    // next to it is still read. Even a valid-looking reply queued on interface 3 is never asked for.
    [Fact]
    public async Task Kick75IoReceiverIsNeverOpenedWhileTheWh80NextToItIsRead()
    {
        const string dongle = "Node 100 HP Dongle";
        var t = new BhPortTransport(
            Info(0x19f5, 0x2620, "u1-if0", 0x0001, 0x0006, 0, dongle),
            Info(0x19f5, 0x2620, "u1-if1", 0x0001, 0x0006, 1, dongle),
            Info(0x19f5, 0x2620, "u1-if2-cc", 0x000c, 0x0001, 2, dongle),
            Info(0x19f5, 0x2620, "u1-if2-mouse", 0x0001, 0x0002, 2, dongle),
            Info(0x19f5, 0x2620, "u1-if2-sys", 0x0001, 0x0080, 2, dongle),
            Info(0x19f5, 0x2620, "u1-if3", 0x0001, 0x0000, 3, dongle),
            Info(0x19f5, NuphyProvider.Wh80ProductId, "wh80", 0x0001, 0x0000, 1));
        var u1 = t.Device("u1-if3", [Wh80Reply(66)]);
        t.Device("wh80", [Wh80Reply(55)]);
        var provider = new NuphyProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false);
        var found = Assert.Single(await provider.PollAsync());
        Assert.Equal(("nuphy:wh80", "NuPhy WH80", 55), (found.Key, found.Name, found.Level!.Value));
        Assert.Equal(["wh80"], t.Opened);
        Assert.Empty(u1.Writes);
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("Kick75") || line.Contains("2620"));
    }

    private static (int Level, bool Charging)? Feed(int[] usages, double start = 0.0)
    {
        var frame = new NuphyHalo96Frame(); (int, bool)? output = null; double now = start;
        foreach (int usage in usages) { output = frame.Consume([0x03, (byte)(usage & 0xff), (byte)(usage >> 8)], now); now += 0.05; }
        return output;
    }

    [Fact]
    public void DigitsWithoutCharging() => Assert.Equal((89, false), Feed([0x07, 0x08 + 5, 0x10 + 9, 0x00]));

    [Fact]
    public void ChargingPrefix() => Assert.Equal((100, true), Feed([0x0f, 0x07, 0x08 + 6, 0x10 + 4, 0x00]));

    [Fact]
    public void IncompleteFrameIsIgnored() => Assert.Null(Feed([0x07, 0x08 + 5]));

    [Fact]
    public void OldPrefixDoesNotCharge()
    {
        var frame = new NuphyHalo96Frame();
        frame.Consume([0x03, 0x0f, 0x00], 0.0);
        frame.Consume([0x03, 0x07, 0x00], 1.0);
        frame.Consume([0x03, 0x08 + 5, 0x00], 1.05);
        frame.Consume([0x03, 0x10 + 0, 0x00], 1.10);
        Assert.Equal((80, false), frame.Consume([0x03, 0x00, 0x00], 1.15));
    }

    [Fact]
    public void FrameRefusesOverHundredSlowDigitsAndForeignReports()
    {
        Assert.Null(Feed([0x07, 0x08 + 6, 0x10 + 5, 0x00]));          // 101 %
        var slow = new NuphyHalo96Frame();
        slow.Consume([0x03, 0x07, 0x00], 0.0);
        Assert.Null(slow.Consume([0x03, 0x08 + 5, 0x00], 0.6));      // gap over 0.5 s resets
        Assert.Equal(NuphyHalo96Frame.Start, slow.Next);
        var foreign = new NuphyHalo96Frame();
        Assert.Null(foreign.Consume([0x01, 0x07, 0x00], 0.0));
        Assert.Null(foreign.Consume([0x03, 0x07], 0.0));
        Assert.Equal(NuphyHalo96Frame.Start, foreign.Next);
    }

    [Theory]
    [InlineData(0, false)] [InlineData(100, false)] [InlineData(100, true)]
    public void Wh80LevelBounds(int level, bool charging) => Assert.Equal((level, charging), NuphyProvider.ParseWh80(Wh80Reply(level, charging)));

    [Fact]
    public void Wh80RefusesOutOfRangeTruncatedAndWrongCommand()
    {
        Assert.Null(NuphyProvider.ParseWh80(Wh80Reply(101)));
        Assert.Null(NuphyProvider.ParseWh80(Wh80Reply(127, true)));
        Assert.Null(NuphyProvider.ParseWh80(Wh80Reply(50)[..63]));
        Assert.Null(NuphyProvider.ParseWh80([]));
        var wire = new byte[65]; Wh80Reply(42).CopyTo(wire, 1);
        Assert.Equal((42, false), NuphyProvider.ParseWh80(wire));
        var request = Wh80Reply(42); request[0] = 0x55;
        Assert.Null(NuphyProvider.ParseWh80(request));
    }

    [Fact]
    public async Task Wh80WithoutInterfaceOneIsNotOpened()
    {
        var t = new BhPortTransport(Info(0x19f5, NuphyProvider.Wh80ProductId, "kbd", 0x0001, 0x0006, 0));
        var provider = new NuphyProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(t.Opened);
        Assert.Contains("[NuPhy] WH80: no interface 1 0001:0000 collection among 1; not queried", provider.Diagnostics);
    }

    [Fact]
    public async Task Wh80SilentOrDisappearingGivesNoStatus()
    {
        var t = new BhPortTransport(Info(0x19f5, NuphyProvider.Wh80ProductId, "k", 0x0001, 0x0000, 1));
        var dev = t.Device("k");
        var provider = new NuphyProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[NuPhy] WH80: no battery reply", provider.Diagnostics);
        dev.ReadFailure = new IOException("unplugged");
        Assert.Empty(await provider.PollAsync());
        // The pre-write drain is outside the read guard in Python too: "query", not "read".
        Assert.Contains("[NuPhy] WH80 query: unplugged", provider.Diagnostics);
        var fresh = new BhPortTransport(Info(0x19f5, NuphyProvider.Wh80ProductId, "k", 0x0001, 0x0000, 1));
        fresh.Device("k").ReadFailure = new IOException("unplugged");
        var second = new NuphyProvider(fresh, fresh.Clock, fresh.Clock.Monotonic);
        Assert.Empty(await second.PollAsync());
        Assert.Contains("[NuPhy] WH80 read: unplugged", second.Diagnostics);
    }

    private sealed class FakeReader : INuphyHalo96Reader
    {
        public (int Level, bool Charging)? Sample;
        public bool Alive { get; set; } = true;
        public bool Stopped { get; private set; }
        public (int Level, bool Charging)? Take() => Sample;
        public IReadOnlyList<string> Diagnostics() => ["  reader line"];
        public void Stop() { Stopped = true; Alive = false; }
    }

    [Fact]
    public async Task Halo96UsesOneReaderPerReceiverAndStopsItWhenUnplugged()
    {
        var info = Info(0x19f5, NuphyProvider.Halo96ProductId, "halo", 0x000c, 0x0001, 1, " NuPhy Halo96 V2 Dongle ");
        var t = new BhPortTransport(info);
        var readers = new List<FakeReader>();
        var provider = new NuphyProvider(t, t.Clock, t.Clock.Monotonic, path => { var r = new FakeReader(); readers.Add(r); return r; });
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[NuPhy] Halo96 V2: no fresh battery broadcast yet", provider.Diagnostics);
        Assert.Contains("  reader line", provider.Diagnostics);
        readers[0].Sample = (64, true);
        var found = Assert.Single(await provider.PollAsync());
        Assert.Equal(("nuphy:halo96:" + NuphyProvider.Identity(info.Path), "NuPhy Halo96 V2", 64, true, "keyboard"), (found.Key, found.Name, found.Level!.Value, found.Charging, found.Kind));
        Assert.Equal(12, NuphyProvider.Identity(info.Path).Length);
        Assert.Single(readers);
        // Python returns before its reader cleanup when no 19f5:3247 collection is enumerated;
        // the reader ends on its own read error once the receiver is really gone.
        t.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
        Assert.False(readers[0].Stopped);
        t.Infos.Add(info with { Path = "halo-moved"u8.ToArray() });
        Assert.Empty(await provider.PollAsync());
        Assert.True(readers[0].Stopped);
        Assert.Equal(2, readers.Count);
        Assert.Empty(t.Opened);   // the provider itself never opens the receiver
    }

    [Fact]
    public async Task Halo96DeadReaderIsReplacedAndOtherProductsAreNotOpened()
    {
        var t = new BhPortTransport(Info(0x19f5, NuphyProvider.Halo96ProductId, "halo", 0x000c, 0x0001, 1, "NuPhy Halo96 V2 Dongle"));
        var readers = new List<FakeReader>();
        var provider = new NuphyProvider(t, t.Clock, t.Clock.Monotonic, path => { var r = new FakeReader(); readers.Add(r); return r; });
        await provider.PollAsync();
        readers[0].Alive = false;
        await provider.PollAsync();
        Assert.Equal(2, readers.Count);
        Assert.True(readers[0].Stopped);
        t.Infos[0] = t.Infos[0] with { Product = "Other Dongle" };
        Assert.Empty(await provider.PollAsync());
        Assert.True(readers[1].Stopped);
        Assert.Contains("[NuPhy] Halo96 V2 receiver id present, but not the 'NuPhy Halo96 V2 Dongle' product; not opened", provider.Diagnostics);
    }

    private sealed class BroadcastDevice(Queue<byte[]> reports) : Core.Transport.IHidDevice
    {
        public volatile bool Disposed;
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Halo96 must never be written to");
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Halo96 must never be written to");
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public byte[] Read(int length, int timeoutMilliseconds)
        {
            Assert.Equal((3, 250), (length, timeoutMilliseconds));
            lock (reports) if (reports.Count > 0) return reports.Dequeue();
            Thread.Sleep(1); return [];
        }
        public void SetNonBlocking(bool nonBlocking) { }
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
        public Core.Transport.HidReportLengths? GetReportLengths() => null;
        public void Dispose() => Disposed = true;
    }

    private sealed class BroadcastTransport(Core.Transport.IHidDevice device) : Core.Transport.IHidTransport
    {
        public IReadOnlyList<Core.Transport.HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => [];
        public Core.Transport.IHidDevice OpenPath(byte[] path) => device;
    }

    [Fact]
    public async Task Halo96ReaderListensOnlyAndExpiresItsSample()
    {
        var reports = new Queue<byte[]>(new[] { 0x0f, 0x07, 0x08 + 4, 0x10 + 2, 0x00 }.Select(u => new byte[] { 0x03, (byte)u, 0x00 }));
        var device = new BroadcastDevice(reports);
        double now = 10;
        var reader = new NuphyHalo96Reader(new BroadcastTransport(device), "halo"u8.ToArray(), () => Volatile.Read(ref now));
        try
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (reader.Take() is null && DateTime.UtcNow < until) await Task.Delay(5);
            Assert.Equal((66, true), reader.Take());
            Assert.Contains("  battery report: 03 00 00 -> 66% charging", reader.Diagnostics());
            Volatile.Write(ref now, 10 + NuphyProvider.Halo96SampleLifetimeSeconds + 1);
            Assert.Null(reader.Take());
        }
        finally { reader.Stop(); }
        await reader.Completion.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.True(device.Disposed);
        Assert.False(reader.Alive);
    }

    [Fact]
    public async Task Halo96ReaderKeepsOnlyItsMostRecentDiagnostics()
    {
        // 30 broadcasts, levels 1..30: the reader lives as long as the receiver is plugged in, so
        // its diagnostics must not grow with every report (PR #1 review, providers part B item 5).
        var reports = new Queue<byte[]>(Enumerable.Range(1, 30)
            .SelectMany(level => new[] { 0x07, 0x08 + (level >> 4), 0x10 + (level & 0x0f), 0x00 })
            .Select(u => new byte[] { 0x03, (byte)u, 0x00 }));
        var device = new BroadcastDevice(reports);
        var reader = new NuphyHalo96Reader(new BroadcastTransport(device), "halo"u8.ToArray(), () => 10);
        try
        {
            var until = DateTime.UtcNow.AddSeconds(10);
            while (reader.Take()?.Level != 30 && DateTime.UtcNow < until) await Task.Delay(5);
            var lines = reader.Diagnostics();
            Assert.Equal(NuphyHalo96Reader.MaxDiagnostics, lines.Count);
            Assert.Equal("  battery report: 03 00 00 -> 11%", lines[0]);
            Assert.Equal("  battery report: 03 00 00 -> 30%", lines[^1]);
        }
        finally { reader.Stop(); }
        await reader.Completion.WaitAsync(TimeSpan.FromSeconds(10));
    }
}
