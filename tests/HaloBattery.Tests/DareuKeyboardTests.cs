using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using static HaloBattery.Tests.BhFixtures;

namespace HaloBattery.Tests;

// DAREU EK75 Pro (Togran feature report 0A) and A84 (SONiX feature 04 F6): BatteryHub 1.1.4
// src/drivers/dareu.cpp (1f964ae1). BatteryHub's tests have no frames for these paths, so the
// replies below are built from its parser: Togran replies echo class/cmd with (byte 1 & 0F) == 2,
// the slot list has count at [7] and present/pid-hi/pid-lo per slot from [8], the battery reply
// has status [7], level [8], maximum [9]; the A84 reply has the level at [5] and nonzero [15].
public sealed class DareuKeyboardTests
{
    private static byte[] Togran(int slot, int cls, int cmd, params int[] data)
    {
        var r = new byte[65]; r[0] = 0x0a; r[1] = (byte)(slot << 4 | 2); r[2] = (byte)data.Length; r[3] = (byte)cls; r[4] = (byte)cmd;
        for (int i = 0; i < data.Length; i++) r[7 + i] = (byte)data[i];
        return r;
    }
    private static byte[] SlotList(params (int Present, int Pid)[] slots) =>
        Togran(0, 0x00, 0xa0, [slots.Length, .. slots.SelectMany(s => new[] { s.Present, s.Pid >> 8, s.Pid & 0xff })]);
    private static byte[] Battery(int slot, int status, int level, int max = 100) => Togran(slot, 0x07, 0x80, status, level, max);
    private static byte[] Pending => Pad(Bytes(0x0a, 0x01), 65);     // not ready yet: (byte 1 & 0F) != 2

    // Each id lists keyboard, consumer-control (the Togran collection) and a vendor collection.
    private static HidDeviceInfo[] Layout(ushort pid, string prefix) =>
    [
        Info(0x260d, pid, prefix + "-kbd", 0x0001, 0x0006, 0),
        Info(0x260d, pid, prefix, 0x000c, 0x0001, 1),
        Info(0x260d, pid, prefix + "-vendor", 0xff02, 0x0002, 2),
    ];

