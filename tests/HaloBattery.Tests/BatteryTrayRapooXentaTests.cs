using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

// Ids and reader changes taken from qu1ncky/BatteryTray @0d0cb99 (MIT, facts only):
// src/providers/devices/passive_mice.rs (Rapoo VT) and src/providers/xenta.rs (Xenta receivers).
// Report-07 frames below are the owners' captures BatteryHub's docs/rapoo.md quotes (VT3 Max Gen 2
// receiver at 25 %, VT9 Gen 2 receiver at 100 %), changed one byte at a time where a case needs it.
public sealed class BatteryTrayRapooXentaTests
{
    private static byte[] Hex(string text) => Convert.FromHexString(text.Replace(" ", ""));
    // 19 bytes: link nibble 0 (receiver), state 1, 25 %, paired mouse 17 46 (= 4617), byte 18 BC (linked)
    private const string Vt3MaxReceiver = "07 20 03 20 03 20 03 01 19 00 04 84 00 17 46 00 02 03 BC";
    // 16 bytes: state 1, 100 %, paired mouse 14 46 (= 4614)
    private const string Vt9Receiver = "07 10 03 40 06 40 06 01 64 00 03 01 00 14 46 01";
    private static byte[] With(string frame, int at, byte value) { var r = Hex(frame); r[at] = value; return r; }

    private static async Task<IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus>> PollRapoo(int pid, byte[] frame, int attempts = 1)
    {
        var a = Rapoo("r", pid); var s = new List<HidReplayStep> { Enum(0x24ae, a) };
        Passive(s, a, 64, frame, attempts); var t = new KeyboardTransactionsTransport(s);
        var rows = await new RapooProvider(t, t.Clock).PollAsync(); t.Complete(); return rows;
    }

    [Theory]
    [InlineData(0x1b08, "rapoo:1b08", "Rapoo VT9 Max V2")]
    [InlineData(0x4b08, "rapoo:1b08", "Rapoo VT9 Max V2")]           // its cable: the receiver's icon
    [InlineData(0x14a5, "rapoo:14a5", "Rapoo VT3 Pro V2")]
    [InlineData(0x1453, "rapoo:1453", "Rapoo VT9S V2")]
    [InlineData(0x144a, "rapoo:144a", "Rapoo VT0 Max Master")]
    [InlineData(0x46a9, "rapoo:14a9", "Rapoo VT9 Pro V2")]           // the VT9 Pro V2's cable
    public async Task NewNordicIdsReadReportSevenUnderTheReceiverKey(int pid, string key, string name)
    {
        // a 13-byte report (no paired-mouse id), so the table names the mouse
        var r = Assert.Single(await PollRapoo(pid, RapooFrame(61)));
        Assert.Equal((key, name, (int?)61, false, true, "mouse"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Kind));
    }

    [Fact]
    public void NewNordicTableHasFiftyThreeModelsPlusTheVt9ProV2Cable()
    {
        string[] receivers = ["14a1", "144a", "1b0a", "146a", "1b12", "1475", "1b09", "1468", "14a4", "1b13", "1476", "1b04", "145d", "1b0c", "146d", "14a5", "1462", "14a2", "1b0d", "144b", "146e", "1b07", "14a6", "1464", "1b14", "1477", "1b03", "145b", "1451", "1452", "1b0e", "1470", "1b05", "14a7", "1460", "1b0f", "1471", "1b02", "14a8", "1459", "1b15", "1478", "1b0b", "146c", "1b10", "1473", "1b08", "1466", "1b11", "1474", "1b01", "14aa", "1453"];
        Assert.Equal(53, receivers.Distinct().Count());
        foreach (string hex in receivers)
        {
            ushort receiver = Convert.ToUInt16(hex, 16), cable = (ushort)(receiver + (receiver >= 0x1b00 ? 0x3000 : 0x3200));
            Assert.Equal(receiver, RapooProvider.Pids[receiver].Logical); Assert.Equal(receiver, RapooProvider.Pids[cable].Logical);
            Assert.Equal(RapooProvider.Pids[receiver].Name, RapooProvider.Pids[cable].Name);
            Assert.False(RapooProvider.LegacyBbPids.Contains(receiver));
        }
        Assert.Equal((ushort)0x14a9, RapooProvider.Pids[0x46a9].Logical);
    }

