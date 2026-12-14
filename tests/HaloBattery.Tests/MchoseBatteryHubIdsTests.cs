using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// MCHOSE ids from BatteryHub 1.1.4 (1f964ae1): src/drivers/mchose.cpp (inverted 06 status on the
// Realtek 3837 dongles 100C A5 V2 Ultra and 1001 K7 Ultra) and src/drivers/mchose_modern.cpp
// (0900 device info on the K7 V2 Ultra+ receiver 1014 and cable 4028). Frames are BatteryHub's:
// its L7 Ultra+ receiver capture (tests/mchose_driver_test.cpp), with the vid field changed the
// way that test does for 3837 / 41E4, and its mchose_modern Reply(link, charge, percent).
public sealed class MchoseBatteryHubIdsTests
{
    private static readonly byte[] L7UltraPlus = [0x12, 0xf9, 0xc8, 0xc7, 0xe9, 0xbf, 0xdd, 0xfa, 0xfa, 0xff, 0xf6, 0xae, 0xff, 0xa9];

    // BatteryHub's "other" frame: paired model changed, vid field set to 3837 or 41E4, answered on report 11.
    private static byte[] Status(int vid)
    {
        var r = L7UltraPlus.ToArray(); r[0] = 0x11; r[4] ^= 1; r[2] = (byte)(vid & 0xff ^ 0xff); r[3] = (byte)(vid >> 8 ^ 0xff);
        return [.. r, .. Enumerable.Repeat((byte)0xff, 7)];
    }

    private static byte[] DeviceInfo(int link, int charge, int percent)
    {
        var r = new byte[64]; r[0] = 0x4d; r[1] = 1; r[2] = 1; r[3] = 16; r[5] = 0x09; r[8] = 0x37; r[9] = 0x38; r[10] = 0x26; r[11] = 0x40;
        r[18] = (byte)link; r[19] = (byte)charge; r[20] = (byte)percent;
        // Checksum byte 24: XOR of bytes 2-23 (header after the id, then the 16-byte payload).
        r[24] = r.AsSpan(2, 22).ToArray().Aggregate((byte)0, (sum, b) => (byte)(sum ^ b));
        return r;
    }

    // Mouse collection, the FF01:0001 vendor collection (here on interface 1) and a FF0B sibling.
    private static HidDeviceInfo[] Layout(ushort pid, int vendorInterface = 1) =>
    [
        Info(0x3837, pid, "mouse", 0x0001, 0x0002, 0, "MCHOSE fixture"),
        Info(0x3837, pid, "vendor", 0xff01, 0x0001, vendorInterface, "MCHOSE fixture"),
        Info(0x3837, pid, "sibling", 0xff0b, 0x0104, 2, "MCHOSE fixture"),
    ];

    [Theory]
    [InlineData(0x100c, 0x41e4)]   // A5 V2 Ultra: vid field 41E4
    [InlineData(0x1001, 0x3837)]   // K7 Ultra
    public async Task RealtekDonglesReadTheInvertedStatus(int pid, int identity)
    {
        var clock = new BhFakeClock(); var vendor = new BhScriptHid(clock, [Status(identity)]);
        var hid = new BhPathTransport(Layout((ushort)pid), new Dictionary<string, IHidDevice> { ["vendor"] = vendor });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:3837", "MCHOSE fixture", 81, false, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Kind));
        Assert.Equal(["vendor"], hid.Opened);
        Assert.Equal(MchoseProvider.MakeRequest(6, 0x11, 20), Assert.Single(vendor.FeaturesSent));
    }

    [Fact]
    public void TheFortyOneE4IdentityIsOnlyAcceptedFromARealtekDongle()
    {
        Assert.Null(MchoseProvider.ParseStatus(Status(0x41e4)));
        Assert.Equal(81, MchoseProvider.ParseStatus(Status(0x41e4), realtekDongle: true)?.Level);
        Assert.Null(MchoseProvider.ParseStatus(Status(0x41e5), realtekDongle: true));
    }

