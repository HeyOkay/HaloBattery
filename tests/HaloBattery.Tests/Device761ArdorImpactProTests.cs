using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #761: ARDOR GAMING Impact PRO on receiver 3554:F53C ("Compx" / "2.4G Wireless Receiver"). The
// reporter's diagnostics list the CompX ff02:0002 collection on interface 1 next to ff03, ff04 and
// ff05 (no ff06), so the receiver gets the same read-only 08 04 power poll as the other 3554 ones.
public sealed class Device761ArdorImpactProTests
{
    private const string Product = "2.4G Wireless Receiver";

    [Fact]
    public async Task TheReceiverIsAskedOnFf02UnderANeutralName()
    {
        HidDeviceInfo[] infos =
        [
            Info(0x3554, 0xf53c, "a", page: 0xff02, usage: 2, iface: 1, product: Product),
            Info(0x3554, 0xf53c, "ff04", page: 0xff04, usage: 2, iface: 1, product: Product),
            Info(0x3554, 0xf53c, "ff05", page: 0xff05, usage: 0, iface: 1, product: Product),
            Info(0x3554, 0xf53c, "ff03", page: 0xff03, usage: 0, iface: 1, product: Product),
        ];
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, infos[0], Power(93, 0, 4110)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:3554f53c", "Compx 2.4 GHz mouse", 93, false, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }
}
