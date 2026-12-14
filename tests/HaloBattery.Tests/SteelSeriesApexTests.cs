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

    private static (int, bool) Pair(DeviceStatus s) => (s.Level ?? -1, s.Charging);
    private static byte[] Report(byte v) { var r = new byte[65]; r[1] = 0x12; r[2] = v; return r; }
    private static byte[] Other() { var r = new byte[65]; r[1] = 0xbc; return r; }
    private static HidDeviceInfo Info(string path, int iface, int page, int usage) =>
        new(Encoding.ASCII.GetBytes(path), 0x1038, 0x1630, null, 0, "SteelSeries", "Apex Pro TKL Wireless", (ushort)page, (ushort)usage, iface);
    private static (SteelSeriesProvider, FakeClock) Make(Sessions sessions)
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x1038, 0).Returns(Receiver());
        var clock = new FakeClock(); return (new SteelSeriesProvider(hid, clock, sessions: sessions), clock);
    }

    private sealed class FakeClock : IClock
    {
        public double Seconds { get; set; } = 1000;
        public double UnixSeconds => Seconds;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { Seconds += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }

    private sealed class Sessions(params byte[][] reports) : IHyperXSessionFactory
    {
        private readonly Queue<byte[]> queue = new(reports);
        public List<string> Opened { get; } = []; public int Writes { get; set; }
        public IHyperXSession Open(byte[] path) { Opened.Add(Encoding.ASCII.GetString(path)); return new Session(this); }
        private sealed class Session(Sessions owner) : IHyperXSession
        {
            public int Write(ReadOnlySpan<byte> report) { owner.Writes++; return report.Length; }
            public int SendFeatureReport(ReadOnlySpan<byte> report) { owner.Writes++; return report.Length; }
            public byte[] GetFeatureReport(byte reportId, int length) => throw new IOException("not expected");
            public byte[] GetInputReport(byte reportId, int length)
            { Assert.Equal((0, 65), (reportId, length)); return owner.queue.Dequeue(); }
            public byte[] Read(int length, int timeoutMilliseconds) => throw new IOException("not expected");
            public void SetNonBlocking(bool nonBlocking) { }
            public string Error() => "";
            public void Dispose() { }
        }
    }
}
