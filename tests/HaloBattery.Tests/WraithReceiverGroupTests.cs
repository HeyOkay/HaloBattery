using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Review on #842: a Wraith and an INCOTT (or two of either) on 093A:522C each answer the 09 8F
// identity and push the 09 status on their own receiver. The reader must take both from the same
// physical receiver (the instance in the HID path), and give each receiver a key that follows it.
public sealed class WraithReceiverGroupTests
{
    private static readonly byte[] G23V2Identity = [9, 0x8f, 1, 0x0e, 2, 0xf0, 0xf1, 0, 0xff];
    private static readonly byte[] FreestyleIdentity = [9, 0x8f, 0, 20, 0, 0, 0, 0, 0];

    // One physical mouse behind its own receiver: a feature collection (identity, button queries) and an
    // input collection (pushed status). It pushes when a button query reached it, or always while in use.
    private sealed class Mouse(string instance, byte[] identity, byte[] status, bool inUse = false, int featureInterface = 1, int inputInterface = 1, string? inputInstance = null)
    {
        public byte[] Identity { get; } = identity;
        public byte[] Status { get; } = status;
        public bool InUse { get; } = inUse;
        public bool Asked { get; set; }
        public HidDeviceInfo Feature { get; } = Info(instance, featureInterface, 1, 0);
        public HidDeviceInfo Input { get; } = Info(inputInstance ?? instance, inputInterface, 2, 1);
        private static HidDeviceInfo Info(string instance, int iface, int col, int index) =>
            new(Encoding.UTF8.GetBytes($@"\\?\hid#vid_093a&pid_522c&mi_0{iface}&col0{col}#{instance}&000{index}#{{4d1e55b2-f16f-11cf-88cb-001111000030}}"),
                0x093a, 0x522c, null, 0, null, null, 0xff05, (ushort)col, iface);
    }

    private sealed class Bench : IHidTransport
    {
        public VendorMouseQueryClock Clock { get; } = new() { TimeProbeStepMilliseconds = 1 };
        public VendorMouseQueryCaps Caps { get; } = new();
        public List<Mouse> Plugged { get; } = [];
        public void Plug(params Mouse[] mice)
        {
            Plugged.Clear(); Plugged.AddRange(mice);
            foreach (var m in mice) { m.Asked = false; Caps.Set(m.Feature, feature: 9); Caps.Set(m.Input, input: 9); }
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Plugged.SelectMany(m => new[] { m.Feature, m.Input }).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            foreach (var m in Plugged)
            {
                if (m.Feature.Path.AsSpan().SequenceEqual(path)) return new Handle(m, false, Clock);
                if (m.Input.Path.AsSpan().SequenceEqual(path)) return new Handle(m, true, Clock);
            }
            throw new IOException("not plugged");
        }
        private sealed class Handle(Mouse mouse, bool input, VendorMouseQueryClock clock) : IHidDevice
        {
            private byte last;
            public int Write(ReadOnlySpan<byte> report) => throw new IOException("no output report");
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                if (input) throw new IOException("input collection");
                last = report[1]; if (last == 0x86) mouse.Asked = true; return report.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length) => input ? throw new IOException("input collection") : last == 0x8f ? mouse.Identity : [9, last];
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                if (input && (mouse.Asked || mouse.InUse)) return mouse.Status;
                clock.Milliseconds += timeoutMilliseconds; return [];
            }
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => null;
            public HidReportLengths? GetReportLengths() => null;
            public void Dispose() { }
        }
    }

    private static Mouse WraithFreestyle(string instance = "7&aaaa1111&0", int level = 44) => new(instance, FreestyleIdentity, [9, (byte)level]);
    // An INCOTT in use pushes its status unasked (09 E1 = 97 % charging, captured on a G23V2).
    private static Mouse IncottInUse(string instance = "7&bbbb2222&0") => new(instance, G23V2Identity, [9, 0xe1, 0x10, 4, 0, 0x0f, 0x0f, 0x10], inUse: true);

    private static async Task<(string Key, string Name, int? Level, bool Charging)[]> Poll(WraithProvider provider) =>
        (await provider.PollAsync()).Select(s => (s.Key, s.Name, s.Level, s.Charging)).OrderBy(s => s.Key, StringComparer.Ordinal).ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AWraithAndAnIncottOnTwoReceiversEachShowTheirOwnLevel(bool incottFirst)
    {
        var bench = new Bench(); var wraith = WraithFreestyle(); var incott = IncottInUse();
        if (incottFirst) bench.Plug(incott, wraith); else bench.Plug(wraith, incott);
        var rows = await Poll(new WraithProvider(bench, bench.Clock, bench.Caps));
        Assert.Equal(new[] { ("incott:522c", "INCOTT G23V2", (int?)97, true), ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, false) }, rows);
    }

    [Fact]
    public async Task ALoneWraithWithItsCollectionsOnTwoInterfacesIsStillOneDevice()
    {
        // Each interface has its own instance in the path; one instance per interface is one device.
        var bench = new Bench(); bench.Plug(new Mouse("7&aaaa1111&0", FreestyleIdentity, [9, 0xac], featureInterface: 1, inputInterface: 2, inputInstance: "7&cccc3333&0"));
        Assert.Equal(new[] { ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, true) }, await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoWraithReceiversGetKeysByInstanceNotByListOrder(bool reversed)
    {
        var bench = new Bench(); var a = WraithFreestyle("7&aaaa1111&0", 44); var b = WraithFreestyle("7&bbbb2222&0", 61);
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        Assert.Equal(new[] { ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, false), ("wraithw1:522c:7&bbbb2222&0", "Wraith W1 Freestyle", (int?)61, false) },
            await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    [Fact]
    public async Task TheSecondReceiverKeepsItsKeyAfterTheFirstLeavesAndANewcomerGetsItsOwn()
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44); var b = WraithFreestyle("7&bbbb2222&0", 61); var c = WraithFreestyle("7&0000cccc&0", 30);
        bench.Plug(a, b);
        Assert.Equal(["wraithw1:522c", "wraithw1:522c:7&bbbb2222&0"], (await Poll(p)).Select(r => r.Key));
        bench.Plug(b);
        Assert.Equal([("wraithw1:522c:7&bbbb2222&0", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        bench.Plug(c, b);   // c sorts before b and arrives while the holder is away: it still gets its own key
        Assert.Equal([("wraithw1:522c:7&0000cccc&0", (int?)30), ("wraithw1:522c:7&bbbb2222&0", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        bench.Plug(c, a, b);
        Assert.Equal([("wraithw1:522c", (int?)44), ("wraithw1:522c:7&0000cccc&0", (int?)30), ("wraithw1:522c:7&bbbb2222&0", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
    }

    [Fact]
    public async Task ALoneReceiverMovedToAnotherPortKeepsThePlainKey()
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        bench.Plug(WraithFreestyle("7&aaaa1111&0", 44));
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        bench.Plug(WraithFreestyle("7&dddd4444&0", 43));
        Assert.Equal([("wraithw1:522c", (int?)43)], (await Poll(p)).Select(r => (r.Key, r.Level)));
    }
}
