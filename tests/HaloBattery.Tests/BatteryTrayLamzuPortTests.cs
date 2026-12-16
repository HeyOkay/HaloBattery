using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.AuroraMouseWire;

namespace HaloBattery.Tests;

// LAMZU 37B0 ids from qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT; facts
// only, untested there), read by LamzuDongleV2Provider with the Aurora 0x83 exchange on the
// interface-2 ffff:0000 collection, each under its own icon.
public sealed class BatteryTrayLamzuPortTests
{
    // The Aurora layout LAMZU's receivers and cables share: a mouse collection, ffff:0001 on
    // interface 1 and the ffff:0000 battery collection on interface 2.
    private static HidDeviceInfo[] Device(int pid, string tag, string product = "LAMZU") =>
    [
        Info(0x37b0, pid, tag + "-if0", 0x0001, 0x02, 0, product),
        Info(0x37b0, pid, tag + "-if1", 0xffff, 0x01, 1, product),
        Info(0x37b0, pid, tag + "-if2", 0xffff, 0x00, 2, product),
    ];
    private static (string Key, string Name, int Level, bool Charging, bool Online, bool Asleep) Row(DeviceStatus r) =>
        (r.Key, r.Name, r.Level ?? -1, r.Charging, r.Online, r.Asleep);
    private static byte[] PairedRequest() { var r = new byte[65]; r[3] = 1; r[4] = 6; r[6] = 0x8b; r[7] = 2; return r; }
    /// <summary>A done 8B answer as GET_FEATURE returns it: report id, a1 00 01 06 00 8b 02 01, vid, pid.</summary>
    private static byte[] PairedReply(int vid, int pid, byte status = 0xa1, byte length = 6)
    { var r = new byte[65]; new byte[] { 0, status, 0, 1, length, 0, 0x8b, 2, 1, (byte)(vid >> 8), (byte)vid, (byte)(pid >> 8), (byte)pid }.CopyTo(r, 0); return r; }
    private static void PairedQuery(List<HidReplayStep> s, HidDeviceInfo d, byte[]? reply)
    {
        s.Add(Open(d)); s.Add(Send(PairedRequest()));
        if (reply is null) for (int i = 0; i < 5; i++) s.Add(Feature()); else s.Add(Feature(reply));
        s.Add(Close());
    }

