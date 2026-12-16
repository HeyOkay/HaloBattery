using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;

namespace HaloBattery.Tests;

public sealed class MchoseTests
{
    private static readonly byte[] McCapture = Convert.FromHexString("4D01011000090000373826400400000000100200550008E4DE");
    private static byte[] LegacyCapture() => Convert.FromHexString("11F9ACADCEFFFDFAF8FFF6BBFFBBFFFFFFFFFFFFFFFFFF");
    private static HidDeviceInfo Info(ushort vid, ushort pid, ushort page, ushort usage = 1, int number = 2, string path = "allowed", string? product = "MCHOSE fixture") => new(Encoding.UTF8.GetBytes(path), vid, pid, null, 0, null, product, page, usage, number);

    [Fact]
    public async Task AbsentFourVidsUseCfgMgrWithoutEnteringHidApi()
    {
        var native = Substitute.For<IHidTransport>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new MchoseProvider(cache).PollAsync());
        // Five since the BatteryTray port added A8A4 (the 2255 family's and the T520 Max's cables).
        Assert.Empty(native.ReceivedCalls()); Assert.Equal(5, cache.AbsentSkips);
    }

    [Theory]
    [InlineData(0x3837, 0x3033, 0xff70, 0x71, 3)]
    [InlineData(0x3837, 0x1016, 0xff01, 1, 2)]
    [InlineData(0x3837, 0x9999, 0xff01, 1, 2)]
    [InlineData(0x3837, 0x100b, 0xff01, 1, 1)]
    [InlineData(0x3837, 0x100a, 0xff01, 2, 2)]
    [InlineData(0x3837, 0x4018, 0xff0b, 0x104, 2)]
    [InlineData(0x3837, 0x1018, 0xff01, 2, 2)]
    [InlineData(0x3837, 0x6045, 0xff90, 2, 2)]
    [InlineData(0x3837, 0x6044, 0xff90, 1, 2)]
    [InlineData(0xa8a5, 0x9999, 0xff01, 0x10, 2)]
    [InlineData(0xa8a5, 0x2255, 0xff05, 0x88, 2)]
    [InlineData(0x2023, 0xf014, 0xffff, 1, 1)]   // F017 is an A5 Pro identity since Python 1759c059; F014 is not
    [InlineData(0x2023, 0xf013, 0xffa0, 1, 1)]
    public async Task UnsourcedIdentityOrEndpointNeverOpensOrWrites(int vid, int pid, int page, int usage, int number)
    {
        var bus = new Bus([Info((ushort)vid, (ushort)pid, (ushort)page, (ushort)usage, number)]);
        Assert.Empty(await new MchoseProvider(bus, new Clock()).PollAsync()); Assert.Empty(bus.Opened);
    }

    [Fact]
    public void LiteralStatusFrameDecodesOnlyTheInvertedMchoseIdentityAndRange()
    {
        byte[] response = LegacyCapture(); var parsed = MchoseProvider.ParseStatus(response);
        Assert.Equal((68, 0, 0x31, 9), parsed);
        response[11] = 255; Assert.Equal(0, MchoseProvider.ParseStatus(response)?.Level);
        response[11] = (byte)(101 ^ 255); Assert.Null(MchoseProvider.ParseStatus(response));
        response = LegacyCapture(); response[2] = 0; Assert.Null(MchoseProvider.ParseStatus(response));
        for (int length = 0; length < 13; length++) Assert.Null(MchoseProvider.ParseStatus(LegacyCapture()[..length]));
    }

    [Fact]
    public async Task LegacyReasksEveryReadAndUsesExactlyFourShortThenFourLongAttempts()
    {
        var dev = new Device(); var clock = new Clock(); var bus = new Bus([]); bus.Set("allowed", dev);
        Assert.Null(await new MchoseProvider(bus, clock).ReadCollectionAsync(Encoding.UTF8.GetBytes("allowed")));
        Assert.Equal(8, dev.FeaturesSent.Count); Assert.Equal(8, dev.FeaturesRead.Count); Assert.Equal(8, clock.Delays.Count); Assert.All(clock.Delays, ms => Assert.Equal(120, ms));
        Assert.Equal(new[] { 0x11, 0x11, 0x11, 0x11, 0x12, 0x12, 0x12, 0x12 }, dev.FeaturesSent.Select(r => (int)r[0]));
        Assert.Equal(new[] { 21, 21, 21, 21, 65, 65, 65, 65 }, dev.FeaturesRead.Select(r => r.Length));
        Assert.All(dev.FeaturesSent, frame => { Assert.Equal(0xf9, frame[1]); Assert.All(frame[2..], value => Assert.Equal(255, value)); });
        Assert.Empty(dev.Writes); Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public async Task RawFeatureSendExceptionMovesToLongChannelButNegativeReturnStillReads()
    {
        var dev = new Device { FeatureSend = r => r[0] == 0x11 ? throw new IOException("short refused") : -1 };
        byte[] response = LegacyCapture(); response[0] = 0x12; dev.FeatureResponses.Enqueue(response);
        var bus = new Bus([]); bus.Set("allowed", dev);
        var result = await new MchoseProvider(bus, new Clock()).ReadCollectionAsync(Encoding.UTF8.GetBytes("allowed"));
        Assert.Equal(68, result?.Level); Assert.Equal(new[] { 0x11, 0x12 }, dev.FeaturesSent.Select(r => (int)r[0])); Assert.Single(dev.FeaturesRead); Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public async Task A5HasExactlyEightReadsAndOneResendBeforeFourthRead()
    {
        var dev = new Device(); var bus = new Bus([]); bus.Set("allowed", dev); var clock = new Clock();
        Assert.Null(await new MchoseProvider(bus, clock).ReadA5Async(Encoding.UTF8.GetBytes("allowed")));
        Assert.Equal(2, dev.FeaturesSent.Count); Assert.Equal(8, dev.FeaturesRead.Count);
        Assert.Equal(new[] { 34, 30, 30, 30, 34, 30, 30, 30, 30, 30 }, clock.Delays);
        var expected = new byte[65]; expected[3] = 2; expected[4] = 2; expected[6] = 0x83;
        Assert.All(dev.FeaturesSent, r => Assert.Equal(expected, r)); Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public async Task G7UsesOneOutputWithNonblockingReadAndExactlyItsBoundedGaps()
    {
        var dev = new Device { WriteResult = -1 }; var bus = new Bus([]); bus.Set("allowed", dev); var clock = new Clock();
        Assert.Null(await new MchoseProvider(bus, clock).ReadG7Async(Encoding.UTF8.GetBytes("allowed")));
        Assert.Equal(new[] { true }, dev.Nonblocking); Assert.Single(dev.Writes); Assert.Equal(65, dev.Writes[0].Length);
        Assert.Equal(new byte[] { 0, 0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 1 }, dev.Writes[0][..9]);
        Assert.Equal(25, dev.Reads.Count); Assert.All(dev.Reads, r => Assert.Equal((64, 0), r)); Assert.Equal(25, clock.Delays.Count); Assert.All(clock.Delays, gap => Assert.Equal(20, gap)); Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public void G7Startup80NeedsFiveSpacedSamplesAndFastSamplesDoNotCount()
    {
        var clock = new Clock(); var provider = new MchoseProvider(new Bus([]), clock);
        for (int at = 0; at < 5; at++) { clock.Now = at; Assert.Null(provider.SmoothG7(80, false)); }
        foreach (int at in new[] { 5, 10, 15 }) { clock.Now = at; Assert.Null(provider.SmoothG7(80, false)); }
        clock.Now = 20; Assert.Equal(80, provider.SmoothG7(80, false));
        clock.Now = 21; Assert.Equal(12, provider.SmoothG7(12, true));
    }

    [Fact]
    public void G7LargeDropRequiresTwoSimilarSamplesAndRoundsMedianLikePython()
    {
        var clock = new Clock(); var provider = new MchoseProvider(new Bus([]), clock);
        for (int i = 0; i < 5; i++) { clock.Now = i * 60; Assert.Equal(50, provider.SmoothG7(50, false)); }
        clock.Now = 300; Assert.Equal(50, provider.SmoothG7(10, false));
        clock.Now = 360; Assert.Equal(11, provider.SmoothG7(12, false));
        clock.Now = 960; Assert.Null(provider.SmoothG7(80, false));
        clock.Now = 100; Assert.Equal(2, provider.SmoothG7(2, false));
    }

    [Fact]
    public void G7FastReboundAndOutOfTrend80CancelPendingLowConfirmation()
    {
        var clock = new Clock(); var provider = new MchoseProvider(new Bus([]), clock);
        for (int i = 0; i < 5; i++) { clock.Now = i * 60; provider.SmoothG7(50, false); }
        clock.Now = 300; Assert.Equal(50, provider.SmoothG7(10, false));
        clock.Now = 301; Assert.Equal(50, provider.SmoothG7(50, false));
        clock.Now = 305; Assert.Equal(50, provider.SmoothG7(10, false));
        clock.Now = 310; Assert.Equal(10, provider.SmoothG7(10, false));
        provider = new MchoseProvider(new Bus([]), clock);
        for (int i = 0; i < 5; i++) { clock.Now = i * 60; provider.SmoothG7(50, false); }
        clock.Now = 300; Assert.Equal(50, provider.SmoothG7(10, false));
        clock.Now = 330; Assert.Equal(50, provider.SmoothG7(80, false));
        clock.Now = 360; Assert.Equal(50, provider.SmoothG7(10, false));
        clock.Now = 420; Assert.Equal(10, provider.SmoothG7(10, false));
    }

    [Fact]
    public void McLiteralCaptureValidatesEveryTruncationChecksumAndZeroTail()
    {
        Assert.Equal((85, false), MchoseProvider.ParseMcInfo(McCapture)); Assert.Equal((85, false), MchoseProvider.ParseMcInfo([.. McCapture, .. new byte[39]]));
        for (int length = 0; length < McCapture.Length; length++) Assert.Null(MchoseProvider.ParseMcInfo(McCapture[..length]));
        foreach (int at in new[] { 0, 1, 2, 3, 4, 5, 8, 20, 24 }) { var changed = McCapture.ToArray(); changed[at] ^= 1; Assert.Null(MchoseProvider.ParseMcInfo(changed)); }
        Assert.Null(MchoseProvider.ParseMcInfo([.. McCapture, 1])); Assert.Null(MchoseProvider.ParseMcInfo([.. McCapture, .. new byte[40]]));
    }

    [Fact]
    public async Task McOnlyBusyOrZeroLevelPayloadRetriesAndAlwaysRequiresFullWrite()
    {
        var dev = new Device();
        dev.InputResponses.Enqueue(Convert.FromHexString("4D01011000090000FF3826400400000000100200550008E416"));
        dev.InputResponses.Enqueue(Convert.FromHexString("4D01011000090000373826400400000000100200000008E48B")); dev.InputResponses.Enqueue(McCapture);
        var bus = new Bus([]); bus.Set("allowed", dev);
        Assert.Equal((85, false), await new MchoseProvider(bus, new Clock()).ReadMcAsync(Encoding.UTF8.GetBytes("allowed")));
        Assert.Equal(3, dev.Writes.Count); Assert.Equal(3, dev.Reads.Count); Assert.Empty(dev.FeaturesSent); Assert.Equal(1, dev.Closed);
        var unknown = McCapture.ToArray(); unknown[19] = 7; unknown[24] ^= 7;
        dev = new Device(); dev.InputResponses.Enqueue(unknown); bus.Set("allowed", dev);
        Assert.Null(await new MchoseProvider(bus, new Clock()).ReadMcAsync(Encoding.UTF8.GetBytes("allowed"))); Assert.Single(dev.Writes); Assert.Single(dev.Reads);
        dev = new Device { WriteResult = 63 }; bus.Set("allowed", dev);
        Assert.Null(await new MchoseProvider(bus, new Clock()).ReadMcAsync(Encoding.UTF8.GetBytes("allowed"))); Assert.Single(dev.Writes); Assert.Empty(dev.Reads); Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public async Task X9GetsOnlyBlkReadAndCableIdentityNeverSuppliesItsNameOrCommands()
    {
        var dev = new Device(); dev.InputResponses.Enqueue(new byte[] { 0x55, 0x65, 40, 2 });
        var bus = new Bus([Info(0x3837, 0x6045, 0xff90, path: "allowed", product: "MCHOSE X9"), Info(0x3837, 0x6044, 0xff90, path: "cable", product: "MCHOSE X9 HEADSET")]); bus.Set("allowed", dev);
        var provider = new MchoseProvider(bus, new Clock()); var status = Assert.Single(await provider.PollAsync());
        Assert.Equal("mchose:3837:6045", status.Key); Assert.Equal(40, status.Level); Assert.Equal("headset", status.Kind);
        Assert.Equal(new[] { "allowed" }, bus.Opened); Assert.Single(dev.Writes); Assert.Equal(new byte[] { 0x55, 0x65, 1 }, dev.Writes[0][..3]);
        Assert.False(provider.SnapshotState().Names.ContainsKey("mchose:3837"));
    }

    // V9 Turbo Headset (3837:6009) / V9 Turbo (3837:600D): BatteryHub mchose_v9turbo.cpp @ 1f964ae1 names
    // the Turbo dongle's interface: ff21:0001 (2-byte reports), ff22:0001 (64-byte feature only), and the
    // two 64-byte vendor collections ff90:0001 / ff82:0001 that answer 55 65 01. The reply frame
    // 55 65 <level> <state> is the one BatteryHub's mchose_v9turbo_driver_test.cpp feeds its parser.
    [Theory]
    [InlineData(0x6009, "mchose:3837:6009", 30, 2, false)]
    [InlineData(0x600d, "mchose:3837:600d", 70, 3, true)]
    public async Task V9TurboBareProfileAsksOnlyTheFf90CollectionWithTheBlkRead(int pid, string key, int level, int state, bool charging)
    {
        var dev = new Device(); dev.InputResponses.Enqueue(Pad64(0x55, 0x65, (byte)level, (byte)state));
        var bus = new Bus([Info(0x3837, (ushort)pid, 0xff21, path: "ff21", product: null), Info(0x3837, (ushort)pid, 0xff22, path: "ff22", product: null),
            Info(0x3837, (ushort)pid, 0xff82, path: "ff82", product: null), Info(0x3837, (ushort)pid, 0xff90, path: "ff90", product: null)]);
        bus.Set("ff90", dev);
        var status = Assert.Single(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal((key, level, charging, "headset", true), (status.Key, status.Level, status.Charging, status.Kind, status.Online));
        Assert.Equal(pid == 0x6009 ? "MCHOSE V9 Turbo Headset" : "MCHOSE V9 Turbo", status.Name);
        Assert.Equal(new[] { "ff90" }, bus.Opened);                       // only the ff90 collection, once
        Assert.Equal(new byte[] { 0x55, 0x65, 1 }, Assert.Single(dev.Writes)[..3]);   // never the AA frame
        Assert.Equal(1, dev.Closed);
    }

    [Fact]
    public async Task V9TurboFallsBackToTheFf82CollectionAndKeepsTheProductName()
    {
        var silent = new Device(); var dev = new Device(); dev.InputResponses.Enqueue(Pad64(0x55, 0x65, 37, 2));
        var bus = new Bus([Info(0x3837, 0x6009, 0xff90, path: "ff90", product: "MCHOSE V9 TURBO HEADSET"), Info(0x3837, 0x6009, 0xff82, path: "ff82", product: "MCHOSE V9 TURBO HEADSET")]);
        bus.Set("ff90", silent); bus.Set("ff82", dev);
        var status = Assert.Single(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal(("mchose:3837:6009", "MCHOSE V9 TURBO HEADSET", 37), (status.Key, status.Name, status.Level));
        Assert.Equal(new[] { "ff90", "ff82" }, bus.Opened);
        Assert.All(silent.Writes, write => Assert.Equal(new byte[] { 0x55, 0x65, 1 }, write[..3]));
    }

    [Fact]
    public async Task V9TurboAsleepStateShowsNothingAndOtherCollectionsStayClosed()
    {
        var dev = new Device(); dev.InputResponses.Enqueue(Pad64(0x55, 0x65, 0, 26));
        var bus = new Bus([Info(0x3837, 0x600d, 0xff90, path: "ff90"), Info(0x3837, 0x600d, 0xff00, path: "ff00")]); bus.Set("ff90", dev);
        Assert.Empty(await new MchoseProvider(bus, new Clock()).PollAsync());
        Assert.Equal(new[] { "ff90" }, bus.Opened);
        // the dock (3837:6008's sibling ids) and unrelated 3837 ids are not widened: 600c stays held
        var other = new Bus([Info(0x3837, 0x600c, 0xff90, path: "ff90")]);
        Assert.Empty(await new MchoseProvider(other, new Clock()).PollAsync()); Assert.Empty(other.Opened);
    }

    private static byte[] Pad64(params byte[] head) { var frame = new byte[64]; head.CopyTo(frame, 0); return frame; }

    [Fact]
    public async Task SourceCacheKeepsLastGoodAt299SecondsButRejectsAt300WithoutRefreshing()
    {
        var clock = new Clock(); var dev = new Device(); dev.InputResponses.Enqueue(McCapture);
        var bus = new Bus([Info(0x3837, 0x1018, 0xff01)]); bus.Set("allowed", dev); var provider = new MchoseProvider(bus, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        clock.Now += 299; var kept = Assert.Single(await provider.PollAsync()); Assert.Equal(85, kept.Level); Assert.False(kept.Online);
        clock.Now += 1; Assert.Empty(await provider.PollAsync());
        bus.Entries = []; Assert.Empty(await provider.PollAsync()); Assert.Single(provider.SnapshotState().Last);
    }

    [Fact]
    public async Task CancellationAfterFinalReadClosesAndRollsBackAllIdentityAndCacheState()
    {
        using var cancel = new CancellationTokenSource(); var dev = new Device(); dev.InputResponses.Enqueue(McCapture); dev.AfterRead = cancel.Cancel;
        var bus = new Bus([Info(0x3837, 0x1018, 0xff01)]); bus.Set("allowed", dev); var provider = new MchoseProvider(bus, new Clock());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); Assert.Equal(1, dev.Closed);
        var state = provider.SnapshotState(); Assert.Empty(state.Last); Assert.Empty(state.Names); Assert.Empty(state.Models); Assert.Empty(state.Kinds); Assert.Empty(state.G7Samples);
        dev.AfterRead = null; Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task CancelledLegacyFeatureReadCannotPublishOrRetainItsLateReply()
    {
        using var cancel = new CancellationTokenSource(); var dev = new Device(); dev.FeatureResponses.Enqueue(LegacyCapture()); dev.AfterFeature = cancel.Cancel;
        var bus = new Bus([Info(0x5253, 0x1020, 0xff01)]); bus.Set("allowed", dev); var provider = new MchoseProvider(bus, new Clock());
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); Assert.Equal(1, dev.Closed); Assert.Empty(provider.SnapshotState().Last); Assert.Empty(provider.SnapshotState().Models);
    }

    [Fact]
    public async Task ArbitraryDisappearingReaderDoesNotHideTheOtherFamily()
    {
        var bus = new Bus([Info(0x5253, 0x1020, 0xff01, path: "good"), Info(0x3837, 0x100a, 0xff01, path: "gone")]);
        var readers = new MchoseReaderOverrides { Collection = (path, _) => Encoding.UTF8.GetString(path) == "gone" ? throw new InvalidOperationException("device vanished") : Task.FromResult<(int, int, int, int)?>((68, 0, 0x31, 9)) };
        var status = Assert.Single(await new MchoseProvider(bus, new Clock(), readerOverrides: readers).PollAsync()); Assert.Equal("mchose", status.Key); Assert.Equal(68, status.Level); Assert.Empty(bus.Opened);
    }

    [Theory]
    [InlineData(0, 2, 0, false)]
    [InlineData(100, 3, 100, true)]
    [InlineData(100, 4, 100, false)]
    [InlineData(255, 26, null, false)]
    public void HeadsetStatesKeepSourceEarlyAsleepAndKnownChargeRules(int level, int state, int? expected, bool charging)
    {
        var parsed = MchoseProvider.ParseStatus55([(byte)0x55, 0x65, (byte)level, (byte)state]); Assert.NotNull(parsed); Assert.Equal(expected, parsed?.Level); Assert.Equal(charging, parsed?.Charging);
    }

    [Fact]
    public void AudioChecksumEnabledAndDisabledDialectsAndSleepAreDistinct()
    {
        byte[] enabled = [0x55, 0xaa, 1, 1, 3, 0, 1, 0x0b, 1, 100, 0x6d];
        Assert.Equal((100, false), MchoseProvider.ParseAudio(enabled)); enabled[10] ^= 1; Assert.Null(MchoseProvider.ParseAudio(enabled));
        byte[] disabled = [0x55, 0xaa, 1, 0, 3, 0, 1, 0x0b, 0, 255, 0];
        Assert.Equal(((int?)null, false), MchoseProvider.ParseAudio(disabled)); disabled[10] = 1; Assert.Null(MchoseProvider.ParseAudio(disabled));
    }

    private sealed class Clock : IClock
    {
        public double Now { get; set; } = 1000;
        public double UnixSeconds => Now;
        public List<int> Delays { get; } = [];
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Delays.Add((int)delay.TotalMilliseconds); return ValueTask.CompletedTask; }
    }
    private sealed class Bus(IReadOnlyList<HidDeviceInfo> entries) : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Entries { get; set; } = entries;
        private readonly Dictionary<string, Device> devices = [];
        public List<string> Opened { get; } = [];
        public void Set(string path, Device device) => devices[path] = device;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Entries.Where(i => i.VendorId == vendorId && (productId == 0 || i.ProductId == productId)).ToArray();
        public IHidDevice OpenPath(byte[] path) { string name = Encoding.UTF8.GetString(path); Opened.Add(name); return devices.TryGetValue(name, out var device) ? device : throw new InvalidOperationException("Unsourced path: " + name); }
    }
    private sealed class Device : IHidDevice
    {
        public Queue<object> FeatureResponses { get; } = []; public Queue<object> InputResponses { get; } = [];
        public List<byte[]> FeaturesSent { get; } = []; public List<(int Report, int Length)> FeaturesRead { get; } = [];
        public List<byte[]> Writes { get; } = []; public List<(int Length, int Timeout)> Reads { get; } = []; public List<bool> Nonblocking { get; } = [];
        public Func<byte[], int>? FeatureSend { get; init; } public int? WriteResult { get; init; }
        public Action? AfterRead { get; set; } public Action? AfterFeature { get; set; } public int Closed { get; private set; }
        public int Write(ReadOnlySpan<byte> report) { Writes.Add(report.ToArray()); return WriteResult ?? report.Length; }
        public int SendFeatureReport(ReadOnlySpan<byte> report) { var copy = report.ToArray(); FeaturesSent.Add(copy); return FeatureSend?.Invoke(copy) ?? report.Length; }
        public byte[] GetFeatureReport(byte reportId, int length) { FeaturesRead.Add((reportId, length)); var result = Next(FeatureResponses); AfterFeature?.Invoke(); return result; }
        public byte[] Read(int length, int timeoutMilliseconds) { Reads.Add((length, timeoutMilliseconds)); var result = Next(InputResponses); AfterRead?.Invoke(); return result; }
        private static byte[] Next(Queue<object> queue) { if (queue.Count == 0) return []; object next = queue.Dequeue(); return next is Exception error ? throw error : (byte[])next; }
        public void SetNonBlocking(bool nonBlocking) => Nonblocking.Add(nonBlocking);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No descriptor query is sourced.");
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("No report caps query is sourced.");
        public void Dispose() => Closed++;
    }
}
