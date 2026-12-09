using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;

namespace HaloBattery.Tests;

/// <summary>
/// Port of tests/test_device_mchose_k87v3_r9.py (#618): the K87 V3 keyboard receiver
/// (3837:1015) and the R9 headset (3837:6013). Both captures are the reporter's raw reads,
/// written down literally.
/// </summary>
public sealed class MchoseK87R9Tests
{
    // K87 V3 receiver on ff80:0001, 0900 device-info read: 85 %, discharging, length byte 0x14.
    private static readonly byte[] K87Capture = Convert.FromHexString("4d0101140009000037382320030200000010020055000ce400d56a6c6d");
    // R9 headset on ff07:0222, AA readBattery frame: awake, 44 %, bit 7 clear (on battery).
    private static readonly byte[] R9Capture = Convert.FromHexString("55aa01010300010b012c25");
    private const string K87Product = "MCHOSE K87 V3 2.4G", R9Product = "MCHOSE R9";

    private static HidDeviceInfo Descriptor(int pid, string path, int iface, int page, int usage, string product = "MCHOSE test device") =>
        new(Encoding.ASCII.GetBytes(path), 0x3837, (ushort)pid, null, 0, null, product, (ushort)page, (ushort)usage, iface);
    private static HidDeviceInfo K87(string path = "k87") => Descriptor(0x1015, path, 2, 0xff80, 0x0001, K87Product);
    private static HidDeviceInfo R9(string path = "r9") => Descriptor(0x6013, path, 3, 0xff07, 0x0222, R9Product);
    private static byte[] K87Frame(int level = 85, int charge = 0)
    {
        var frame = K87Capture.ToArray(); frame[19] = (byte)charge; frame[20] = (byte)level; frame[28] = 0;
        foreach (byte value in frame[2..28]) frame[28] ^= value; return frame;
    }
    private static byte[] R9Frame(int payload0 = 1, int percent = 0x2c)
    {
        var frame = R9Capture.ToArray(); frame[8] = (byte)payload0; frame[9] = (byte)percent;
        frame[10] = (byte)(frame[3] ^ frame[4] ^ frame[5] ^ frame[6] ^ frame[7] ^ frame[8] ^ frame[9]); return frame;
    }
    private static byte[] Pad64(byte[] value) => [.. value, .. new byte[64 - value.Length]];

    [Fact]
    public void LiteralCaptureAndZeroPaddedWindowsBuffer()
    {
        Assert.Equal(11, R9Capture.Length);
        Assert.Equal((85, false), MchoseProvider.ParseMcInfo(K87Capture)); Assert.Equal((85, false), MchoseProvider.ParseMcInfo(Pad64(K87Capture)));
    }

    [Theory]
    [InlineData(99, 0)] [InlineData(99, 1)]
    public void TheK87TrailerAfterTheChecksumIsAccepted(int level, int charge)
    {
        var frame = K87Frame(level, charge);
        Assert.Equal((level, charge == 1), MchoseProvider.ParseMcInfo(Pad64([.. frame, 0, 0, frame[28]]), k87Trailer: true));
    }

    [Fact]
    public void AnyOtherTrailerIsStillRefusedAndMustEchoTheChecksum()
    {
        var frame = K87Frame(); byte cs = frame[28];
        foreach (var tail in new byte[][] { [1], [0, 0, cs, 1], [1, 0, cs], [0, cs], [0, 0, cs, 0, 0, cs], [0, 0, (byte)(cs + 1)], [0, 0, (byte)(cs != 0x5b ? 0x5b : 0x5c)] })
            Assert.Null(MchoseProvider.ParseMcInfo(Pad64([.. frame, .. tail]), k87Trailer: true));
    }

    [Fact]
    public void TheMousePathNeverAcceptsATrailer()
    {
        var frame = K87Frame(); var buffer = Pad64([.. frame, 0, 0, frame[28]]);
        Assert.Null(MchoseProvider.ParseMcInfo(buffer)); Assert.Null(MchoseProvider.McPayload(buffer));
    }

