using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests;

// Controllers ported from BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor) at 1f964ae1 as a
// protocol reference (GPL-3.0, clean-room): GameSir Nova / Nova Vision / T3XS / Cyclone 3 / N3S
// (gamesir.cpp), GameSir NovaPro / Tarantula Pro (gamesir_sapjoy.cpp), BEITONG KP20 / KP70
// (beitong.cpp), FlyDigi Apex 5 (flydigi.cpp) and more 8BitDo D-input ids (eightbitdo.cpp). None was
// tested on hardware by Halo.
public sealed class BatteryHubControllerPortTests
{
    private static byte[] H(string text) => Convert.FromHexString(text.Replace(" ", ""));

    private sealed class Source(ControllerSnapshot snapshot) : IControllerSnapshotSource
    { public Task<ControllerSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(snapshot); }

    // One XInput slot that XInput calls wired (type 1, the pads' own "always charging" answer), and
    // Windows.Gaming.Input's 1000/1000 placeholder for the same identity.
    private static Source OneWiredPad(ushort vid, ushort pid) =>
        new(new([new(0, true, 1, 0)], [new(vid, pid, "Xbox 360 Controller for Windows", false, "Discharging", 1000, 1000)]));

    private static HidDeviceInfo Info(string path, ushort vid, ushort pid, ushort page, ushort usage, string? product = null) =>
        ScriptedHidTransport.Info(path, vid, pid, page, usage, 0, product);

