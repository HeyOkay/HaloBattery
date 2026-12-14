using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// BY keyboard receiver 3554:FB40 on the MCHOSE/BY reader: BatteryHub 1.1.4 src/drivers/aula.cpp
// kReceivers (1f964ae1). The reply is the G75 Pro frame Halo measured on 3554:FA09
// (13 4A 01 00 02 2F 01 .. 90 = 47 %), the same BY 0x4A battery reply on the same collection.
public sealed class MchoseKbFb40Tests
{
    private static byte[] Reply() { var r = Pad(Bytes(0x13, 0x4a, 0x01, 0x00, 0x02, 0x2f, 0x01), 20); r[19] = 0x90; return r; }

    // Interface 1 BY collection FF02:0002 next to the FF04:0002 feature collection, as BatteryHub
    // documents for these receivers; a keyboard collection sits on interface 0.
    private static HidDeviceInfo[] Layout() =>
    [
        Info(0x3554, 0xfb40, "kbd", 0x0001, 0x0006, 0),
        Info(0x3554, 0xfb40, "feature", 0xff04, 0x0002, 1),
        Info(0x3554, 0xfb40, "by", 0xff02, 0x0002, 1),
    ];

    [Fact]
    public async Task TwentyByteReceiverReadsTheBatteryFrame()
    {
        var clock = new BhFakeClock(); var by = new BhScriptHid(clock, [Reply()]);
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = by });
        var s = Assert.Single(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
        Assert.Equal(("mchose_kb:3554fb40", "Compx 2.4 GHz keyboard", 47, false, true, "keyboard"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Kind));
        Assert.Equal([MchoseKbProvider.Request()], by.Sent);
        Assert.Equal(["by"], hid.Opened);
    }

    [Fact]
    public async Task SeventeenByteReceiverIsAnIoMouseAndGetsNothing()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock, [Reply()]) });
        Assert.Empty(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(17, 17, 0))).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task SilentReceiverGetsNoPlaceholder()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(), new Dictionary<string, IHidDevice> { ["by"] = new BhScriptHid(clock) });
        Assert.Empty(await new MchoseKbProvider(hid, clock, new BhBatch456Caps(new(20, 20, 0))).PollAsync());
    }
}
