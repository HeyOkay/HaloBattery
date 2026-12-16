using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

/// <summary>Ids and one reader change taken from OpenMouse-Project/mouse-protocol @fbb6b751
/// (AGPL-3.0, facts only): MCHOSE L7 Ultra+ cable and the L7 Ultra family's link flag, the wired
/// Pulsar XS-1 ids on the Sonix read, and more Ninjutso ids on the shipped JSON exchanges. None of
/// these ids is hardware-tested in Halo.</summary>
public sealed class OpenMouseMiceMiscTests
{
    // ---- MCHOSE -------------------------------------------------------------------------------

    // The inverted 06 status, built from BatteryHub's L7 Ultra+ receiver capture (the same frame
    // MchoseBatteryHubIdsTests uses): 37 38 | 16 40 | 22 05 05 00 | flags | level | charging.
    private static byte[] Status(int model, int flags, int level, int charging = 0, int vid = 0x3837)
    {
        byte[] plain = [(byte)vid, (byte)(vid >> 8), (byte)model, (byte)(model >> 8), 0x22, 0x05, 0x05, 0x00, (byte)flags, (byte)level, (byte)charging];
        byte[] r = [0x11, 0xf9, .. plain.Select(b => (byte)(b ^ 0xff))];
        return [.. r, .. Enumerable.Repeat((byte)0xff, 8)];
    }

    private static HidDeviceInfo[] MchoseLayout(ushort vid, ushort pid, string prefix, int vendorInterface, string product) =>
    [
        Info(vid, pid, prefix + "-mouse", 0x0001, 0x0002, 0, product),
        Info(vid, pid, prefix, 0xff01, 0x0001, vendorInterface, product),
        Info(vid, pid, prefix + "-fw", 0xff0b, 0x0104, 2, product),
    ];

    [Fact]
    public void BatteryHubsL7UltraPlusFrameIsTheBuilderOutput()
    {
        // tests/MchoseBatteryHubIdsTests L7UltraPlus, report 12: model 4016, flags 09, 81 %.
        byte[] capture = [0x12, 0xf9, 0xc8, 0xc7, 0xe9, 0xbf, 0xdd, 0xfa, 0xfa, 0xff, 0xf6, 0xae, 0xff, 0xa9];
        var built = Status(0x4016, 0x09, 81); built[0] = 0x12;
        Assert.Equal(capture[..13], built[..13]);
        Assert.Equal((81, 0, 0x4016, 0x09), MchoseProvider.ParseStatus(capture)!.Value);
    }

    [Fact]
    public async Task L7UltraPlusCableReadsTheStatusUnderItsOwnKeyOnAnyInterface()
    {
        var clock = new BhFakeClock(); var cable = new BhScriptHid(clock, [Status(0x4016, 0x09, 90, 1)]);
        var hid = new BhPathTransport(MchoseLayout(0x3837, 0x4016, "cable", 1, "MCHOSE L7 Ultra+"), new Dictionary<string, IHidDevice> { ["cable"] = cable });
        var s = Assert.Single(await new MchoseProvider(hid, clock).PollAsync());
        Assert.Equal(("mchose:3837:4016", "MCHOSE L7 Ultra+", (int?)90, true, true, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Online, s.Kind));
        Assert.Equal(["cable"], hid.Opened);
        Assert.Equal(MchoseProvider.MakeRequest(6, 0x11, 20), Assert.Single(cable.FeaturesSent));
    }

