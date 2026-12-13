using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// tests/test_device_553_eightbitdo_3c.py and the Ultimate3cTest part of tests/test_xinput.py (#553).
// The first 32 bytes are the reporter's own probe output at 57 %:
//   02 05 00 00 c0 00 2e 00 21 50 2e 00 00 00 00 00 00 00 66 20 00 39 64 00 00 00 d6 02 4c ad f8 50
// The probe printed only that prefix, so the rest of the 46-byte payload is not known: the tail is
// zero-filled and the CRC recomputed in Full(). The CRC routine is pinned against a known vector.
public sealed class Device553EightbitdoUltimate3cTests
{
    private static byte[] H(string text) => Convert.FromHexString(text.Replace(" ", ""));
    private static readonly byte[] Prefix = H("02 05 00 00 c0 00 2e 00 21 50 2e 00 00 00 00 00 00 00 66 20 00 39 64 00 00 00 d6 02 4c ad f8 50");
    private static byte[] Full(int? level = null, int? crc = null)
    {
        var r = new byte[64]; Prefix.CopyTo(r, 0);
        if (level is int l) r[21] = (byte)l;
        int stored = crc ?? Eightbitdo3cBatteryReader.Crc16Modbus(r.AsSpan(18, r[6]));
        r[8] = (byte)(stored & 0xFF); r[9] = (byte)(stored >> 8);
        return r;
    }
    private static readonly byte[] Reply = Full();
    private static HidDeviceInfo Collection(string path = "vendor", ushort pid = Eightbitdo3cBatteryReader.Pid, ushort page = Eightbitdo3cBatteryReader.Page, ushort usage = Eightbitdo3cBatteryReader.Usage) =>
        ScriptedHidTransport.Info(path, Eightbitdo3cBatteryReader.Vid, pid, page, usage, 1, "8BitDo Ultimate 3C+ Wireless Controller");

    [Fact]
    public void TheProbeReplyIsAReading()
    {
        var got = Eightbitdo3cBatteryReader.ParseAnswer(Reply);
        Assert.NotNull(got);
        Assert.Equal(57, got.Level); Assert.Equal("8BitDo Ultimate 3C+", got.Name);
        Assert.False(got.Charging); Assert.False(got.ChargingKnown);
    }

    [Fact]
    public void TheBytesTheProbePrintedAreReadAtTheSameOffsets()
    {
        Assert.Equal(0x2E, Reply[6]);
        Assert.Equal(new byte[] { 0x66, 0x20 }, Reply[18..20]);
        Assert.Equal(0x39, Reply[21]);
        Assert.Equal(new byte[] { 0x21, 0x50 }, Prefix[8..10]);
        Assert.Equal(0x2066, Eightbitdo3cBatteryReader.PadPid(Reply));
    }

    [Fact]
    public void TheCrcIsCrc16Modbus() => Assert.Equal(0x4B37, Eightbitdo3cBatteryReader.Crc16Modbus("123456789"u8));

