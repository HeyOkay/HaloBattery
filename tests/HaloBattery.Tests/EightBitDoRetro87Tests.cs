using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// 8BitDo Retro 87: BatteryHub 1.1.4 src/drivers/eightbitdo.cpp and docs/8bitdo_retro87.md
// (1f964ae1), whose frames come from a USB capture of 8BitDo Ultimate Software V2:
//   81 04 0B -> 02 04 03 0B 01 00 00 00 00 00 LL     (LL = 1 while linked)
//   81 04 0A -> 02 04 03 0A 06 00 00 00 00 00 PP 6B 00 00 00 02
//   02 04 C0 = not available; 02 04 03 09 10 = unsolicited push.
public sealed class EightBitDoRetro87Tests
{
    private static byte[] Link(int linked) => Pad(Bytes(0x02, 0x04, 0x03, 0x0b, 0x01, 0, 0, 0, 0, 0, linked), 64);
    private static byte[] Level(int percent) => Pad(Bytes(0x02, 0x04, 0x03, 0x0a, 0x06, 0, 0, 0, 0, 0, percent, 0x6b, 0, 0, 0, 0x02), 64);
    private static readonly byte[] NotAvailable = Pad(Bytes(0x02, 0x04, 0xc0), 64);
    private static readonly byte[] Push = Pad(Bytes(0x02, 0x04, 0x03, 0x09, 0x10), 64);

    // Keyboard, consumer and the FFA0 vendor collection; a controller on 202E has a gamepad instead.
    private static HidDeviceInfo[] Keyboard(ushort pid, string prefix, bool gamepad = false) =>
    [
        Info(0x2dc8, pid, prefix + "-kbd", 0x0001, gamepad ? (ushort)0x0005 : (ushort)0x0006, 0),
        Info(0x2dc8, pid, prefix + "-consumer", 0x000c, 0x0001, 1),
        Info(0x2dc8, pid, prefix, 0xffa0, 0x0001, 2),
    ];

    [Fact]
    public async Task ReceiverAsksTheLinkThenTheLevel()
    {
        var clock = new BhFakeClock(); var rx = new BhScriptHid(clock, [Push, Link(1)], [Level(96)]);
        var hid = new BhPathTransport(Keyboard(0x202e, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = Assert.Single(await new EightBitDoRetro87Provider(hid, clock).PollAsync());
        Assert.Equal(("8bitdo:retro87", "8BitDo Retro 87 Keyboard", 96, false, "2.4 GHz receiver", "keyboard", "8bitdo"),
            (s.Key, s.Name, s.Level, s.Charging, s.Via, s.Kind, s.Source));
        Assert.Equal([EightBitDoRetro87Provider.MakeRequest(0x0b), EightBitDoRetro87Provider.MakeRequest(0x0a)], rx.Sent);
        Assert.Equal(Pad(Bytes(0x81, 0x04, 0x0a), 64), EightBitDoRetro87Provider.MakeRequest(0x0a));
        Assert.Equal(["rx"], hid.Opened);
    }

    [Fact]
    public async Task CableIsChargingFullAtHundredAndWinsOverTheReceiver()
    {
        var clock = new BhFakeClock(); var cable = new BhScriptHid(clock, [Level(100)]); var rx = new BhScriptHid(clock, [NotAvailable]);
        var hid = new BhPathTransport([.. Keyboard(0x202e, "rx"), .. Keyboard(0x2028, "cable")], new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var s = Assert.Single(await new EightBitDoRetro87Provider(hid, clock).PollAsync());
        Assert.Equal((100, true, true, "USB cable"), (s.Level, s.Charging, s.Full, s.Via));
        Assert.Equal([EightBitDoRetro87Provider.MakeRequest(0x0a)], cable.Sent);   // the cable is not asked for the link
        Assert.Equal(["cable"], hid.Opened);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ReceiverThatSaysNotLinkedShowsNothingAndForgets(bool notAvailable)
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Keyboard(0x202e, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock, [Link(1)], [Level(80)]) });
        var provider = new EightBitDoRetro87Provider(hid, clock);
        Assert.Single(await provider.PollAsync());
        var rx = new BhScriptHid(clock, [notAvailable ? NotAvailable : Link(0)], [Level(80)]);
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = rx };
        Assert.Empty(await provider.PollAsync());
        Assert.Single(rx.Sent);                                  // no level request after "not linked"
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock) };
        Assert.Empty(await provider.PollAsync());                // and no kept level afterwards
    }

    [Fact]
    public async Task SilentReceiverKeepsTheLastLevelAsleepForThirtyMinutes()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Keyboard(0x202e, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock, [Link(1)], [Level(99)]) });
        var provider = new EightBitDoRetro87Provider(hid, clock);
        Assert.Single(await provider.PollAsync());
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock) };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal((99, false, true), (kept.Level, kept.Online, kept.Asleep));
        clock.UnixSeconds += EightBitDoRetro87Provider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    // Receiver A reports 99 %, then is replaced between polls by receiver B at another HID path that
    // stays silent (no link answer, no level): B must not show A's level as asleep.
    [Fact]
    public async Task ReceiverReplacedBySilentOneAtAnotherPathDoesNotShowTheOldLevel()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Keyboard(0x202e, "rx-a"), new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock, [Link(1)], [Level(99)]) });
        var provider = new EightBitDoRetro87Provider(hid, clock);
        Assert.Equal(99, Assert.Single(await provider.PollAsync()).Level);
        var b = new BhScriptHid(clock);
        hid.Infos = Keyboard(0x202e, "rx-b"); hid.Devices = new Dictionary<string, IHidDevice> { ["rx-b"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(2, b.Sent.Count);   // B was asked for the link and the level, and stayed silent
    }

    [Fact]
    public async Task SameReceiverAtTheSamePathKeepsItsGreyedLevelWhileSilent()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Keyboard(0x202e, "rx-a"), new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock, [Link(1)], [Level(99)]) });
        var provider = new EightBitDoRetro87Provider(hid, clock);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);
        for (int i = 0; i < 2; i++)
        {
            hid.Devices = new Dictionary<string, IHidDevice> { ["rx-a"] = new BhScriptHid(clock) };
            var kept = Assert.Single(await provider.PollAsync());
            Assert.Equal((99, false, true), (kept.Level, kept.Online, kept.Asleep));
        }
    }

    [Fact]
    public async Task UltimateThreeModeControllerOnTheSameIdIsNotOpened()
    {
        var clock = new BhFakeClock();
        var controller = Keyboard(0x202e, "pad", gamepad: true);
        HidDeviceInfo[] both = [Info(0x2dc8, 0x202e, "pad-kbd2", 0x0001, 0x0006, 3), .. controller];   // keyboard and gamepad: still a controller
        foreach (var layout in new[] { controller, both, Keyboard(0x202f, "other") })
        {
            var hid = new BhPathTransport(layout, new Dictionary<string, IHidDevice>());
            Assert.Empty(await new EightBitDoRetro87Provider(hid, clock).PollAsync());
            Assert.Empty(hid.Opened);
        }
    }

    [Fact]
    public void LevelAboveHundredIsRefused()
    {
        Assert.Equal((EightBitDoRetro87Provider.Answer.Value, 101), EightBitDoRetro87Provider.Classify(Level(101), 0x0a));
        Assert.Null(EightBitDoRetro87Provider.Classify(Level(50), 0x0b));
        Assert.Null(EightBitDoRetro87Provider.Classify(Push, 0x0a));
    }
}