    [Theory]
    [InlineData(0x003b, "LAMZU Maya X (receiver)")]
    [InlineData(0x003a, "LAMZU Maya X (wired)")]
    [InlineData(0x001f, "LAMZU Maya X V2 (wired)")]
    [InlineData(0x001e, "LAMZU Tachi Lite (receiver)")]
    [InlineData(0x001c, "LAMZU Tachi Lite (wired)")]
    [InlineData(0x000f, "LAMZU Inca (receiver)")]
    [InlineData(0x0010, "LAMZU Inca (receiver)")]
    [InlineData(0x0009, "LAMZU Inca (wired)")]
    [InlineData(0x0013, "LAMZU Maya (receiver)")]
    [InlineData(0x0015, "LAMZU Maya (receiver)")]
    [InlineData(0x0011, "LAMZU Maya (wired)")]
    [InlineData(0x003c, "LAMZU Maya (wired)")]
    [InlineData(0x002c, "LAMZU Maya M (wired)")]
    [InlineData(0x000d, "LAMZU Paro (receiver)")]
    [InlineData(0x000e, "LAMZU Paro (receiver)")]
    [InlineData(0x0007, "LAMZU Paro (wired)")]
    [InlineData(0x0019, "LAMZU Thorn (receiver)")]
    [InlineData(0x001b, "LAMZU Thorn (receiver)")]
    [InlineData(0x0017, "LAMZU Thorn (wired)")]
    [InlineData(0x0023, "LAMZU Thorn V2 (receiver)")]
    [InlineData(0x0032, "LAMZU Thorn V2 (receiver)")]
    [InlineData(0x0021, "LAMZU Thorn V2 (wired)")]
    [InlineData(0x0030, "LAMZU Thorn V2 (wired)")]
    [InlineData(0x0040, "LAMZU Thorn V2 (wired)")]
    [InlineData(0x0027, "LAMZU Atlantis OG Champion (receiver)")]
    [InlineData(0x0025, "LAMZU Atlantis OG Champion (wired)")]
    [InlineData(0x002b, "LAMZU Atlantis Mini (receiver)")]
    [InlineData(0x002a, "LAMZU Atlantis Mini (receiver)")]
    [InlineData(0x0028, "LAMZU Atlantis Mini (wired)")]
    [InlineData(0x0042, "LAMZU Orcus (wired)")]
    [InlineData(0x0054, "LAMZU Mini (receiver)")]
    [InlineData(0x0046, "LAMZU Mini (wired)")]
    [InlineData(0x002e, "LAMZU mouse (receiver)")]
    [InlineData(0x0036, "LAMZU mouse (receiver)")]
    public async Task AuroraIdIsReadOnItsInterfaceTwoCollectionUnderItsOwnIcon(int pid, string name)
    {
        var d = Device(pid, "x"); var s = new List<HidReplayStep> { Enum(0x37b0, d) }; MayaQuery(s, d[2], AuroraReply(64, 1));
        var t = new AuroraMouseTransport(s); var r = Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync()); t.Complete();
        Assert.Equal(($"lamzu:37b0{pid:x4}", name, 64, true, true, false), Row(r)); Assert.Equal("mouse", r.Kind);
    }

    [Fact]
    public async Task ParoReceiverAndCableAreBothAskedAndKeepTheirOwnIcons()
    {
        // No handoff was ever observed for these ids: the cable never takes the receiver's icon.
        var rx = Device(0x000d, "rx", "LAMZU PARO 8K Receiver"); var cable = Device(0x0007, "c", "LAMZU PARO");
        var s = new List<HidReplayStep> { Enum(0x37b0, [.. rx, .. cable]) }; MayaQuery(s, cable[2], AuroraReply(66, 1)); MayaQuery(s, rx[2], AuroraReply(65));
        var t = new AuroraMouseTransport(s); var rows = (await new LamzuDongleV2Provider(t, t.Clock).PollAsync()).Select(Row).ToArray(); t.Complete();
        Assert.Equal([("lamzu:37b00007", "LAMZU Paro (wired)", 66, true, true, false), ("lamzu:37b0000d", "LAMZU Paro (receiver)", 65, false, true, false)], rows);
    }

    [Fact]
    public async Task SharedReceiverIsNamedAfterTheMouseItSaysItHolds()
    {
        // OpenMouse's capture as BatteryTray quotes it: an Aurora receiver holding a Paro answers
        // a1 00 01 06 00 8b 02 01 37 b0 00 07. A missed 8B answer keeps the name, and so does the
        // asleep hold; the key stays the receiver's.
        var rx = Device(0x0001, "rx", "LAMZU 8K Receiver"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) };
        MayaQuery(s, rx[2], AuroraReply(77)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0007));
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], AuroraReply(76)); PairedQuery(s, rx[2], null);
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal(("lamzu:37b00001", "LAMZU Paro", 77, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Contains(p.Diagnostics, line => line == "    holds 37b0:0007: LAMZU Paro");
        Assert.Equal(("lamzu:37b00001", "LAMZU Paro", 76, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00001", "LAMZU Paro", 76, false, false, true), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task APairedIdNoTableKnowsKeepsTheNeutralName()
    {
        var rx = Device(0x0003, "rx", "LAMZU 1K Receiver"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) };
        MayaQuery(s, rx[2], AuroraReply(50)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0034));
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal(("lamzu:37b00003", "LAMZU mouse (1K receiver)", 50, false, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
        Assert.Contains(p.Diagnostics, line => line == "    holds 37b0:0034, not in the model table: neutral name");
    }

    [Fact]
    public async Task ARePairToAnUnlistedMouseOnTheSamePathTakesTheNeutralNameBack()
    {
        // #830 review: known -> unknown on the same receiver path. The receiver first holds a Paro
        // (37B0:0007), then answers 8B with a valid id no table knows (37B0:0034). The new mouse's
        // level must not carry the Paro's name, live or in the asleep hold that follows.
        var rx = Device(0x0001, "rx", "LAMZU 8K Receiver"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) };
        MayaQuery(s, rx[2], AuroraReply(77)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0007));
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], AuroraReply(40)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0034));
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], AuroraReply(39)); PairedQuery(s, rx[2], null);
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], null);
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal(("lamzu:37b00001", "LAMZU Paro", 77, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00001", "LAMZU mouse (8K receiver)", 40, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Contains(p.Diagnostics, line => line == "    holds 37b0:0034, not in the model table: neutral name");
        // A missed 8B answer after that keeps the neutral name; it does not bring the Paro back.
        Assert.Equal(("lamzu:37b00001", "LAMZU mouse (8K receiver)", 39, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00001", "LAMZU mouse (8K receiver)", 39, false, false, true), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task ARePairToAnotherListedMouseOnTheSamePathTakesItsName()
    {
        // The intended path still works: a Paro, then a Thorn (37B0:0017) on the same 1K receiver.
        var rx = Device(0x0003, "rx", "LAMZU 1K Receiver"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) };
        MayaQuery(s, rx[2], AuroraReply(77)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0007));
        s.Add(Enum(0x37b0, rx)); MayaQuery(s, rx[2], AuroraReply(60)); PairedQuery(s, rx[2], PairedReply(0x37b0, 0x0017));
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal(("lamzu:37b00003", "LAMZU Paro", 77, false, true, false), Row(Assert.Single(await p.PollAsync())));
        Assert.Equal(("lamzu:37b00003", "LAMZU Thorn", 60, false, true, false), Row(Assert.Single(await p.PollAsync()))); t.Complete();
    }

    [Fact]
    public async Task TheMayaXOn373ENamesTheReceiverToo()
    {
        var rx = Device(0x0003, "rx"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) };
        MayaQuery(s, rx[2], AuroraReply(50)); PairedQuery(s, rx[2], PairedReply(0x373e, 0x0016));
        var t = new AuroraMouseTransport(s);
        Assert.Equal("LAMZU Maya X V2", Assert.Single(await new LamzuDongleV2Provider(t, t.Clock).PollAsync()).Name); t.Complete();
    }

    [Fact]
    public async Task SilentSharedReceiverIsNotAskedWhichMouseItHolds()
    {
        // 8B is asked only after the level answered; a receiver whose mouse is off gets the 83 request alone.
        var rx = Device(0x0001, "rx"); var s = new List<HidReplayStep> { Enum(0x37b0, rx) }; MayaQuery(s, rx[2], null);
        var t = new AuroraMouseTransport(s); Assert.Empty(await new LamzuDongleV2Provider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Fact]
    public async Task OtherSharedReceiversAndTheOrbitalDongleAreNeverAskedTheirMouse()
    {
        // The strict script holds no 8B exchange: 002E / 0036 (no tool asks them) and 0048.
        var a = Device(0x002e, "a"); var b = Device(0x0036, "b"); var o = Device(0x0048, "o", "LAMZU Orbital 8K Dongle");
        var s = new List<HidReplayStep> { Enum(0x37b0, [.. a, .. b, .. o]) }; MayaQuery(s, a[2], AuroraReply(10)); MayaQuery(s, b[2], AuroraReply(20)); MayaQuery(s, o[2], AuroraReply(30));
        var t = new AuroraMouseTransport(s); var rows = (await new LamzuDongleV2Provider(t, t.Clock).PollAsync()).Select(r => (r.Key, r.Name, r.Level)).ToArray(); t.Complete();
        Assert.Equal([("lamzu:37b0002e", "LAMZU mouse (receiver)", (int?)10), ("lamzu:37b00036", "LAMZU mouse (receiver)", (int?)20), ("lamzu:37b00048", "LAMZU Orbital 8K Dongle", (int?)30)], rows);
    }

    [Fact]
    public async Task AnotherReceiverDoesNotStandInForTheOrbitalDongle()
    {
        // Poll 1: the Orbital dongle answers next to a silent Paro receiver. Poll 2: the dongle goes
        // silent as the LM20 cable appears, while the Paro receiver now answers. Poll 3: the same.
        // Only the dongle's own answers count for the handoff, so the cable takes the Orbital icon
        // and keeps it while the Paro receiver (which keeps its own icon) answers next to it.
        var o = Device(0x0048, "o", "LAMZU Orbital 8K Dongle"); var paro = Device(0x000d, "p"); var c = Device(0x0044, "c", "LAMZU Maya X V2");
        var s = new List<HidReplayStep> { Enum(0x37b0, [.. o, .. paro]) }; MayaQuery(s, paro[2], null); MayaQuery(s, o[2], AuroraReply(70));
        for (int i = 0; i < 2; i++) { s.Add(Enum(0x37b0, [.. o, .. paro, .. c])); MayaQuery(s, c[2], AuroraReply(71, 1)); MayaQuery(s, paro[2], AuroraReply(40)); MayaQuery(s, o[2], null); }
        var t = new AuroraMouseTransport(s); var p = new LamzuDongleV2Provider(t, t.Clock);
        Assert.Equal([("lamzu:37b00048", "LAMZU Orbital 8K Dongle", 70, false, true, false)], (await p.PollAsync()).Select(Row).ToArray());
        for (int i = 0; i < 2; i++)
            Assert.Equal([("lamzu:37b00048", "LAMZU Maya X V2 (wired)", 71, true, true, false), ("lamzu:37b0000d", "LAMZU Paro (receiver)", 40, false, true, false)],
                (await p.PollAsync()).Select(Row).ToArray());
        t.Complete();
    }

    [Fact]
    public void PairedRequestAndAnswersMatchTheSourcesBytes()
    {
        Assert.Equal(Convert.FromHexString("000000010600" + "8B02"), LamzuDongleV2Provider.MakePairedRequest()[..8]);
        Assert.Equal(65, LamzuDongleV2Provider.MakePairedRequest().Length); Assert.All(LamzuDongleV2Provider.MakePairedRequest()[8..], b => Assert.Equal(0, b));
        var capture = Convert.FromHexString("A100010600" + "8B020137B00007");
        Assert.Equal(((ushort)0x37b0, (ushort)0x0007), LamzuDongleV2Provider.ParsePaired(capture));
        Assert.Equal(((ushort)0x37b0, (ushort)0x0007), LamzuDongleV2Provider.ParsePaired(PairedReply(0x37b0, 0x0007)));
        foreach (byte status in new byte[] { 0xa0, 0xa2, 0xa4 }) Assert.Null(LamzuDongleV2Provider.ParsePaired(PairedReply(0x37b0, 7, status)));
        Assert.Null(LamzuDongleV2Provider.ParsePaired(PairedReply(0x37b0, 7, length: 4)));
        Assert.Null(LamzuDongleV2Provider.ParsePaired(PairedRequest()));
        Assert.Null(LamzuDongleV2Provider.ParsePaired(AuroraReply(77)));
        Assert.Null(LamzuDongleV2Provider.ParsePaired(capture.AsSpan(0, 11)));
        var otherPage = PairedReply(0x37b0, 7); otherPage[5] = 1; Assert.Null(LamzuDongleV2Provider.ParsePaired(otherPage));
    }
}
