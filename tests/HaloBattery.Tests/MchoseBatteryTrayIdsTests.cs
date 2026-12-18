using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// MCHOSE / AJAZZ ids from qu1ncky/BatteryTray 0d0cb99 (MIT, facts only): src/providers/devices/
// mice_platforms.rs (the A7 V2 line's cables on the inverted 06 status, the newer mice's cables on
// the 0900 frame, both on FF01:0001) and src/providers/ajazz_mouse.rs (the 2255 family's cable and
// the AJAZZ T520 Max on FF01:0010 with the G7 frame, the T520 gated on its model report's firmware id).
public sealed class MchoseBatteryTrayIdsTests
{
    // BatteryHub's L7 Ultra+ receiver status frame with the vid field set to 3837 (as MchoseBatteryHubIdsTests).
    private static byte[] Status()
    {
        byte[] r = [0x11, 0xf9, 0xc8, 0xc7, 0xe9 ^ 1, 0xbf, 0xdd, 0xfa, 0xfa, 0xff, 0xf6, 0xae, 0xff, 0xa9];
        r[2] = 0x37 ^ 0xff; r[3] = 0x38 ^ 0xff; return [.. r, .. Enumerable.Repeat((byte)0xff, 7)];
    }

    private static byte[] DeviceInfo(int link, int charge, int percent)
    {
        var r = new byte[64]; r[0] = 0x4d; r[1] = 1; r[2] = 1; r[3] = 16; r[5] = 0x09; r[8] = 0x37; r[9] = 0x38; r[10] = 0x26; r[11] = 0x40;
        r[18] = (byte)link; r[19] = (byte)charge; r[20] = (byte)percent;
        byte x = 0; for (int i = 2; i < 24; i++) x ^= r[i]; r[24] = x; return r;
    }

    private static HidDeviceInfo[] Layout(ushort pid, int vendorInterface = 1, string prefix = "") =>
    [
        Info(0x3837, pid, prefix + "mouse", 0x0001, 0x0002, 0, "MCHOSE fixture"),
        Info(0x3837, pid, prefix + "vendor", 0xff01, 0x0001, vendorInterface, "MCHOSE fixture"),
        Info(0x3837, pid, prefix + "sibling", 0xff0b, 0x0104, 2, "MCHOSE fixture"),
    ];

    private static HidDeviceInfo[] Ff01Layout(ushort vid, ushort pid, string prefix, string product = "2.4G Mouse") =>
    [
        Info(vid, pid, prefix + "-mouse", 0x0001, 0x0002, 0, product),
        Info(vid, pid, prefix + "-ff01", 0xff01, 0x0001, 1, product),
        Info(vid, pid, prefix, 0xff01, 0x0010, 1, product),
    ];

    private static byte[] G7Reply(int level, int charging) => Pad(Bytes(0xaa, 0x30, 0xa5, 0x0b, 0x0a, 0x01, 0x01, 0x01, level, charging), 64);

    private static byte[] ModelReply(string firmware)
    { var r = new byte[64]; r[0] = 0xaa; r[1] = 0x52; r[8] = (byte)(firmware.Length + 2); Encoding.ASCII.GetBytes(firmware).CopyTo(r, 9); return r; }

    [Theory]
    [InlineData(0x4015)] [InlineData(0x4019)] [InlineData(0x4021)] [InlineData(0x4023)]
    public async Task A7V2LineCablesReadTheInvertedStatusUnderTheirOwnKey(int pid)
    {
        var clock = new BhFakeClock(); var vendor = new BhScriptHid(clock, [Status()]);
        var hid = new BhPathTransport(Layout((ushort)pid), new Dictionary<string, IHidDevice> { ["vendor"] = vendor });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(($"mchose:3837:{pid:x4}", "MCHOSE fixture", 81, false, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Kind));
        Assert.Equal(["vendor"], hid.Opened);
        Assert.Equal(MchoseProvider.MakeRequest(6, 0x11, 20), Assert.Single(vendor.FeaturesSent));
    }

    [Theory]
    [InlineData(0x4026)] [InlineData(0x4027)] [InlineData(0x4029)] [InlineData(0x402a)] [InlineData(0x4030)] [InlineData(0x4034)] [InlineData(0x4038)]
    public async Task NewerMiceOnTheirCableReadTheDeviceInfoFrameUnderTheirOwnKey(int pid)
    {
        var clock = new BhFakeClock(); var cable = new BhScriptHid(clock, [DeviceInfo(1, 1, 25)]);
        var hid = new BhPathTransport(Layout((ushort)pid, 0), new Dictionary<string, IHidDevice> { ["vendor"] = cable });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(($"mchose:3837:{pid:x4}", 25, true, "mouse"), (s.Key, s.Level, s.Charging, s.Kind));
        Assert.Equal([MchoseProvider.MakeMcRequest()], cable.Sent);
        Assert.Equal(["vendor"], hid.Opened);
    }

