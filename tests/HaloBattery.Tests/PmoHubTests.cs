using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// PMO Hub keyboards: BatteryHub 1.1.4 src/drivers/via_dongle.cpp (1f964ae1). BatteryHub has no test
// file for this driver; the frames follow its documented exchange (pmohub.cn protocol 1, Wave 75 RGB
// capture): START reply AA 10 00 00 .. .. .. 55 00 B0 36 09 30, GET_BATTERY reply AA 30 00 00 .. 55 <pct>.
public sealed class PmoHubTests
{
    private static byte[] Reply(int length, byte command, int status, params int[] tail)
    {
        var r = new byte[length]; r[1] = 0xaa; r[2] = command; r[8] = (byte)status;
        for (int i = 0; i < tail.Length; i++) r[9 + i] = (byte)tail[i];
        return r;
    }
    private static byte[] Start(int length, bool paired = true) => paired ? Reply(length, 0x10, 0x55, 0x00, 0xb0, 0x36, 0x09, 0x30) : Reply(length, 0x10, 0x55);
    private static byte[] Battery(int length, int level) => Reply(length, 0x30, 0x55, level);
    private static byte[] Stop(int length) => Reply(length, 0x11, 0x55);

    private static HidDeviceInfo[] Layout(ushort pid, string prefix, string product = "Wireless 2.4G Dongle") =>
    [
        Info(0x36b0, pid, prefix + "-kbd", 0x0001, 0x0006, 0, product),
        Info(0x36b0, pid, prefix + "-con", 0x000c, 0x0001, 1, product),
        Info(0x36b0, pid, prefix, 0xff60, 0x0061, 1, product),
    ];