    [Fact]
    public async Task ReceiverListsSlotsThenReadsTheEk75ProSlot()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [Pending, SlotList((1, 0x1131), (1, 0x0046))], [Battery(2, 1, 77)]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:0042:0046", "DAREU EK75 Pro", 77, true, true, "2.4 GHz receiver", "keyboard", "dareu"),
            (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Via, s.Kind, s.Source));
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), DareuKeyboardProvider.TogranRequest(2, 4, 0x07, 0x80)], rx.FeaturesSent);
        Assert.Equal(Bytes(0x0a, 0x20, 4, 7, 0x80), DareuKeyboardProvider.TogranRequest(2, 4, 0x07, 0x80)[..5]);
        Assert.Equal(["rx"], hid.Opened);
    }

    [Fact]
    public async Task CableAnswersOnSlotZeroAndWinsOverTheReceiver()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Battery(0, 0, 40, 50)]); var rx = new BhScriptHid(clock, [SlotList((1, 0x0046))], [Battery(1, 1, 90)]);
        var hid = new BhPathTransport([.. Layout(0x0042, "rx"), .. Layout(0x0046, "cable")], new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:0042:0046", 80, false, "USB cable"), (s.Key, s.Level, s.Charging, s.Via));   // 40 of 50 = 80 %
        // The receiver is now asked for its slot list too (it may hold a Husky Nomadic), but the cable
        // keeps winning the EK75 Pro: its receiver slot gets no battery request.
        Assert.Equal(["cable", "rx"], hid.Opened);
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0)], rx.FeaturesSent);
    }

    [Fact]
    public async Task ReceiverWithoutAnEk75ProOrWithAnImplausibleLevelShowsNothing()
    {
        var clock = new BhFakeClock();
        var mouseOnly = new BhScriptHid(clock, [SlotList((1, 0x1131), (0, 0x0046))]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = mouseOnly });
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Single(mouseOnly.FeaturesSent);                          // no battery query for an empty or foreign slot
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock, [SlotList((1, 0x0046))], [Battery(1, 0, 101)]) };
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        hid.Devices = new Dictionary<string, IHidDevice> { ["rx"] = new BhScriptHid(clock) };
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
    }

    // DAREU A980 Pro (qu1ncky/BatteryTray mice_platforms.rs @0d0cb99, MIT): receiver 1131, cable 1148, same Togran exchange.
    [Fact]
    public async Task A980ProReceiverReadsTheSlotHoldingTheMouse()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SlotList((0, 0x0046), (1, 0x1148))], [Battery(2, 0, 63)]);
        var hid = new BhPathTransport(Layout(0x1131, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:1131", "DAREU A980 Pro", 63, false, "2.4 GHz receiver", "mouse"), (s.Key, s.Name, s.Level, s.Charging, s.Via, s.Kind));
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), DareuKeyboardProvider.TogranRequest(2, 4, 0x07, 0x80)], rx.FeaturesSent);
    }

    [Fact]
    public async Task A980ProCableAndReceiverAreTwoIconsAndBothAreAsked()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Battery(0, 1, 70)]); var rx = new BhScriptHid(clock, [SlotList((1, 0x1148))], [Battery(1, 0, 69)]);
        var hid = new BhPathTransport([.. Layout(0x1131, "rx"), .. Layout(0x1148, "cable")], new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var s = await new DareuKeyboardProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("dareu:260d:1148", 70, true, "USB cable"), ("dareu:260d:1131", 69, false, "2.4 GHz receiver") }, s.Select(x => (x.Key, x.Level ?? -1, x.Charging, x.Via)).ToArray());
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 4, 0x07, 0x80)], cable.FeaturesSent);
        Assert.Equal(["cable", "rx"], hid.Opened);
    }

    [Theory]
    [InlineData(0x0046)] [InlineData(0x1150)]
    public async Task A980ReceiverWithAnotherDeviceInItsSlotsShowsNothing(int other)
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SlotList((1, other))], [Battery(1, 0, 50)]);
        var hid = new BhPathTransport(Layout(0x1131, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Single(rx.FeaturesSent);
    }

    [Fact]
    public async Task Ek75ReceiverDoesNotTakeAnA980InItsSlots()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SlotList((1, 0x1148))], [Battery(1, 0, 50)]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Single(rx.FeaturesSent);
    }

    [Fact]
    public async Task TwoTogranCollectionsOnOneIdAreAmbiguousAndNotOpened()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] twice = [.. Layout(0x0046, "a"), Info(0x260d, 0x0046, "b", 0x000c, 0x0001, 3)];
        var hid = new BhPathTransport(twice, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    private static byte[] A84Reply(int level, int marker = 1) { var r = new byte[65]; r[5] = (byte)level; r[15] = (byte)marker; return r; }

    [Fact]
    public async Task A84ReadsItsKeyboardCollectionAfterThreeDiscardedReads()
    {
        var clock = new BhFakeClock();
        var a84 = new BhScriptHid(clock, [A84Reply(11), A84Reply(12), A84Reply(13), A84Reply(0, 0), A84Reply(64)]);
        var hid = new BhPathTransport(Layout(0x0022, "a84-vendor"), new Dictionary<string, IHidDevice> { ["a84-vendor-kbd"] = a84 });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:0022", "DAREU A84", 64, false, "keyboard"), (s.Key, s.Name, s.Level, s.ChargingKnown, s.Kind));
        Assert.Equal([Pad(Bytes(0, 0x04, 0xf6), 65)], a84.FeaturesSent);
        Assert.Equal(5, a84.FeatureReads.Count);
        Assert.Equal(["a84-vendor-kbd"], hid.Opened);
    }

    [Fact]
    public async Task A84WithoutAMarkedReplyOrOnAnotherInterfaceShowsNothing()
    {
        var clock = new BhFakeClock();
        var silent = new BhScriptHid(clock, [A84Reply(11), A84Reply(12), A84Reply(13), A84Reply(50, 0), A84Reply(50, 0), A84Reply(50, 0)]);
        var hid = new BhPathTransport(Layout(0x0022, "a"), new Dictionary<string, IHidDevice> { ["a-kbd"] = silent });
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(6, silent.FeatureReads.Count);
        var elsewhere = new BhPathTransport([Info(0x260d, 0x0022, "k1", 0x0001, 0x0006, 1)], new Dictionary<string, IHidDevice>());
        Assert.Empty(await new DareuKeyboardProvider(elsewhere, clock).PollAsync());
        Assert.Empty(elsewhere.Opened);
        Assert.Null(DareuKeyboardProvider.ParseA84(A84Reply(101)));
    }

    // Husky Nomadic (Husky HTG800) on DAREU's receiver 260D:0042, device pid 0101 in its slot. The
    // reporter's test build sent report-0 requests (sizes 7 and 3) on interface 3's 000C:0001 and its
    // Diagnostics printed the replies without their report-ID byte; here that byte (00) is put back.
    // battery: "12 03 07 80 00 00 01 1c 64 00" (status 1 = charging, level 0x1c = 28 of 0x64 = 100)
    private static readonly byte[] ReporterBattery = Pad(Bytes(0x00, 0x12, 0x03, 0x07, 0x80, 0x00, 0x00, 0x01, 0x1c, 0x64, 0x00), 65);
    // "report 00: 1 slot(s); connected: slot 1 pid 0101", in the slot-list layout: count [7], then present, pid hi, pid lo.
    private static readonly byte[] ReporterSlots = Pad(Bytes(0x00, 0x02, 0x07, 0x00, 0xa0, 0x00, 0x00, 0x01, 0x01, 0x01, 0x01), 65);
    private static byte[] Report0List => Pad(Bytes(0x00, 0x00, 0x07, 0x00, 0xa0), 65);
    private static byte[] Report0Battery(int slot) => Pad(Bytes(0x00, slot << 4, 0x03, 0x07, 0x80), 65);

    // The reporter's receiver, in Diagnostics order: 000C:0001 on interface 2 comes before interface 3's.
    private static HidDeviceInfo[] ReporterLayout() =>
    [
        Info(0x260d, 0x0042, "if0", 0x0001, 0x0002, 0),
        Info(0x260d, 0x0042, "if1", 0x0001, 0x0006, 1),
        Info(0x260d, 0x0042, "if2-kbd", 0x0001, 0x0006, 2),
        Info(0x260d, 0x0042, "if2", 0x000c, 0x0001, 2),
        Info(0x260d, 0x0042, "if2-system", 0x0001, 0x0080, 2),
        Info(0x260d, 0x0042, "if2-vendor-a", 0xff00, 0x0001, 2),
        Info(0x260d, 0x0042, "if2-vendor-b", 0xff00, 0x0001, 2),
        Info(0x260d, 0x0042, "if3", 0x000c, 0x0001, 3),
        Info(0x260d, 0x0042, "if4-digitizer", 0x000d, 0x0004, 4),
        Info(0x260d, 0x0042, "if4", 0x0001, 0x000e, 4),
    ];

    [Fact]
    public async Task ReporterLayoutReadsTheHuskyNomadicOnInterface3WithReportZeroWhenReport0AGetsNoAnswer()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [], [ReporterSlots], [ReporterBattery]);   // 0A: no reply at all
        var interface2 = new BhScriptHid(clock, [], [ReporterSlots], [ReporterBattery]);
        var hid = new BhPathTransport(ReporterLayout(), new Dictionary<string, IHidDevice> { ["if3"] = rx, ["if2"] = interface2 });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:0042:0101", "Husky Nomadic", 28, true, true, "2.4 GHz receiver", "keyboard", "dareu"),
            (s.Key, s.Name, s.Level, s.Charging, s.ChargingKnown, s.Via, s.Kind, s.Source));
        Assert.Equal(["if3"], hid.Opened);
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), Report0List, Report0Battery(1)], rx.FeaturesSent);
        Assert.Equal([((byte)0x0a, 65), ((byte)0x00, 65), ((byte)0x00, 65)], rx.FeatureReads);
    }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task AReceiverThatRefusesReport0AIsReadWithReportZero(bool nativeErrors)
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [ReporterSlots], [ReporterBattery]);
        var hid = new BhPathTransport(ReporterLayout(), new Dictionary<string, IHidDevice> { ["if3"] = new RefusesReport0A(rx) });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock, nativeWriteErrorsAsNegative: nativeErrors).PollAsync());
        Assert.Equal(("dareu:260d:0042:0101", 28, true), (s.Key, s.Level, s.Charging));
        Assert.Equal([Report0List, Report0Battery(1)], rx.FeaturesSent);
    }

    [Fact]
    public async Task TheFormThatAnsweredIsKeptUntilTheReceiverDisappears()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [], [ReporterSlots], [ReporterBattery], [ReporterSlots], [ReporterBattery], [], [ReporterSlots], [ReporterBattery]);
        var hid = new BhPathTransport(ReporterLayout(), new Dictionary<string, IHidDevice> { ["if3"] = rx });
        var provider = new DareuKeyboardProvider(hid, clock);
        Assert.Equal(28, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(3, rx.FeaturesSent.Count);
        Assert.Equal(28, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal([Report0List, Report0Battery(1)], rx.FeaturesSent[3..]);          // no report-0A request again
        hid.Infos = [];                                                                  // receiver unplugged
        Assert.Empty(await provider.PollAsync());
        hid.Infos = ReporterLayout();
        Assert.Equal(28, Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), Report0List, Report0Battery(1)], rx.FeaturesSent[5..]);
    }

    [Fact]
    public void ReporterBytesParseOnlyInTheReportZeroForm()
    {
        Assert.Equal((28, true), DareuKeyboardProvider.ParseTogranBattery(ReporterBattery, 0x00));
        Assert.Null(DareuKeyboardProvider.ParseTogranBattery(ReporterBattery));
        Assert.Equal([(1, (ushort)0x0101)], DareuKeyboardProvider.ParseSlots(ReporterSlots, 0x00));
        Assert.Empty(DareuKeyboardProvider.ParseSlots(ReporterSlots));
        Assert.Null(DareuKeyboardProvider.ParseTogranBattery(Battery(1, 1, 28), 0x00));   // a 0A reply is not a report-0 reply
        Assert.Equal(Report0List, DareuKeyboardProvider.TogranForm.Report0.SlotListRequest());
        Assert.Equal(Report0Battery(1), DareuKeyboardProvider.TogranForm.Report0.BatteryRequest(1));
        Assert.Equal(Bytes(0x0a, 0x00, 6, 0x00, 0xa0), DareuKeyboardProvider.TogranForm.Classic.SlotListRequest()[..5]);
        Assert.Equal(Bytes(0x0a, 0x20, 4, 0x07, 0x80), DareuKeyboardProvider.TogranForm.Classic.BatteryRequest(2)[..5]);
    }

    // DAREU's web driver battery module (pages/subpage/ohid/module/batterymodule.html): status 1 or 2 is charging.
    [Theory]
    [InlineData(0, false)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, false)]
    public void BatteryStatusOneOrTwoIsCharging(int status, bool charging) =>
        Assert.Equal((50, charging), DareuKeyboardProvider.ParseTogranBattery(Battery(1, status, 50)));

    [Fact]
    public async Task ReceiverWithAnEk75ProAndAHuskyNomadicListsItsSlotsOnceAndReadsBoth()
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SlotList((1, 0x0101), (1, 0x0046))], [Battery(1, 0, 55)], [Battery(2, 2, 77)]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = await new DareuKeyboardProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("dareu:260d:0042:0101", "Husky Nomadic", 55, false), ("dareu:260d:0042:0046", "DAREU EK75 Pro", 77, true) },
            s.Select(x => (x.Key, x.Name, x.Level ?? -1, x.Charging)).ToArray());
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), DareuKeyboardProvider.TogranRequest(1, 4, 0x07, 0x80), DareuKeyboardProvider.TogranRequest(2, 4, 0x07, 0x80)], rx.FeaturesSent);
        Assert.Equal(["rx"], hid.Opened);
    }

    [Fact]
    public async Task AnEk75ProOnItsCableStillLetsTheReceiverReadAHuskyNomadic()
    {
        var clock = new BhFakeClock();
        var cable = new BhScriptHid(clock, [Battery(0, 0, 40, 50)]);
        var rx = new BhScriptHid(clock, [SlotList((1, 0x0046), (1, 0x0101))], [Battery(2, 1, 64)], [Battery(1, 0, 10)]);
        var hid = new BhPathTransport([.. Layout(0x0042, "rx"), .. Layout(0x0046, "cable")], new Dictionary<string, IHidDevice> { ["rx"] = rx, ["cable"] = cable });
        var s = await new DareuKeyboardProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("dareu:260d:0042:0046", 80, false, "USB cable"), ("dareu:260d:0042:0101", 64, true, "2.4 GHz receiver") },
            s.Select(x => (x.Key, x.Level ?? -1, x.Charging, x.Via)).ToArray());
        Assert.Equal([DareuKeyboardProvider.TogranRequest(0, 6, 0x00, 0xa0), DareuKeyboardProvider.TogranRequest(2, 4, 0x07, 0x80)], rx.FeaturesSent);
        Assert.Equal(["cable", "rx"], hid.Opened);
    }

    [Theory]
    [InlineData(0x0100)] [InlineData(0x0102)] [InlineData(0x1131)]
    public async Task ReceiverSlotWithAnotherDevicePidIsNotRead(int other)
    {
        var clock = new BhFakeClock();
        var rx = new BhScriptHid(clock, [SlotList((1, other))], [Battery(1, 0, 50)]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Single(rx.FeaturesSent);
    }

    // #960 review: replies echo their slot in the high nibble of byte 1. A late slot-1 battery reply read after the
    // slot-2 request is skipped and the exchange keeps reading until slot 2's own reply, in both report forms.
    private static byte[] As(byte reportId, byte[] reply) { var r = (byte[])reply.Clone(); r[0] = reportId; return r; }

    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task ALateReplyForAnotherSlotIsNotTakenAsTheAskedSlotsReading(bool report0)
    {
        var clock = new BhFakeClock(); byte id = report0 ? (byte)0x00 : (byte)0x0a;
        var list = As(id, SlotList((1, 0x0101), (1, 0x0046)));
        byte[][][] batches = [[list], [As(id, Battery(1, 0, 55))], [As(id, Battery(1, 0, 55)), As(id, Battery(2, 2, 77))]];
        var rx = new BhScriptHid(clock, report0 ? [[], .. batches] : batches);   // report 0: 0A gets no reply first
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = rx });
        var s = await new DareuKeyboardProvider(hid, clock).PollAsync();
        Assert.Equal(new[] { ("dareu:260d:0042:0101", 55, false), ("dareu:260d:0042:0046", 77, true) },
            s.Select(x => (x.Key, x.Level ?? -1, x.Charging)).ToArray());
        Assert.False(DareuKeyboardProvider.IsTogranReplyTo(As(id, Battery(1, 0, 55)), DareuKeyboardProvider.TogranRequest(id, 2, 4, 0x07, 0x80)));
        Assert.True(DareuKeyboardProvider.IsTogranReplyTo(ReporterBattery, DareuKeyboardProvider.TogranForm.Report0.BatteryRequest(1)));
    }

    [Fact]
    public async Task AFailingSlotOnlyLosesThatSlotsKeyboard()
    {
        var clock = new BhFakeClock();
        var inner = new BhScriptHid(clock, [SlotList((1, 0x0101), (1, 0x0046))], [Battery(1, 0, 55)], [Battery(2, 1, 77)]);
        var hid = new BhPathTransport(Layout(0x0042, "rx"), new Dictionary<string, IHidDevice> { ["rx"] = new FailsSlot(inner, 1) });
        var s = Assert.Single(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Equal(("dareu:260d:0042:0046", 77, true), (s.Key, s.Level, s.Charging));
        Assert.Equal(3, inner.FeaturesSent.Count);
    }

    [Fact]
    public async Task ReceiverWithTwoConsumerCollectionsAndNoneOnInterface3IsNotOpened()
    {
        var clock = new BhFakeClock();
        HidDeviceInfo[] twice = [Info(0x260d, 0x0042, "a", 0x000c, 0x0001, 1), Info(0x260d, 0x0042, "b", 0x000c, 0x0001, 2)];
        var hid = new BhPathTransport(twice, new Dictionary<string, IHidDevice>());
        Assert.Empty(await new DareuKeyboardProvider(hid, clock).PollAsync());
        Assert.Empty(hid.Opened);
    }

    // A receiver whose read fails after one slot's battery request (that slot's exchange only).
    private sealed class FailsSlot(IHidDevice inner, int slot) : IHidDevice
    {
        private bool failing;
        public int Write(ReadOnlySpan<byte> report) => inner.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) { failing = report[3] == 0x07 && report[1] >> 4 == slot; return inner.SendFeatureReport(report); }
        public byte[] GetFeatureReport(byte reportId, int length) => failing ? throw new IOException("slot read failed") : inner.GetFeatureReport(reportId, length);
        public byte[] Read(int length, int timeoutMilliseconds) => inner.Read(length, timeoutMilliseconds);
        public void SetNonBlocking(bool nonBlocking) => inner.SetNonBlocking(nonBlocking);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() => inner.Dispose();
    }

    // Windows refusing a report ID the collection does not declare: the send fails.
    private sealed class RefusesReport0A(IHidDevice inner) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => inner.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => report[0] == 0x0a ? throw new IOException("refused") : inner.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte reportId, int length) => reportId == 0x0a ? throw new IOException("refused") : inner.GetFeatureReport(reportId, length);
        public byte[] Read(int length, int timeoutMilliseconds) => inner.Read(length, timeoutMilliseconds);
        public void SetNonBlocking(bool nonBlocking) => inner.SetNonBlocking(nonBlocking);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() => inner.Dispose();
    }
}