    [Fact]
    public async Task ReceiverAndANewCableAreTwoIconsAndTheReceiverIsStillAsked()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [DeviceInfo(2, 0, 60)]); var cable = new BhScriptHid(clock, [DeviceInfo(1, 1, 61)]);
        var hid = new BhPathTransport([.. Layout(0x1014, 1, "rx-"), .. Layout(0x4029, 0, "cb-")], new Dictionary<string, IHidDevice> { ["rx-vendor"] = rx, ["cb-vendor"] = cable });
        var statuses = await new MchoseProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("mchose:3837", 60, false), ("mchose:3837:4029", 61, true) }, statuses.Select(s => (s.Key, s.Level ?? -1, s.Charging)).OrderBy(s => s.Key).ToArray());
        Assert.Single(rx.Sent); Assert.Single(cable.Sent);
    }

    [Theory]
    [InlineData(0x1016)] [InlineData(0x102c)] [InlineData(0x102d)] [InlineData(0x4024)] [InlineData(0x402b)] [InlineData(0x4039)]
    public async Task HeldReceiversAndUnlistedNeighboursStayUnopened(int pid)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout((ushort)pid, 2), new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock, [DeviceInfo(2, 0, 29)]) });
        Assert.Empty(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TheCableOfThe2255FamilyReadsTheG7FrameOnFf01Usage10Only()
    {
        var clock = new BhFakeClock(); var cable = new BhScriptHid(clock, [G7Reply(71, 1)]);
        var hid = new BhPathTransport(Ff01Layout(0xa8a4, 0x2255, "cable", "K-Snake X11"), new Dictionary<string, IHidDevice> { ["cable"] = cable });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:a8a4:2255", "K-Snake X11", 71, true, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Kind));
        Assert.Equal([MchoseProvider.G7Request()], cable.Sent);
        Assert.Equal(["cable"], hid.Opened);
        Assert.Contains((ushort)0xa8a4, hid.Enumerated);
        Assert.Equal(new ushort[] { 0x5253, 0x3837, 0xa8a5, 0x2023, 0xa8a4 }, MchoseProvider.VendorIds);
    }

    [Fact]
    public async Task OtherA8A4IdsAndOtherCollectionsAreNeverOpened()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] layout = [.. Ff01Layout(0xa8a4, 0x2277, "other"), Info(0xa8a4, 0x2255, "wrong", 0xff01, 0x0001, 1, "x"), Info(0xa8a5, 0x2266, "wrong2", 0xff01, 0x0002, 1, "x")];
        var hid = new BhPathTransport(layout, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Theory]
    [InlineData(0xa8a5)] [InlineData(0xa8a4)]
    public async Task T520MaxIsReadOnlyAfterItsFirmwareIdMatches(int vid)
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [ModelReply(MchoseProvider.T520Firmware)], [G7Reply(64, 0)]);
        var hid = new BhPathTransport(Ff01Layout((ushort)vid, 0x2266, "t520", "2.4G Wireless"), new Dictionary<string, IHidDevice> { ["t520"] = dev });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(($"mchose:{vid:x4}:2266", "AJAZZ T520 Max", (int?)64, false), (s.Key, s.Name, s.Level, s.Charging));
        Assert.Equal([MchoseProvider.T520ModelRequest(), MchoseProvider.G7Request()], dev.Sent);
        Assert.Equal(Bytes(0, 0x55, 0x52, 1, 0, 0x1a), MchoseProvider.T520ModelRequest()[..6]);
    }

    [Theory]
    [InlineData("20250830111206-T520-3396")] [InlineData("")] [InlineData("20250830111206-T520-339")]
    public async Task T520MaxWithAnotherFirmwareIsNotAskedForTheBattery(string firmware)
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [ModelReply(firmware)], [G7Reply(64, 0)]);
        var hid = new BhPathTransport(Ff01Layout(0xa8a5, 0x2266, "t520"), new Dictionary<string, IHidDevice> { ["t520"] = dev });
        Assert.Empty(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal([MchoseProvider.T520ModelRequest()], dev.Sent);
    }

    [Fact]
    public async Task T520MaxChargingAtAReported100ShowsChargingWithoutALevel()
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [ModelReply(MchoseProvider.T520Firmware)], [G7Reply(100, 1)]);
        var hid = new BhPathTransport(Ff01Layout(0xa8a4, 0x2266, "t520"), new Dictionary<string, IHidDevice> { ["t520"] = dev });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:a8a4:2266", (int?)null, true, true), (s.Key, s.Level, s.Charging, s.Online));
        dev = new BhScriptHid(clock, [ModelReply(MchoseProvider.T520Firmware)], [G7Reply(99, 1)]);
        hid = new BhPathTransport(Ff01Layout(0xa8a4, 0x2266, "t520"), new Dictionary<string, IHidDevice> { ["t520"] = dev });
        Assert.Equal(99, Assert.Single(await new MchoseProvider(hid, clock).PollAsync()).Level);
    }

    [Fact]
    public void T520ParsersFollowTheSourceLayout()
    {
        Assert.Equal((64, false), MchoseProvider.ParseT520(G7Reply(64, 0)));
        Assert.Equal((0, true), MchoseProvider.ParseT520(G7Reply(0, 1)));
        Assert.Null(MchoseProvider.ParseT520(G7Reply(0, 0)));
        Assert.Null(MchoseProvider.ParseT520(G7Reply(101, 0)));
        Assert.Null(MchoseProvider.ParseT520(G7Reply(64, 2)));
        foreach (int at in new[] { 0, 1, 2, 4, 5, 6, 7 }) { var r = G7Reply(64, 0); r[at] ^= 0x40; Assert.Null(MchoseProvider.ParseT520(r)); }
        Assert.Equal(MchoseProvider.T520Firmware, MchoseProvider.ParseT520Firmware(ModelReply(MchoseProvider.T520Firmware)));
        var notModel = ModelReply(MchoseProvider.T520Firmware); notModel[1] = 0x30; Assert.Null(MchoseProvider.ParseT520Firmware(notModel));
        var tooLong = ModelReply("x"); tooLong[8] = 60; Assert.Null(MchoseProvider.ParseT520Firmware(tooLong));
    }
}