    [Fact]
    public async Task FiveTwoFiveThreeReceiverStillRefusesTheFortyOneE4Identity()
    {
        var clock = new BhFakeClock(); var vendor = new BhScriptHid(clock, [Status(0x41e4)]);
        HidDeviceInfo[] layout = [Info(0x5253, 0x1020, "vendor", 0xff01, 0x0001, 2, "MCHOSE fixture")];
        var hid = new BhPathTransport(layout, new Dictionary<string, IHidDevice> { ["vendor"] = vendor });
        Assert.Empty(await new MchoseProvider(hid, clock).PollAsync());
    }

    [Fact]
    public async Task K7V2UltraPlusReceiverAndCableReadTheDeviceInfoFrame()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [DeviceInfo(2, 0, 29)]);
        var hid = new BhPathTransport(Layout(0x1014), new Dictionary<string, IHidDevice> { ["vendor"] = rx });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:3837", 29, false, "mouse"), (s.Key, s.Level, s.Charging, s.Kind));
        Assert.Equal([MchoseProvider.MakeMcRequest()], rx.Sent);
        Assert.Equal(["vendor"], hid.Opened);

        var cable = new BhScriptHid(clock, [DeviceInfo(1, 1, 25)]);
        hid = new BhPathTransport(Layout(0x4028, 0), new Dictionary<string, IHidDevice> { ["vendor"] = cable });
        s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal((25, true), (s.Level, s.Charging));
    }

    // G3 V2 (BatteryHub mchose_g3.cpp): the G7's request on FF01:0010; reply AA 30 .., level at
    // byte 8, charging at byte 9. BatteryHub's tests have no G3 frame, so this is the G7 reply
    // Halo's owner captured (aa 30 a5 0b 0a 01 01 01 2e 00 ..), which the same parser reads.
    private static byte[] G3Reply(int level, int charging) => Pad(Bytes(0xaa, 0x30, 0xa5, 0x0b, 0x0a, 0x01, 0x01, 0x01, level, charging), 64);

    private static HidDeviceInfo[] G3Layout(ushort pid, string prefix) =>
    [
        Info(0x3837, pid, prefix + "-mouse", 0x0001, 0x0002, 0, "MCHOSE G3 V2"),
        Info(0x3837, pid, prefix + "-ff01", 0xff01, 0x0001, 1, "MCHOSE G3 V2"),
        Info(0x3837, pid, prefix, 0xff01, 0x0010, 1, "MCHOSE G3 V2"),
    ];

    [Fact]
    public async Task G3V2ReceiverReadsTheG7FrameUnderItsOwnKey()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [G3Reply(46, 0)]);
        var hid = new BhPathTransport(G3Layout(0x4245, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:3837:g3v2", "MCHOSE G3 V2", 46, false, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Kind));
        Assert.Equal([MchoseProvider.G7Request()], rx.Sent);
        Assert.Equal(["rx"], hid.Opened);
    }

    [Fact]
    public async Task G3V2CableAndReceiverShareOneIconThatShowsTheCharge()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [G3Reply(70, 0)]); var cable = new BhScriptHid(clock, [G3Reply(71, 1)]);
        var hid = new BhPathTransport([.. G3Layout(0x4245, "rx"), .. G3Layout(0x418c, "cable")], new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:3837:g3v2", 71, true), (s.Key, s.Level, s.Charging));
        Assert.DoesNotContain("rx-ff01", hid.Opened);
        Assert.DoesNotContain("cable-ff01", hid.Opened);
    }

    [Theory]
    [InlineData(0x1016)]   // M HUB groups it with the receivers, but Halo keeps it held
    [InlineData(0x102c)]
    [InlineData(0x1012)]
    public async Task OtherNewReceiverIdsStayUnopened(int pid)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout((ushort)pid, 2), new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock, [DeviceInfo(2, 0, 29)]) });
        Assert.Empty(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