    [Fact]
    public void ACorruptReplyIsRefused() => Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(Full(57, 0x1234)));

    [Fact]
    public void APayloadThatDoesNotCoverTheLevelIsRefused()
    {
        // declared 3 bytes: the CRC would only cover the pid, leaving byte 21 unverified
        var shortCrc = Reply.ToArray(); shortCrc[6] = 3;
        int stored = Eightbitdo3cBatteryReader.Crc16Modbus(shortCrc.AsSpan(18, 3));
        shortCrc[8] = (byte)(stored & 0xFF); shortCrc[9] = (byte)(stored >> 8);
        Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(shortCrc));
    }

    [Fact]
    public void ATruncatedReadIsRefused()
    {
        Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(Reply[..22]));
        var cut = Reply.ToArray(); cut[6] = 46;
        Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(cut[..40]));
    }

    [Theory]
    [InlineData(0)] [InlineData(101)]
    public void ALevelOutsideOneToOneHundredIsNotAReading(int level) => Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(Full(level)));

    [Theory]
    [InlineData(0x04)] [InlineData(0x05)]
    public void BothAnswerIdsAreAccepted(byte id)
    { var r = Reply.ToArray(); r[1] = id; Assert.NotNull(Eightbitdo3cBatteryReader.ParseAnswer(r)); }

    [Fact]
    public void AnotherFrameIsNotAnAnswer()
    {
        Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer(H("02 04 04 00 21 01 06 00 00 00")));
        Assert.Null(Eightbitdo3cBatteryReader.ParseAnswer([]));
    }

    [Fact]
    public void TheRequestIsTheByteSequenceV2Sends() =>
        Assert.Equal(new byte[] { 0x81, 0x85, 0xC0 }.Concat(new byte[61]), Eightbitdo3cBatteryReader.Frame(Eightbitdo3cBatteryReader.Query));

    private static (ControllerBatteryReading? Got, List<string> Diag, ScriptedHidTransport Hid, ScriptedHidDevice Device) RunRead(byte[][] replies, params HidDeviceInfo[] infos)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(infos.Length == 0 ? [Collection()] : infos) { Clock = clock };
        var device = new ScriptedHidDevice([[], .. replies]);   // nothing queued: the drain stops at once
        hid.Next.Enqueue(device);
        var diag = new List<string>();
        return (new Eightbitdo3cBatteryReader(hid, clock).ReadConnected(diag), diag, hid, device);
    }

    [Fact]
    public void ALiveControllerIsRead()
    {
        var (got, diag, _, device) = RunRead([Reply]);
        Assert.Equal(57, got!.Level);
        var write = Assert.Single(device.Writes); Assert.Equal(64, write.Length);
        Assert.Contains("controller pid 0x2066", string.Join("\n", diag));
        Assert.Equal(1, device.Closed);
    }

    [Fact]
    public void ASilentDongleReportsNothing()
    {
        var (got, diag, _, device) = RunRead([]);
        Assert.Null(got);
        Assert.Contains("no answer within 0.50 s", string.Join("\n", diag));
        Assert.All(device.ReadCalls.Skip(1), call => Assert.InRange(call.Timeout, 1, 50));
    }

    [Fact]
    public void AnIdleDongleHasNoCollection()
    {
        var (got, diag, hid, _) = RunRead([Reply], Collection(pid: Eightbitdo3cBatteryReader.IdlePid));
        Assert.Null(got);
        Assert.Contains("no 0xFFA0:0x0001 collection", string.Join("\n", diag));
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public void UnrelatedFramesAreSkipped()
    {
        var (got, diag, _, _) = RunRead([H("02 01 00 00 00 00"), Reply]);
        Assert.Equal(57, got!.Level);
        Assert.Contains("other frame skipped", string.Join("\n", diag));
    }

    [Fact]
    public void TheXinputCollectionIsNeverOpened()
    {
        var (got, _, hid, _) = RunRead([Reply], Collection("xinput", page: 0x0001, usage: 0x0005), Collection());
        Assert.Equal(new[] { "vendor" }, hid.Opened);
        Assert.Equal(57, got!.Level);
    }

    // --- test_xinput.py Ultimate3cTest: the 3C+ dongle supplies the level for the slot it occupies

    private sealed class Source(ControllerSnapshot snapshot) : IControllerSnapshotSource
    { public Task<ControllerSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(snapshot); }
    private static WgiReading Report(ushort vid, ushort pid, int remain, int full) =>
        new(vid, pid, "Dispositivo de juego  compatible con HID", false, "Discharging", remain, full);

    [Fact]
    public async Task TheDongleReadingIsUsedForTheOneSlot()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], Reply));
        var source = new Source(new([new(0, true, 1, 0)], [Report(0x2DC8, 0x2069, 1000, 1000)]));
        var res = await new ControllerProvider(source, hid, clock).PollAsync();
        Assert.Equal(new[] { ("8BitDo Ultimate 3C+", (int?)57) }, res.Select(r => (r.Name, r.Level)));
        Assert.False(res[0].ChargingKnown);
    }

    [Fact]
    public async Task NoAnswerShowsNoLevelRatherThanThePlaceholder()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        var source = new Source(new([new(0, true, 1, 0)], [Report(0x2DC8, 0x2069, 1000, 1000)]));
        var res = await new ControllerProvider(source, hid, clock).PollAsync();
        var only = Assert.Single(res);
        Assert.Null(only.Level); Assert.False(only.ChargingKnown); Assert.Equal("state.unreported", only.UiMessage);
    }

    [Fact]
    public async Task AnIdleDongleNextToAnotherPadIsNotAsked()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        var source = new Source(new([new(0, true, 3, 3)], [Report(0x2DC8, 0x2069, 1000, 1000), Report(0x045E, 0x0B12, 800, 1000)]));
        await new ControllerProvider(source, hid, clock).PollAsync();
        Assert.Empty(hid.Opened);
    }

    // --- next to other pads (Python PR #721, test build 2's diagnostics): XInputGetCapabilitiesEx
    // gave no ids; slot 0 "wired" (the 3C+ on its dongle), slot 1 "alkaline" (an Xbox pad on its
    // wireless adapter); Windows.Gaming.Input listed both with remain=full=1000.

    private const byte Wired = 1, Alkaline = 2, Nimh = 3;
    private static readonly WgiReading Dongle3c = Named(0x2DC8, 0x2069, "Xbox 360 Controller for Windows");
    private static readonly WgiReading XboxPad = Named(0x045E, 0x0B12, "Xbox One Game Controller");
    private static WgiReading Named(ushort vid, ushort pid, string name, int remain = 1000) => new(vid, pid, name, true, "Discharging", remain, 1000);
    private static XInputReading Slot(int slot, byte type, byte grade) => new(slot, true, type, grade);

    private static async Task<(IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus> Res, ControllerProvider Provider, ScriptedHidTransport Hid)> PollPads(
        XInputReading[] slots, WgiReading[] reports, bool answers = true, int level = 57)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Collection()) { Clock = clock };
        if (answers) hid.Next.Enqueue(new ScriptedHidDevice([], Full(level)));
        var provider = new ControllerProvider(new Source(new(slots, reports)), hid, clock);
        return (await provider.PollAsync(), provider, hid);
    }
    private static (string Key, string Name, int? Level)[] Rows(IReadOnlyList<HaloBattery.Core.Abstractions.DeviceStatus> res) =>
        res.Select(r => (r.Key, r.Name, r.Level)).ToArray();

    [Fact]
    public async Task WithAnXboxPadEachKeepsItsOwnNameAndLevel()
    {
        var (res, provider, hid) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3)], [Dongle3c, XboxPad]);
        Assert.Equal(new[] { ("xinput:0", "8BitDo Ultimate 3C+", (int?)57), ("xinput:1", "Xbox One Game Controller", (int?)100) }, Rows(res));
        Assert.False(res[0].ChargingKnown);                    // the dongle's answer has no charging flag
        Assert.True(res[1].ChargingKnown);
        Assert.Equal(new[] { "vendor" }, hid.Opened);         // only the dongle's 0xFFA0 collection
        Assert.Contains(provider.Diagnostics, line => line.Contains("the only \"wired\" slot"));
    }

    [Fact]
    public async Task TheSlotOrderDoesNotMatter()
    {
        var (res, _, _) = await PollPads([Slot(0, Alkaline, 2), Slot(1, Wired, 3)], [XboxPad, Dongle3c]);
        Assert.Equal(new[] { ("xinput:0", "Xbox One Game Controller", (int?)55), ("xinput:1", "8BitDo Ultimate 3C+", (int?)57) }, Rows(res));
    }

    [Fact]
    public async Task TwoWiredSlotsNameNeitherAndTheDongleIsNotAsked()
    {
        var (res, _, hid) = await PollPads([Slot(0, Wired, 3), Slot(1, Wired, 3)], [Dongle3c, XboxPad]);
        Assert.Equal(new[] { "Gamepad 1", "Gamepad 2" }, res.Select(r => r.Name));
        Assert.Equal(new int?[] { null, null }, res.Select(r => r.Level));
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AnIdle3cDongleNextToAWiredPadNamesNothing()
    {
        var (res, _, hid) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3)], [Named(0x2DC8, Eightbitdo3cBatteryReader.IdlePid, "Xbox 360 Controller for Windows"), XboxPad]);
        Assert.Empty(hid.Opened);
        Assert.DoesNotContain("8BitDo Ultimate 3C+", res.Select(r => r.Name));
    }

    [Fact]
    public async Task APadOnAUsbCableIsNotTakenForThe3c()
    {
        var (res, _, hid) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3)], [XboxPad, Named(0x045E, 0x0B13, "Xbox Wireless Controller", 800)]);
        Assert.Empty(hid.Opened);
        Assert.DoesNotContain("8BitDo Ultimate 3C+", res.Select(r => r.Name));
        Assert.Equal(new[] { "Gamepad 1", "Gamepad 2" }, res.Select(r => r.Name));
    }

    [Fact]
    public async Task AnotherEightbitdoDongleListedNamesNothing()
    {
        var (res, _, hid) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3)], [Dongle3c, XboxPad, Named(0x2DC8, 0x310B, "8BitDo Ultimate 2")]);
        Assert.Empty(hid.Opened);
        Assert.DoesNotContain("8BitDo Ultimate 3C+", res.Select(r => r.Name));
    }

    [Fact]
    public async Task The3cNotAnsweringKeepsItsNameWithoutALevel()
    {
        var (res, provider, _) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3)], [Dongle3c, XboxPad], answers: false);
        Assert.Equal(new[] { ("xinput:0", "8BitDo Ultimate 3C+", (int?)null), ("xinput:1", "Xbox One Game Controller", (int?)100) }, Rows(res));
        Assert.False(res[0].Charging); Assert.False(res[0].ChargingKnown); Assert.Equal("state.unreported", res[0].UiMessage);
        Assert.Contains(provider.Diagnostics, line => line.Contains("did not answer its dongle"));
    }

    [Fact]
    public async Task WithTwoOtherPadsOnlyThe3cIsNamed()
    {
        var (res, _, _) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 3), Slot(2, Nimh, 1)], [Dongle3c, XboxPad, Named(0x045E, 0x0B13, "Xbox Wireless Controller")]);
        Assert.Equal(new[] { ("xinput:0", "8BitDo Ultimate 3C+", (int?)57), ("xinput:1", "Gamepad 1", (int?)100), ("xinput:2", "Gamepad 2", (int?)20) }, Rows(res));
    }

    [Fact]
    public async Task TheOtherPadIsNotNamedFromAnUntrustedVendorReport()
    {
        // a third-party Xbox-protocol pad (#596's 2c16:a2b3): its vendor is not one whose Windows
        // identity names a pad, so it keeps the generic name - unnumbered, nothing else reads the same
        var (res, _, _) = await PollPads([Slot(0, Wired, 3), Slot(1, Alkaline, 2)], [Dongle3c, Named(0x2C16, 0xA2B3, "Xbox One Game Controller")]);
        Assert.Equal(new[] { ("xinput:0", "8BitDo Ultimate 3C+", (int?)57), ("xinput:1", "Gamepad", (int?)55) }, Rows(res));
    }

    [Fact]
    public async Task TheOtherPadTakesItsReportsDisplayName()
    {
        // the same normalisation as a single pad's name: Windows' generic Xbox names read "Xbox controller"
        var (res, _, _) = await PollPads([Slot(0, Alkaline, 1), Slot(1, Wired, 3)], [Named(0x045E, 0x0B12, "Xbox Wireless Controller"), Dongle3c]);
        Assert.Equal(new[] { ("xinput:0", "Xbox controller", (int?)20), ("xinput:1", "8BitDo Ultimate 3C+", (int?)57) }, Rows(res));
    }

    [Fact]
    public async Task ASlotWhoseBatteryQueryFailedIsNotCountedAsWired()
    {
        // type byte 1 with the battery query failing is not XInput saying "wired"
        var (res, _, hid) = await PollPads([new(0, true, Wired, 3, BatteryAvailable: false), Slot(1, Alkaline, 3)], [Dongle3c, XboxPad]);
        Assert.Empty(hid.Opened);
        Assert.DoesNotContain("8BitDo Ultimate 3C+", res.Select(r => r.Name));
    }

    [Fact]
    public async Task The3csQueryFailingNextToAUsbPadNamesNeither()
    {
        // Review on #746: the 3C+'s battery query fails while an Xbox pad on a USB cable answers
        // "wired". The USB pad is then the only "wired" slot, but nothing shows the other slot is
        // wireless, so neither gets the 3C+'s name or its dongle's level.
        var (res, _, hid) = await PollPads([new(0, true, Wired, 3, BatteryAvailable: false), Slot(1, Wired, 3)],
            [Dongle3c, Named(0x045E, 0x0B12, "Xbox Wireless Controller")]);
        Assert.Empty(hid.Opened);
        Assert.Equal(new[] { "Gamepad 1", "Gamepad 2" }, res.Select(r => r.Name));
        Assert.DoesNotContain(57, res.Select(r => r.Level));
    }

    [Theory]
    [InlineData(true, (byte)0)]      // battery query answered "disconnected"
    [InlineData(true, (byte)0xFF)]   // battery query answered "unknown"
    [InlineData(false, (byte)2)]     // battery query failed: its type byte means nothing
    public void AnOtherSlotWithoutAKnownBatteryTypeNamesNothing(bool available, byte type) =>
        Assert.Equal(Ultimate3cPairing.None, ControllerProvider.PairUltimate3c(
            [Slot(0, Wired, 3), new(1, true, type, 3, BatteryAvailable: available)], [Dongle3c, XboxPad]));

    [Theory]
    [InlineData(Alkaline)]
    [InlineData(Nimh)]
    public void EveryOtherSlotWithARealBatteryTypeLetsThe3cBeNamed(byte type) =>
        Assert.Equal(0, ControllerProvider.PairUltimate3c([Slot(0, Wired, 3), Slot(1, type, 2), Slot(2, Nimh, 1)],
            [Dongle3c, XboxPad, Named(0x045E, 0x0B13, "Xbox Wireless Controller")]).Ultimate3cSlot);

    [Fact]
    public void PairingNeedsMoreThanOneSlot() =>
        Assert.Equal(Ultimate3cPairing.None, ControllerProvider.PairUltimate3c([Slot(0, Wired, 3)], [Dongle3c]));

    [Fact]
    public void NamesAreNumberedOnlyWhereTheyCollide()
    {
        Assert.Equal(new[] { "8BitDo Ultimate 3C+", "Gamepad 1", "Xbox controller", "Gamepad 2" },
            ControllerProvider.NumberCollidingNames(["8BitDo Ultimate 3C+", "Gamepad", "Xbox controller", "Gamepad"]));
        Assert.Equal(new[] { "Gamepad" }, ControllerProvider.NumberCollidingNames(["Gamepad"]));
        Assert.Equal(new[] { "Gamepad 1", "Gamepad 2", "Gamepad 3" }, ControllerProvider.NumberCollidingNames(["Gamepad", "Gamepad", "Gamepad"]));
    }
}