    private static async Task<(DeviceStatus Status, ScriptedHidTransport Hid, ScriptedHidDevice Device, ControllerProvider Provider)> PollOne(
        ushort vid, ushort pid, byte[][] replies, params HidDeviceInfo[] infos)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(infos) { Clock = clock };
        var device = new ScriptedHidDevice([[], .. replies]);   // the first empty read ends the drain
        hid.Next.Enqueue(device);
        var provider = new ControllerProvider(OneWiredPad(vid, pid), hid, clock);
        var status = Assert.Single(await provider.PollAsync());
        return (status, hid, device, provider);
    }

    // ---- GameSir FF7A "device info" (gamesir.cpp; frames as in BatteryHub's gamesir_driver_test.cpp)

    private static byte[] NovaReply(byte level) { var r = new byte[64]; r[0] = 0x01; r[18] = level; return r; }
    private static byte[] Cyclone3Reply(byte battery, byte charge) { var r = new byte[64]; r[0] = 0x20; r[2] = 0x23; r[21] = battery; r[22] = charge; return r; }
    // The pads' vendor collection next to a collection that must never be touched.
    private static HidDeviceInfo[] GameSirLayout(ushort pid, ushort page = GamesirVendorBatteryReader.NovaPage, string? product = null) =>
        [Info("gamepad", 0x3537, pid, 0x0001, 0x0005, product), Info("vendor", 0x3537, pid, page, 0x0001, product), Info("other", 0x3537, pid, 0xFFF0, 0x0040, product)];

    [Theory]
    [InlineData(0x1098, 42, "2.4 GHz receiver")]
    [InlineData(0x100F, 0, "USB cable")]
    [InlineData(0x1040, 100, "2.4 GHz receiver")]
    public async Task NovaLevelIsReadFromTheFf7aCollectionOnly(int pid, int level, string via)
    {
        var (status, hid, device, _) = await PollOne(0x3537, (ushort)pid, [H("f4 00 00 00"), NovaReply((byte)level)], GameSirLayout((ushort)pid));
        Assert.Equal(("GameSir Nova", (int?)level, false, true), (status.Name, status.Level, status.Charging, status.ChargingKnown));
        Assert.Equal(new[] { "vendor" }, hid.Opened);
        Assert.Equal(new byte[] { 0x00, 0x01, 0x01 }, Assert.Single(device.Writes));
        Assert.Equal(1, device.Closed);
        Assert.Equal(via, GamesirVendorBatteryReader.ModelFor(pid)!.Via);
    }

    [Fact]
    public async Task NovaChargingByteNeverInventsOrCarriesOverALevel()
    {
        // Review on #791: the Nova answer names no pad, so a level read on battery cannot be tied to the
        // pad that later says "charging" in the same slot (another Nova may have taken it in between).
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x100F)) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], NovaReply(0xFF)));
        var provider = new ControllerProvider(OneWiredPad(0x3537, 0x100F), hid, clock);
        var first = Assert.Single(await provider.PollAsync());
        Assert.Null(first.Level); Assert.True(first.Charging); Assert.Equal("state.charging_level_unknown", first.UiMessage);

        hid.Next.Enqueue(new ScriptedHidDevice([], NovaReply(70)));
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);
        hid.Next.Enqueue(new ScriptedHidDevice([], NovaReply(0xFF)));
        var charging = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)null, true, "state.charging_level_unknown"), (charging.Level, charging.Charging, charging.UiMessage));
        Assert.False(charging.UiParams.ContainsKey("level"));
    }

    [Theory]
    [InlineData(0x10BD, 0x80 | 55, "GameSir Nova Vision", 55, true)]
    [InlineData(0x1141, 30, "GameSir Nova Vision", 30, false)]
    [InlineData(0x105A, 42, "GameSir T3XS", 42, false)]
    [InlineData(0x10BE, 0x80 | 100, "GameSir T3XS", 100, true)]
    public async Task NovaVisionAndT3xsCarryChargingInBitSeven(int pid, int value, string name, int level, bool charging)
    {
        var (status, _, _, _) = await PollOne(0x3537, (ushort)pid, [NovaReply((byte)value)], GameSirLayout((ushort)pid));
        Assert.Equal((name, (int?)level, charging), (status.Name, status.Level, status.Charging));
    }

    [Fact]
    public async Task ABitSevenLevelAbove100IsNotAReading()
    {
        // 0xFF is 127 % on these pads: the slot keeps Halo's existing "not reported" state.
        var (status, _, _, _) = await PollOne(0x3537, 0x10BE, [NovaReply(0xFF)], GameSirLayout(0x10BE));
        Assert.Null(status.Level); Assert.Equal("state.unreported", status.UiMessage);
    }

    [Fact]
    public async Task Cyclone3BaseInfoSkipsStateFramesAndWrongLengths()
    {
        var state = NovaReply(0); state[0] = 0xF4;
        var wrongLength = Cyclone3Reply(50, 0); wrongLength[2] = 0x22;
        var (status, hid, device, _) = await PollOne(0x3537, 0x10EF, [state, wrongLength, Cyclone3Reply(101, 0), Cyclone3Reply(77, 1)], GameSirLayout(0x10EF));
        Assert.Equal(("GameSir Cyclone 3", (int?)77, true), (status.Name, status.Level, status.Charging));
        Assert.Equal(new byte[] { 0x00, 0x20, 0x00, 0x04, 0x24 }, Assert.Single(device.Writes));
        Assert.Equal(new[] { "vendor" }, hid.Opened);
    }

    [Fact]
    public async Task N3sUsesTheCyclone3Query()
    {
        var (status, _, device, _) = await PollOne(0x3537, 0x10E8, [Cyclone3Reply(30, 0)], GameSirLayout(0x10E8));
        Assert.Equal(("GameSir N3S", (int?)30, false), (status.Name, status.Level, status.Charging));
        Assert.Equal(GamesirVendorBatteryReader.Cyclone3Request, Assert.Single(device.Writes));
    }

    [Fact]
    public async Task ASilentPadIsNotZeroAndTheWaitIsBounded()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x10ED)) { Clock = clock };
        var device = new ScriptedHidDevice();
        hid.Next.Enqueue(device);
        var status = Assert.Single(await new ControllerProvider(OneWiredPad(0x3537, 0x10ED), hid, clock).PollAsync());
        Assert.Null(status.Level);
        Assert.InRange(clock.Now - 1000, 0.79, 0.9);
        Assert.All(device.ReadCalls.Skip(1), call => Assert.InRange(call.Timeout, 1, 50));
    }

    [Theory]
    [InlineData(0x10ED, GamesirVendorBatteryReader.SapjoyPage)]   // a Cyclone 3 is asked on FF7A only
    [InlineData(0x103E, GamesirVendorBatteryReader.NovaPage)]     // a SAPJoy pad is asked on FFA0 only
    [InlineData(0x1142, GamesirVendorBatteryReader.NovaPage)]     // not a pad BatteryHub reads this way
    [InlineData(0x100B, GamesirVendorBatteryReader.NovaPage)]     // Cyclone 2 stays with its own FFF0 reader
    public async Task OtherIdsAndCollectionsAreNotOpened(int pid, ushort page)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport([Info("vendor", 0x3537, (ushort)pid, page, 0x0001)]) { Clock = clock };
        await new ControllerProvider(OneWiredPad(0x3537, (ushort)pid), hid, clock).PollAsync();
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task TwoSlotsNeverPairAVendorAnswerWithASlot()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x1098)) { Clock = clock };
        var source = new Source(new([new(0, true, 3, 2), new(1, true, 3, 1)], [new(0x3537, 0x1098, "Xbox 360 Controller for Windows", false, "Discharging", 1000, 1000)]));
        Assert.Equal(2, (await new ControllerProvider(source, hid, clock).PollAsync()).Count);
        Assert.Empty(hid.Opened);
    }

    // ---- GameSir SAPJoy device info (gamesir_sapjoy.cpp; reply from gamesir_sapjoy_protocol_test.cpp)

    private static byte[] SapjoyReply(byte battery)
    {
        var r = H("06 0e 0a 01 03 01 16 aa bb cc dd ee ff 00 00");
        Array.Resize(ref r, 64); r[13] = battery; return r;
    }

    [Theory]
    [InlineData(0x103E, 0x60, 96)]
    [InlineData(0x100E, 0, 0)]
    [InlineData(0x1050, 100, 100)]
    public async Task SapjoyDeviceInfoSkipsNoiseAndUsesTheProductName(int pid, int battery, int level)
    {
        var noiseCommand = SapjoyReply(0x60); noiseCommand[2] = 0x03;
        var noiseLength = SapjoyReply(0x60); noiseLength[1] = 64;
        var (status, hid, device, provider) = await PollOne(0x3537, (ushort)pid, [new byte[5], noiseCommand, noiseLength, SapjoyReply(0xD0), SapjoyReply((byte)battery)],
            GameSirLayout((ushort)pid, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro"));
        Assert.Equal(("GameSir-T4n Pro", (int?)level, false), (status.Name, status.Level, status.Charging));
        var write = Assert.Single(device.Writes);
        Assert.Equal(32, write.Length);
        Assert.Equal(new byte[] { 0x07, 0x03, 0x0A, 0x01 }, write[..4]);
        Assert.All(write[4..], b => Assert.Equal(0, b));
        Assert.Equal(new[] { "vendor" }, hid.Opened);
        Assert.Contains(provider.Diagnostics, line => line.Contains("Sapjoy:", StringComparison.Ordinal));
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("AABBCCDDEEFF", StringComparison.OrdinalIgnoreCase));
    }

    [Theory]
    [InlineData(101)]
    [InlineData(0xD0)]
    [InlineData(0xFE)]
    public async Task SapjoyInvalidBatteryNeverBecomesFullOrCharging(int value)
    {
        var frame = SapjoyReply((byte)value);
        Assert.Null(GamesirVendorBatteryReader.ParseSapjoy(frame, "x"));
        var (status, _, _, _) = await PollOne(0x3537, 0x103E, [frame],
            GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage));
        Assert.Null(status.Level);
        Assert.False(status.ChargingKnown);
        Assert.Equal("state.unreported", status.UiMessage);
    }

    [Fact]
    public async Task SapjoySilentVendorDoesNotTurnWiredAndChargingPlaceholderIntoALevel()
    {
        var source = new Source(new([new(0, true, 1, 0)], [new(0x3537, 0x103E, "Pad", false, "Charging", 1000, 1000)]));
        var status = Assert.Single(await new ControllerProvider(source).PollAsync());
        Assert.Null(status.Level);
        Assert.False(status.ChargingKnown);
        Assert.Equal("state.unreported", status.UiMessage);
    }

    [Fact]
    public async Task SapjoyLosesItsPreviousLevelAfterASilentPoll()
    {
        var (first, hid, _, provider) = await PollOne(0x3537, 0x103E, [SapjoyReply(62)],
            GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage));
        Assert.Equal(62, first.Level);
        hid.Next.Enqueue(new ScriptedHidDevice());
        Assert.Null(Assert.Single(await provider.PollAsync()).Level);

        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReply(0xFF)));
        var charging = Assert.Single(await provider.PollAsync());
        Assert.Null(charging.Level);
        Assert.Equal("state.charging_level_unknown", charging.UiMessage);
    }

    [Theory]
    [InlineData("path")]
    [InlineData("disconnect")]
    [InlineData("silence")]
    public async Task NovaForgetsAReadingWhenContinuityIsLost(string reason)
    {
        var (first, hid, _, provider) = await PollOne(0x3537, 0x100F, [NovaReply(57)], GameSirLayout(0x100F));
        Assert.Equal(57, first.Level);
        if (reason == "path") hid.Devices[1] = Info("other-pad", 0x3537, 0x100F, GamesirVendorBatteryReader.NovaPage, 1);
        else if (reason == "disconnect") provider.RecordConnections([]);
        else Assert.Null(Assert.Single(await provider.PollAsync()).Level);

        hid.Next.Enqueue(new ScriptedHidDevice([], NovaReply(0xFF)));
        var charging = Assert.Single(await provider.PollAsync());
        Assert.Null(charging.Level);
        Assert.Equal("state.charging_level_unknown", charging.UiMessage);
    }

    private static byte[] SapjoyReplyFrom(string address, byte battery)
    {
        var r = SapjoyReply(battery); H(address).CopyTo(r, 7); return r;
    }

    private sealed class SwappableSource(ControllerSnapshot snapshot) : IControllerSnapshotSource
    {
        public ControllerSnapshot Snapshot { get; set; } = snapshot;
        public Task<ControllerSnapshot> ReadAsync(CancellationToken token) => Task.FromResult(Snapshot);
    }

    // Review on #791: pad A reads 70 % on battery in slot 0; pad B (another address) takes slot 0
    // before any poll sees the slot empty and says "charging" with no percentage.
    [Fact]
    public async Task ACachedLevelIsNotShownForAnotherSapjoyPadInTheSameSlot()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro")) { Clock = clock };
        var provider = new ControllerProvider(OneWiredPad(0x3537, 0x103E), hid, clock);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 70)));
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);

        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("11 22 33 44 55 66", 0xFF)));
        var other = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)null, true, "state.charging_level_unknown"), (other.Level, other.Charging, other.UiMessage));
        Assert.False(other.UiParams.ContainsKey("level"));

        // Pad A comes back charging: pad B's poll ended A's continuity, so nothing is carried over.
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 0xFF)));
        Assert.Null(Assert.Single(await provider.PollAsync()).Level);
    }

    [Fact]
    public async Task TheSameSapjoyPadKeepsItsLevelWhileCharging()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro")) { Clock = clock };
        var provider = new ControllerProvider(OneWiredPad(0x3537, 0x103E), hid, clock);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 70)));
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 0xFF)));
        var charging = Assert.Single(await provider.PollAsync());
        Assert.Equal((70, true, "state.charging_was"), (charging.Level, charging.Charging, charging.UiMessage));
        Assert.Equal(70, charging.UiParams["level"]);
    }

    [Fact]
    public async Task ASlotSeenEmptyForgetsTheKeptLevel()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro")) { Clock = clock };
        var pad = await OneWiredPad(0x3537, 0x103E).ReadAsync(default);
        var source = new SwappableSource(pad);
        var provider = new ControllerProvider(source, hid, clock);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 70)));
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);
        source.Snapshot = new([], []);
        Assert.Empty(await provider.PollAsync());
        source.Snapshot = pad;
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 0xFF)));
        Assert.Null(Assert.Single(await provider.PollAsync()).Level);
    }

    [Theory]
    [InlineData("00 00 00 00 00 00")]
    [InlineData("ff ff ff ff ff ff")]
    public async Task AnAddressThatNamesNoPadKeepsNoLevel(string address)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro")) { Clock = clock };
        var provider = new ControllerProvider(OneWiredPad(0x3537, 0x103E), hid, clock);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom(address, 70)));
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom(address, 0xFF)));
        Assert.Null(Assert.Single(await provider.PollAsync()).Level);
    }

    // A level another source read for an earlier pad in the slot (here an Xbox pad's Windows.Gaming.Input
    // 70 %) is never this vendor pad's pre-charge level either.
    [Fact]
    public async Task ALevelFromAnotherPadsWindowsReportIsNotAVendorPadsPreChargeLevel()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(GameSirLayout(0x103E, GamesirVendorBatteryReader.SapjoyPage, "GameSir-T4n Pro")) { Clock = clock };
        var source = new SwappableSource(new([new(0, true, 3, 2)], [new(0x045E, 0x0B12, "Xbox Wireless Controller", true, "Discharging", 700, 1000, -100)]));
        var provider = new ControllerProvider(source, hid, clock);
        Assert.Equal(70, Assert.Single(await provider.PollAsync()).Level);

        source.Snapshot = await OneWiredPad(0x3537, 0x103E).ReadAsync(default);
        hid.Next.Enqueue(new ScriptedHidDevice([], SapjoyReplyFrom("aa bb cc dd ee ff", 0xFF)));
        var pad = Assert.Single(await provider.PollAsync());
        Assert.Equal(((int?)null, true, "state.charging_level_unknown"), (pad.Level, pad.Charging, pad.UiMessage));
    }

    [Fact]
    public async Task SapjoyChargingCarriesNoPercentageAndABlankProductGetsTheGenericName()
    {
        var (status, _, _, _) = await PollOne(0x3537, 0x1050, [SapjoyReply(0xFF)], GameSirLayout(0x1050, GamesirVendorBatteryReader.SapjoyPage, " "));
        Assert.Equal(("GameSir controller", (int?)null, true, "state.charging_level_unknown"), (status.Name, status.Level, status.Charging, status.UiMessage));
    }

    [Theory]
    [InlineData(0)] [InlineData(13)] [InlineData(64)] [InlineData(255)]
    public void SapjoyLengthThatDoesNotCoverTheFieldsIsRefused(int length)
    {
        var r = SapjoyReply(96); r[1] = (byte)length;
        Assert.Null(GamesirVendorBatteryReader.ParseSapjoy(r, "x"));
        Assert.Null(GamesirVendorBatteryReader.ParseSapjoy(SapjoyReply(96)[..14], "x"));
    }

    [Fact]
    public void TheG7AndCycloneTwoReaderStillDoesNotClaimTheNova() =>
        Assert.False(GamesirBatteryReader.IsSupported(0x1098));   // golden gamesir.is_supported(4248) is false

    // ---- BEITONG KP20 / KP70 (beitong.cpp). BatteryHub has no beitong test file: the KP20 reply is
    // built from its documented cipher and plain layout 02 15 <level> 00 <charge>.

    private static byte[] Kp20Reply(byte level, byte charge)
    {
        var r = new byte[64];
        r[0] = 2; r[1] = BeitongBatteryReader.Encode(0x15); r[2] = BeitongBatteryReader.Encode(level); r[3] = BeitongBatteryReader.Encode(0); r[4] = BeitongBatteryReader.Encode(charge);
        return r;
    }
    private static byte[] Kp70Reply(byte level, byte charge) { var r = new byte[64]; r[0] = 2; r[1] = 0x15; r[2] = level; r[4] = charge; return r; }
    private static HidDeviceInfo[] BeitongLayout(ushort pid) =>
        [Info("gamepad", 0x20BC, pid, 0x0001, 0x0005), Info("vendor", 0x20BC, pid, 0x00FF, 0x0003), Info("other", 0x20BC, pid, 0x00FF, 0x0001)];

    [Fact]
    public void TheCipherMatchesBatteryHubsWireBytesAndRoundTrips()
    {
        Assert.Equal(0xAD, BeitongBatteryReader.Encode(0x15));   // "02 15 -> on the wire: 02 AD"
        for (int x = 0; x < 256; x++) Assert.Equal(x, BeitongBatteryReader.Decode(BeitongBatteryReader.Encode((byte)x)));
    }

    [Theory]
    [InlineData(88, 0, false)]
    [InlineData(100, 1, true)]
    public async Task Kp20ScrambledStatusIsDecoded(int level, int charge, bool charging)
    {
        var (status, hid, device, _) = await PollOne(0x20BC, 0x5128, [Kp20Reply((byte)level, (byte)charge)], BeitongLayout(0x5128));
        Assert.Equal(("BEITONG KP20", (int?)level, charging, true), (status.Name, status.Level, status.Charging, status.ChargingKnown));
        var write = Assert.Single(device.Writes);
        Assert.Equal(64, write.Length); Assert.Equal(new byte[] { 0x02, 0xAD }, write[..2]); Assert.All(write[2..], b => Assert.Equal(0, b));
        Assert.Equal(new[] { "vendor" }, hid.Opened);
    }

    [Fact]
    public void Kp20UnknownChargeStateKeepsTheLevelButNotTheChargingFlag()
    {
        var got = BeitongBatteryReader.ParseReceiverReply(Kp20Reply(40, 5), BeitongBatteryReader.Kp20Pid)!;
        Assert.Equal((40, false, false), (got.Level, got.Charging, got.ChargingKnown));
        Assert.Null(BeitongBatteryReader.ParseReceiverReply(Kp20Reply(101, 0), BeitongBatteryReader.Kp20Pid));
        Assert.Null(BeitongBatteryReader.ParseReceiverReply(Kp70Reply(40, 0), BeitongBatteryReader.Kp20Pid));   // plain 15 is not the KP20's AD
    }

    [Fact]
    public async Task Kp70PlainStatusSkipsTheEchoAndMasksTheChargeNibble()
    {
        var echo = Kp70Reply(0, 0);
        var (status, _, device, _) = await PollOne(0x20BC, 0x5130, [echo, Kp70Reply(64, 0x51)], BeitongLayout(0x5130));
        Assert.Equal(("BEITONG KP70", (int?)64, true), (status.Name, status.Level, status.Charging));
        Assert.Equal(new byte[] { 0x02, 0x15 }, Assert.Single(device.Writes)[..2]);
    }

    [Fact]
    public async Task Kp20WithTwoVendorCollectionsOrTheStartupIdIsNotRead()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport([.. BeitongLayout(0x5128), Info("vendor2", 0x20BC, 0x5128, 0x00FF, 0x0003)]) { Clock = clock };
        Assert.Null(Assert.Single(await new ControllerProvider(OneWiredPad(0x20BC, 0x5128), hid, clock).PollAsync()).Level);
        Assert.Empty(hid.Opened);
        var startup = new ScriptedHidTransport([Info("vendor", 0x20DD, 0x5130, 0x00FF, 0x0003)]) { Clock = clock };
        await new ControllerProvider(OneWiredPad(0x20DD, 0x5130), startup, clock).PollAsync();
        Assert.Empty(startup.Opened);
    }

    // ---- FlyDigi Apex 5 (flydigi.cpp). BatteryHub has no flydigi test: the frames are built from
    // its parser (numbered input report 04, 5A A5 <command>, info byte 5 model, 6 link, 11 battery).

    private static byte[] Arch(bool modern) { var r = new byte[32]; r[0] = 4; r[1] = 0x5A; r[2] = 0xA5; r[3] = 7; r[4] = (byte)(modern ? 1 : 2); return r; }
    private static byte[] ApexInfo(int model, int connection, int battery)
    { var r = new byte[32]; r[0] = 4; r[1] = 0x5A; r[2] = 0xA5; r[3] = 1; r[6] = (byte)model; r[7] = (byte)connection; r[12] = (byte)battery; return r; }
    private static HidDeviceInfo[] FlydigiLayout() =>
        [Info("gamepad", 0x37D7, 0x2501, 0x0001, 0x0005), Info("vendor", 0x37D7, 0x2501, 0xFFA0, 0x0001), Info("vader", 0x37D7, 0x2401, 0x0001, 0x0005)];

    [Theory]
    [InlineData(true, 135, 1, 0x03, 60, false)]
    [InlineData(true, 128, 0, 0x15, 100, true)]   // charging, step 5
    [InlineData(false, 133, 2, 0x20, 100, true)]  // fully charged
    public void Apex5ArchitectureThenInfoAsReport3(bool modern, int model, int connection, int battery, int level, bool charging)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(FlydigiLayout()) { Clock = clock };
        var device = new ScriptedHidDevice([], Arch(modern), ApexInfo(model, connection, battery));
        hid.Next.Enqueue(device);
        var got = new FlydigiBatteryReader(hid, clock).ReadApex5Connected([]);
        Assert.Equal((FlydigiBatteryReader.Apex5Name, (int?)level, charging), (got!.Name, got.Level, got.Charging));
        Assert.Equal(new[] { FlydigiBatteryReader.Apex5ArchRequest, FlydigiBatteryReader.Apex5InfoRequest }, device.Writes);
        Assert.Equal(new byte[] { 3, 0x5A, 0xA5, 7, 0, 0 }, device.Writes[0]);
        Assert.Equal(new byte[] { 3, 0x5A, 0xA5, 1, 2, 0 }, device.Writes[1]);
        Assert.Equal(new[] { "vendor" }, hid.Opened);
    }

    [Theory]
    [InlineData(true, 130, 1, 0x03)]    // the Vader 5 Pro's model id is not an Apex 5
    [InlineData(true, 135, 2, 0x03)]    // a modern link byte above 1
    [InlineData(false, 135, 0, 0x03)]   // a legacy link byte outside 1-2
    [InlineData(true, 135, 1, 0x06)]    // step 6
    [InlineData(true, 135, 1, 0x33)]    // state 3
    public void Apex5RefusesWhatBatteryHubRefuses(bool modern, int model, int connection, int battery)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(FlydigiLayout()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], Arch(modern), ApexInfo(model, connection, battery)));
        Assert.Null(new FlydigiBatteryReader(hid, clock).ReadApex5Connected([]));
    }

    [Fact]
    public async Task Apex5IsReadForItsXinputSlot()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(FlydigiLayout()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], Arch(true), ApexInfo(134, 1, 0x04)));
        var source = new Source(new([new(0, true, 3, 3)], [new(0x37D7, 0x2501, "Flydigi Apex 5", false, "Discharging", 1000, 1000)]));
        var status = Assert.Single(await new ControllerProvider(source, hid, clock).PollAsync());
        Assert.Equal((FlydigiBatteryReader.Apex5Name, (int?)80), (status.Name, status.Level));
        Assert.Equal(new[] { "vendor" }, hid.Opened);
    }

    [Fact]
    public async Task Apex5IsReadByTheStandaloneProviderWithoutXinput()
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(FlydigiLayout()) { Clock = clock };
        hid.Next.Enqueue(new ScriptedHidDevice([], Arch(true), ApexInfo(135, 0, 0x02)));
        var provider = new FlydigiProvider(hid, clock, xinputLoader: () => null, monotonicSeconds: () => clock.Now,
            readBattery: (_, _, _) => throw new InvalidOperationException("the Vader reader must not be used for the Apex 5"));
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal((FlydigiBatteryReader.Apex5Name, (int?)40, "flydigi", "gamepad"), (status.Name, status.Level, status.Source, status.Kind));
        Assert.StartsWith("flydigi:", status.Key, StringComparison.Ordinal);
        Assert.Equal(new[] { "vendor" }, hid.Opened);
    }

    // ---- 8BitDo D-input ids (eightbitdo.cpp; the 3106 frame is BatteryHub's eightbitdo_driver_test.cpp:
    // a 34-byte report 01 with byte 14 = 0x80 | 60 on a 0001:0005 collection)

    private static byte[] EightBitDoState(byte report, byte battery) { var r = new byte[34]; r[0] = report; r[14] = battery; return r; }
    private static async Task<(IReadOnlyList<DeviceStatus> Statuses, ScriptedHidTransport Hid, ScriptedHidDevice Device)> Poll8BitDo(byte[][] reports, params HidDeviceInfo[] infos)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(infos) { Clock = clock };
        var device = new ScriptedHidDevice(reports);
        hid.Next.Enqueue(device);
        return (await new EightBitDoProvider(hid, clock).PollAsync(), hid, device);
    }

    [Fact]
    public async Task EightBitDo3106IsReadFromItsGamepadReportAndNamedByItsProduct()
    {
        var (statuses, hid, device) = await Poll8BitDo([EightBitDoState(0x01, 0x80 | 60)],
            Info("gamepad", 0x2DC8, 0x3106, 0x0001, 0x0005, "8BitDo Ultimate Wireless"), Info("vendor", 0x2DC8, 0x3106, 0xFF7A, 0x0001, "8BitDo Ultimate Wireless"));
        var status = Assert.Single(statuses);
        Assert.Equal(("8BitDo Ultimate Wireless", (int?)60, true, "gamepad"), (status.Name, status.Level, status.Charging, status.Kind));
        Assert.Empty(device.Writes); Assert.Empty(device.Features);
        Assert.Equal(new[] { "gamepad" }, hid.Opened);
    }

    [Theory]
    [InlineData(0x202F, 0x04, "8BitDo Ultimate 3-mode")]
    [InlineData(0x301B, 0x01, "8BitDo Ultimate 2C Wireless")]
    [InlineData(0x3012, 0x04, "8BitDo Ultimate 2.4G")]
    [InlineData(0x6007, 0x01, "8BitDo Ultimate Bluetooth")]
    public async Task EightBitDoBatteryHubIdsAcceptReportOneOrFour(int pid, byte report, string name)
    {
        var (statuses, _, _) = await Poll8BitDo([EightBitDoState(report, 40)], Info("gamepad", 0x2DC8, (ushort)pid, 0x0001, 0x0005));
        var status = Assert.Single(statuses);
        Assert.Equal((name, (int?)40, false), (status.Name, status.Level, status.Charging));
    }

    [Fact]
    public async Task TheRetro87ReceiverOnTheSharedIdIsNotTreatedAsAController()
    {
        var (statuses, hid, _) = await Poll8BitDo([EightBitDoState(0x01, 50)],
            Info("keyboard", 0x2DC8, 0x202E, 0x0001, 0x0006, "8BitDo Retro 87 Adapter X"), Info("vendor", 0x2DC8, 0x202E, 0xFFA0, 0x0001, "8BitDo Retro 87 Adapter X"));
        Assert.Empty(statuses); Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task ASilentBatteryHubIdIsPendingNotSwitchedAndUnknownIdsAreIgnored()
    {
        var (statuses, _, _) = await Poll8BitDo([], Info("gamepad", 0x2DC8, 0x301A, 0x0001, 0x0005), Info("unknown", 0x2DC8, 0x3199, 0x0001, 0x0005));
        var status = Assert.Single(statuses);
        Assert.Equal(("8BitDo Ultimate 2C Wireless", (int?)null, "state.pending"), (status.Name, status.Level, status.UiMessage));
        // A report other than 01 / 04, or a level of 0, is not a reading.
        var (others, _, _) = await Poll8BitDo([EightBitDoState(0x03, 40), EightBitDoState(0x01, 0)], Info("gamepad", 0x2DC8, 0x202F, 0x0001, 0x0005));
        Assert.Null(Assert.Single(others).Level);
    }

    // ---- #758: 8BitDo Ultimate 2C Wireless receiver in XInput mode (2DC8:310A). The collections are the
    // reporter's Diagnostics: Windows' own gamepad collection on interface 0 (made by Microsoft, "&IG_00"
    // in its path), keyboard/consumer/mouse on interface 1 and the vendor channel ff7a:0001 on interface 2.

    private const string XInputPath = @"\\?\hid#vid_2dc8&pid_310a&ig_00#8&1a2b3c4d&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
    private static HidDeviceInfo[] Ultimate2cXInputLayout(ushort pid = 0x310A) =>
    [
        new(System.Text.Encoding.ASCII.GetBytes(XInputPath), 0x2DC8, pid, null, 0, "Microsoft", "Controller (8BitDo Ultimate 2C Wireless Controller)", 0x0001, 0x0005, 0),
        ScriptedHidTransport.Info("keyboard", 0x2DC8, pid, 0x0001, 0x0006, 1, "8BitDo Ultimate 2C Wireless Controller"),
        ScriptedHidTransport.Info("consumer", 0x2DC8, pid, 0x000C, 0x0001, 1, "8BitDo Ultimate 2C Wireless Controller"),
        ScriptedHidTransport.Info("mouse", 0x2DC8, pid, 0x0001, 0x0002, 1, "8BitDo Ultimate 2C Wireless Controller"),
        ScriptedHidTransport.Info("vendor", 0x2DC8, pid, 0xFF7A, 0x0001, 2, "8BitDo Ultimate 2C Wireless Controller"),
    ];
    // Answers in the Ultimate 2 layout the reader already parses: "device info" (internal id at 22..23)
    // and the pad answer (byte 18 = percent).
    private static byte[] UltimateAnswer(byte[] header, int offset, params byte[] values) { var r = new byte[64]; header.CopyTo(r, 0); values.CopyTo(r, offset); return r; }

    // On hardware (#758, test build 1) the receiver answered neither Ultimate 2 question
    // ("device info: no answer", "controller query: no answer"), and 8BitDo's own software shows no
    // battery for the 2C. So the receiver is named but never opened or asked, even if it would answer.
    [Fact]
    public async Task Ultimate2cReceiverIsNamedButNeverAsked()
    {
        var (status, hid, device, provider) = await PollOne(0x2DC8, 0x310A,
            [UltimateAnswer(EightbitdoUltimate2BatteryReader.AnswerInfo, 22, 0x13, 0x60), [], UltimateAnswer(EightbitdoUltimate2BatteryReader.AnswerPad, 18, 64)],
            Ultimate2cXInputLayout());
        Assert.Equal(("8BitDo Ultimate 2C Wireless", (int?)null, "state.unreported", "xinput:0"), (status.Name, status.Level, status.UiMessage, status.Key));
        Assert.Empty(hid.Opened); Assert.Empty(device.Writes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("8BitDo Ultimate 2C receiver (2dc8:310a): it has no battery readout", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Ultimate2cKeepsWindowsPlaceholderOutOfTheTray()
    {
        var (status, hid, _, _) = await PollOne(0x2DC8, 0x310A, [], Ultimate2cXInputLayout());
        Assert.Equal(("8BitDo Ultimate 2C Wireless", (int?)null, "state.unreported"), (status.Name, status.Level, status.UiMessage));
        Assert.False(status.ChargingKnown);
        Assert.Empty(hid.Opened);
    }

    // One XInput slot with the given battery type/grade and one Windows.Gaming.Input 1000/1000 report
    // (Windows' placeholder) with the given status, for the given 8BitDo id, on the 2C's collections.
    private static async Task<(DeviceStatus Status, ScriptedHidTransport Hid)> Poll8BitDoXInput(ushort pid, string wgiStatus, byte type, byte grade)
    {
        var clock = new ReceiverClock();
        var hid = new ScriptedHidTransport(Ultimate2cXInputLayout(pid)) { Clock = clock };
        var source = new Source(new([new(0, true, type, grade)], [new(0x2DC8, pid, "Xbox 360 Controller for Windows", false, wgiStatus, 1000, 1000)]));
        var status = Assert.Single(await new ControllerProvider(source, hid, clock).PollAsync());
        return (status, hid);
    }

    // Review of #822: with the 2C no longer asked, a placeholder whose status is not "Discharging" let
    // XInput's "wired" answer through as 100 % charging. The identified 2C has no battery reading at
    // all, so it takes the explicit "not reported" result whatever Windows and XInput say.
    [Theory]
    [InlineData("Unknown", 1, 0)]       // the reviewer's case: XInput "wired", placeholder status Unknown
    [InlineData("Discharging", 1, 0)]
    [InlineData("Idle", 1, 0)]
    [InlineData("Charging", 1, 0)]
    [InlineData("NotPresent", 1, 0)]
    [InlineData(null, 1, 0)]
    [InlineData("Unknown", 2, 3)]       // XInput "alkaline, full"
    [InlineData("Discharging", 3, 1)]   // XInput "NiMH, low"
    [InlineData("Unknown", 0xFF, 0)]    // XInput "unknown battery"
    public async Task Ultimate2cIsUnreportedWhateverWindowsAndXInputSay(string? wgiStatus, int type, int grade)
    {
        var (status, hid) = await Poll8BitDoXInput(0x310A, wgiStatus!, (byte)type, (byte)grade);
        Assert.Equal(("8BitDo Ultimate 2C Wireless", (int?)null, false, false, "state.unreported"),
            (status.Name, status.Level, status.Charging, status.ChargingKnown, status.UiMessage));
        Assert.Equal("connected, battery level not reported", status.Approx);
        Assert.Empty(hid.Opened);
    }

    [Fact]
    public async Task AnotherEightBitDoXInputIdOnItsCableStillShowsTheCable()
    {
        // The unreported rule is the 2C's own: another 8BitDo id with the same answers keeps the cable path.
        var (status, _) = await Poll8BitDoXInput(0x310C, "Unknown", 1, 0);
        Assert.Equal(((int?)100, true, true, "state.cable"), (status.Level, status.Charging, status.ChargingKnown, status.UiMessage));
    }

    [Fact]
    public void OnlyTheUltimate2sOwnReceiverIsAskedTheUltimate2Questions()
    {
        Assert.True(EightbitdoUltimate2BatteryReader.IsSupported(0x310B));
        Assert.False(EightbitdoUltimate2BatteryReader.IsSupported(0x310A));
    }

    [Fact]
    public async Task OtherEightBitDoXInputIdsAreNotSentTheUltimateQuery()
    {
        var (status, hid, device, _) = await PollOne(0x2DC8, 0x310C, [UltimateAnswer(EightbitdoUltimate2BatteryReader.AnswerPad, 18, 64)], Ultimate2cXInputLayout(0x310C));
        Assert.Empty(hid.Opened); Assert.Empty(device.Writes);
        Assert.NotEqual((int?)64, status.Level);
    }

    [Fact]
    public async Task TheDInputListenerNeverOpensWindowsOwnXInputCollection()
    {
        // Reading the receiver's XInput-facing collection makes XInput drop the pad (#461).
        var (statuses, hid, _) = await Poll8BitDo([EightBitDoState(0x01, 50)], Ultimate2cXInputLayout());
        Assert.Empty(statuses); Assert.Empty(hid.Opened);
        // Same id with an 8BitDo-made gamepad collection (D-input mode) is still listened to.
        var (dinput, _, _) = await Poll8BitDo([EightBitDoState(0x01, 50)], Info("gamepad", 0x2DC8, 0x310A, 0x0001, 0x0005, "8BitDo Ultimate 2C Wireless Controller"));
        Assert.Equal((int?)50, Assert.Single(dinput).Level);
    }

    [Theory]
    [InlineData(XInputPath, null)]                  // the "&IG_" path alone marks it
    [InlineData("plain-path", "Microsoft")]         // so does Windows' manufacturer string alone
    public void EitherMarkMakesACollectionXInputFacing(string path, string? manufacturer)
    {
        Assert.True(EightBitDoProvider.IsXInputFacing(new(System.Text.Encoding.ASCII.GetBytes(path), 0x2DC8, 0x310A, null, 0, manufacturer, null, 0x0001, 0x0005, 0)));
        Assert.False(EightBitDoProvider.IsXInputFacing(new(System.Text.Encoding.ASCII.GetBytes("plain-path"), 0x2DC8, 0x310A, null, 0, "8BitDo", null, 0x0001, 0x0005, 0)));
    }
}