    [Fact]
    public void LevelBoundsUnknownChargeTruncationAndCorruption()
    {
        Assert.Equal((100, true), MchoseProvider.ParseMcInfo(K87Frame(100, 1)));
        foreach (var frame in new[] { K87Frame(0), K87Frame(101), K87Frame(255), K87Frame(85, 7) }) Assert.Null(MchoseProvider.ParseMcInfo(frame));
        for (int length = 0; length < K87Capture.Length; length++) Assert.Null(MchoseProvider.ParseMcInfo(K87Capture[..length]));
        foreach (int at in new[] { 2, 3, 4, 8, 19, 20, 28 }) { var frame = K87Capture.ToArray(); frame[at] ^= 1; Assert.Null(MchoseProvider.ParseMcInfo(frame)); }
        Assert.Null(MchoseProvider.ParseMcInfo([.. K87Capture, 1]));
        // one exchange delivered this 0700 frame before the 0900 answer
        var other = Pad64(Convert.FromHexString("4d010123000700000400000002"));
        Assert.Null(MchoseProvider.ParseMcInfo(other)); Assert.Null(MchoseProvider.McPayload(other));
    }

    [Fact]
    public void R9AudioReplies()
    {
        Assert.Equal(((int?)44, false), MchoseProvider.ParseAudio(R9Capture)); Assert.Equal(((int?)44, false), MchoseProvider.ParseAudio([.. R9Capture, .. new byte[53]]));
        Assert.Equal(((int?)44, true), MchoseProvider.ParseAudio(R9Frame(1, 0xac))); Assert.Equal(((int?)100, true), MchoseProvider.ParseAudio(R9Frame(1, 0xe4)));
        Assert.Equal(((int?)null, false), MchoseProvider.ParseAudio(R9Frame(0, 0)));
        foreach (int percent in new[] { 0x65, 0xff }) Assert.Null(MchoseProvider.ParseAudio(R9Frame(1, percent)));
        for (int length = 0; length < 4; length++) Assert.Null(MchoseProvider.ParseAudio(R9Capture[..length]));
        var bad = R9Capture.ToArray(); bad[10] ^= 1; Assert.Null(MchoseProvider.ParseAudio(bad));
        Assert.Null(MchoseProvider.ParseAudio(Convert.FromHexString("65012c02"))); Assert.Null(MchoseProvider.ParseAudio([]));
        Assert.Null(MchoseProvider.ParseStatus55(R9Capture));
    }

