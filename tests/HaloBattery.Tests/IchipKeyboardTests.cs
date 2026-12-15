using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// I-CHIP 056D:C077 keyboard receiver: BatteryHub 1.1.4 src/drivers/ichip_keyboard.cpp (1f964ae1).
// Reply frames follow BatteryHub's tests/ichip_keyboard_driver_test.cpp Reply(): 64 bytes,
// 0A 05 .., level at byte 14, voltage (100 mV units) at byte 15.
public sealed class IchipKeyboardTests
{
    private static byte[] Reply(int level, int voltage = 0x2a) { var r = Pad(Bytes(0x0a, 0x05), 64); r[14] = (byte)level; r[15] = (byte)voltage; return r; }

    private static HidDeviceInfo[] Layout(string product = "2.4G Receiver", ushort pid = IchipKeyboardProvider.ProductId) =>
    [
        Info(IchipKeyboardProvider.VendorId, pid, "kbd", 0x0001, 0x0006, 0, product),
        Info(IchipKeyboardProvider.VendorId, pid, "consumer", 0x000c, 0x0001, 1, product),
        Info(IchipKeyboardProvider.VendorId, pid, "vendor0", 0xff00, 0x0001, 2, product),
        Info(IchipKeyboardProvider.VendorId, pid, "vendor", 0xff00, 0x0001, 1, product),
    ];

    [Fact]
    public async Task ReadsTheLevelFromTheInterfaceOneVendorCollectionOnly()
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [Reply(80)]);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["vendor"] = dev });
        var s = Assert.Single(await new IchipKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("ichip:056d:c077", "I-CHIP wireless keyboard", 80, true, false, "keyboard", "2.4 GHz receiver"),
            (s.Key, s.Name, s.Level, s.Online, s.ChargingKnown, s.Kind, s.Via));
        Assert.Equal(["vendor"], hid.Opened);
        Assert.Equal([Pad(Bytes(0x0a, 0x05), 64)], dev.Sent);
    }

    [Fact]
    public async Task NamedReceiverKeepsItsProductNameAndOtherReportsAreSkipped()
    {
        var clock = new BhFakeClock(); var other = Reply(80); other[1] = 0x06;
        var hid = new BhPathTransport(Layout("YUNZII B87"), new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock, [other, Reply(35, 0x24)]) });
        var s = Assert.Single(await new IchipKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("YUNZII B87", 35), (s.Name, s.Level));
        Assert.Equal((35, 3600), IchipKeyboardProvider.ParseReply(Reply(35, 0x24)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public async Task ImplausibleLevelsAndSilenceShowNothing(int level)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock, [Reply(level)]) });
        Assert.Empty(await new IchipKeyboardProvider(hid, clock).PollAsync());
        hid.Devices = new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock) };
        Assert.Empty(await new IchipKeyboardProvider(hid, clock).PollAsync());
        var wrongId = Reply(50); wrongId[0] = 0;
        Assert.Null(IchipKeyboardProvider.ParseReply(wrongId));
        Assert.Null(IchipKeyboardProvider.ParseReply(Reply(50)[..15]));
    }

    [Fact]
    public async Task SiblingProductIdIsNotOpened()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(pid: 0xc078), new Dictionary<string, IHidDevice> { ["vendor"] = new BhScriptHid(clock, [Reply(80)]) });
        Assert.Empty(await new IchipKeyboardProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }
}
