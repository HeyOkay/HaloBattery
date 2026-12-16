using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Review on #842: a Wraith and an INCOTT (or two of either) on 093A:522C each answer the 09 8F
// identity and push the 09 status on their own receiver. The reader must take both from the same
// physical receiver, and give each receiver a key that follows it. Follow-up review: the instance in
// the HID path only covers one USB interface, so collections on different interfaces are joined only
// when IHidTransport.PhysicalParentOf names the same USB device; unknown = never joined.
public sealed class WraithReceiverGroupTests
{
    private static readonly byte[] G23V2Identity = [9, 0x8f, 1, 0x0e, 2, 0xf0, 0xf1, 0, 0xff];
    private static readonly byte[] FreestyleIdentity = [9, 0x8f, 0, 20, 0, 0, 0, 0, 0];

    // One physical mouse behind its own receiver: a feature collection (identity, button queries) and an
    // input collection (pushed status). It pushes when a button query reached it, or always while in use.
    private sealed class Mouse(string instance, byte[] identity, byte[] status, bool inUse = false, int featureInterface = 1, int inputInterface = 1, string? inputInstance = null, string? parent = null)
    {
        // The composite USB device PhysicalParentOf names for both collections; null = unknown.
        public string? Parent { get; } = parent;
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
        // A poll where Windows' device tree lookup fails (ConfigMgr error): every USB device is unknown.
        public bool ParentsFail { get; set; }
        public void Plug(params Mouse[] mice)
        {
            Plugged.Clear(); Plugged.AddRange(mice);
            foreach (var m in mice) { m.Asked = false; Caps.Set(m.Feature, feature: 9); Caps.Set(m.Input, input: 9); }
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Plugged.SelectMany(m => new[] { m.Feature, m.Input }).ToArray();
        public string? PhysicalParentOf(byte[] path) => ParentsFail ? null :
            Plugged.FirstOrDefault(m => m.Feature.Path.AsSpan().SequenceEqual(path) || m.Input.Path.AsSpan().SequenceEqual(path))?.Parent;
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

    private static Mouse WraithFreestyle(string instance = "7&aaaa1111&0", int level = 44, int iface = 1, string? parent = null) =>
        new(instance, FreestyleIdentity, [9, (byte)level], featureInterface: iface, inputInterface: iface, parent: parent);
    // An INCOTT in use pushes its status unasked (09 E1 = 97 % charging, captured on a G23V2).
    private static Mouse IncottInUse(string instance = "7&bbbb2222&0", int iface = 1, string? parent = null) =>
        new(instance, G23V2Identity, [9, 0xe1, 0x10, 4, 0, 0x0f, 0x0f, 0x10], inUse: true, featureInterface: iface, inputInterface: iface, parent: parent);
    // A Wraith whose feature collection is on interface 1 and its input collection on interface 2 (two HID instances).
    private static Mouse SplitWraith(string? parent) =>
        new("7&aaaa1111&0", FreestyleIdentity, [9, 0xac], featureInterface: 1, inputInterface: 2, inputInstance: "7&cccc3333&0", parent: parent);
    private const string ParentA = @"USB\VID_093A&PID_522C\6&1F2E&0&2", ParentB = @"USB\VID_093A&PID_522C\6&5D6E&0&4";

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
    public async Task ALoneWraithWithItsCollectionsOnTwoInterfacesOfOneUsbDeviceIsOneDevice()
    {
        // Each interface has its own instance in the path; the USB device above both makes them one receiver.
        var bench = new Bench(); bench.Plug(SplitWraith(ParentA));
        Assert.Equal(new[] { ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, true) }, await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    // The follow-up review's case: A's FF05 collections only on interface 1 and B's only on interface 2. One
    // instance per interface number looked like one device, so the identity and status were read across both.
    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public async Task TwoReceiversWithNoSharedInterfaceNumberEachShowTheirOwnLevel(bool incottFirst, bool parentsKnown)
    {
        var bench = new Bench();
        var wraith = WraithFreestyle("7&aaaa1111&0", 44, iface: 1, parent: parentsKnown ? ParentA : null);
        var incott = IncottInUse("7&bbbb2222&0", iface: 2, parent: parentsKnown ? ParentB : null);
        if (incottFirst) bench.Plug(incott, wraith); else bench.Plug(wraith, incott);
        Assert.Equal(new[] { ("incott:522c", "INCOTT G23V2", (int?)97, true), ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, false) },
            await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    // With a second receiver present, grouping by HID instance split the split Wraith into a feature-only and an
    // input-only half: its name showed with no level. Its USB device keeps both halves together.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AMultiInterfaceWraithNextToAnotherReceiverIsNotSplit(bool incottFirst)
    {
        var bench = new Bench(); var wraith = SplitWraith(ParentA); var incott = IncottInUse("7&bbbb2222&0", iface: 1, parent: ParentB);
        if (incottFirst) bench.Plug(incott, wraith); else bench.Plug(wraith, incott);
        Assert.Equal(new[] { ("incott:522c", "INCOTT G23V2", (int?)97, true), ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, true) },
            await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    [Fact]
    public async Task ALoneWraithOnOneInterfaceReadsWhenItsUsbDeviceIsUnknown()
    {
        var bench = new Bench(); bench.Plug(WraithFreestyle("7&aaaa1111&0", 44, parent: null));
        Assert.Equal(new[] { ("wraithw1:522c", "Wraith W1 Freestyle", (int?)44, false) }, await Poll(new WraithProvider(bench, bench.Clock, bench.Caps)));
    }

    // Unknown USB device: two instances are never joined, so a split Wraith shows its name without a level rather
    // than a level that could be another receiver's; next to an INCOTT that pushes 97 % it never takes the INCOTT's.
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    public async Task InterfacesOfAnUnknownUsbDeviceAreNeverJoined(int others)
    {
        var bench = new Bench(); var wraith = SplitWraith(parent: null);
        if (others == 0) bench.Plug(wraith);
        else if (others == 1) bench.Plug(IncottInUse("7&bbbb2222&0", iface: 2, parent: ParentB), wraith);
        else bench.Plug(wraith, IncottInUse("7&bbbb2222&0", iface: 2, parent: null));
        var rows = await Poll(new WraithProvider(bench, bench.Clock, bench.Caps));
        Assert.Contains(("wraithw1:522c", "Wraith W1 Freestyle", (int?)null, false), rows);
        if (others > 0) Assert.Contains(("incott:522c", "INCOTT G23V2", (int?)97, true), rows);
        Assert.Equal(others == 0 ? 1 : 2, rows.Length);
    }

    // Keys follow the USB device when it is known: a lone receiver's key holder is the same identity it has once
    // a second receiver arrives (B's device id sorts first, so a holder by HID instance would hand B the plain key).
    [Fact]
    public async Task AKnownUsbDeviceNamesTheReceiverForItsKey()
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&0000aaaa&0", 44, parent: ParentB); var b = WraithFreestyle("7&ffffbbbb&0", 61, iface: 2, parent: ParentA);
        bench.Plug(a);
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        bench.Plug(b, a);
        Assert.Equal([("wraithw1:522c", (int?)44), ("wraithw1:522c:6&1f2e&0&2", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
    }

    // Follow-up review on #842: the USB device lookup failing for one poll renamed both receivers to their HID
    // instance, so the second one's key (and here the first one's too: its holder name was gone) changed for that
    // poll and its icon settings and history detached. Each keeps the key it was first read under.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoReceiversOfOneFamilyKeepTheirKeysWhenTheUsbDeviceLookupFailsForAPoll(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentA); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentB);
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        foreach (bool fails in new[] { false, true, false })
        {
            bench.ParentsFail = fails;
            Assert.Equal([("wraithw1:522c", (int?)44), ("wraithw1:522c:6&5d6e&0&4", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        }
    }

    // A receiver first read while its USB device was unknown keeps its HID instance name once the lookup works.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TwoReceiversFirstReadWithAnUnknownUsbDeviceKeepTheirKeysOnceItIsKnown(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentB); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentA);
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        foreach (bool fails in new[] { true, false, true, false })
        {
            bench.ParentsFail = fails;
            Assert.Equal([("wraithw1:522c", (int?)44), ("wraithw1:522c:7&bbbb2222&0", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        }
    }

    // The remembered name only names groups; it never joins. On the poll where the lookup fails, the split Wraith's
    // two interfaces stay apart (its name, no level) under its usual key, and its level returns with the lookup.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ARememberedNameNeverJoinsInterfacesWhileTheUsbDeviceIsUnknown(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var split = SplitWraith(ParentA); var other = WraithFreestyle("7&bbbb2222&0", 61, iface: 2, parent: ParentB);
        if (reversed) bench.Plug(other, split); else bench.Plug(split, other);
        foreach (bool fails in new[] { false, true, false })
        {
            bench.ParentsFail = fails;
            Assert.Equal([("wraithw1:522c", fails ? null : (int?)44, !fails), ("wraithw1:522c:6&5d6e&0&4", (int?)61, false)],
                (await Poll(p)).Select(r => (r.Key, r.Level, r.Charging)));
        }
    }

    // Both interfaces of one receiver answer on their own while its USB device is unknown: they share its key, so
    // they make one icon, and the half that read a level is shown whichever is listed first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task HalvesOfOneReceiverReadApartShowOneIconWithTheLevel(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var silent = new Mouse("7&aaaa1111&0", FreestyleIdentity, [9, 0xff], featureInterface: 1, inputInterface: 1, parent: ParentA);
        var pushing = new Mouse("7&cccc3333&0", FreestyleIdentity, [9, 44], inUse: true, featureInterface: 2, inputInterface: 2, parent: ParentA);
        if (reversed) bench.Plug(pushing, silent); else bench.Plug(silent, pushing);
        foreach (bool fails in new[] { false, true, false })
        {
            bench.ParentsFail = fails;
            Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        }
    }

    // Names are kept only while the collections stay listed: an unplugged receiver's paths are forgotten.
    [Fact]
    public async Task AnUnpluggedReceiversCollectionsAreForgotten()
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentA); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentB);
        bench.Plug(a, b); await Poll(p);
        Assert.Equal(4, p.RememberedPaths);
        bench.Plug(a);
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(2, p.RememberedPaths);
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

    // Follow-up review on #842: a poll cancelled after its own last cancellation check (the cancellation lands just
    // before PollAsync's final check, so the caller gets no result) must leave every piece of key state as it was:
    // the next poll publishes the keys it would have published had the cancelled poll never run. Each case also runs
    // the same published polls on a twin provider that never saw the cancelled poll.
    private static async Task CancelLate(WraithProvider provider)
    {
        using var cts = new CancellationTokenSource();
        provider.BeforeFinalCancellationCheck = cts.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cts.Token));
        provider.BeforeFinalCancellationCheck = null;
    }

    // Populate: the cancelled first poll would have remembered both receivers' USB names, made A the plain-key holder
    // and recorded the model. With the lookup failing on the next poll, the receivers are named by HID instance, as
    // on a first poll.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledPollRemembersNoNamesHolderOrModel(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps); var twin = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentA); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentB);
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        await CancelLate(p);
        Assert.Equal(0, p.RememberedPaths); Assert.Empty(p.SnapshotState());
        bench.ParentsFail = true;
        var expected = new[] { ("wraithw1:522c", (int?)44), ("wraithw1:522c:7&bbbb2222&0", (int?)61) };
        Assert.Equal(expected, (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(expected, (await Poll(twin)).Select(r => (r.Key, r.Level)));
    }

    // Prune: B is unplugged during the cancelled poll, which would have forgotten its remembered name. Back with the
    // lookup failing, it keeps the key it was first read under.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledPollForgetsNoNames(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps); var twin = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentA); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentB);
        void PlugBoth() { if (reversed) bench.Plug(b, a); else bench.Plug(a, b); }
        var known = new[] { ("wraithw1:522c", (int?)44), ("wraithw1:522c:6&5d6e&0&4", (int?)61) };
        PlugBoth();
        Assert.Equal(known, (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(known, (await Poll(twin)).Select(r => (r.Key, r.Level)));
        bench.Plug(a); await CancelLate(p);
        Assert.Equal(4, p.RememberedPaths);
        PlugBoth(); bench.ParentsFail = true;
        Assert.Equal(known, (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(known, (await Poll(twin)).Select(r => (r.Key, r.Level)));
    }

    // Holder/suffix: B arriving next to A in the cancelled poll would have been recorded as suffixed, which reserves
    // the plain key for A. Without that poll B is a lone receiver on a new port and takes the plain key.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledPollGivesNoReceiverASuffix(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps); var twin = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44); var b = WraithFreestyle("7&bbbb2222&0", 61);
        bench.Plug(a);
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(twin)).Select(r => (r.Key, r.Level)));
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        await CancelLate(p);
        bench.Plug(b);
        Assert.Equal([("wraithw1:522c", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal([("wraithw1:522c", (int?)61)], (await Poll(twin)).Select(r => (r.Key, r.Level)));
    }

    // Holder: A held the plain key alone; the cancelled poll saw only B (a lone receiver on a new port) and would have
    // handed it the plain key. Without that poll A still holds it when both are listed, whichever comes first.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ACancelledPollMovesNoPlainKey(bool reversed)
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps); var twin = new WraithProvider(bench, bench.Clock, bench.Caps);
        var a = WraithFreestyle("7&aaaa1111&0", 44); var b = WraithFreestyle("7&bbbb2222&0", 61);
        bench.Plug(a);
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal([("wraithw1:522c", (int?)44)], (await Poll(twin)).Select(r => (r.Key, r.Level)));
        bench.Plug(b); await CancelLate(p);
        if (reversed) bench.Plug(b, a); else bench.Plug(a, b);
        var expected = new[] { ("wraithw1:522c", (int?)44), ("wraithw1:522c:7&bbbb2222&0", (int?)61) };
        Assert.Equal(expected, (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(expected, (await Poll(twin)).Select(r => (r.Key, r.Level)));
    }

    // The positive side: the same late hook without a cancellation commits the poll as usual.
    [Fact]
    public async Task APollThatIsNotCancelledStillCommitsItsKeys()
    {
        var bench = new Bench(); var p = new WraithProvider(bench, bench.Clock, bench.Caps); int hooked = 0;
        p.BeforeFinalCancellationCheck = () => hooked++;
        var a = WraithFreestyle("7&aaaa1111&0", 44, parent: ParentA); var b = WraithFreestyle("7&bbbb2222&0", 61, parent: ParentB);
        bench.Plug(a, b);
        Assert.Equal([("wraithw1:522c", (int?)44), ("wraithw1:522c:6&5d6e&0&4", (int?)61)], (await Poll(p)).Select(r => (r.Key, r.Level)));
        Assert.Equal(1, hooked); Assert.Equal(4, p.RememberedPaths); Assert.Equal(20, Assert.Single(p.SnapshotState()).Value);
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
