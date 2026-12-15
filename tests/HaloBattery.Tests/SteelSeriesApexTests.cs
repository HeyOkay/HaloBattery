using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;

namespace HaloBattery.Tests;

// #770: SteelSeries Apex Pro TKL Wireless on its receiver 1038:1630, read listen-only from the
// FFC1:0001 control-input report (00 12 VV; bit 7 charging, (VV - 1) * 5 %).
public sealed class SteelSeriesApexTests
{
    // The #770 reporter's receiver collections.
    private static HidDeviceInfo[] Receiver() =>
    [
        Info("if0", 0, 0x0001, 0x0002), Info("if1a", 1, 0x0001, 0x0006), Info("if1b", 1, 0x0001, 0x0002), Info("if1c", 1, 0x000c, 0x0001),
        Info("if2", 2, 0x000c, 0x0001), Info("if3", 3, 0xffc0, 0x0001), Info("if4", 4, 0xffc1, 0x0001), Info("if5", 5, 0x0001, 0x0006),
    ];

    [Theory]
    [InlineData(new byte[] { 0x00, 0x12, 0x13 }, 90, false)]
    [InlineData(new byte[] { 0x00, 0x12, 0x14 }, 95, false)]
    [InlineData(new byte[] { 0x00, 0x12, 0x91 }, 80, true)]
    [InlineData(new byte[] { 0x00, 0x12, 0x15 }, 100, false)]
    [InlineData(new byte[] { 0x00, 0x12, 0x01 }, 0, false)]
    public void BatteryReportDecodesLikeRivalcfg(byte[] report, int level, bool charging) =>
        Assert.Equal((level, charging), SteelSeriesProvider.ParseApex(report));

    [Theory]
    [InlineData(new byte[] { 0x00, 0xbc, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x12, 0x00 })]
    [InlineData(new byte[] { 0x00, 0x12, 0x16 })]
    [InlineData(new byte[] { 0x12, 0x13 })]
    public void OtherReportsAreNotLevels(byte[] report) => Assert.Null(SteelSeriesProvider.ParseApex(report));

    [Fact]
    public async Task OnlyTheFfc1CollectionIsOpenedAndNothingIsWritten()
    {
        var sessions = new Sessions(Report(0x13)); var (provider, _) = Make(sessions);
        var r = Assert.Single(await provider.PollAsync());
        Assert.Equal(("steelseries:1630", "SteelSeries Apex Pro TKL Wireless", (int?)90, false, true, "keyboard"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
        Assert.Equal(["if4"], sessions.Opened); Assert.Equal(0, sessions.Writes);
    }

    [Fact]
    public async Task AnotherEventKeepsTheLastLevelForAnHourThenDrops()
    {
        var sessions = new Sessions(Report(0x91), Other(), Other()); var (provider, clock) = Make(sessions);
        Assert.Equal((80, true), Pair(Assert.Single(await provider.PollAsync())));
        clock.Seconds += 3599; Assert.Equal((80, true), Pair(Assert.Single(await provider.PollAsync())));
        clock.Seconds += 2; Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task NoBatteryReportYetShowsNothing()
    {
        var (provider, _) = Make(new Sessions(Other())); Assert.Empty(await provider.PollAsync());
    }

    // #770 test build 1: level confirmed, but with the cable in the icon did not show charging.
    // The keyboard then also enumerated as 1038:1632 next to the receiver.
    private static HidDeviceInfo[] Cable() =>
    [
        Info("c0", 0, 0x0001, 0x0002, 0x1632), Info("c1", 1, 0x0001, 0x0002, 0x1632), Info("c2", 2, 0x000c, 0x0001, 0x1632),
        Info("c3", 3, 0xffc0, 0x0001, 0x1632), Info("c4", 4, 0xffc1, 0x0001, 0x1632), Info("c5", 5, 0x0001, 0x0006, 0x1632),
    ];

    [Fact]
    public async Task WithTheCableInTheReceiverLevelShowsAsCharging()
    {
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Report(0x13)], ["c4"] = [Other()] });
        var (provider, _) = Make(sessions, [.. Receiver(), .. Cable()]);
        var r = Assert.Single(await provider.PollAsync());
        Assert.Equal(("steelseries:1630", 90, true), (r.Key, r.Level ?? -1, r.Charging));
        Assert.Equal(["if4", "c4"], sessions.Opened); Assert.Equal(0, sessions.Writes);
        Assert.Contains("  on its USB cable (1632): shown as charging", provider.Diagnostics);
        Assert.Contains("  cable input report: 00 bc 00 00 00 00 00 00", provider.Diagnostics);
    }

