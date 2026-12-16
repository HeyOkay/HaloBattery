using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.BatteryHubMiceTableTests;

namespace HaloBattery.Tests;

/// <summary>Declarative mouse readers ported from BatteryHub @ 1f964ae1 (GPL-3.0, protocol
/// reference only). Each test runs a full provider poll over the collection layout BatteryHub
/// documents and asserts the exact bytes sent; replies are the ones BatteryHub quotes or, where it
/// only documents a layout, frames built from that layout (said per test).</summary>
public sealed class BatteryHubMiceReaderTests
{
    private sealed class Caps(int input, int output, int feature) : IGenericHidReportCaps
    {
        public HidReportLengths? Get(byte[] path) => new(input, output, feature);
    }
    private static byte[] Frame(int length, string hex) { var bytes = Convert.FromHexString(hex.Replace(" ", "")); var r = new byte[length]; bytes.CopyTo(r, 0); return r; }
    private static IEnumerable<HidReplayStep> Silent(int length, int timeout, int count) => Enumerable.Range(0, count).Select(_ => Read(length, timeout));

    // ml903_nearlink.cpp: A0 02 output (report id A0, 64 bytes) on FFA0:0002 64/64; reply A1 02 with
    // 02 25 at bytes 20-21 and the level at byte 22. BatteryHub's three hardware queries returned 73 %.
    private static byte[] Ml903Reply(byte level, byte marker = 0x25) { var r = Frame(64, "A102"); r[20] = 2; r[21] = marker; r[22] = level; return r; }
    private static HidDeviceInfo Ml903(int usage = 2, string path = "ml903") => Info(0x369b, 0x0024, 0xffa0, usage, 0, "ML903", path);

    [Fact]
    public async Task ThunderobotMl903AsksOnlyTheFfa0Usage2Collection()
    {
        var other = Ml903(1, "other"); var info = Ml903();
        var steps = new List<HidReplayStep> { Enumerate(0x369b, other, info), Open(info), Read(64, 1), Send(false, Frame(64, "A002")), Read(64, 100, Ml903Reply(73)), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("thunderobot").PollAsync());
        Assert.Equal(("thunderobot:ml903", "Thunderobot ML903", (int?)73, false, false, "NearLink receiver", "thunderobot"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Via, s.Source));
        test.Complete();
    }