    [Fact]
    public async Task TheK87V3ReceiverIsReadOnItsOwnCollectionOnly()
    {
        var bus = new Bus([Descriptor(0x1015, "wrong-interface", 1, 0xff80, 1, K87Product), Descriptor(0x1015, "sibling-ff70", 3, 0xff70, 0x71, K87Product),
            Descriptor(0x1015, "sibling-ff81", 4, 0xff81, 1, K87Product), K87()]) { Replies = { ["k87"] = K87Capture } };
        var status = Assert.Single(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal(("mchose:3837:1015", K87Product, (int?)85, false, true, "keyboard", true), (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind, status.WakeOnInput));
        Assert.Equal(new[] { "k87" }, bus.Opened); Assert.Equal(new[] { MchoseProvider.MakeMcRequest() }, bus.Writes); Assert.Equal(0, bus.FeatureSends);
    }

    [Fact]
    public async Task TheK87AnswersWithItsTrailerEndToEnd()
    {
        var frame = K87Frame(99, 1); var bus = new Bus([K87()]) { Replies = { ["k87"] = Pad64([.. frame, 0, 0, frame[28]]) } };
        var status = Assert.Single(await new MchoseProvider(bus, new Clock()).PollAsync()); Assert.Equal(((int?)99, true, true), (status.Level, status.Charging, status.Online));
    }

    [Fact]
    public async Task AnAwakeThenSilentK87KeepsItsInputRefresh()
    {
        var bus = new Bus([K87()]) { Replies = { ["k87"] = K87Capture } }; var provider = new MchoseProvider(bus, new Clock());
        Assert.True(Assert.Single(await provider.PollAsync()).WakeOnInput);
        bus.Replies.Clear(); var silent = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose:3837:1015", (int?)85, false, true), (silent.Key, silent.Level, silent.Online, silent.WakeOnInput));
    }

    [Fact]
    public async Task ASilentK87ReceiverGetsNoPlaceholderAndNoLegacyFrame()
    {
        var bus = new Bus([K87()]);
        Assert.Empty(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal(new[] { MchoseProvider.MakeMcRequest() }, bus.Writes); Assert.Equal(5, bus.Reads); Assert.Equal(0, bus.FeatureSends);
    }

    [Fact]
    public async Task TheR9AnswersTheAaFrameAndNeverTheStatusFrame()
    {
        var bus = new Bus([Descriptor(0x6013, "wrong-usage", 3, 0xff07, 0x0223, R9Product), Descriptor(0x6013, "audio-page", 3, 0x000b, 5, R9Product), R9()]) { Replies = { ["r9"] = R9Capture } };
        var status = Assert.Single(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal(("mchose:3837:6013", R9Product, (int?)44, false, true, "headset"), (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind));
        Assert.Equal(new[] { "r9" }, bus.Opened); Assert.Equal(new[] { MchoseProvider.AudioRequest() }, bus.Writes); Assert.Equal(0, bus.FeatureSends);
    }

    [Fact]
    public async Task AnAsleepR9InventsNoLevel()
    {
        var bus = new Bus([R9()]) { Replies = { ["r9"] = R9Frame(0, 0) } };
        Assert.Empty(await new MchoseProvider(bus, new Clock()).PollAsync());
    }

    [Fact]
    public async Task K87R9AndAWiredMouseStayThreeIcons()
    {
        var a7 = Convert.FromHexString("4d01011000090000373826400400000000100200550008e4de");
        var bus = new Bus([K87(), R9(), Descriptor(0x1018, "a7", 2, 0xff01, 1, "MCHOSE A7 V3 Ultra+")]) { Replies = { ["k87"] = K87Capture, ["r9"] = R9Capture, ["a7"] = a7 } };
        var result = await new MchoseProvider(bus, new Clock()).PollAsync();
        Assert.Equal(new[] { ("mchose:3837", "mouse"), ("mchose:3837:1015", "keyboard"), ("mchose:3837:6013", "headset") }, result.Select(s => (s.Key, s.Kind)).Order());
    }

    [Fact]
    public async Task AVanishingK87DoesNotHideTheR9()
    {
        var bus = new Bus([K87(), R9()]) { Replies = { ["r9"] = R9Capture }, Gone = { "k87" } };
        var provider = new MchoseProvider(bus, new Clock());
        Assert.Equal(new[] { ("mchose:3837:6013", (int?)44) }, (await provider.PollAsync()).Select(s => (s.Key, s.Level)));
        Assert.Contains(provider.Diagnostics, line => line.Contains("not connected", StringComparison.Ordinal));
    }

    private sealed class Clock : IClock
    {
        public double UnixSeconds => 1000;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    // The Python test's Mock device: every read on an opened path returns that path's reply.
    private sealed class Bus(IReadOnlyList<HidDeviceInfo> entries) : IHidTransport
    {
        public Dictionary<string, byte[]> Replies { get; } = new(StringComparer.Ordinal);
        public HashSet<string> Gone { get; } = new(StringComparer.Ordinal);
        public List<string> Opened { get; } = [];
        public List<byte[]> Writes { get; } = [];
        public int Reads, FeatureSends;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => entries.Where(i => i.VendorId == vendorId).ToArray();
        public IHidDevice OpenPath(byte[] path)
        {
            string name = Encoding.ASCII.GetString(path); Opened.Add(name);
            if (Gone.Contains(name)) throw new IOException("[Errno 1167] The device is not connected.");
            return new Device(this, name);
        }
        private sealed class Device(Bus owner, string path) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) { owner.Writes.Add(report.ToArray()); return 64; }
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.FeatureSends++; return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("No feature read is sourced.");
            public byte[] Read(int length, int timeoutMilliseconds) { owner.Reads++; return owner.Replies.TryGetValue(path, out var reply) ? reply.ToArray() : []; }
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public void Dispose() { }
        }
    }
}