    [Fact]
    public async Task ABatteryReportOnTheCableWinsOverTheReceiver()
    {
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Report(0x13)], ["c4"] = [Report(0x15)] });
        var (provider, _) = Make(sessions, [.. Receiver(), .. Cable()]);
        Assert.Equal((100, true), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task UnpluggingTheCableTurnsChargingOffAgain()
    {
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Other(), Other(), Other()], ["c4"] = [Other()] });
        var hid = Substitute.For<IHidTransport>(); var clock = new FakeClock();
        var provider = new SteelSeriesProvider(hid, clock, sessions: sessions);
        // the reporter's second file: the receiver held 40 % and showed "00 bc 00" with the cable in
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        sessions.Queue("if4", Report(0x09));
        Assert.Equal((40, false), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns([.. Receiver(), .. Cable()]);
        Assert.Equal((40, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        Assert.Equal((40, false), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task ALevelReadWithTheCableInIsNotHeldAsCharging()
    {
        // the cable's charging is not stored with the level: unplugged, the held level is not charging
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Report(0x13), Other()], ["c4"] = [Other()] });
        var hid = Substitute.For<IHidTransport>(); var provider = new SteelSeriesProvider(hid, new FakeClock(), sessions: sessions);
        hid.Enumerate(0x1038, 0).Returns([.. Receiver(), .. Cable()]);
        Assert.Equal((90, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        Assert.Equal((90, false), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task TheCablesChargingBitIsNotHeldOnTheReceiverAfterUnplugging()
    {
        // PR #817 review: the cable reported 00 12 94 (95 %, charging bit set, seen in #770). Unplugged,
        // the receiver answers with a key/lighting report, so the held reading is used: level, no charging.
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Other(), Other()], ["c4"] = [Report(0x94)] });
        var hid = Substitute.For<IHidTransport>(); var provider = new SteelSeriesProvider(hid, new FakeClock(), sessions: sessions);
        hid.Enumerate(0x1038, 0).Returns([.. Receiver(), .. Cable()]);
        Assert.Equal((95, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        var r = Assert.Single(await provider.PollAsync());
        Assert.Equal(("steelseries:1630", 95, false), (r.Key, r.Level ?? -1, r.Charging));
        Assert.Equal(["if4", "c4", "if4"], sessions.Opened);
        Assert.Contains("  the kept report's charging came with the cable, which is unplugged: not shown", provider.Diagnostics);
    }

    [Fact]
    public async Task TheCablesChargingBitShowsWhileTheCableIsIn()
    {
        // the cable's own 00 12 94, then key/lighting reports on both: still 95 % and charging while 1632 is there
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Other(), Other(), Other()], ["c4"] = [Report(0x94), Other()] });
        var hid = Substitute.For<IHidTransport>(); var provider = new SteelSeriesProvider(hid, new FakeClock(), sessions: sessions);
        hid.Enumerate(0x1038, 0).Returns([.. Receiver(), .. Cable()]);
        Assert.Equal((95, true), Pair(Assert.Single(await provider.PollAsync())));
        Assert.Equal((95, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        Assert.Equal((95, false), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task OnlyTheCablesChargingReportIsNotHeldWhenTheReceiverComesBack()
    {
        // cable alone (00 12 94), then the receiver alone answering a key/lighting report: level kept, not charging
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Other()], ["c4"] = [Report(0x94)] });
        var hid = Substitute.For<IHidTransport>(); var provider = new SteelSeriesProvider(hid, new FakeClock(), sessions: sessions);
        hid.Enumerate(0x1038, 0).Returns(Cable());
        Assert.Equal((95, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        Assert.Equal((95, false), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task AReceiverChargingBitReadWithTheCableInIsNotHeldAfterUnplugging()
    {
        // the same rule when the receiver's own report carries the charging bit while the cable is in
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["if4"] = [Report(0x94), Other()], ["c4"] = [Other()] });
        var hid = Substitute.For<IHidTransport>(); var provider = new SteelSeriesProvider(hid, new FakeClock(), sessions: sessions);
        hid.Enumerate(0x1038, 0).Returns([.. Receiver(), .. Cable()]);
        Assert.Equal((95, true), Pair(Assert.Single(await provider.PollAsync())));
        hid.Enumerate(0x1038, 0).Returns(Receiver());
        Assert.Equal((95, false), Pair(Assert.Single(await provider.PollAsync())));
    }

    [Fact]
    public async Task OnlyTheCableIsShownUnderTheReceiverIcon()
    {
        var sessions = new Sessions(new Dictionary<string, byte[][]> { ["c4"] = [Report(0x10)] });
        var (provider, _) = Make(sessions, Cable());
        var r = Assert.Single(await provider.PollAsync());
        Assert.Equal(("steelseries:1630", "SteelSeries Apex Pro TKL Wireless", 75, true), (r.Key, r.Name, r.Level ?? -1, r.Charging));
        Assert.Equal(["c4"], sessions.Opened);
    }

    [Fact]
    public async Task OnlyTheCableWithoutAReportOrAHeldLevelShowsNothing()
    {
        var (provider, _) = Make(new Sessions(new Dictionary<string, byte[][]> { ["c4"] = [Other()] }), Cable());
        Assert.Empty(await provider.PollAsync());
    }

    private static (int, bool) Pair(DeviceStatus s) => (s.Level ?? -1, s.Charging);
    private static byte[] Report(byte v) { var r = new byte[65]; r[1] = 0x12; r[2] = v; return r; }
    private static byte[] Other() { var r = new byte[65]; r[1] = 0xbc; return r; }
    private static HidDeviceInfo Info(string path, int iface, int page, int usage, int pid = 0x1630) =>
        new(Encoding.ASCII.GetBytes(path), 0x1038, (ushort)pid, null, 0, "SteelSeries", "Apex Pro TKL Wireless", (ushort)page, (ushort)usage, iface);
    private static (SteelSeriesProvider, FakeClock) Make(Sessions sessions, HidDeviceInfo[]? infos = null)
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x1038, 0).Returns(infos ?? Receiver());
        var clock = new FakeClock(); return (new SteelSeriesProvider(hid, clock, sessions: sessions), clock);
    }

    private sealed class FakeClock : IClock
    {
        public double Seconds { get; set; } = 1000;
        public double UnixSeconds => Seconds;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { Seconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }

    /// <summary>Input reports per collection path, handed out in order.</summary>
    private sealed class Sessions : IHyperXSessionFactory
    {
        private readonly Dictionary<string, Queue<byte[]>> queues = new(StringComparer.Ordinal);
        public Sessions(params byte[][] reports) => queues["if4"] = new(reports);
        public Sessions(Dictionary<string, byte[][]> reports) { foreach (var (path, list) in reports) queues[path] = new(list); }
        public void Queue(string path, byte[] report)
        {
            if (!queues.TryGetValue(path, out var q)) queues[path] = q = new();
            var rest = q.ToArray(); q.Clear(); q.Enqueue(report); foreach (var r in rest) q.Enqueue(r);
        }
        public List<string> Opened { get; } = []; public int Writes { get; set; }
        public IHyperXSession Open(byte[] path) { string p = Encoding.ASCII.GetString(path); Opened.Add(p); return new Session(this, queues[p]); }
        private sealed class Session(Sessions owner, Queue<byte[]> queue) : IHyperXSession
        {
            public int Write(ReadOnlySpan<byte> report) { owner.Writes++; return report.Length; }
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.Writes++; return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length) => throw new IOException("not expected");
            public byte[] GetInputReport(byte reportId, int length)
            { Assert.Equal((0, 65), (reportId, length)); return queue.Dequeue(); }
            public byte[] Read(int length, int timeoutMilliseconds) => throw new IOException("not expected");
            public void SetNonBlocking(bool nonBlocking) { }
            public string Error() => "";
            public void Dispose() { }
        }
    }
}
