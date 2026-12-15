using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #748: iRocks M49R on its receiver 14A5:C018 ("Compx" / "Wireless mouse 2K"). The reporter's
// diagnostics list the standard CompX ff02:0002 collection on interface 1 next to ff03-ff06 and
// no ff01, so the Pulsar/CompX reader asks it; the M31R ids stay with IRocksProvider.
public sealed class Device748IrocksM49rTests
{
    private static HidDeviceInfo[] Receiver() =>
    [
        Info(0x14a5, 0xc018, "ff05", page: 0xff05, usage: 0, iface: 1, product: "Wireless mouse 2K"),
        Info(0x14a5, 0xc018, "ff03", page: 0xff03, usage: 0, iface: 1, product: "Wireless mouse 2K"),
        Info(0x14a5, 0xc018, "a", page: 0xff02, usage: 2, iface: 1, product: "Wireless mouse 2K"),
        Info(0x14a5, 0xc018, "ff04", page: 0xff04, usage: 2, iface: 1, product: "Wireless mouse 2K"),
        Info(0x14a5, 0xc018, "ff06", page: 0xff06, usage: 2, iface: 1, product: "Wireless mouse 2K"),
    ];

    [Fact]
    public async Task TheReceiverIsAskedOnFf02()
    {
        var infos = Receiver(); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x14a5 && !sonix) Query(steps, infos[2], Power(64, 0, 3880)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:14a5c018", "iRocks M49R (2.4 GHz)", 64, false, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }

    [Fact]
    public async Task AnM31RReceiverIsNotOpenedByThisReader()
    {
        HidDeviceInfo[] m31r =
        [
            Info(0x14a5, 0xc009, "a", page: 0xff02, usage: 2, iface: 1, product: "Wireless mouse"),
            Info(0x14a5, 0xc009, "ff01", page: 0xff01, usage: 0, iface: 1, product: "Wireless mouse"),
        ];
        var steps = new List<HidReplayStep>(); Poll(steps, m31r);
        var t = new PulsarTestTransport(steps); Assert.Empty(await t.Provider().PollAsync()); t.Complete();
    }

    [Fact]
    public void TheM31RIdsStayWithTheirOwnReader()
    {
        Assert.False(PulsarProvider.Pids[0x14a5].ContainsKey(0xc009));
        Assert.False(PulsarProvider.Pids[0x14a5].ContainsKey(0xc010));
        Assert.True(IRocksProvider.Pids.ContainsKey(0xc009));
        Assert.False(IRocksProvider.Pids.ContainsKey(0xc018));
    }
}
