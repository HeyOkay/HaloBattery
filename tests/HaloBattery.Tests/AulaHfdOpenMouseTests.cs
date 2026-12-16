using HaloBattery.Core.Providers.Generic;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// AULA SONiX HFD keyboards (Definitions/aula.json) with the facts from OpenMouse-Project/keyboard-protocol
// @53c81135 (AGPL-3.0, facts only): src/aula/index.ts decodeAulaHfdDeviceInfo (block byte 18 = charging),
// src/aula/transport.ts (8-byte 55 <cmd> header, 64-byte USB reports) and docs/aula-hfd-support.md
// (MINI60HE MAX receiver 0C45:FEFC and cable 0C45:80A1, both tested on hardware there).
public sealed class AulaHfdOpenMouseTests
{
    private static GenericHidProtocolProvider Provider(BhPortTransport t) => new("aula", t, t.Clock);

    // Receiver reply with the report-id byte, as hidapi returns it: level at 26, charging at 27.
    private static byte[] ReceiverReply(int level, int charge)
    { var r = new byte[33]; r[1] = 0x55; r[2] = 0x10; r[3] = 0x18; r[26] = (byte)level; r[27] = (byte)charge; return r; }

    // Cable reply without a report-id byte: 55 10 38 00 00 00 01 00, block from byte 8.
    private static byte[] CableReply(int level, int charge)
    { var r = new byte[64]; r[0] = 0x55; r[1] = 0x10; r[2] = 0x38; r[6] = 0x01; r[25] = (byte)level; r[26] = (byte)charge; return r; }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    [InlineData(2, true)]
    [InlineData(0x80, true)]
    public async Task ReceiverReadsTheChargingFlagAfterTheLevel(int charge, bool charging)
    {
        var t = new BhPortTransport(Info(0x0c45, 0xfefc, "rx", 0xff80, 0x0001, 2, "MINI60HE MAX Dongle"));
        var dev = t.Device("rx", [ReceiverReply(64, charge)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("aula:fefc", "MINI60HE MAX Dongle", 64, charging, true), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown));
        var request = Assert.Single(dev.Writes);
        Assert.Equal(new byte[] { 0x00, 0xaa, 0x10, 0x00 }, request[..4]);
        Assert.Equal(33, request.Length);
    }

    [Fact]
    public void BothReplyLayoutsCarryTheFlagAndShortFramesStillGiveTheLevel()
    {
        var parser = GenericHidDefinitions.Get("aula").Parsers.Single(p => p.Id == "reply");
        Assert.Equal((70, true), Pair(HidReplyDecoder.Parse(parser, ReceiverReply(70, 1))));
        Assert.Equal((70, true), Pair(HidReplyDecoder.Parse(parser, ReceiverReply(70, 1)[1..])));
        Assert.Equal((70, false), Pair(HidReplyDecoder.Parse(parser, ReceiverReply(70, 0)[1..])));
        // A frame that ends at the level byte has no flag to read: level only, as before.
        Assert.Equal((70, false), Pair(HidReplyDecoder.Parse(parser, ReceiverReply(70, 1)[1..27])));
        Assert.Equal((70, false), Pair(HidReplyDecoder.Parse(parser, ReceiverReply(70, 1)[..27])));
        Assert.Null(HidReplyDecoder.Parse(parser, ReceiverReply(0, 1)));
        Assert.Null(HidReplyDecoder.Parse(parser, ReceiverReply(101, 1)[1..]));
    }

    private static (int?, bool)? Pair(ParsedHidStatus? s) => s is null ? null : (s.Level, s.Charging);

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, true)]
    public async Task Mini60HeMaxCableIsReadOnItsOwnCollectionUnderItsOwnKey(int charge, bool charging)
    {
        var t = new BhPortTransport(
            Info(0x0c45, 0x80a1, "kbd", 0x0001, 0x0006, 0, "AULA MINI60HE MAX"),
            Info(0x0c45, 0x80a1, "cfg", 0xff68, 0x0061, 1, "AULA MINI60HE MAX"),
            Info(0x0c45, 0x80a1, "other", 0xff80, 0x0001, 2, "AULA MINI60HE MAX"));
        var dev = t.Device("cfg", [CableReply(88, charge)]);
        var s = Assert.Single(await Provider(t).PollAsync());
        Assert.Equal(("aula:80a1", "AULA MINI60HE MAX", 88, charging, "USB cable", "keyboard"), (s.Key, s.Name, s.Level, s.Charging, s.Via, s.Kind));
        Assert.Equal(["cfg"], t.Opened);
        var request = Assert.Single(dev.Writes);
        Assert.Equal(65, request.Length);
        Assert.Equal(new byte[] { 0x00, 0xaa, 0x10, 0x38, 0x00, 0x00, 0x00, 0x01, 0x00 }, request[..9]);
        Assert.All(request[9..], b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task ReceiverAndCableAreBothAskedAndKeepSeparateIcons()
    {
        var t = new BhPortTransport(
            Info(0x0c45, 0xfefc, "rx", 0xff80, 0x0001, 2, "MINI60HE MAX Dongle"),
            Info(0x0c45, 0x80a1, "cfg", 0xff68, 0x0061, 1, "AULA MINI60HE MAX"));
        t.Device("rx", [ReceiverReply(50, 0)]);
        t.Device("cfg", [CableReply(51, 1)]);
        var found = await Provider(t).PollAsync();
        Assert.Equal(new[] { ("aula:fefc", 50, false), ("aula:80a1", 51, true) }, found.Select(s => (s.Key, s.Level ?? -1, s.Charging)));
        Assert.Equal(["rx", "cfg"], t.Opened);
    }

    [Fact]
    public async Task CableIdOnAnotherCollectionOrAnotherSonixIdIsNotOpened()
    {
        var t = new BhPortTransport(
            Info(0x0c45, 0x80a1, "a", 0xff68, 0x0001, 1),
            Info(0x0c45, 0x80a1, "b", 0xff80, 0x0001, 2),
            Info(0x0c45, 0x80a2, "c", 0xff68, 0x0061, 1));
        Assert.Empty(await Provider(t).PollAsync());
        Assert.Empty(t.Opened);
    }
}