    [Fact]
    public async Task ThunderobotMl903WrongMarkerIsNotALevelAndSilenceKeepsTheLastReadingAsleepFor300Seconds()
    {
        var info = Ml903();
        var steps = new List<HidReplayStep> { Enumerate(0x369b, info), Open(info), Read(64, 1), Send(false, Frame(64, "A002")), Read(64, 100, Ml903Reply(73, 0x24)) };
        steps.AddRange(Silent(64, 100, 10)); steps.Add(Close());
        steps.AddRange([Enumerate(0x369b, info), Open(info), Read(64, 1), Send(false, Frame(64, "A002")), Read(64, 100, Ml903Reply(73)), Close()]);
        // Later polls hear only an unrelated report, then nothing until the 1 s deadline.
        for (int i = 0; i < 2; i++) { steps.AddRange([Enumerate(0x369b, info), Open(info), Read(64, 1), Send(false, Frame(64, "A002")), Read(64, 100, Frame(64, "A103"))]); steps.AddRange(Silent(64, 100, 10)); steps.Add(Close()); }
        var test = new Replay(steps); var provider = test.Provider("thunderobot");
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(73, Assert.Single(await provider.PollAsync()).Level);
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)73, false, true), (asleep.Level, asleep.Online, asleep.Asleep));
        test.Clock.Milliseconds += 300_000;
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public async Task ThunderobotSiblingPidIsNotOpened()
    {
        var test = new Replay([Enumerate(0x369b, Info(0x369b, 0x0025, 0xffa0, 2))]);
        Assert.Empty(await test.Provider("thunderobot").PollAsync()); test.Complete();
    }

    // ninjutso.cpp PollTen: feature report 06 (16 bytes) on FF01:0001, 06 <cmd> 00 00 01, the value at
    // byte 8 of the GET_FEATURE 06 reply echoing the command. Replies built from that layout.
    private static HidDeviceInfo Ten(int pid, string path = "ten") => Info(0x093a, pid, 0xff01, 1, 1, "Ninjutso Ten Air", path);
    private static void TenAsk(List<HidReplayStep> steps, byte command, byte value)
    { steps.Add(Send(true, Frame(16, $"06{command:X2}000001"))); var r = Frame(16, $"06{command:X2}"); r[8] = value; steps.Add(Feature(6, 16, r)); }

    [Theory]
    [InlineData(0xeb01, 57, 0, false, "2.4 GHz receiver")]
    [InlineData(0xe020, 88, 1, true, "USB cable")]
    public async Task NinjutsoTenAsksOnlineThenLevelThenCharging(int pid, byte level, byte charging, bool expected, string via)
    {
        var info = Ten(pid); var keyboard = Info(0x093a, pid, 1, 6, 0, path: "kbd");
        var steps = new List<HidReplayStep> { Enumerate(0x093a, keyboard, info), Open(info) };
        TenAsk(steps, 0x13, 1); TenAsk(steps, 0x12, level); TenAsk(steps, 0x11, charging); steps.Add(Close());
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("ninjutso_ten").PollAsync());
        Assert.Equal(("ninjutso:ten", (int?)level, expected, true, via, "ninjutso_sprime"), (s.Key, s.Level, s.Charging, s.ChargingKnown, s.Via, s.Source));
        test.Complete();
    }

    [Fact]
    public async Task NinjutsoTenOfflineMouseGivesNoDeviceAndNoFurtherQuery()
    {
        var info = Ten(0xeb01); var steps = new List<HidReplayStep> { Enumerate(0x093a, info), Open(info) };
        TenAsk(steps, 0x13, 0); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider("ninjutso_ten").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task NinjutsoTenSwitchedOffAfterAReadingDropsTheDeviceAtOnce()
    {
        var info = Ten(0xeb01); var steps = new List<HidReplayStep> { Enumerate(0x093a, info), Open(info) };
        TenAsk(steps, 0x13, 1); TenAsk(steps, 0x12, 57); TenAsk(steps, 0x11, 0); steps.Add(Close());
        steps.AddRange([Enumerate(0x093a, info), Open(info)]); TenAsk(steps, 0x13, 0); steps.Add(Close());
        var test = new Replay(steps); var provider = test.Provider("ninjutso_ten");
        Assert.Equal(57, Assert.Single(await provider.PollAsync()).Level);
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    // sinowealth_receiver.cpp: interface 1 FF00:0001 feature-only (8 bytes); 05 80 link (byte 2 = 1),
    // then 05 90 answered 05 90 11 <percent>. Replies built from that layout.
    private static HidDeviceInfo Sino(int iface = 1, string path = "sino") => Info(0x258a, 0x002f, 0xff00, 1, iface, "2.4G Wireless Receiver", path);

    [Fact]
    public async Task SinowealthReceiverAsksLinkThenBatteryOnInterfaceOneOnly()
    {
        var wrong = Sino(0, "iface0"); var info = Sino();
        var steps = new List<HidReplayStep> { Enumerate(0x258a, wrong, info), Open(info),
            Send(true, Frame(8, "0580")), Feature(5, 8, Frame(8, "058001")), Send(true, Frame(8, "0590")), Feature(5, 8, Frame(8, "0590114B")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("sinowealth", new Caps(0, 0, 8)).PollAsync());
        Assert.Equal(("sinowealth:258a:002f", "Sinowealth wireless mouse", (int?)75, false, "sinowealth"), (s.Key, s.Name, s.Level, s.ChargingKnown, s.Source));
        Assert.Equal(new[] { 100d, 100d }, test.Clock.Delays); test.Complete();
    }

    [Theory]
    [InlineData("058000", null)]       // receiver: mouse not linked
    [InlineData("058001", "0590104B")] // battery reply without the 11 marker
    public async Task SinowealthUnlinkedOrForeignReplyGivesNoDevice(string link, string? battery)
    {
        var info = Sino(); var steps = new List<HidReplayStep> { Enumerate(0x258a, info), Open(info), Send(true, Frame(8, "0580")), Feature(5, 8, Frame(8, link)) };
        if (battery is not null) { steps.Add(Send(true, Frame(8, "0590"))); steps.Add(Feature(5, 8, Frame(8, battery))); }
        steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider("sinowealth", new Caps(0, 0, 8)).PollAsync()); test.Complete();
    }

    [Fact]
    public async Task SinowealthCollectionWithAnotherFeatureLengthIsNotAsked()
    {
        var test = new Replay([Enumerate(0x258a, Sino())]);
        Assert.Empty(await test.Provider("sinowealth", new Caps(0, 0, 65)).PollAsync()); test.Complete();
    }

    // fnatic_eweadn_x23.cpp PollFnatic: output 00 0C on interface 1 00FF:0001 (65/65); reply 0C <percent>.
    private static HidDeviceInfo Bolt(int pid = 0x0203, string path = "bolt") => Info(0x2f0e, pid, 0x00ff, 1, 1, "FNATIC BOLT", path);

    [Fact]
    public async Task FnaticBoltReceiverAnswersTheZeroCQuery()
    {
        var info = Bolt(); var mouse = Info(0x2f0e, 0x0203, 1, 2, 0, path: "mouse");
        var steps = new List<HidReplayStep> { Enumerate(0x2f0e, mouse, info), Open(info), Read(64, 1), Send(false, Frame(65, "000C")), Read(64, 100, Frame(64, "0C58")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("fnatic").PollAsync());
        Assert.Equal(("fnatic:bolt", "FNATIC BOLT", (int?)88, false), (s.Key, s.Name, s.Level, s.ChargingKnown)); test.Complete();
    }

    [Fact]
    public async Task FnaticBoltCableIsNeverAsked()
    {
        var test = new Replay([Enumerate(0x2f0e, Bolt(0x0204))]);
        Assert.Empty(await test.Provider("fnatic").PollAsync()); test.Complete();
    }

    // raigor.cpp: output B5 05 00.. on FFB5:0001 (8/8); the status page streams B5 05 <addr> 04 ...;
    // chunk 94 = 35 09 40 38 -> 64 % (BatteryHub's hardware reading); B5 67 pushes carry the level at 7.
    private static HidDeviceInfo Raigor(int pid = 0x0066, int page = 0xffb5, string path = "raigor") => Info(0x1ea7, pid, page, 1, 1, "2.4G Mouse", path);

    [Fact]
    public async Task RaigorStatusPageChunk94CarriesTheLevel()
    {
        var info = Raigor(); var other = Raigor(page: 0xff00, path: "other");
        var steps = new List<HidReplayStep> { Enumerate(0x1ea7, other, info), Open(info), Read(8, 1), Send(false, Frame(8, "B505")),
            Read(8, 200, Frame(8, "B505000401020304")), Read(8, 200, Frame(8, "B505900400000000")), Read(8, 200, Frame(8, "B505940435094038")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("fantech_raigor").PollAsync());
        Assert.Equal(("raigor:1ea7:0066", "2.4G Mouse", (int?)64, false, "fantech"), (s.Key, s.Name, s.Level, s.ChargingKnown, s.Source)); test.Complete();
    }

    [Fact]
    public async Task RaigorWakePushIsAlsoALevel()
    {
        var info = Raigor(0x0064);
        var steps = new List<HidReplayStep> { Enumerate(0x1ea7, info), Open(info), Read(8, 1), Send(false, Frame(8, "B505")), Read(8, 200, Frame(8, "B567010203040129")), Close() };
        var test = new Replay(steps);
        Assert.Equal(41, Assert.Single(await test.Provider("fantech_raigor").PollAsync()).Level); test.Complete();
    }

    // eweadn.cpp: feature report 3 (64 bytes) on FF00:0001; 03 <sum> 50 00 <sn> <cmd> <sub>; reply
    // 03 50 <ack> <len> <sn> .. data at 6. BatteryHub's S9 Pro 8K answered 4F 81 with 5D (93 %).
    private static HidDeviceInfo Eweadn(int pid, string path = "eweadn") => Info(0x372e, pid, 0xff00, 1, 2, "Gaming 2.4G", path);

    [Fact]
    public async Task EweadnReceiverChecksTheLinkThenReadsBasics()
    {
        var info = Eweadn(0x1026);
        var steps = new List<HidReplayStep> { Enumerate(0x372e, info), Open(info),
            Send(true, Frame(64, "0397500000 4700")), Feature(3, 64, Frame(64, "035000010000 01")),
            Send(true, Frame(64, "03205000004F81")), Feature(3, 64, Frame(64, "035000010081DD")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("eweadn_beiying").PollAsync());
        Assert.Equal(("eweadn:s9", "EWEADN wireless mouse", (int?)93, true, true, "eweadn"), (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Source));
        Assert.Equal(new[] { 100d, 100d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task EweadnUnlinkedReceiverGivesNoDevice()
    {
        var info = Eweadn(0x103d);
        var steps = new List<HidReplayStep> { Enumerate(0x372e, info), Open(info), Send(true, Frame(64, "0397500000 4700")), Feature(3, 64, Frame(64, "035000010000 00")), Close() };
        var test = new Replay(steps); Assert.Empty(await test.Provider("eweadn_beiying").PollAsync()); test.Complete();
    }

    [Fact]
    public async Task EweadnCableSkipsTheLinkCheckAndUsesItsModelName()
    {
        var info = Eweadn(0x1029);
        var steps = new List<HidReplayStep> { Enumerate(0x372e, info), Open(info), Send(true, Frame(64, "03205000004F81")), Feature(3, 64, Frame(64, "035000010081 5D")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("eweadn_beiying").PollAsync());
        Assert.Equal(("eweadn:s9-cable", "EWEADN S9 Pro", (int?)93, false, "USB cable"), (s.Key, s.Name, s.Level, s.Charging, s.Via)); test.Complete();
    }

    [Theory]
    [InlineData(0x1019, "rk:m3", "RK M3")]
    [InlineData(0x101f, "machenike:l9-x1", "MACHENIKE L9 X1")]
    public async Task RkVariantUsesSequenceNumberTwoAndNeedsTheAnsweredFlag(int pid, string key, string name)
    {
        var info = Eweadn(pid);
        var steps = new List<HidReplayStep> { Enumerate(0x372e, info), Open(info), Send(true, Frame(64, "03225000024F81")),
            Feature(3, 64, Frame(64, "035000010200 50")), Feature(3, 64, Frame(64, "035000010201 50")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("eweadn_beiying").PollAsync());
        Assert.Equal((key, name, (int?)80), (s.Key, s.Name, s.Level));
        Assert.Equal(new[] { 100d, 100d, 100d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task EweadnForeignVendorProductIsNotAsked()
    {
        var test = new Replay([Enumerate(0x372e, Eweadn(0x106c))]);
        Assert.Empty(await test.Provider("eweadn_beiying").PollAsync()); test.Complete();
    }

    // roccat.cpp PollKoneProAir: output 00 90 0A; reply 90 0A 04 00 00 <percent>; 90 0A 03 = asleep.
    // Deliberate change (OpenMouse-Project/mouse-protocol src/roccat/index.ts @fbb6b751): byte 6 is the
    // charging flag, so this full-length frame (byte 6 = 0) is not charging on the cable either; before,
    // the cable always counted as charging. Byte 10 is 0 here, so the level still comes from byte 5.
    [Theory]
    [InlineData(0x2c8e, 0xff00, 0, false, "2.4 GHz receiver")]
    [InlineData(0x2c92, 0xff13, 1, false, "USB cable")]
    public async Task RoccatKoneProAirReadsDongleOrCable(int pid, int page, int iface, bool charging, string via)
    {
        var info = Info(0x1e7d, pid, page, 1, iface, "ROCCAT Kone Pro Air");
        var steps = new List<HidReplayStep> { Enumerate(0x1e7d, info), Open(info), Read(64, 1), Send(false, Frame(65, "00900A")), Read(64, 100, Frame(64, "900A040000 4D")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("roccat_kone").PollAsync());
        Assert.Equal(("roccat:kone-pro-air", (int?)77, charging, via, "roccat"), (s.Key, s.Level, s.Charging, s.Via, s.Source)); test.Complete();
    }

    [Fact]
    public async Task RoccatKoneProAirAsleepReplyIsNotALevel()
    {
        var info = Info(0x1e7d, 0x2c8e, 0xff00, 1);
        var steps = new List<HidReplayStep> { Enumerate(0x1e7d, info), Open(info), Read(64, 1), Send(false, Frame(65, "00900A")), Read(64, 100, Frame(64, "900A030000 4D")) };
        steps.AddRange(Silent(64, 100, 6)); steps.Add(Close());
        var test = new Replay(steps); Assert.Empty(await test.Provider("roccat_kone").PollAsync()); test.Complete();
    }

    // hyperx.cpp PulsefireDart: heartbeat 00 51 on MI_02 FF00:0001 (65-byte reports); reply
    // 51 00 00 03 <percent> <1 = charging>; 51 00 02 EC 05 (seen on hardware) is not a level.
    [Fact]
    public async Task HyperXDartHeartbeatCarriesTheLevel()
    {
        var info = Info(0x0951, 0x16e1, 0xff00, 1, 2, "HyperX Pulsefire Dart");
        var steps = new List<HidReplayStep> { Enumerate(0x0951, info), Open(info), Send(false, Frame(65, "0051")), Read(64, 100, Frame(64, "510000034500")), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("hyperx_dart").PollAsync());
        Assert.Equal(("hyperx_ngenuity:16e1", "HyperX Pulsefire Dart", (int?)69, false, "hyperx_ngenuity"), (s.Key, s.Name, s.Level, s.Charging, s.Source)); test.Complete();
    }

    [Fact]
    public async Task HyperXDartOtherHeartbeatEndsTheExchangeWithoutALevel()
    {
        var info = Info(0x0951, 0x16e1, 0xff00, 1, 2);
        var steps = new List<HidReplayStep> { Enumerate(0x0951, info), Open(info), Send(false, Frame(65, "0051")), Read(64, 100, Frame(64, "510002EC05")), Close() };
        var test = new Replay(steps); Assert.Empty(await test.Provider("hyperx_dart").PollAsync()); test.Complete();
    }

    // misc_mice.cpp PollMotospeed: output B5 06 on interface 4 (output report >= 21 bytes); input B4,
    // byte 20 = level, +128 while charging. Frame built from that layout.
    [Fact]
    public async Task MotospeedX6ReceiverReadsByteTwenty()
    {
        var info = Info(0x0bda, 0xffe0, 0xff00, 1, 4, "Motospeed X6"); var other = Info(0x0bda, 0xffe0, 0xff00, 1, 3, path: "iface3");
        var reply = Frame(33, "B4"); reply[20] = 0x80 | 60;
        var steps = new List<HidReplayStep> { Enumerate(0x0bda, other, info), Open(info), Read(64, 1), Send(false, Frame(33, "B506")), Read(64, 100, reply), Close() };
        var test = new Replay(steps);
        var s = Assert.Single(await test.Provider("motospeed", new Caps(33, 33, 0)).PollAsync());
        Assert.Equal(("motospeed:x6", (int?)60, true), (s.Key, s.Level, s.Charging)); test.Complete();
    }
}
