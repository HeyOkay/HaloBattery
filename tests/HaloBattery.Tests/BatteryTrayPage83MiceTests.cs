using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

/// <summary>373E page-command mice from qu1ncky/BatteryTray src/providers/devices/compx_page.rs
/// @0d0cb99 (MIT), added as groups of the attackshark_r5 definition. Request and reply bytes below
/// are literal facts from that source, never built from the JSON under test.</summary>
public sealed class BatteryTrayPage83MiceTests
{
    private const ushort Vid = 0x373e;

    private static HidDeviceInfo Entry(ushort pid, string path, ushort page = 0xffff, ushort usage = 0, int iface = 2) =>
        BhPortTransport.Info(Vid, pid, path, page, usage, iface);

    // Feature report 0 as Windows returns it: report id, status A1, 00, target, length 2, page 00, command 83, charge, level.
    private static byte[] Reply(byte level, byte charge = 0, byte status = 0xa1, byte target = 2, byte command = 0x83)
    { var r = new byte[65]; new byte[] { 0, status, 0, target, 2, 0, command, charge, level }.CopyTo(r, 0); return r; }

    private static byte[] Request(byte target)
    { var r = new byte[65]; new byte[] { 0, 0, 0, target, 2, 0, 0x83 }.CopyTo(r, 0); return r; }

    [Theory]
    [InlineData(0x0046, "attackshark:0046", "Attack Shark R5 Ultra", true, 2)]
    [InlineData(0x0022, "attackshark:0022", "Attack Shark R6", false, 2)]
    [InlineData(0x0021, "attackshark:0021", "Attack Shark R6", true, 2)]
    [InlineData(0x003b, "attackshark:003b", "Attack Shark R8", false, 2)]
    [InlineData(0x003a, "attackshark:003a", "Attack Shark R8", true, 2)]
    [InlineData(0x006b, "crdrako:006b", "CRDRAKO KO-ONE", false, 2)]
    [InlineData(0x006a, "crdrako:006a", "CRDRAKO KO-ONE", true, 0)]
    [InlineData(0x0033, "lunafury:0033", "LunaFury LUNA33", false, 2)]
    [InlineData(0x0032, "lunafury:0032", "LunaFury LUNA33", true, 0)]
    [InlineData(0x0084, "lunafury:0084", "LunaFury TYPE33", false, 2)]
    [InlineData(0x0054, "lunafury:0054", "LunaFury TYPE33", true, 0)]
    public async Task EachIdIsAskedWithItsOwnTargetAndShownUnderItsOwnKey(int pid, string key, string name, bool cable, byte target)
    {
        var hid = new BhPortTransport(Entry((ushort)pid, "mouse", page: 0x0001, usage: 2, iface: 0), Entry((ushort)pid, "cfg"));
        var device = hid.Device("cfg", featureReplies: [Reply(64, cable ? (byte)1 : (byte)0, target: target)]);
        var status = Assert.Single(await new GenericHidProtocolProvider("attackshark_r5", hid, hid.Clock).PollAsync());
        Assert.Equal((key, name, (int?)64, cable, true, "mouse", cable ? "USB cable" : "2.4 GHz receiver"),
            (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind, status.Via));
        Assert.Equal(["cfg"], hid.Opened);
        Assert.Equal(Request(target), Assert.Single(device.Features));
        Assert.Equal([((byte)0, 65)], device.FeatureGets);
        Assert.Equal([Vid], hid.Enumerated);
    }

    [Fact]
    public async Task ReceiverAndCableOfOneModelAreTwoIconsAndTheReceiverIsStillAsked()
    {
        var hid = new BhPortTransport(Entry(0x0022, "receiver"), Entry(0x0021, "cable"));
        var receiver = hid.Device("receiver", featureReplies: [Reply(70)]);
        var cable = hid.Device("cable", featureReplies: [Reply(71, 1)]);
        var statuses = await new GenericHidProtocolProvider("attackshark_r5", hid, hid.Clock).PollAsync();
        Assert.Equal(new[] { ("attackshark:0022", 70, false), ("attackshark:0021", 71, true) },
            statuses.Select(s => (s.Key, s.Level ?? -1, s.Charging)).ToArray());
        Assert.Single(receiver.Features); Assert.Single(cable.Features);
    }

    [Fact]
    public async Task ReceiverAnsweringZeroOrNoMouseShowsNothing()
    {
        // A receiver whose mouse is off answers a level of 0 or status A4 (BatteryTray compx_page.rs).
        foreach (var reply in new[] { Reply(0), Reply(55, status: 0xa4), Reply(55, status: 0xa0) })
        {
            var hid = new BhPortTransport(Entry(0x006b, "receiver"));
            hid.Device("receiver", featureReplies: [reply, reply]);
            Assert.Empty(await new GenericHidProtocolProvider("attackshark_r5", hid, hid.Clock).PollAsync());
        }
    }

    [Fact]
    public async Task OnlyTheSixtyFiveByteVendorCollectionIsOpened()
    {
        var hid = new BhPortTransport(Entry(0x003b, "mouse", page: 0x0001, usage: 2, iface: 0), Entry(0x003b, "vendor", page: 0xffa0, usage: 1),
            Entry(0x1234, "other"));
        Assert.Empty(await new GenericHidProtocolProvider("attackshark_r5", hid, hid.Clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public void ParserReadsBothFramingsAndRefusesOtherAnswers()
    {
        var provider = new GenericHidProtocolProvider("attackshark_r5", new BhPortTransport());
        var full = provider.Parse("page83", Reply(100, 2));
        Assert.Equal((100, true), (full?.Level, full?.Charging));
        var unnumbered = provider.Parse("page83", Reply(42, 1)[1..]);
        Assert.Equal((42, true), (unnumbered?.Level, unnumbered?.Charging));
        Assert.Null(provider.Parse("page83", Reply(101)));
        Assert.Null(provider.Parse("page83", Reply(50, 3)));
        Assert.Null(provider.Parse("page83", Reply(50, command: 0x84)));
        Assert.Null(provider.Parse("page83", Reply(50, status: 0xa2)));
        var wrongPage = Reply(50); wrongPage[5] = 1; Assert.Null(provider.Parse("page83", wrongPage));
        var wrongLength = Reply(50); wrongLength[4] = 6; Assert.Null(provider.Parse("page83", wrongLength));
    }

    [Fact]
    public void TheR5UltraReceiverGroupAndItsRequestAreUnchanged()
    {
        var definition = GenericHidDefinitions.Get("attackshark_r5");
        Assert.Equal("attackshark:0047", definition.Groups[0].Key);
        Assert.Equal(71, Assert.Single(definition.Groups[0].Bindings).Pid);
        Assert.Equal("status", definition.Groups[0].Bindings[0].Exchange);
        Assert.Equal([14142], definition.VendorIds);
        var provider = new GenericHidProtocolProvider("attackshark_r5", new BhPortTransport());
        Assert.Equal(Request(2), provider.BuildRequest("status"));
        Assert.Equal(Request(2), provider.BuildRequest("page83"));
        Assert.Equal(Request(0), provider.BuildRequest("page83Self"));
    }
}
