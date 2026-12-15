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
    private static HidDeviceInfo[] Receiver(string? product) =>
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

    [Theory]
    [InlineData(0xf515)]
    [InlineData(0xf517)]
    public async Task MissingOrAmbiguousControlsAreNeverOpened(int pid)
    {
        var steps = new List<HidReplayStep>();
        Poll(steps, [Info(pid: pid, iface: 0), Info(pid: pid, path: "other", page: 0xff04),
            Info(pid: pid, path: "wrong-usage", usage: 1)]);
        Poll(steps, [Info(pid: pid), Info(pid: pid, path: "second")]);
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Empty(await p.PollAsync());
        Assert.Empty(await p.PollAsync());
        Assert.Empty(t.Caps.Calls);
        t.Complete();
    }

    [Theory]
    [InlineData(0xf515)]
    [InlineData(0xf517)]
    public async Task AnIncompatibleControlDoesNotFallBackToAnotherCollection(int pid)
    {
        var control = Info(pid: pid); var steps = new List<HidReplayStep>();
        Poll(steps, [control, Info(pid: pid, path: "other", page: 0xff04)]);
        var t = new PulsarTestTransport(steps);
        t.Caps.Answers[Convert.ToHexString(control.Path)] = 16;
        Assert.Empty(await t.Provider().PollAsync());
        Assert.Equal(control.Path, Assert.Single(t.Caps.Calls));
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

    private static (string, string, int, bool, bool) Row(HaloBattery.Core.Abstractions.DeviceStatus r) => (r.Key, r.Name, r.Level.GetValueOrDefault(), r.Charging, r.Online);

    // Review on #809: F517 is shared by several brands. A mouse on its cable next to an F517
    // receiver that names another model, both answering, keeps two icons: the cable must not
    // take the receiver's key and hide the other mouse. A receiver with no product string is
    // not known to be a Revenger, so it keeps its own icon too.
    [Theory]
    [InlineData("Revenger Pro 8K", "ATTACK SHARK Mouse", "Cougar Revenger Pro 8K", "Compx 8K receiver")]
    [InlineData("Revenger Pro 8K", null, "Cougar Revenger Pro 8K", "Compx 8K receiver")]
    [InlineData("8K Mouse", "Revenger Pro 8K Wireless", "Compx 8K mouse (wired)", "Cougar Revenger Pro 8K")]
    public async Task ACableNextToAnotherModelsF517ReceiverKeepsBothIcons(string cableProduct, string? receiverProduct, string cableName, string receiverName)
    {
        var cable = Cable(cableProduct); var receiver = Receiver(receiverProduct); var steps = new List<HidReplayStep>();
        Poll(steps, [.. cable, .. receiver], (vid, sonix) =>
        {
            if (vid != 0x3554 || sonix) return;
            Query(steps, cable[2], Power(95, 1, 4099), id: "cable");
            Query(steps, receiver[2], Power(16, 0, 3640));
        });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var rows = await p.PollAsync();
        Assert.Equal(
            [("pulsar:3554f515", cableName, 95, true, true), ("pulsar:3554f517", receiverName, 16, false, true)],
            rows.Select(Row).OrderBy(r => r.Item1, StringComparer.Ordinal).ToArray());
        Assert.Empty(p.LegacyKeyAliases);
        t.Complete();
    }

    // The reporter's setup: the Revenger's own receiver stays plugged in while the mouse is on its
    // cable. Both name a Revenger, so the cable's reading takes the receiver's icon (the receiver's
    // reply in the same poll is not used); unplugged, the receiver's reading shows again.
    [Fact]
    public async Task ARevengerCableNextToItsOwnReceiverKeepsOneIconAndReturnsToWireless()
    {
        var cable = Cable("Revenger Pro 8K"); var receiver = Receiver("Revenger Pro 8K Wireless"); var steps = new List<HidReplayStep>();
        Poll(steps, [.. cable, .. receiver], (vid, sonix) =>
        {
            if (vid != 0x3554 || sonix) return;
            Query(steps, cable[2], Power(95, 1, 4099), id: "cable");
            Query(steps, receiver[2], Power(94, 0, 4000));
        });
        Poll(steps, receiver, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, receiver[2], Power(94, 0, 4000)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 95, true, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal("pulsar:3554f517", p.LegacyKeyAliases["pulsar:3554f515"]);
        Assert.Contains("    already read on its cable this poll; not used", p.Diagnostics);
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 94, false, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Empty(p.LegacyKeyAliases);
        t.Complete();
    }

    // Review on #809: the key follows what is plugged in. Cable alone: the receiver's key. Another
    // brand's F517 receiver plugged in with its mouse asleep: the cable moves to its own key, and
    // the receiver's icon does not keep the Revenger's cable reading as the other mouse's. Both
    // answering: two icons. That receiver unplugged again: one icon, no greyed F515 left behind.
    [Fact]
    public async Task TheRevengerCableMovesOffTheSharedKeyWhileAnotherBrandsReceiverIsPluggedIn()
    {
        var cable = Cable("Revenger Pro 8K"); var shark = Receiver("ATTACK SHARK Mouse"); var steps = new List<HidReplayStep>();
        void CableOnly(byte level) => Poll(steps, cable, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, cable[2], Power(level, 1, 4099), id: "cable"); });
        void Both(byte level, byte[]? sharkReply) => Poll(steps, [.. cable, .. shark], (vid, sonix) =>
        {
            if (vid != 0x3554 || sonix) return;
            Query(steps, cable[2], Power(level, 1, 4099), id: "cable");
            Query(steps, shark[2], sharkReply);
        });
        CableOnly(90); Both(91, null); Both(92, Power(16, 0, 3640)); CableOnly(93);
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 90, true, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("pulsar:3554f515", "Cougar Revenger Pro 8K", 91, true, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(
            [("pulsar:3554f515", "Cougar Revenger Pro 8K", 92, true, true), ("pulsar:3554f517", "Compx 8K receiver", 16, false, true)],
            (await p.PollAsync()).Select(Row).OrderBy(r => r.Item1, StringComparer.Ordinal).ToArray());
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 93, true, true), Row(Assert.Single(await p.PollAsync())));
        t.Complete();
    }

    private const string Dropped = "[Pulsar] pulsar:3554f517: the kept reading came from the F515 cable, and the F517 receiver plugged in is not known to be the same Revenger; dropped";

    // Review on #809 (direct swap): the cable alone leaves its reading under the F517 key. Then, before
    // the next poll, the cable is unplugged and an F517 receiver that is not the Revenger's (another
    // brand, no product string) is plugged in with its mouse silent. That receiver must not show the
    // Revenger's 95 % greyed; it gets its own icon once its mouse answers. A cable that never named a
    // Revenger does not hand its reading to a Revenger receiver either.
    [Theory]
    [InlineData("Revenger Pro 8K", "ATTACK SHARK Mouse", "Cougar Revenger Pro 8K", "Compx 8K receiver")]
    [InlineData("Revenger Pro 8K", null, "Cougar Revenger Pro 8K", "Compx 8K receiver")]
    [InlineData("8K Mouse", "Revenger Pro 8K Wireless", "Compx 8K mouse (wired)", "Cougar Revenger Pro 8K")]
    public async Task ACableReadingIsNotCarriedOntoAnotherMousesF517ReceiverAfterADirectSwap(string cableProduct, string? receiverProduct, string cableName, string receiverName)
    {
        var cable = Cable(cableProduct); var receiver = Receiver(receiverProduct); var steps = new List<HidReplayStep>();
        Poll(steps, cable, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, cable[2], Power(95, 1, 4099), id: "cable"); });
        Poll(steps, receiver, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, receiver[2], null); });
        Poll(steps, receiver, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, receiver[2], Power(16, 0, 3640)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Equal(("pulsar:3554f517", cableName, 95, true, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Empty(await p.PollAsync());
        Assert.Contains(Dropped, p.Diagnostics);
        Assert.Equal(("pulsar:3554f517", receiverName, 16, false, true), Row(Assert.Single(await p.PollAsync())));
        t.Complete();
    }

    // The owner's path from #743: the Revenger on its cable alone, then the cable unplugged and the
    // Revenger's own receiver plugged in. While the mouse has not answered yet, its receiver keeps
    // the cable's level greyed under the Revenger's name; then its own reading takes over.
    [Fact]
    public async Task TheRevengersOwnReceiverKeepsItsCableReadingUntilTheMouseAnswers()
    {
        var cable = Cable("Revenger Pro 8K"); var receiver = Receiver("Revenger Pro 8K Wireless"); var steps = new List<HidReplayStep>();
        Poll(steps, cable, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, cable[2], Power(95, 1, 4099), id: "cable"); });
        Poll(steps, receiver, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, receiver[2], null); });
        Poll(steps, receiver, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, receiver[2], Power(94, 0, 4000)); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 95, true, true), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 95, false, false), Row(Assert.Single(await p.PollAsync())));
        Assert.DoesNotContain(Dropped, p.Diagnostics);
        Assert.Equal(("pulsar:3554f517", "Cougar Revenger Pro 8K", 94, false, true), Row(Assert.Single(await p.PollAsync())));
        t.Complete();
    }
}
