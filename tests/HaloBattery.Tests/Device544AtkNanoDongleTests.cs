using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

// #544: the ATK 8K NANO dongle 373B:11FE ("Compx" / "Wireless mouse 8k NANO dongle-L") and the same mouse on its
// USB cable, 373B:12FF ("Compx" / "ATK X1 ULTRA MAX 2.0"). Collection layouts and the four dongle replies are
// from the owner's five Diagnostics files on test build 2 (an ATK V1 X2): level 55 % as in ATK HUB, the cable
// switching the mouse to 12FF while the dongle goes quiet, and a wall charger with byte 7 staying 00.
public sealed class Device544AtkNanoDongleTests
{
    private const string Dongle = "pulsar:373b11fe";
    private const string CableKey = "pulsar:373b12ff";

    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", "", StringComparison.Ordinal));

    // The owner's dongle replies (Diagnostics "reply 1:" lines).
    private static readonly byte[] ChargingOnCable = Hex("08 04 00 00 00 02 37 01 0f 5b 00 00 00 00 00 00 a5"); // 55 %, flag 1, 3931 mV
    private static readonly byte[] CableInFlagZero = Hex("08 04 00 00 00 02 3c 00 0f 6d 00 00 00 00 00 00 8f"); // 60 %, flag 0, 3949 mV
    private static readonly byte[] Unplugged = Hex("08 04 00 00 00 02 3c 00 0f 72 00 00 00 00 00 00 8a");       // 60 %, flag 0, 3954 mV
    private static readonly byte[] WallCharger = Hex("08 04 00 00 00 02 41 00 0f ad 00 00 00 00 00 00 4a");     // 65 %, flag 0, 4013 mV
    // No 12FF reply has been captured yet: a well-formed power frame stands in for the cable's answer.
    private static readonly byte[] CableReply = Power(62, 1, 4060);

    // The owner's 11FE and 12FF collection lists, one path per collection.
    private static HidDeviceInfo[] Layout(int pid, string tag) =>
    [
        Info(0x373b, pid, tag + "-if0-mouse", page: 0x0001, usage: 0x0002, iface: 0),
        Info(0x373b, pid, tag + "-consumer", page: 0x000c, usage: 0x0001),
        Info(0x373b, pid, tag + "-system", page: 0x0001, usage: 0x0080),
        Info(0x373b, pid, tag + "-ff02", page: 0xff02, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff04", page: 0xff04, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff06", page: 0xff06, usage: 0x0002),
        Info(0x373b, pid, tag + "-if1-mouse", page: 0x0001, usage: 0x0002),
        Info(0x373b, pid, tag + "-ff05", page: 0xff05, usage: 0x0000),
        Info(0x373b, pid, tag + "-ff03", page: 0xff03, usage: 0x0000),
        Info(0x373b, pid, tag + "-keyboard", page: 0x0001, usage: 0x0006, iface: 2),
    ];
    private static readonly HidDeviceInfo[] DongleInfos = Layout(0x11fe, "nano");
    private static readonly HidDeviceInfo[] CableInfos = Layout(0x12ff, "cable");
    private static HidDeviceInfo DongleControl => DongleInfos[3];
    private static HidDeviceInfo CableControl => CableInfos[3];

    private static void Poll373b(List<HidReplayStep> steps, HidDeviceInfo[] infos, Action queries) =>
        Poll(steps, infos, (vid, sonix) => { if (vid == 0x373b && !sonix) queries(); });

    private static PulsarTestTransport Transport(List<HidReplayStep> steps)
    {
        var t = new PulsarTestTransport(steps);
        // Windows caps: both FF02:0002 collections take the 17-byte report 8 (test build 2 logged output=17 on 11FE).
        t.Caps.Answers[Convert.ToHexString(DongleControl.Path)] = 17;
        t.Caps.Answers[Convert.ToHexString(CableControl.Path)] = 17;
        return t;
    }

    [Fact]
    public void DongleHasANeutralNameUnderItsOldKeyAndTheCableFoldsIntoIt()
    {
        Assert.Equal("ATK mouse (8K NANO dongle)", PulsarProvider.Pids[0x373b][0x11fe]);
        Assert.Equal(Dongle, PulsarProvider.ReceiverOf[CableKey]);
        Assert.Equal("ATK X1 Ultra Max 2.0", PulsarProvider.AtkHubPids[0x12ff]);
        Assert.False(PulsarProvider.SetReportFallbackPids.Contains((0x373b, 0x12ff)));
    }

