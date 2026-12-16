using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #819: GravaStar Mercury M1 Pro on the receiver 3554:F548 ("Compx" / "2.4G Wireless Receiver").
// The reporter's diagnostics list the CompX ff02:0002 collection on interface 1 next to ff03-ff05,
// so the receiver gets the same read-only 08 04 power poll as the other 3554 receivers.
public sealed class Device819GravastarMercuryM1ProTests
{
    private const string Product = "2.4G Wireless Receiver";

    // Every collection of the receiver as listed in the reporter's diagnostics.
    private static HidDeviceInfo[] Reporter() =>
    [
        Info(0x3554, 0xf548, "kbd", page: 0x0001, usage: 6, iface: 0, product: Product),
        Info(0x3554, 0xf548, "a", page: 0xff02, usage: 2, iface: 1, product: Product),
        Info(0x3554, 0xf548, "ff04", page: 0xff04, usage: 2, iface: 1, product: Product),
        Info(0x3554, 0xf548, "ff05", page: 0xff05, usage: 0, iface: 1, product: Product),
        Info(0x3554, 0xf548, "ff03", page: 0xff03, usage: 0, iface: 1, product: Product),
        Info(0x3554, 0xf548, "cons", page: 0x000c, usage: 1, iface: 1, product: Product),
        Info(0x3554, 0xf548, "sys", page: 0x0001, usage: 0x80, iface: 1, product: Product),
        Info(0x3554, 0xf548, "mouse", page: 0x0001, usage: 2, iface: 2, product: Product),
    ];

    [Theory]
    [InlineData(64, 0, false)]
    [InlineData(80, 1, true)]
    public async Task TheReceiverIsAskedOnFf02(int level, int charging, bool shown)
    {
        var infos = Reporter();
        var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, infos[1], Power((byte)level, (byte)charging, 3900)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:3554f548", "Compx 2.4 GHz mouse", level, shown, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }

    // #859 review: only the interface-1 ff02:0002 control was seen answering, and the generic receiver name may
    // cover other variants. Without that control (missing, on another interface, or with an output report that
    // can't take the 17-byte frame) the receiver is skipped: no other collection is opened.
    [Theory]
    [InlineData("missing")]
    [InlineData("other-interface")]
    [InlineData("wrong-length")]
    public async Task WithoutItsInterfaceOneControlNothingIsOpened(string layout)
    {
        var infos = Reporter().ToList();
        if (layout == "missing") infos.RemoveAt(1);
        if (layout == "other-interface") infos[1] = infos[1] with { InterfaceNumber = 2 };
        var steps = new List<HidReplayStep>(); Poll(steps, [.. infos]);
        var t = new PulsarTestTransport(steps);
        if (layout == "wrong-length") t.Caps.Answers[Convert.ToHexString(infos[1].Path)] = 65;
        Assert.Empty(await t.Provider().PollAsync());
        t.Complete();
    }
}
