using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #937: the reporter's two CX receivers, as their Diagnostics list them (v2.1.1): the Redragon M991 / K1NG Max mouse
// receiver 3554:F5D5 with its 17-byte FF02:0002 control, and the Redragon K673 Pro keyboard receiver 3554:FA09 whose
// FF02:0002 control takes 20-byte reports. The old PickCore fallback sent the 17-byte power frame to that 20-byte control
// at every poll ("no power reply"), and the keyboard dropped its link each time.
public sealed class CompxFa09PulsarTests
{
    private static HidDeviceInfo Fa09(string path, int page, int usage, int iface = 1) => Info(0x3554, 0xfa09, path, page, usage, iface, "2.4G Wireless Receiver");
    private static HidDeviceInfo F5d5(string path, int page, int usage, int iface = 1) => Info(0x3554, 0xf5d5, path, page, usage, iface, "2.4G Wireless Receiver");
    // In the order the reporter's skip lines list them: ff02:0002 output=20, then 000c:0001, 0001:0080, 0001:0002,
    // ff04:0002 (output 0), 0001:0006 output=2 (the boot keyboard on interface 0) and 0001:0006 output=0.
    private static readonly HidDeviceInfo[] Keyboard =
    [
        Fa09("kb-ff02", 0xff02, 2), Fa09("kb-000c", 0x000c, 1), Fa09("kb-0080", 0x0001, 0x80), Fa09("kb-0002", 0x0001, 2),
        Fa09("kb-ff04", 0xff04, 2), Fa09("kb-0006-0", 0x0001, 6, iface: 0), Fa09("kb-0006-1", 0x0001, 6),
    ];
    private static readonly HidDeviceInfo[] Mouse =
    [
        F5d5("m-0006", 0x0001, 6, iface: 0), F5d5("m-ff03", 0xff03, 0), F5d5("m-000c", 0x000c, 1), F5d5("m-0080", 0x0001, 0x80),
        F5d5("m-ff02", 0xff02, 2), F5d5("m-ff04", 0xff04, 2), F5d5("m-0002", 0x0001, 2),
    ];
    private static void Lengths(PulsarTestTransport t, int keyboardControl)
    {
        t.Caps.Answers[Convert.ToHexString("kb-ff02"u8.ToArray())] = keyboardControl;
        foreach (var d in Keyboard.Skip(1)) t.Caps.Answers[Convert.ToHexString(d.Path)] = d.Path.AsSpan().SequenceEqual("kb-0006-0"u8) ? 2 : 0;
        t.Caps.Answers[Convert.ToHexString("m-ff02"u8.ToArray())] = 17;
    }

    [Fact]
    public async Task TheK673ReceiverGetsNoFrameWhileTheM991ReceiverKeepsItsExchange()
    {
        // The reporter's M991 reply: 75 %, flag 0, 4000 mV.
        var reply = Convert.FromHexString("080400000002" + "4b000fa0" + "000000000000" + "4d"); Assert.Equal(Power(75, 0, 4000), reply);
        var steps = new List<HidReplayStep>();
        Poll(steps, [.. Mouse, .. Keyboard], (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, Mouse[4], reply); });
        var t = new PulsarTestTransport(steps); Lengths(t, 20); var p = t.Provider();
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("pulsar:3554f5d5", "Redragon M991 / K1NG Max (2.4 GHz)", (int?)75, false, true), (status.Key, status.Name, status.Level, status.Charging, status.Online));
        Assert.Contains(p.Diagnostics, line => line == "[Pulsar] pid=3554:fa09: no collection to read among 7");
        Assert.DoesNotContain(p.Diagnostics, line => line.StartsWith("[Pulsar] pid=3554:fa09 '", StringComparison.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task TheAulaF75VariantWithASeventeenByteControlIsStillRead()
    {
        var steps = new List<HidReplayStep>();
        Poll(steps, Keyboard, (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, Keyboard[0], Power(80)); });
        var t = new PulsarTestTransport(steps); Lengths(t, 17);
        var status = Assert.Single(await t.Provider().PollAsync());
        Assert.Equal(("pulsar:3554fa09", "Compx 2.4 GHz keyboard", (int?)80, "keyboard"), (status.Key, status.Name, status.Level, status.Kind)); t.Complete();
    }
}
