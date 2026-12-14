using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #744: INCOTT 2K receiver 3554:F53E ("Compx" / "incott 2K receiver"). The reporter's diagnostics
// list the CompX ff02:0002 collection on interface 1 next to ff03-ff06, so the receiver gets
// the same read-only 08 04 power poll as the other 3554 receivers.
public sealed class Device744Incott2kReceiverTests
{
    [Fact]
    public async Task TheReceiverIsAskedOnFf02()
    {
        HidDeviceInfo[] infos =
        [
            Info(0x3554, 0xf53e, "ff04", page: 0xff04, usage: 2, iface: 1, product: "incott 2K receiver"),
            Info(0x3554, 0xf53e, "ff05", page: 0xff05, usage: 0, iface: 1, product: "incott 2K receiver"),
            Info(0x3554, 0xf53e, "ff06", page: 0xff06, usage: 2, iface: 1, product: "incott 2K receiver"),
            Info(0x3554, 0xf53e, "ff03", page: 0xff03, usage: 0, iface: 1, product: "incott 2K receiver"),
            Info(0x3554, 0xf53e, "a", page: 0xff02, usage: 2, iface: 1, product: "incott 2K receiver"),
        ];
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, infos[4], Power(57, 1, 3950)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:3554f53e", "INCOTT mouse (2K receiver)", 57, true, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }
}