    [Theory]
    [InlineData(0x1205, "BBB05120030162", 98, false)]   // the VT9 Pro on its receiver at 98 %
    [InlineData(0x4405, "BBB07184030 25F", 95, true)]   // on its cable, charging
    public async Task Vt9ProOnTheOtherReceiverReadsTheOlderBbReport(int pid, string frame, int level, bool charging)
    {
        var r = Assert.Single(await PollRapoo(pid, Hex(frame)));
        Assert.Equal(("rapoo:1205", "Rapoo VT9 Pro", (int?)level, charging, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
    }

    [Fact]
    public async Task Vt9ProOnTheOtherReceiverIgnoresReportSeven() =>
        Assert.Empty(await PollRapoo(0x1205, Hex(Vt3MaxReceiver), attempts: 12));

    // Old: state 3 was not a battery shape (the poll saw nothing); level 0 showed 0 %.
    [Theory]
    [InlineData(84, 1, 84, false)]
    [InlineData(100, 2, 100, true)]
    [InlineData(50, 3, 50, true)]      // Rapoo Hub reads 3 as charging too
    [InlineData(0, 1, null, false)]    // 0: not measured yet, not an empty battery
    [InlineData(0, 3, null, true)]
    public void ReportSevenReadsStateThreeAsChargingAndLevelZeroAsNoLevel(byte level, byte state, int? expected, bool charging) =>
        Assert.Equal(((int?, bool)?)(expected, charging), RapooProvider.ParseReport(RapooFrame(level, state)));

    [Theory]
    [InlineData(101, 1)] [InlineData(50, 0)] [InlineData(50, 4)]
    public void ReportSevenStillRefusesOtherStatesAndLevelsAbove100(byte level, byte state) => Assert.Null(RapooProvider.ParseReport(RapooFrame(level, state)));

    [Fact]
    public async Task StateThreeOnTheReceiverIsChargingThroughAPoll()
    {
        var r = Assert.Single(await PollRapoo(0x1417, With(Vt3MaxReceiver, 7, 3)));
        Assert.Equal(("rapoo:1417", (int?)25, true, true), (r.Key, r.Level, r.Charging, r.Online));
    }

    [Fact]
    public async Task LevelZeroShowsTheMouseWithoutALevelAndKeepsTheLastOne()
    {
        var a = Rapoo("r", 0x1417); var s = new List<HidReplayStep> { Enum(0x24ae, a) };
        Passive(s, a, 64, Hex(Vt3MaxReceiver)); s.Add(Enum(0x24ae, a)); Passive(s, a, 64, With(Vt3MaxReceiver, 8, 0));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new RapooProvider(t, t.Clock);
        Assert.Equal(25, Assert.Single(await p.PollAsync()).Level);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1417", (int?)null, false, true), (r.Key, r.Level, r.Charging, r.Online));
        Assert.Equal(25, p.SnapshotState().Last["rapoo:1417"].Level); t.Complete();
    }

    // Byte 18 of the receiver's 19-byte report: bit 7 = the mouse is linked. Old: the level byte of
    // an unlinked receiver was shown live.
    [Fact]
    public async Task UnlinkedReceiverReportIsNoReadingAndTheLastLevelGreysOut()
    {
        var a = Rapoo("r", 0x1417); var s = new List<HidReplayStep> { Enum(0x24ae, a) };
        Passive(s, a, 64, Hex(Vt3MaxReceiver)); s.Add(Enum(0x24ae, a)); Passive(s, a, 64, With(Vt3MaxReceiver, 18, 0x3c), attempts: 12);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new RapooProvider(t, t.Clock);
        Assert.True(Assert.Single(await p.PollAsync()).Online);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1417", (int?)25, false, false, true), (r.Key, r.Level, r.Charging, r.Online, r.Asleep));
        Assert.Contains(p.Diagnostics, line => line.EndsWith("(the receiver says no mouse is linked)", StringComparison.Ordinal)); t.Complete();
    }

    [Fact]
    public async Task UnlinkedReceiverWithNoEarlierLevelShowsNothing() =>
        Assert.Empty(await PollRapoo(0x1417, With(Vt3MaxReceiver, 18, 0x3c), attempts: 12));

    [Theory]
    [InlineData(1, 19, true)]     // link 1 (Bluetooth): byte 18 is not the receiver's link bit
    [InlineData(2, 19, true)]     // link 2 (cable): byte 18 is 0 there and means nothing
    [InlineData(0, 20, true)]     // only the 19-byte report carries it
    [InlineData(0, 19, false)]
    public void LinkBitCountsOnlyInTheReceiversNineteenByteReport(int link, int length, bool reading)
    {
        var r = new byte[length]; Hex(Vt3MaxReceiver).CopyTo(r, 0); r[1] = (byte)(0x20 | link); r[18] = 0x3c;
        Assert.Equal(reading, RapooProvider.ParseReport(r) is not null);
    }

    // Bytes 13-14 (15-byte reports and longer): the paired mouse's own cable id.
    [Theory]
    [InlineData(0x1417, Vt9Receiver, "Rapoo VT9 (Gen-2)")]           // a VT9 on the VT3 Max's receiver
    [InlineData(0x1214, Vt3MaxReceiver, "Rapoo VT3 Max (Gen-2)")]    // the generic receiver gets the model
    [InlineData(0x1417, Vt3MaxReceiver, "Rapoo VT3 Max (Gen-2)")]
    public async Task PairedMouseIdNamesTheIconWithoutMovingItsKey(int pid, string frame, string name)
    {
        var r = Assert.Single(await PollRapoo(pid, Hex(frame)));
        Assert.Equal(($"rapoo:{pid:x4}", name), (r.Key, r.Name));
    }

    [Theory]
    [InlineData(0x34, 0x12)]   // 1234: no model of ours
    [InlineData(0x14, 0x14)]   // 1414: a receiver id, not the mouse's own id
    [InlineData(0x33, 0x44)]   // 4433: the VT1 Pro Max's cable, an older BB-report mouse
    [InlineData(0x8a, 0x41)]   // 418a: the original VT9 Pro's cable
    [InlineData(0x24, 0x19)]   // 1924: the V700DIY-98 keyboard
    [InlineData(0x00, 0x00)]   // no id
    public async Task PairedIdThatIsNotAReportSevenMouseCableKeepsTheTableName(byte low, byte high)
    {
        var frame = Hex(Vt3MaxReceiver); frame[13] = low; frame[14] = high;
        var r = Assert.Single(await PollRapoo(0x1417, frame));
        Assert.Equal(("rapoo:1417", "Rapoo VT3 Max (Gen-2)", (int?)25), (r.Key, r.Name, r.Level));
    }

    [Fact]
    public async Task PairedNameStaysOnTheGreyedReading()
    {
        var a = Rapoo("r", 0x1214); var s = new List<HidReplayStep> { Enum(0x24ae, a) };
        Passive(s, a, 64, Hex(Vt9Receiver)); s.Add(Enum(0x24ae, a)); Passive(s, a, 64, attempts: 12);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new RapooProvider(t, t.Clock);
        Assert.Equal("Rapoo VT9 (Gen-2)", Assert.Single(await p.PollAsync()).Name);
        var grey = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1214", "Rapoo VT9 (Gen-2)", (int?)100, false), (grey.Key, grey.Name, grey.Level, grey.Online)); t.Complete();
    }

    // PR #829 review: the cached level and the name it is shown under must be the same mouse.
    // Three polls on the generic 1214 receiver: a VT9 (paired id 4614) at 72 %, then the given report,
    // then silence.
    private static async Task<(IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus> Second, IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus> Silent, RapooSnapshot State)> VtNineAtSeventyTwoThen(byte[] second)
    {
        var a = Rapoo("r", 0x1214); var s = new List<HidReplayStep> { Enum(0x24ae, a) };
        Passive(s, a, 64, With(Vt9Receiver, 8, 72)); s.Add(Enum(0x24ae, a)); Passive(s, a, 64, second); s.Add(Enum(0x24ae, a)); Passive(s, a, 64, attempts: 12);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new RapooProvider(t, t.Clock);
        var first = Assert.Single(await p.PollAsync());
        Assert.Equal(("rapoo:1214", "Rapoo VT9 (Gen-2)", (int?)72), (first.Key, first.Name, first.Level));
        var then = await p.PollAsync(); var silent = await p.PollAsync(); t.Complete(); return (then, silent, p.SnapshotState());
    }

    // Old: the VT3 Max's report with no level renamed the icon but kept the VT9's 72 %, and the greyed
    // row then showed 72 % as the VT3 Max's.
    [Fact]
    public async Task RePairedMouseWithNoLevelYetDropsThePreviousMousesLevel()
    {
        var (second, silent, state) = await VtNineAtSeventyTwoThen(With(Vt3MaxReceiver, 8, 0));
        var live = Assert.Single(second);
        Assert.Equal(("rapoo:1214", "Rapoo VT3 Max (Gen-2)", (int?)null, true), (live.Key, live.Name, live.Level, live.Online));
        Assert.Empty(silent);
        Assert.False(state.Last.ContainsKey("rapoo:1214"));
    }

    // The single-mouse case: the same VT9 with no level yet keeps its 72 % under its own name.
    [Fact]
    public async Task SameMouseWithNoLevelKeepsItsLevelAndNameForTheGreyedRow()
    {
        var (second, silent, _) = await VtNineAtSeventyTwoThen(With(Vt9Receiver, 8, 0));
        Assert.Equal(("Rapoo VT9 (Gen-2)", (int?)null), (Assert.Single(second).Name, Assert.Single(second).Level));
        var grey = Assert.Single(silent);
        Assert.Equal(("rapoo:1214", "Rapoo VT9 (Gen-2)", (int?)72, false, true), (grey.Key, grey.Name, grey.Level, grey.Online, grey.Asleep));
    }

    // A report that names no paired mouse (13 bytes) can't say the mouse changed: the level stays.
    [Fact]
    public async Task ReportWithoutAPairedIdKeepsTheLevel()
    {
        var (_, silent, _) = await VtNineAtSeventyTwoThen(RapooFrame(0));
        var grey = Assert.Single(silent);
        Assert.Equal(("rapoo:1214", "Rapoo VT9 (Gen-2)", (int?)72, false), (grey.Key, grey.Name, grey.Level, grey.Online));
    }

    // A re-paired mouse that sends a level: the greyed row shows that level under that mouse's name.
    [Fact]
    public async Task RePairedMouseWithALevelKeepsItsOwnNameOnTheGreyedRow()
    {
        var (_, silent, _) = await VtNineAtSeventyTwoThen(With(Vt3MaxReceiver, 8, 40));
        var grey = Assert.Single(silent);
        Assert.Equal(("rapoo:1214", "Rapoo VT3 Max (Gen-2)", (int?)40, false), (grey.Key, grey.Name, grey.Level, grey.Online));
    }

    // ---- Xenta (InphicProvider) ----

    // PR #829 review, same class on fa65: an Attack Shark V3 Pro (code e5, now read on fa65) at 75 %,
    // then an In9 Pro's charging frame (code 93, no level). Old: the In9 Pro row showed the V3 Pro's
    // 75 %, and kept it once silent.
    [Fact]
    public async Task Fa65ChargingFrameOfAnotherModelDoesNotKeepThePreviousModelsLevel()
    {
        var a = Inphic("status", 0xfa65); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, "03 E5 40 01 4B", "03 E5 40 01 4B")); s.Add(Enum(0x1d57, a)); s.AddRange(Window(a, Then(11, "03 93 40 03 50")));
        s.Add(Enum(0x1d57, a)); s.AddRange(Window(a, Then(12)));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal(("Attack Shark V3 Pro", (int?)75), (Assert.Single(await p.PollAsync()).Name, Assert.Single(p.SnapshotState().Last).Value.Level));
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", "Inphic In9 Pro", (int?)null, true), (r.Key, r.Name, r.Level, r.Charging));
        var quiet = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", "Inphic In9 Pro", (int?)null), (quiet.Key, quiet.Name, quiet.Level)); t.Complete();
    }

