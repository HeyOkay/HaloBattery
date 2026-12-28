using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// #954: SinoWealth's "Gaming KB" receiver 258A:0233 (EWEADN X98 Touch, RK X98, iRocks K107R) on the VGN / iLovBee
// BY reader. The layout is the reporter's own Diagnostics (iRocks K107R, Halo 2.1.1); the 75 % reply is the
// level an EWEADN X98 Touch owner read through this receiver in myfinder-device-battery (issue #1933, facts only).
// Unverified in Halo.
public sealed class Device954Sinowealth0233Tests
{
    private static readonly byte[] Frame = Bytes(0x13, 0x4a, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x5e);
    private static readonly byte[] At75 = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x4b, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xab);
    private static readonly byte[] At75Cable = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x4b, 0x10, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xbb);
    private static readonly byte[] Off = Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x00, 0x00, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0x60);
    private const string By = "if1-ff02-0002";

    // The reporter's receiver, collection for collection and in his order (product "Gaming KB " with its trailing space).
    private static HidDeviceInfo[] Reporter(ushort vid = 0x258a, ushort pid = 0x0233, string prefix = "") =>
    [
        Info(vid, pid, prefix + "if0-0001-0006", 0x0001, 0x0006, 0, "Gaming KB "),
        Info(vid, pid, prefix + "if1-0001-0006", 0x0001, 0x0006, 1, "Gaming KB "),
        Info(vid, pid, prefix + By, 0xff02, 0x0002, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-0001-0080", 0x0001, 0x0080, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-000c-0001", 0x000c, 0x0001, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-ff02-0001", 0xff02, 0x0001, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-ff00-0001-a", 0xff00, 0x0001, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-0001-000e", 0x0001, 0x000e, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-ff00-0001-b", 0xff00, 0x0001, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-ff01-0001", 0xff01, 0x0001, 1, "Gaming KB "),
        Info(vid, pid, prefix + "if1-0001-0002", 0x0001, 0x0002, 1, "Gaming KB "),
    ];

    // Every collection can be opened and answers with the reply, so only the reader's own gate decides what is written.
    private static Dictionary<string, BhScriptHid> Devices(BhFakeClock clock, byte[] reply, IEnumerable<HidDeviceInfo> layout) =>
        layout.ToDictionary(i => System.Text.Encoding.ASCII.GetString(i.Path), _ => new BhScriptHid(clock, [reply]));
    private static BhPathTransport Transport(IEnumerable<HidDeviceInfo> layout, Dictionary<string, BhScriptHid> devices) =>
        new(layout.ToArray(), devices.ToDictionary(p => p.Key, p => (IHidDevice)p.Value));
    private static MchoseKbVgnProvider Provider(BhPathTransport hid, BhFakeClock clock, int input = 20, int output = 20) =>
        new(hid, clock, new BhBatch456Caps(new(input, output, 0)));

    [Fact]
    public async Task ReportersLayoutGetsTheFrameOnlyOnItsFf020002CollectionAndReads75()
    {
        var clock = new BhFakeClock(); var layout = Reporter(); var devices = Devices(clock, At75, layout);
        var hid = Transport(layout, devices);
        var s = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal(("mchose_kb:258a0233", "2.4 GHz keyboard (SinoWealth receiver)", (int?)75, false, true, true, "keyboard", "2.4 GHz receiver", "mchose_kb"),
            (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Online, s.Kind, s.Via, s.Source));
        Assert.Equal([By], hid.Opened);
        Assert.Equal([Frame], devices[By].Sent);
        foreach (var other in new[] { "if1-ff02-0001", "if1-ff00-0001-a", "if1-ff00-0001-b", "if1-ff01-0001" })
            Assert.Empty(devices[other].Sent);
        Assert.Equal(1, devices.Values.Sum(d => d.Sent.Count + d.FeaturesSent.Count));
    }

    [Fact]
    public async Task CableFlagInTheHighNibbleOfByte6IsCharging()
    {
        var clock = new BhFakeClock(); var layout = Reporter();
        var s = Assert.Single(await Provider(Transport(layout, Devices(clock, At75Cable, layout)), clock).PollAsync());
        Assert.Equal(("mchose_kb:258a0233", (int?)75, true, true), (s.Key, s.Level, s.Charging, s.ChargingKnown));
    }

    [Fact]
    public async Task LevelZeroIsNoReadingAndHoldsNothing()
    {
        var clock = new BhFakeClock(); var layout = Reporter(); var hid = Transport(layout, Devices(clock, Off, layout));
        var provider = Provider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  level 0: keyboard off, no reading", provider.Diagnostics);
        hid.Devices = new Dictionary<string, IHidDevice> { [By] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());
    }

    [Theory]
    [InlineData(64, 64)]
    [InlineData(20, 64)]
    [InlineData(64, 20)]
    [InlineData(17, 17)]
    [InlineData(19, 21)]
    public async Task ReportersLayoutWithOtherReportLengthsGetsNothingSent(int input, int output)
    {
        var clock = new BhFakeClock(); var layout = Reporter(); var devices = Devices(clock, At75, layout);
        var hid = Transport(layout, devices); var provider = Provider(hid, clock, input, output);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(hid.Opened); Assert.All(devices.Values, d => Assert.Empty(d.Sent));
        Assert.Contains($"  258a:0233 ff02:0002 reports {input}/{output} bytes, not 20: nothing sent", provider.Diagnostics);
    }

    [Theory]
    [InlineData(0x258a, 0x002f)]   // the SinoWealth wireless mouse receiver (sinowealth.json)
    [InlineData(0x258a, 0x2022)]   // Glorious receivers on the same vendor id
    [InlineData(0x258a, 0x2011)]
    [InlineData(0x258a, 0x0150)]   // the other "Gaming KB" receiver, whose read was disproven: stays unread
    [InlineData(0x391d, 0x0233)]   // the new pid under VGN's other vendor id
    public async Task OtherIdsWithTheReportersLayoutAreNeverOpened(int vid, int pid)
    {
        var clock = new BhFakeClock(); var layout = Reporter((ushort)vid, (ushort)pid);
        var hid = Transport(layout, Devices(clock, At75, layout));
        Assert.Empty(await Provider(hid, clock).PollAsync()); Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task SinowealthReceiverNextToTheIlovbeeReceiverHasItsOwnKey()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] b75 = [Info(0x258a, 0x01bb, "b75", 0xff02, 0x0002, 1, "2.4G Wireless Receiver")];
        var layout = Reporter().Concat(b75).ToArray();
        var devices = Devices(clock, At75, layout);
        devices["b75"] = new BhScriptHid(clock, [Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x64, 0x01, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0xc5)]);
        var got = (await Provider(Transport(layout, devices), clock).PollAsync()).ToDictionary(s => s.Key);
        Assert.Equal(["mchose_kb:258a01bb", "mchose_kb:258a0233"], got.Keys.Order());
        Assert.Equal(("2.4 GHz keyboard (SinoWealth receiver)", (int?)75), (got["mchose_kb:258a0233"].Name, got["mchose_kb:258a0233"].Level));
        Assert.Equal(("2.4 GHz keyboard (iLovBee receiver)", (int?)100), (got["mchose_kb:258a01bb"].Name, got["mchose_kb:258a01bb"].Level));
    }

    // Like every id in this table, only the first eligible 258A:0233 receiver is asked in a poll; the second gets
    // nothing sent. This does not keep two receivers apart over time: both use the one VID/PID key, so if the first
    // is removed or enumeration order changes, the next successful read can come from the other receiver.
    [Fact]
    public async Task SecondSinowealthReceiverOnTheSameIdIsNotAsked()
    {
        var clock = new BhFakeClock(); var layout = Reporter(prefix: "a-").Concat(Reporter(prefix: "b-")).ToArray();
        var devices = Devices(clock, At75, layout); var hid = Transport(layout, devices);
        var s = Assert.Single(await Provider(hid, clock).PollAsync());
        Assert.Equal(("mchose_kb:258a0233", (int?)75), (s.Key, s.Level));
        Assert.Equal(["a-" + By], hid.Opened); Assert.Empty(devices["b-" + By].Sent);
    }

    [Fact]
    public async Task SilentSinowealthReceiverKeepsItsLevelAsleepForThirtyMinutes()
    {
        var clock = new BhFakeClock(); var layout = Reporter(); var hid = Transport(layout, Devices(clock, At75, layout));
        var provider = Provider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        hid.Devices = new Dictionary<string, IHidDevice> { [By] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_kb:258a0233", (int?)75, false, true, false), (kept.Key, kept.Level, kept.Online, kept.Asleep, kept.ChargingKnown));
        clock.UnixSeconds += 1801;
        Assert.Empty(await provider.PollAsync());
    }
}
