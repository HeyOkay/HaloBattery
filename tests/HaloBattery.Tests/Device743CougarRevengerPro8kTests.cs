using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #743: COUGAR Revenger Pro 8K on its Compx 8K dongle 3554:F517 ("Compx" / "Revenger Pro 8K Wireless").
// The dongle lists ff02:0002 on interface 1 next to ff03-ff06; alexandrewillame/shark-deck
// documents the same 08 04 power poll on that collection for this dongle id (ATTACK SHARK V8).
// The id is shared by several brands, so the icon is the mouse's name only for a Revenger.
public sealed class Device743CougarRevengerPro8kTests
{
    private static HidDeviceInfo[] Receiver(string product) =>
    [
        Info(0x3554, 0xf517, "ff05", page: 0xff05, usage: 0, iface: 1, product: product),
        Info(0x3554, 0xf517, "ff03", page: 0xff03, usage: 0, iface: 1, product: product),
        Info(0x3554, 0xf517, "a", page: 0xff02, usage: 2, iface: 1, product: product),
        Info(0x3554, 0xf517, "ff04", page: 0xff04, usage: 2, iface: 1, product: product),
        Info(0x3554, 0xf517, "ff06", page: 0xff06, usage: 2, iface: 1, product: product),
    ];

    [Theory]
    [InlineData("Revenger Pro 8K Wireless", "Cougar Revenger Pro 8K")]
    [InlineData("ATTACK SHARK Mouse", "Compx 8K receiver")]
    public async Task TheReceiverIsAskedOnFf02AndNamedOnlyForARevenger(string product, string name)
    {
        var infos = Receiver(product); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, infos[2], Power(16, 0, 3640)); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:3554f517", name, 16, false, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        t.Complete();
    }

    // The reporter's cable id: the same collections as the receiver, product "Revenger Pro 8K".
    private static HidDeviceInfo[] Cable(string product) =>
    [
        Info(0x3554, 0xf515, "c-ff05", page: 0xff05, usage: 0, iface: 1, product: product),
        Info(0x3554, 0xf515, "c-ff03", page: 0xff03, usage: 0, iface: 1, product: product),
        Info(0x3554, 0xf515, "cable", page: 0xff02, usage: 2, iface: 1, product: product),
        Info(0x3554, 0xf515, "c-ff04", page: 0xff04, usage: 2, iface: 1, product: product),
        Info(0x3554, 0xf515, "c-ff06", page: 0xff06, usage: 2, iface: 1, product: product),
    ];

    [Theory]
    [InlineData("Revenger Pro 8K", "Cougar Revenger Pro 8K")]
    [InlineData("8K Mouse", "Compx 8K mouse (wired)")]
    public async Task OnItsCableTheMouseKeepsTheReceiversIconAndShowsCharging(string product, string name)
    {
        var infos = Cable(product); var steps = new List<HidReplayStep>();
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, infos[2], Power(95, 1, 4099), id: "cable"); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:3554f517", name, 95, true, true), (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online));
        Assert.Equal("pulsar:3554f517", p.LegacyKeyAliases["pulsar:3554f515"]);
        t.Complete();
    }
}