    [Fact]
    public async Task DongleOpensASessionReadsTheBatteryAndNamesThePairedBoard()
    {
        var clock = new BhFakeClock(); var dongle = new BhScriptHid(clock, [Start(33)], [Battery(33, 78)], [Stop(33)]);
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = dongle });
        var s = Assert.Single(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Equal(("pmo:36b0:3009", "PMO Wave 75", 78, false, "2.4 GHz receiver", "keyboard"), (s.Key, s.Name, s.Level, s.ChargingKnown, s.Via, s.Kind));
        Assert.Equal([PmoHubProvider.Frame(33, 0x10, 0x18), PmoHubProvider.Frame(33, 0x30, 0x18), PmoHubProvider.Frame(33, 0x11, 0x18)], dongle.Sent);
        Assert.Equal(Pad(Bytes(0, 0xaa, 0x10, 0, 0, 0x18), 33), PmoHubProvider.Frame(33, 0x10, 0x18));
        Assert.Equal(["rx"], hid.Opened);
    }

    private static byte[] StartNaming(int length, ushort board) => Reply(length, 0x10, 0x55, 0x00, 0xb0, 0x36, board & 0xff, board >> 8);

    [Fact]
    public async Task CableUsesTheLongSessionLengthAndADongleThatNeverNamedItsBoardIsStillAsked()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 64)], [Stop(65)]); var dongle = new BhScriptHid(clock);
        var hid = new BhPathTransport([.. Layout(0x3002, "rx"), .. Layout(0x3009, "cable", "WAVE 75")], new Dictionary<string, IHidDevice> { ["rx"] = dongle, ["cable"] = cable });
        var s = Assert.Single(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Equal(("pmo:36b0:3009", "PMO Wave 75", 64, "USB cable"), (s.Key, s.Name, s.Level, s.Via));
        Assert.Equal(PmoHubProvider.Frame(65, 0x10, 0x38), cable.Sent[0]);
        Assert.Equal(["cable", "rx"], hid.Opened);   // pairing unknown: the dongle may hold another board
    }

    // Review on #790: a Wave 75 (3009) on its cable must not hide an Aurora 80 (3004) on the dongle.
    [Fact]
    public async Task CableOfOneBoardDoesNotHideAnotherBoardOnTheDongle()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport([.. Layout(0x3002, "rx"), .. Layout(0x3009, "cable", "WAVE 75")], new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3004)], [Battery(33, 41)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 64)], [Stop(65)]),
        });
        var provider = new PmoHubProvider(hid, clock);
        var first = (await provider.PollAsync()).Select(s => (s.Key, s.Name, s.Level, s.Via)).ToArray();
        Assert.Equal([("pmo:36b0:3009", "PMO Wave 75", 64, "USB cable"), ("pmo:36b0:3004", "PMO Aurora 80", 41, "2.4 GHz receiver")], first);

        // Pairing now known (Aurora 80): the Wave 75's cable still doesn't stop the dongle.
        hid.Devices = new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3004)], [Battery(33, 40)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 63)], [Stop(65)]),
        };
        var second = (await provider.PollAsync()).Select(s => (s.Key, s.Level, s.Via, s.Online)).ToArray();
        Assert.Equal([("pmo:36b0:3009", 63, "USB cable", true), ("pmo:36b0:3004", 40, "2.4 GHz receiver", true)], second);
        Assert.Equal(["cable", "rx", "cable", "rx"], hid.Opened);
    }

    [Fact]
    public async Task CableOfTheBoardTheDongleNamedIsPreferredAndTheDongleLeftAlone()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3009)], [Battery(33, 70)], [Stop(33)]),
        });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Equal("2.4 GHz receiver", Assert.Single(await provider.PollAsync()).Via);

        // The same Wave 75 is plugged in: its dongle goes silent and is not asked.
        var silent = new BhScriptHid(clock);
        hid.Infos = [.. Layout(0x3002, "rx"), .. Layout(0x3009, "cable", "WAVE 75")];
        hid.Devices = new Dictionary<string, IHidDevice>
        {
            ["rx"] = silent,
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 71)], [Stop(65)]),
        };
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3009", 71, "USB cable", true), (s.Key, s.Level, s.Via, s.Online));
        Assert.Equal(["rx", "cable"], hid.Opened);
        Assert.Empty(silent.Sent);
    }

    // Review on #790: the dongle named the Wave 75, is unplugged, and comes back paired with an
    // Aurora 80 while the Wave 75 answers on its cable. The old pairing must not hide the Aurora 80.
    [Fact]
    public async Task PairingIsForgottenWhenTheDongleIsRemovedAndItsNewBoardShows()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3009)], [Battery(33, 70)], [Stop(33)]),
        });
        var provider = new PmoHubProvider(hid, clock);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3009", "2.4 GHz receiver"), (first.Key, first.Via));

        // Dongle unplugged, the Wave 75 on its cable.
        hid.Infos = Layout(0x3009, "cable", "WAVE 75");
        hid.Devices = new Dictionary<string, IHidDevice>
        {
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 71)], [Stop(65)]),
        };
        Assert.Equal("USB cable", Assert.Single(await provider.PollAsync()).Via);

        // Dongle back at the same path, now paired with an Aurora 80; the Wave 75 cable still answers.
        hid.Infos = [.. Layout(0x3002, "rx"), .. Layout(0x3009, "cable", "WAVE 75")];
        hid.Devices = new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3004)], [Battery(33, 42)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 72)], [Stop(65)]),
        };
        var third = (await provider.PollAsync()).Select(s => (s.Key, s.Name, s.Level, s.Via, s.Online)).ToArray();
        Assert.Equal([("pmo:36b0:3009", "PMO Wave 75", 72, "USB cable", true), ("pmo:36b0:3004", "PMO Aurora 80", 42, "2.4 GHz receiver", true)], third);
        Assert.Equal(["rx", "cable", "cable", "rx"], hid.Opened);
    }

    // Same, without a poll that misses the dongle: it reappears at another HID path (another port).
    [Fact]
    public async Task PairingIsForgottenWhenTheDongleMovesToAnotherPath()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3009)], [Battery(33, 70)], [Stop(33)]),
        });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Equal("pmo:36b0:3009", Assert.Single(await provider.PollAsync()).Key);

        hid.Infos = [.. Layout(0x3002, "rx2"), .. Layout(0x3009, "cable", "WAVE 75")];
        hid.Devices = new Dictionary<string, IHidDevice>
        {
            ["rx2"] = new BhScriptHid(clock, [StartNaming(33, 0x3004)], [Battery(33, 43)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 71)], [Stop(65)]),
        };
        var second = (await provider.PollAsync()).Select(s => (s.Key, s.Level, s.Via)).ToArray();
        Assert.Equal([("pmo:36b0:3009", 71, "USB cable"), ("pmo:36b0:3004", 43, "2.4 GHz receiver")], second);
        Assert.Equal(["rx", "cable", "rx2"], hid.Opened);
    }

    // Review on #790: dongle A never replies and goes into backoff (it never named a board, so it has
    // no pairing). Before A's 30 s retry is due it is replaced by a responsive dongle B at another
    // path: B must be asked on the very next poll, not after A's delay.
    [Fact]
    public async Task ReplacedSilentDongleIsAskedOnTheNextPollNotAfterTheOldOnesDelay()
    {
        var clock = new BhFakeClock(); var a = new BhScriptHid(clock);
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = a });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(3, a.Sent.Count);   // two STARTs and the closing STOP: A is now backing off

        clock.UnixSeconds += 5;   // well inside A's 30 s delay
        var b = new BhScriptHid(clock, [StartNaming(33, 0x3004)], [Battery(33, 41)], [Stop(33)]);
        hid.Infos = Layout(0x3002, "rx2");
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx2"] = b };
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3004", "PMO Aurora 80", 41, "2.4 GHz receiver", true), (s.Key, s.Name, s.Level, s.Via, s.Online));
        Assert.Equal(["rx", "rx2"], hid.Opened);
        Assert.Equal(3, b.Sent.Count);
    }

    // The intended backoff still holds for the same receiver: a silent dongle at the same path is not
    // asked again before its 30 s delay, and is asked once it is due.
    [Fact]
    public async Task SilentDongleAtTheSamePathStaysInBackoff()
    {
        var clock = new BhFakeClock(); var a = new BhScriptHid(clock);
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = a });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        clock.UnixSeconds += 5;
        Assert.Empty(await provider.PollAsync());
        clock.UnixSeconds += 5;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(3, a.Sent.Count);
        Assert.Equal(["rx"], hid.Opened);
        clock.UnixSeconds += 30;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(6, a.Sent.Count);
        Assert.Equal(["rx", "rx"], hid.Opened);
    }

    // The held (asleep) reading is the dongle's too: dongle A reported 50 % without naming a 36B0
    // board, then a silent dongle B takes its place. B must not show A's 50 % as asleep.
    [Fact]
    public async Task ReplacedDongleDoesNotInheritTheOldOnesHeldReading()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [Start(33, paired: false)], [Battery(33, 50)], [Stop(33)]),
        });
        var provider = new PmoHubProvider(hid, clock);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3002", "PMO Hub keyboard", 50), (first.Key, first.Name, first.Level));

        var b = new BhScriptHid(clock);
        hid.Infos = Layout(0x3002, "rx2");
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx2"] = b };
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(3, b.Sent.Count);
    }

    // Same rule for a cable id: a silent Wave 75 on its cable backs off (no new session at the same
    // path), but another Wave 75 plugged in at another path before the delay ends is asked at once.
    [Fact]
    public async Task SilentCableBacksOffButAnotherBoardOnTheSameIdIsAskedAtOnce()
    {
        var clock = new BhFakeClock(); var a = new BhScriptHid(clock);
        var hid = new BhPathTransport(Layout(0x3009, "cable", "WAVE 75"), new Dictionary<string, IHidDevice> { ["cable"] = a });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Empty(await provider.PollAsync());
        clock.UnixSeconds += 5;
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(3, a.Sent.Count);
        Assert.Equal(["cable"], hid.Opened);

        clock.UnixSeconds += 5;
        hid.Infos = Layout(0x3009, "cable2", "WAVE 75");
        hid.Devices = new Dictionary<string, IHidDevice> { ["cable2"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 64)], [Stop(65)]) };
        var s = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3009", 64, "USB cable", true), (s.Key, s.Level, s.Via, s.Online));
        Assert.Equal(["cable", "cable2"], hid.Opened);
    }

    [Fact]
    public async Task DongleNamingABoardWhoseCableAnsweredIsDroppedForTheCable()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport([.. Layout(0x3002, "rx"), .. Layout(0x3009, "cable", "WAVE 75")], new Dictionary<string, IHidDevice>
        {
            ["rx"] = new BhScriptHid(clock, [StartNaming(33, 0x3009)], [Battery(33, 55)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, paired: false)], [Battery(65, 64)], [Stop(65)]),
        });
        var s = Assert.Single(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Equal(("pmo:36b0:3009", 64, "USB cable"), (s.Key, s.Level, s.Via));
        Assert.Equal(["cable", "rx"], hid.Opened);
    }

    [Fact]
    public async Task DifferentPairedBoardsKeepIndependentLevelsWhenOneSwitchesToCable()
    {
        var clock = new BhFakeClock();
        byte[] aurora = Reply(33, 0x10, 0x55, 0x00, 0xb0, 0x36, 0x04, 0x30);
        var devices = new Dictionary<string, IHidDevice>
        {
            ["wave"] = new BhScriptHid(clock, [Start(33)], [Battery(33, 78)], [Stop(33)]),
            ["aurora"] = new BhScriptHid(clock, [aurora], [Battery(33, 44)], [Stop(33)],
                [aurora], [Battery(33, 43)], [Stop(33)]),
            ["cable"] = new BhScriptHid(clock, [Start(65, false)], [Battery(65, 80)], [Stop(65)])
        };
        var hid = new BhPathTransport([.. Layout(0x3002, "wave"), .. Layout(0x3002, "aurora"),
            .. Layout(0x3002, "urx", "URX Core75")], devices);
        var provider = new PmoHubProvider(hid, clock);
        var first = await provider.PollAsync();
        Assert.Equal(78, Assert.Single(first, s => s.Key == "pmo:36b0:3009").Level);
        Assert.Equal(44, Assert.Single(first, s => s.Key == "pmo:36b0:3004").Level);
        hid.Infos = [.. hid.Infos, .. Layout(0x3009, "cable")];
        var second = await provider.PollAsync();
        Assert.Equal(80, Assert.Single(second, s => s.Key == "pmo:36b0:3009").Level);
        Assert.Equal(43, Assert.Single(second, s => s.Key == "pmo:36b0:3004").Level);
        Assert.Equal(["wave", "aurora", "cable", "aurora"], hid.Opened);
    }

    [Fact]
    public async Task RefusedStartIsClosedAndNoBatteryIsAsked()
    {
        var clock = new BhFakeClock(); var dongle = new BhScriptHid(clock, [Reply(33, 0x10, 0x0f)], [Stop(33)]);
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = dongle });
        Assert.Empty(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Equal([PmoHubProvider.Frame(33, 0x10, 0x18), PmoHubProvider.Frame(33, 0x11, 0x18)], dongle.Sent);
    }

    [Fact]
    public async Task UrxDongleIsNeverSentPmoFrames()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx", "URX Core75 Wireless"), new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock) });
        Assert.Empty(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task SilentDongleBacksOffAndKeepsTheLastLevelAsleep()
    {
        var clock = new BhFakeClock();
        var hid = new BhPathTransport(Layout(0x3002, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock, [Start(33)], [Battery(33, 50)], [Stop(33)]) });
        var provider = new PmoHubProvider(hid, clock);
        Assert.Single(await provider.PollAsync());
        var silent = new BhScriptHid(clock);
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = silent };
        var kept = Assert.Single(await provider.PollAsync());
        Assert.Equal(("pmo:36b0:3009", 50, false, true), (kept.Key, kept.Level, kept.Online, kept.Asleep));
        int sent = silent.Sent.Count;   // two STARTs, then the closing STOP without waiting
        Assert.Equal(3, sent);
        Assert.Single(await provider.PollAsync());
        Assert.Equal(sent, silent.Sent.Count);   // backing off: not asked again within 30 s
        clock.UnixSeconds += PmoHubProvider.AsleepKeepSeconds + 1;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task OtherCollectionsAndImplausibleLevelsAreRefused()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] wrongInterface = [Info(0x36b0, 0x3002, "rx2", 0xff60, 0x0061, 2)];
        var hid = new BhPathTransport(wrongInterface, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new PmoHubProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
        Assert.Null(PmoHubProvider.ParseBattery(Battery(33, 101), 33));
        Assert.Null(PmoHubProvider.ParseBattery(Reply(33, 0x30, 0x0f, 50), 33));
        Assert.Null(PmoHubProvider.PairedPid(Reply(33, 0x10, 0x55, 0x00, 0x5d, 0x34, 0x09, 0x30), 33));
    }
}