    [Theory]
    [InlineData("charging on the PC cable", 55, true, 3931)]
    [InlineData("cable in, flag 0", 60, false, 3949)]
    [InlineData("unplugged", 60, false, 3954)]
    [InlineData("wall charger", 65, false, 4013)]
    public async Task OwnersDongleRepliesDecodeUnderTheDongleKey(string capture, int level, bool charging, int mv)
    {
        byte[] reply = capture switch { "charging on the PC cable" => ChargingOnCable, "cable in, flag 0" => CableInFlagZero, "unplugged" => Unplugged, _ => WallCharger };
        Assert.Equal(Power((byte)level, (byte)(charging ? 1 : 0), (ushort)mv), reply);
        var steps = new List<HidReplayStep>();
        Poll373b(steps, DongleInfos, () => Query(steps, DongleControl, reply));
        var t = Transport(steps); var p = t.Provider();
        var s = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)level, charging, true, true, "mouse"),
            (s.Key, s.Name, s.Level, s.Charging, s.Online, s.ChargingKnown, s.Kind));
        Assert.Contains($"  {mv} mV", p.Diagnostics);
    }

    // Cable and dongle both plugged in and both answering: the cable is asked first and its reading (with its
    // charging flag) is the one icon's; the dongle's answer in the same poll is not used.
    [Fact]
    public async Task CableAndDongleAnsweringShowOneIconWithTheCablesReading()
    {
        var steps = new List<HidReplayStep>();
        Poll373b(steps, [.. DongleInfos, .. CableInfos], () =>
        {
            Query(steps, CableControl, CableReply, id: "cable");
            Query(steps, DongleControl, CableInFlagZero, id: "dongle");
        });
        var t = Transport(steps); var p = t.Provider();
        var s = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)62, true, true, true),
            (s.Key, s.Name, s.Level, s.Charging, s.Online, s.ChargingKnown));
        Assert.Equal(Dongle, p.LegacyKeyAliases[CableKey]);
        Assert.Contains("    already read on its cable this poll; not used", p.Diagnostics);
    }

    // The owner's sequence: dongle alone, cable plugged in (the dongle still answers once, then goes quiet),
    // cable unplugged. One icon throughout; the quiet dongle never greys it while the cable answers.
    [Fact]
    public async Task OwnersHandoffKeepsOneIconAndTheSilentDongleNeverGreysIt()
    {
        var steps = new List<HidReplayStep>();
        Poll373b(steps, DongleInfos, () => Query(steps, DongleControl, Unplugged, id: "dongle"));
        Poll373b(steps, [.. DongleInfos, .. CableInfos], () =>
        {
            Query(steps, CableControl, CableReply, id: "cable");
            Query(steps, DongleControl, ChargingOnCable, id: "dongle");
        });
        Poll373b(steps, [.. DongleInfos, .. CableInfos], () =>
        {
            Query(steps, CableControl, CableReply, id: "cable");
            Query(steps, DongleControl, null, id: "dongle");
        });
        // Unplugged while the mouse is still quiet on the dongle: the cable's level, greyed, not charging.
        Poll373b(steps, DongleInfos, () => Query(steps, DongleControl, null, id: "dongle"));
        Poll373b(steps, DongleInfos, () => Query(steps, DongleControl, Unplugged, id: "dongle"));
        var t = Transport(steps); var p = t.Provider();

        var before = Assert.Single(await p.PollAsync());
        Assert.Equal((Dongle, (int?)60, false, true), (before.Key, before.Level, before.Charging, before.Online));
        foreach (int poll in new[] { 2, 3 })
        {
            var cable = Assert.Single(await p.PollAsync());
            Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)62, true, true, false),
                (cable.Key, cable.Name, cable.Level, cable.Charging, cable.Online, cable.Asleep));
            Assert.DoesNotContain(p.Diagnostics, line => line.Contains("did not answer", StringComparison.Ordinal));
        }
        var grey = Assert.Single(await p.PollAsync());
        Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)62, false, false, true),
            (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online, grey.Asleep));
        Assert.Empty(p.LegacyKeyAliases);
        var back = Assert.Single(await p.PollAsync());
        Assert.Equal((Dongle, (int?)60, false, true), (back.Key, back.Level, back.Charging, back.Online));
        t.Complete();
    }

    // A cable that answers nothing changes nothing: the dongle reads as before, then greys its last level when
    // it goes quiet, and no 12FF row appears.
    [Fact]
    public async Task SilentCableLeavesTheDonglesBehaviourUnchanged()
    {
        var steps = new List<HidReplayStep>();
        Poll373b(steps, [.. DongleInfos, .. CableInfos], () =>
        {
            Query(steps, CableControl, null, id: "cable");
            Query(steps, DongleControl, CableInFlagZero, id: "dongle");
        });
        Poll373b(steps, [.. DongleInfos, .. CableInfos], () =>
        {
            Query(steps, CableControl, null, id: "cable");
            Query(steps, DongleControl, null, id: "dongle");
        });
        var t = Transport(steps); var p = t.Provider();
        var live = Assert.Single(await p.PollAsync());
        Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)60, false, true), (live.Key, live.Name, live.Level, live.Charging, live.Online));
        var grey = Assert.Single(await p.PollAsync()); t.Complete();
        Assert.Equal((Dongle, "ATK mouse (8K NANO dongle)", (int?)60, false, false, true),
            (grey.Key, grey.Name, grey.Level, grey.Charging, grey.Online, grey.Asleep));
        Assert.Contains("[Pulsar] ATK mouse (8K NANO dongle) did not answer; keeping 60% greyed (its receiver is still plugged in; asleep, not charging)", p.Diagnostics);
        Assert.DoesNotContain(CableKey, p.SnapshotState().Last.Keys);
    }

    // Without an 11FE dongle plugged in, a 12FF cable keeps its own ATK HUB icon, alone or next to another ATK
    // receiver that answers too.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CableWithoutTheNanoDongleKeepsItsOwnIcon(bool madDongleToo)
    {
        var mad = Info(0x373b, 0x1040, "mad-8k", product: "MAD 8K DONGLE");
        HidDeviceInfo[] infos = madDongleToo ? [mad, .. CableInfos] : CableInfos;
        var steps = new List<HidReplayStep>();
        Poll373b(steps, infos, () =>
        {
            Query(steps, CableControl, CableReply, id: "cable");
            if (madDongleToo) Query(steps, mad, Unplugged, id: "mad");
        });
        var t = Transport(steps); var p = t.Provider();
        var result = await p.PollAsync(); t.Complete();
        var cable = Assert.Single(result, s => s.Key == CableKey);
        Assert.Equal(("ATK X1 Ultra Max 2.0", (int?)62, true, true), (cable.Name, cable.Level, cable.Charging, cable.Online));
        Assert.Equal(madDongleToo ? 2 : 1, result.Count);
        Assert.DoesNotContain(result, s => s.Key == Dongle);
        Assert.Empty(p.LegacyKeyAliases);
    }
}
