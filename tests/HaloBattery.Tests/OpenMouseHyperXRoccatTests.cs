using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.BatteryHubMiceTableTests;

namespace HaloBattery.Tests;

/// <summary>HyperX and ROCCAT changes from OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts
/// only): the Pulsefire Haste 2 S on the NGENUITY definition, and the Kone Pro Air's exact percent and
/// charging flag. Replies are the frames OpenMouse quotes from hardware (its tests, konectl's notes and
/// its own Kone Pro Air capture); each test runs a full provider poll.</summary>
public sealed class OpenMouseHyperXRoccatTests
{
    private static byte[] Frame(int length, string hex) { var bytes = Convert.FromHexString(hex.Replace(" ", "")); var r = new byte[length]; bytes.CopyTo(r, 0); return r; }

    // docs/hyperx-pulsefire-haste-2-s.md: receiver 03F0:0BB8 and cable 03F0:0AB8 on FF90:FF00; the real
    // battery packet from universal-hid.test.ts is 51 02 2f 00 1c 00 e8 0e 01 01 0a (47 %, discharging, 3816 mV).
    private const string Haste2SBattery = "51 02 2f 00 1c 00 e8 0e 01 01 0a";

    [Fact]
    public async Task HyperXHaste2SReceiverUsesTheLinkThenBatteryPairOnItsFf90Collection()
    {
        var input = Info(0x03f0, 0x0bb8, 1, 2, 0, path: "mouse-input");
        var vendor = Info(0x03f0, 0x0bb8, 0xff90, 0xff00, 1, path: "vendor");
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, input, vendor), Open(vendor) };
        steps.Add(Send(false, Packet(64, 0x52, 1))); steps.Add(Read(64, 50, Packet(64, 0x53, 1, 1)));
        steps.Add(Send(false, Packet(64, 0x50, 2))); steps.Add(Read(64, 50, Frame(64, Haste2SBattery)));
        steps.Add(Close());
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("hyperx_ngenuity").PollAsync());
        Assert.Equal(("hyperx_ngenuity:0bb8", "HyperX Pulsefire Haste 2 S", (int?)47, false, true, "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Kind));
        test.Complete();
    }

    [Fact]
    public async Task HyperXHaste2SReceiverWithTheMouseAsleepGivesNoDevice()
    {
        var vendor = Info(0x03f0, 0x0bb8, 0xff90, 0xff00, 1);
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, vendor), Open(vendor), Send(false, Packet(64, 0x52, 1)), Read(64, 50, Packet(64, 0x53, 1, 0)), Close() };
        var test = new Replay(steps); Assert.Empty(await test.Provider("hyperx_ngenuity").PollAsync()); test.Complete();
    }

    // On the cable 52 01 answers 0 (OpenMouse skips it there), so the cable is asked for the battery only
    // and keeps its own key. Charge status 1 = charging.
    [Fact]
    public async Task HyperXHaste2SCableIsAskedForTheBatteryOnly()
    {
        var vendor = Info(0x03f0, 0x0ab8, 0xff90, 0xff00, 1, path: "cable");
        var reply = Frame(64, Haste2SBattery); reply[2] = 0x58; reply[3] = 1;
        var steps = new List<HidReplayStep> { Enumerate(0x03f0, vendor), Open(vendor), Send(false, Packet(64, 0x50, 2)), Read(64, 50, reply), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("hyperx_ngenuity").PollAsync());
        Assert.Equal(("hyperx_ngenuity:0ab8", "HyperX Pulsefire Haste 2 S", (int?)88, true, true), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown));
        test.Complete();
    }

    // The Haste 2 S is only asked on FF90:FF00; the Haste 2 Wireless page (FF00:0001) or another usage
    // on FF90 gets nothing.
    [Theory]
    [InlineData(0x0bb8, 0xff00, 1)]
    [InlineData(0x0bb8, 0xff90, 1)]
    [InlineData(0x0ab8, 0xff00, 1)]
    [InlineData(0x0ab8, 0xff90, 0xff01)]
    [InlineData(0x0cb8, 0xff90, 0xff00)]
    public async Task HyperXHaste2SNeedsItsOwnCollection(int pid, int page, int usage)
    {
        var test = new Replay([Enumerate(0x03f0, Info(0x03f0, pid, page, usage, 1))]);
        Assert.Empty(await test.Provider("hyperx_ngenuity").PollAsync()); test.Complete();
    }

    // Kone Pro Air, 90 0A answer: byte 4 = 01 on cable power, byte 6 = 01 charging, byte 10 = exact percent,
    // byte 5 = percent rounded down to 10 % (roccat/index.test.ts frames from konectl's hardware notes).
    private static async Task<HaloBattery.Core.Abstractions.DeviceStatus?> KonePoll(bool cable, byte[] reply)
    {
        var info = cable ? Info(0x1e7d, 0x2c92, 0xff13, 1, 1, "ROCCAT Kone Pro Air") : Info(0x1e7d, 0x2c8e, 0xff00, 1, 2, "ROCCAT Kone Pro Air");
        var steps = new List<HidReplayStep> { Enumerate(0x1e7d, info), Open(info), Read(64, 1), Send(false, Frame(65, "00900A")), Read(64, 100, reply), Close() };
        var test = new Replay(steps); var rows = await test.Provider("roccat_kone").PollAsync(); test.Complete();
        return rows.SingleOrDefault();
    }

    // Before: byte 5 (50) and no charging. Now: byte 10 (54).
    [Fact]
    public async Task KoneProAirReadsTheExactPercentAtByteTen()
    {
        var s = await KonePoll(false, Frame(64, "90 0a 04 00 00 32 00 00 e4 0a 36"));
        Assert.Equal(("roccat:kone-pro-air", (int?)54, false, true, "2.4 GHz receiver"), (s!.Key, s.Level, s.Charging, s.ChargingKnown, s.Via));
    }

    // Before: the cable always counted as charging. Now byte 6 decides: charging at 90 %, not at 100 %.
    [Theory]
    [InlineData("90 0a 04 00 01 5a 01 00 fb 0b 5a", 90, true)]
    [InlineData("90 0a 04 00 01 64 00 00 f3 0b 64", 100, false)]
    public async Task KoneProAirCableChargingComesFromByteSix(string hex, int level, bool charging)
    {
        var s = await KonePoll(true, Frame(64, hex));
        Assert.Equal(((int?)level, charging, true, "USB cable"), (s!.Level, s.Charging, s.ChargingKnown, s.Via));
    }

    // OpenMouse's own dongle capture (captures/roccat-kone-pro-air/session-2026-10-14.txt): byte 5 = 20,
    // byte 10 = 28, byte 6 = 01 without cable power. Before: 20 %, not charging.
    [Fact]
    public async Task KoneProAirDongleChargingFlagIsReadWithoutTheCable()
    {
        var s = await KonePoll(false, Frame(64, "90 0a 04 00 00 14 01 00 44 0b 1c"));
        Assert.Equal(((int?)28, true), (s!.Level, s.Charging));
    }

    // A byte 10 above 100 is unknown there: the coarse byte 5 is shown instead, still with byte 6's flag.
    [Theory]
    [InlineData(false, "90 0a 04 00 00 32 00 00 e4 0a 9c", 50, false)]
    [InlineData(true, "90 0a 04 00 01 32 01 00 e4 0a 9c", 50, true)]
    [InlineData(true, "90 0a 04 00 01 32 00 00 e4 0a 00", 50, false)]
    public async Task KoneProAirFallsBackToByteFiveWhenByteTenIsNotAPercent(bool cable, string hex, int level, bool charging)
    {
        var s = await KonePoll(cable, Frame(64, hex));
        Assert.Equal(((int?)level, charging, true), (s!.Level, s.Charging, s.ChargingKnown));
    }

    // Only a reply too short to carry byte 6 keeps the old rule: the cable counts as charging.
    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public async Task KoneProAirShortReplyKeepsTheCableFallback(bool cable, bool charging)
    {
        var s = await KonePoll(cable, Convert.FromHexString("900A0400004D"));
        Assert.Equal(((int?)77, charging), (s!.Level, s.Charging));
    }

    [Fact]
    public async Task KoneProAirZeroInBothLevelBytesIsNotAReading()
    {
        var info = Info(0x1e7d, 0x2c8e, 0xff00, 1, 2);
        var steps = new List<HidReplayStep> { Enumerate(0x1e7d, info), Open(info), Read(64, 1), Send(false, Frame(65, "00900A")), Read(64, 100, Frame(64, "90 0a 04 00 00 00 01 00 00 00 00")) };
        for (int i = 0; i < 6; i++) steps.Add(Read(64, 100)); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider("roccat_kone").PollAsync()); test.Complete();
    }
}