    [Fact]
    public async Task L7UltraPlusCableAndAnA7V2ReceiverKeepTwoIcons()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Status(0x4016, 0x09, 90, 1)]);
        var receiver = new BhScriptHid(clock, [Status(0x4021, 0x09, 41)]);
        var hid = new BhPathTransport([.. MchoseLayout(0x3837, 0x4016, "cable", 1, "MCHOSE L7 Ultra+"), .. MchoseLayout(0x3837, 0x100b, "rx", 2, "MCHOSE A7 V2 Ultra+")],
            new Dictionary<string, IHidDevice> { ["cable"] = cable, ["rx"] = receiver });
        var rows = (await new MchoseProvider(hid, clock).PollAsync()).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal([("mchose:3837", (int?)41, false), ("mchose:3837:4016", (int?)90, true)], rows.Select(r => (r.Key, r.Level, r.Charging)));
    }

    // Old: the 5253 receiver's reply was shown whatever its flags said. New (OpenMouse, L7 Ultra family
    // only): bit 3 clear means the receiver has no mouse linked, so there is no fresh level; a level read
    // before stays greyed (asleep) for the usual 300 s.
    [Fact]
    public async Task L7UltraReceiverWithTheMouseNotLinkedShowsNoFreshLevel()
    {
        var clock = new BhFakeClock();
        var receiver = new BhScriptHid(clock, [Status(0x00b1, 0x09, 77, vid: 0x5253)], [Status(0x00b1, 0x01, 50, vid: 0x5253)]);
        var hid = new BhPathTransport(MchoseLayout(0x5253, 0x1020, "rx", 2, "MCHOSE L7 Ultra"), new Dictionary<string, IHidDevice> { ["rx"] = receiver });
        var provider = new MchoseProvider(hid, clock);
        var linked = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose", (int?)77, true), (linked.Key, linked.Level, linked.Online));
        // the old reader showed 50 % online here
        var unlinked = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose", (int?)77, false), (unlinked.Key, unlinked.Level, unlinked.Online));
        Assert.Contains("    mouse 0x00b1 not linked (flags 0x01): no level", provider.Diagnostics);
        // the reply is final: the receiver's other vendor collection is not asked
        Assert.Equal(["rx", "rx"], hid.Opened);
    }

    [Theory]
    [InlineData(0x4016, 0x5253, 0x1020, 0x09, true)]   // L7 Ultra+ behind its receiver, linked
    [InlineData(0x4016, 0x5253, 0x1020, 0x01, false)]  // ... not linked
    [InlineData(0x00b1, 0x5253, 0x00b1, 0x00, true)]   // the L7 Ultra on its own cable id: no link to ask about
    [InlineData(0x0031, 0x5253, 0x1020, 0x01, true)]   // the M7 Ultra: not the L7 family, flags unused
    [InlineData(0x4021, 0x3837, 0x100b, 0x09, true)]   // A7 V2 Ultra+ (OpenMouse's capture): bit 4 clear, still read
    [InlineData(0x4021, 0x3837, 0x100b, 0x00, true)]
    public async Task OnlyTheL7UltraFamilyOnAReceiverUsesTheLinkBit(int model, int vid, int pid, int flags, bool shown)
    {
        var clock = new BhFakeClock(); var device = new BhScriptHid(clock, [Status(model, flags, 66, vid: vid)]);
        var hid = new BhPathTransport(MchoseLayout((ushort)vid, (ushort)pid, "v", 2, "MCHOSE fixture"), new Dictionary<string, IHidDevice> { ["v"] = device });
        var rows = await new MchoseProvider(hid, clock).PollAsync();
        if (shown) Assert.Equal(66, Assert.Single(rows).Level); else Assert.Empty(rows);
        Assert.Equal(!shown, MchoseProvider.ReportsMouseUnlinked(pid, model, flags));
    }

    // ---- Pulsar Sonix (XS-1) ------------------------------------------------------------------

    [Theory]
    [InlineData(0x3404, "Pulsar X2A V3 (wired)")]
    [InlineData(0x3409, "Pulsar mouse (wired)")]
    [InlineData(0x3410, "Pulsar mouse (wired)")]
    public async Task WiredXs1IdsTakeTheSonixReadOnInterfaceThree(int pid, string name)
    {
        var wrong = PulsarTestWire.Info(0x3710, pid, "wrong", iface: 2); var a = PulsarTestWire.Info(0x3710, pid, iface: 3);
        var steps = new List<HidReplayStep>();
        PulsarTestWire.Poll(steps, [wrong, a], (vid, sonix) => { if (sonix) PulsarTestWire.SonixQuery(steps, a, 64); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync());
        // a wired id is the mouse on its cable: no 08 83 01 question, shown charging (as 3402 / 3406)
        Assert.Equal(($"pulsar:3710{pid:x4}", name, (int?)64, true, true), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown));
        t.Complete();
    }

    // ---- Ninjutso -----------------------------------------------------------------------------

    private sealed class UnknownCaps : IGenericHidReportCaps { public HidReportLengths? Get(byte[] path) => null; }

    private static byte[] SoraStatus(int level, int charging, int online) { var r = new byte[32]; r[0] = 5; r[1] = 0x15; r[9] = (byte)level; r[10] = (byte)charging; r[12] = (byte)online; return r; }

    private static byte[] SoraRequest() { var r = new byte[32]; r[0] = 5; r[1] = 0x15; r[4] = 1; return r; }

    [Theory]
    [InlineData(0xae8c, false, "ninjutso:sora_v2:ae8c", 70, false, "2.4 GHz receiver")]
    [InlineData(0xae8a, false, "ninjutso:sora_v2:ae8a", 70, false, "2.4 GHz receiver")]
    [InlineData(0xae12, true, "ninjutso:sora_v2:ae12", 70, true, "USB cable")]
    [InlineData(0xae16, true, "ninjutso:sora_v2:ae16", 70, true, "USB cable")]
    public async Task MoreSoraV2IdsTakeTheStatusReadUnderTheirOwnKeys(int pid, bool cable, string key, int level, bool charging, string via)
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [SoraStatus(level, charging ? 1 : 0, cable ? 0 : 1)]);
        HidDeviceInfo[] infos = [Info(0x1915, (ushort)pid, "kbd", 0x0001, 0x0006, 0, "Ninjutso Sora V2"), Info(0x1915, (ushort)pid, "v", 0xffa0, 0x0001, 2, "Ninjutso Sora V2")];
        var hid = new BhPathTransport(infos, new Dictionary<string, IHidDevice> { ["v"] = dev });
        var s = Assert.Single(await new GenericHidProtocolProvider("ninjutso_sprime", hid, clock, new UnknownCaps()).PollAsync());
        Assert.Equal((key, "Ninjutso Sora V2", (int?)level, charging, true, via), (s.Key, s.Name, s.Level, s.Charging, s.Online, s.Via));
        Assert.Equal(["v"], hid.Opened);
        Assert.Equal(SoraRequest(), dev.FeaturesSent[0]);
    }

    [Fact]
    public async Task ASoraV2CableNextToTheReceiverKeepsItsOwnIcon()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SoraStatus(60, 0, 1)]); var cable = new BhScriptHid(clock, [SoraStatus(61, 1, 0)]);
        HidDeviceInfo[] infos = [Info(0x1915, 0xae1c, "rx", 0xffa0, 0x0001, 2, "Ninjutso Sora V2"), Info(0x1915, 0xae14, "cable", 0xffa0, 0x0001, 2, "Ninjutso Sora V2")];
        var hid = new BhPathTransport(infos, new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var rows = (await new GenericHidProtocolProvider("ninjutso_sprime", hid, clock, new UnknownCaps()).PollAsync()).OrderBy(r => r.Key, StringComparer.Ordinal).ToArray();
        Assert.Equal([("ninjutso:sora_v2", (int?)60, false), ("ninjutso:sora_v2:ae14", (int?)61, true)], rows.Select(r => (r.Key, r.Level, r.Charging)));
    }

    private static byte[] TenReply(byte command, byte value) { var r = new byte[16]; r[0] = 6; r[1] = command; r[8] = value; return r; }

    private static byte[] TenRequest(byte command) { var r = new byte[16]; r[0] = 6; r[1] = command; r[4] = 1; return r; }

    [Fact]
    public async Task NinjutsoTenEa01ReadsTheTenSequenceUnderItsOwnKey()
    {
        var clock = new BhFakeClock(); var dev = new BhScriptHid(clock, [TenReply(0x13, 1)], [TenReply(0x12, 83)], [TenReply(0x11, 1)]);
        HidDeviceInfo[] infos = [Info(0x093a, 0xea01, "kbd", 0x0001, 0x0006, 0, "Ninjutso Ten"), Info(0x093a, 0xea01, "v", 0xff01, 0x0001, 1, "Ninjutso Ten")];
        var hid = new BhPathTransport(infos, new Dictionary<string, IHidDevice> { ["v"] = dev });
        var s = Assert.Single(await new GenericHidProtocolProvider("ninjutso_ten", hid, clock, new UnknownCaps()).PollAsync());
        Assert.Equal(("ninjutso:ten:ea01", "Ninjutso Ten / Ten Air", (int?)83, true, true, "USB cable", "ninjutso_sprime"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Via, s.Source));
        Assert.Equal([TenRequest(0x13), TenRequest(0x12), TenRequest(0x11)], dev.FeaturesSent);
        Assert.Equal(["v"], hid.Opened);
    }
}
