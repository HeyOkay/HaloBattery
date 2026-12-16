using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// CHERRY MX-LP 2.1 Compact Wireless on the CHERRY reader: BatteryHub 1.1.4 src/drivers/cherry.cpp
// (1f964ae1). The receiver frames are BatteryHub's hardware capture from tests/cherry_driver_test.cpp:
// an acknowledgement (type AA) first, then the 33 % status (type 1A, byte 8 = 0x21); the cable sets
// byte 9 while USB powered. Both dongle and cable expose a second FF1C:0092 collection with 9-byte
// reports that must not be opened.
public sealed class CherryMxLpTests
{
    private static readonly byte[] Ack = Pad(Bytes(0x04, 0xaa, 0x00, 0xaa, 0x03, 0x00, 0x00, 0x55), 64);
    private static byte[] Status(int usb = 0) => Pad(Bytes(0x04, 0x72, 0x00, 0x1a, 0x03, 0x00, 0x00, 0x55, 0x21, usb), 64);
    private static byte[] Mx30sReply(int level, int usb = 0) { var r = CherryProvider.BuildQuery(); r[8] = (byte)level; r[9] = (byte)usb; return r; }

    private sealed class Caps : HaloBattery.Core.Providers.Generic.IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => System.Text.Encoding.ASCII.GetString(path).EndsWith("-short") ? new(9, 9, 0) : new(64, 64, 0);
    }

    private static HidDeviceInfo[] Layout(ushort pid, string name) =>
    [
        Info(0x046a, pid, name + "-kbd", 0x0001, 0x0006, 0),
        Info(0x046a, pid, name + "-short", 0xff1c, 0x0092, 2),
        Info(0x046a, pid, name, 0xff1c, 0x0092, 2),
    ];

    [Fact]
    public async Task ReceiverReadsTheCapturedStatusNextToAnMx30s()
    {
        var clock = new BhFakeClock();
        var receiver = new BhScriptHid(clock, [Ack, Status()]); var mx30s = new BhScriptHid(clock, [Mx30sReply(90, 1)]);
        var hid = new BhPathTransport([.. Layout(0x01b7, "lp"), .. Layout(0x00e3, "mx")],
            new Dictionary<string, IHidDevice> { ["lp"] = receiver, ["mx"] = mx30s });
        var got = await new CherryProvider(hid, clock, new Caps()).PollAsync();
        Assert.Equal(2, got.Count);
        Assert.Equal(("cherry:mx30s", 90, "USB cable"), (got[0].Key, got[0].Level, got[0].Via));
        Assert.Equal(("cherry:mxlp21", "CHERRY MX-LP 2.1 Compact Wireless", 33, false, "2.4 GHz receiver", "keyboard"),
            (got[1].Key, got[1].Name, got[1].Level, got[1].Charging, got[1].Via, got[1].Kind));
        Assert.Equal(["mx", "lp"], hid.Opened);
        Assert.Equal([CherryProvider.BuildQuery()], receiver.Sent);
    }

    [Fact]
    public async Task CableWinsAndReportsUsbPower()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Status(usb: 1)]); var receiver = new BhScriptHid(clock, [Status()]);
        var hid = new BhPathTransport([.. Layout(0x01b7, "rx"), .. Layout(0x01b2, "cable")],
            new Dictionary<string, IHidDevice> { ["rx"] = receiver, ["cable"] = cable });
        var s = Assert.Single(await new CherryProvider(hid, clock, new Caps()).PollAsync());
        Assert.Equal(("cherry:mxlp21", 33, true, "USB cable"), (s.Key, s.Level, s.Charging, s.Via));
        Assert.Equal(["cable"], hid.Opened);
        Assert.Empty(receiver.Sent);
    }

    [Fact]
    public async Task SilentKeyboardKeepsItsLevelAsleepForThirtyMinutesThenDrops()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x01b7, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock, [Ack, Status()]) });
        var provider = new CherryProvider(hid, clock, new Caps());
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((33, false, true, false), (kept.Level, kept.Online, kept.Asleep, kept.ChargingKnown));
        clock.UnixSeconds += CherryProvider.MxLpAsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    // Dongle A reports 33 %, then is replaced between polls by dongle B at another HID path whose
    // keyboard stays silent: B must not show A's level as asleep.
    [Fact]
    public async Task DongleReplacedBySilentOneAtAnotherPathDoesNotShowTheOldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x01b7, "rx-a"), new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock, [Ack, Status()]) });
        var provider = new CherryProvider(hid, clock, new Caps());
        Assert.Equal(33, Assert.Single(await provider.PollAsync()).Level);
        var b = new BhScriptHid(clock);
        hid.Infos = Layout(0x01b7, "rx-b"); hid.Devices = new Dictionary<string, IHidDevice> { ["rx-b"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.NotEmpty(b.Sent);   // B was asked and stayed silent
    }

    [Fact]
    public async Task SameDongleAtTheSamePathKeepsItsGreyedLevelWhileSilent()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x01b7, "rx-a"), new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock, [Ack, Status()]) });
        var provider = new CherryProvider(hid, clock, new Caps());
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        for (int i = 0; i < 2; i++)
        {
            hid.Devices = new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock) };
            var kept = Assert.Single(await provider.PollAsync());
            Assert.Equal((33, false, true), (kept.Level, kept.Online, kept.Asleep));
        }
    }

    [Fact]
    public async Task SilentKeyboardWithoutAReadingAndOtherCherryIdsShowNothing()
    {
        var clock = new BhFakeClock();
        // 01E5 is a CHERRY id no row claims (the PIXIU 75, 01E4, used here before, is read since the BatteryTray port)
        var hid = new BhPathTransport([.. Layout(0x01b7, "rx"), .. Layout(0x01e5, "other")],
            new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock), ["other"] = new BhScriptHid(clock, [Status()]) });
        Assert.Empty(await new CherryProvider(hid, clock, new Caps()).PollAsync());
        Assert.Equal(["rx"], hid.Opened);
    }
}