    // The In9 Pro itself changes its code with the frame type (95 level, 93 charging): its level stays.
    [Fact]
    public async Task Fa65In9ProChargingFrameKeepsItsOwnLevel()
    {
        var a = Inphic("status", 0xfa65); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, "03 95 40 01 3C")); s.Add(Enum(0x1d57, a)); s.AddRange(Window(a, Then(11, "03 93 40 03 50")));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal(60, Assert.Single(await p.PollAsync()).Level);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa65", "Inphic In9 Pro", (int?)60, true), (r.Key, r.Name, r.Level, r.Charging)); t.Complete();
    }

    private static List<HidReplayStep> Window(HidDeviceInfo a, params string[] frames)
    {
        var s = new List<HidReplayStep> { Open(a) };
        foreach (string f in frames) s.Add(Read(100, 250, f.Length == 0 ? [] : Hex(f)));
        s.Add(Close()); return s;
    }
    private static string[] Then(int empty, params string[] frames) => [.. frames, .. Enumerable.Repeat("", empty)];
    private static int Reads(int pid) => pid == 0xfa65 ? 12 : 5;

    [Theory]
    [InlineData(0xfa60, "03 E5 40 01 4B", "Attack Shark V3 Pro", 75)]
    [InlineData(0xfa65, "03 E5 40 01 4B", "Attack Shark V3 Pro", 75)]
    [InlineData(0xfa60, "03 20 40 01 4D", "Delux M600 Pro", 77)]
    [InlineData(0xfa65, "03 50 40 01 3C", "Delux M900 Pro", 60)]
    [InlineData(0xfa60, "03 66 41 01 50", "FURYCUBE G3", 80)]         // event 41
    [InlineData(0xfa60, "03 05 43 01 57", "FURYCUBE F1 Pro / F3", 87)] // event 43
    [InlineData(0xfa60, "03 BC 40 01 2A", "MAMBASNAKE M3", 42)]
    [InlineData(0xfa65, "03 42 40 01 33", "Inphic IN9", 51)]
    [InlineData(0xfa60, "03 85 40 01 2D", "Attack Shark X6", 45)]
    public async Task BatteryTrayModelCodesReadOnBothReceiversAfterTwoMatchingFrames(int pid, string frame, string name, int level)
    {
        var a = Inphic("status", pid); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, frame, frame));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var r = Assert.Single(await new InphicProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"inphic:{pid:x4}", name, (int?)level, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online)); t.Complete();
    }

    [Theory]
    [InlineData(0xfa60, "03 E5 40 01 4B")]
    [InlineData(0xfa71, "03 20 40 01 4D")]
    public async Task OneBatteryTrayFrameAloneIsNotALevel(int pid, string frame)
    {
        var a = Inphic("status", pid); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, Then(Reads(pid) - 1, frame)));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        Assert.Empty(await new InphicProvider(t, t.Clock).PollAsync()); t.Complete();
    }

    [Theory]
    [InlineData("03 05 41 01 57")] // 41 is not the F1 Pro's
    [InlineData("03 E5 43 01 57")] // 43 only with code 05
    [InlineData("03 66 43 01 50")]
    [InlineData("03 C2 41 01 50")]
    [InlineData("03 E5 42 01 57")]
    [InlineData("03 FA 40 01 50")] // an unknown code
    public void EventBytesAreWidenedOnlyForTheModelsSeenWithThem(string frame)
    {
        Assert.Null(InphicProvider.ParseFrame(Hex(frame), InphicProvider.Pids[0xfa60].Models));
        Assert.Null(InphicProvider.ParseFrame(Hex(frame), InphicProvider.Pids[0xfa65].Models));
    }

    // State 02 (cable or dock): BatteryTray says the level byte is frozen there. Halo's own codes keep
    // INPHIC HUB's "full = 100 %"; the codes taken from BatteryTray show charging without that byte.
    [Theory]
    [InlineData(0xe5, null)]
    [InlineData(0x05, null)]
    [InlineData(0xbc, null)]
    [InlineData(0x55, 100)]
    [InlineData(0x07, 100)]
    public void StateTwoIsChargingWithoutTheFrozenLevelOnlyForBatteryTrayCodes(byte model, int? level) =>
        Assert.Equal(((int?, bool)?)(level, true), InphicProvider.ParseFrame([3, model, 0x40, 2, 0x43], InphicProvider.Pids[0xfa60].Models));

    [Theory]
    [InlineData(10, null)] [InlineData(1, null)] [InlineData(11, 11)] [InlineData(100, 100)]
    public void WebDriverX6LevelUpToTenIsNotShown(byte raw, int? level)
    {
        var got = InphicProvider.ParseFrame([3, 0x85, 0x40, 1, raw], InphicProvider.Pids[0xfa60].Models);
        if (level is int n) Assert.Equal(((int?, bool)?)(n, false), got); else Assert.Null(got);
        // other codes keep their low levels
        Assert.Equal(((int?, bool)?)(raw, false), InphicProvider.ParseFrame([3, 0xe5, 0x40, 1, raw], InphicProvider.Pids[0xfa60].Models));
    }

    [Fact]
    public void ModelTenKeepsStateThreeAsChargingFromOurOwnCapture() =>
        // #567: 03 10 40 03 07 recorded while charging at 70 %; BatteryTray calls this byte the DPI stage
        Assert.Equal(((int?, bool)?)(70, true), InphicProvider.ParseFrame(Hex("03 10 40 03 07"), InphicProvider.Pids[0xfa60].Models));

    [Fact]
    public async Task ChargingFrameOfABatteryTrayCodeKeepsTheLastLevel()
    {
        var a = Inphic("status", 0xfa60); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, "03 E5 40 01 4B", "03 E5 40 01 4B")); s.Add(Enum(0x1d57, a)); s.AddRange(Window(a, Then(4, "03 E5 40 02 4B")));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal(75, Assert.Single(await p.PollAsync()).Level);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark V3 Pro", (int?)75, true), (r.Key, r.Name, r.Level, r.Charging)); t.Complete();
    }

    [Theory]
    [InlineData(0xfa55, "03 55 40 03 5F", "Attack Shark X11 (USB cable)")]
    [InlineData(0x2155, "03 55 40 03 5F", "Attack Shark mouse (USB cable)")]
    [InlineData(0xfa71, "03 20 40 03 4D", "Delux M600 Pro (USB cable)")]
    [InlineData(0x2126, "03 08 40 03 4E", "Attack Shark X8 Pro (USB cable)")]
    [InlineData(0x2015, "03 47 40 03 64", "IO Nova SE (USB cable)")]
    public async Task CableIdsReadChargingUnderTheirOwnKey(int pid, string frame, string name)
    {
        var a = Inphic("cable", pid); var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        s.AddRange(Window(a, Then(Reads(pid) - 1, frame)));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var r = Assert.Single(await new InphicProvider(t, t.Clock).PollAsync());
        Assert.Equal(($"inphic:{pid:x4}", name, (int?)null, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online)); t.Complete();
    }

    [Fact]
    public async Task CableNextToAnAnsweringReceiverIsASecondIconAndTheReceiverIsStillAsked()
    {
        var receiver = Inphic("receiver", 0xfa60); var cable = Inphic("cable", 0xfa55);
        var s = new List<HidReplayStep> { Enum(0x1d57, receiver, cable) };
        s.AddRange(Window(receiver, "03 55 40 01 40")); s.AddRange(Window(cable, Then(4, "03 55 40 03 5F")));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var rows = await new InphicProvider(t, t.Clock).PollAsync();
        Assert.Equal(new[] { ("inphic:fa60", (int?)64, false), ("inphic:fa55", (int?)null, true) }, rows.Select(r => (r.Key, r.Level, r.Charging)));
        t.Complete();
    }

    [Fact]
    public async Task SilentReceiverDoesNotTakeTheCablesReading()
    {
        // receiver answered before, then goes silent while the cable appears: no fold, two icons
        var receiver = Inphic("receiver", 0xfa60); var cable = Inphic("cable", 0xfa55);
        var s = new List<HidReplayStep> { Enum(0x1d57, receiver) };
        s.AddRange(Window(receiver, "03 55 40 01 40"));
        s.Add(Enum(0x1d57, receiver, cable)); s.AddRange(Window(receiver, Then(5))); s.AddRange(Window(cable, Then(4, "03 55 40 03 5F")));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal("inphic:fa60", Assert.Single(await p.PollAsync()).Key);
        var rows = await p.PollAsync();
        Assert.Equal(new[] { ("inphic:fa60", (int?)64, false), ("inphic:fa55", (int?)null, true) }, rows.Select(r => (r.Key, r.Level, r.Charging)));
        t.Complete();
    }

    [Fact]
    public void BatteryTrayCodesStayOffTheOtherReceiversAndCables()
    {
        foreach (int code in InphicProvider.BatteryTrayModels.Keys)
        {
            Assert.DoesNotContain(code, InphicProvider.Pids[0xfa61].Models); Assert.DoesNotContain(code, InphicProvider.Pids[0xfa41].Models);
            Assert.Equal(InphicProvider.BatteryTrayModels[code], InphicProvider.ModelNames[(0xfa60, code)]);
            Assert.Equal(InphicProvider.BatteryTrayModels[code], InphicProvider.ModelNames[(0xfa65, code)]);
        }
        Assert.Equal(23, InphicProvider.BatteryTrayModels.Count);
        Assert.DoesNotContain(InphicProvider.BatteryTrayCables.Keys, InphicProvider.CableIcons.ContainsKey);
    }
}
