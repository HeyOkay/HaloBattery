using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using Xunit;
using static HaloBattery.Tests.BhBatch456Hid;

namespace HaloBattery.Tests;

/// <summary>tests/test_bh_batch6.py: ROCCAT Syn Max Air and MAONO PD200W (Python #583, 49c418cd).
/// test_standard_hid_fallback_skips_the_receiver covers providers/hid_battery.py and is ported
/// with that provider.</summary>
public sealed class BhBatch6Tests
{
    // ---- ROCCAT Syn Max Air ----------------------------------------------------------------

    private static byte[] RoccatReply(int mv = 3920, bool charging = false)
    {
        var b = new byte[64];
        new byte[] { 0x8a, 0x83, 0x06, 0x02 }.CopyTo(b, 0);
        b[4] = 4; b[5] = 0;
        b[6] = (byte)(mv & 0xff); b[7] = (byte)(mv >> 8);
        b[8] = (byte)(mv & 0xff); b[9] = (byte)(mv >> 8);
        b[10] = (byte)(charging ? 1 : 0);
        return b;
    }

    private static HidDeviceInfo RoccatInfo(int pid = RoccatProvider.Pid, int page = 0xff00) => Info(RoccatProvider.Vid, pid, page, 1, iface: 0, path: "r");
    private static async Task<IReadOnlyList<DeviceStatus>> RunRoccat(BhBatch456Hid fake) => await new RoccatProvider(fake, fake.Clock).PollAsync();

    [Fact]
    public void RoccatCurve()
    {
        Assert.Equal(100, RoccatProvider.PercentFromMillivolts(4080));
        Assert.Equal(100, RoccatProvider.PercentFromMillivolts(4200));
        Assert.Equal(0, RoccatProvider.PercentFromMillivolts(3500));
        Assert.Equal(78, RoccatProvider.PercentFromMillivolts(3920));
        Assert.Equal(68, RoccatProvider.PercentFromMillivolts(3860));
    }

    [Fact]
    public async Task RoccatParseAndPoll()
    {
        var parsed = RoccatProvider.ParseReply(RoccatReply(3920))!.Value;
        Assert.Equal((3920, false), (parsed.Millivolts, parsed.Charging));
        var found = await RunRoccat(new BhBatch456Hid([RoccatInfo()], replies: [[], RoccatReply(3920)]));
        Assert.Equal((78, false), (found[0].Level!.Value, found[0].Charging));
        Assert.Equal(("roccat:3a3f", "ROCCAT Syn Max Air", "roccat", "headset", true), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind, found[0].Online));
    }

    [Fact]
    public async Task RoccatChargingHasNoVoltagePercent()
    {
        Assert.True(RoccatProvider.ParseReply(RoccatReply(4200, true))!.Value.Charging);
        // Python also sets full=True for this reading; the C# DeviceStatus gains Full with #569.
        var full = await RunRoccat(new BhBatch456Hid([RoccatInfo()], replies: [[], RoccatReply(4200, true)]));
        Assert.Equal((100, true, true), (full[0].Level!.Value, full[0].Charging, full[0].Online));
        var charging = await RunRoccat(new BhBatch456Hid([RoccatInfo()], replies: [[], RoccatReply(4000, true)]));
        Assert.Equal(((int?)null, true, true), (charging[0].Level, charging[0].Charging, charging[0].Online));
        Assert.Equal("state.charging_level_unknown", charging[0].UiMessage);
        Assert.Equal("charging (level not reported while charging)", charging[0].Approx);
    }

    [Fact]
    public async Task RoccatRequestAndEventSkipping()
    {
        var fake = new BhBatch456Hid([RoccatInfo()], replies: [[], [0xe0, 1, 2], [0x8a, 0x83], [0x00, .. RoccatReply(3920)]]);
        var found = await RunRoccat(fake);
        Assert.Equal(new byte[] { 0x00, 0x8a, 0x07, 0x06, 0x01 }, Assert.Single(fake.Sent)[..5]);
        Assert.Equal(64, fake.Sent[0].Length);
        Assert.Equal((78, true), (found[0].Level!.Value, found[0].Online));
    }

    [Fact]
    public async Task RoccatGarbageAndZeroVoltageAreNotReadings()
    {
        Assert.Null(RoccatProvider.ParseReply([]));
        Assert.Null(RoccatProvider.ParseReply([0x8a, 0x83, 0x06, 0x02, 4]));
        Assert.Null(RoccatProvider.ParseReply(RoccatReply(0)));
        Assert.Null(RoccatProvider.ParseReply(RoccatReply(0, true)));
        var found = await RunRoccat(new BhBatch456Hid([RoccatInfo()], replies: [[], RoccatReply(0)]));
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
        Assert.True(found[0].ChargingKnown);
    }

    [Fact]
    public async Task RoccatSilenceOrRefusedWriteIsOffline()
    {
        var silent = new BhBatch456Hid([RoccatInfo()]);
        var provider = new RoccatProvider(silent, silent.Clock);
        var found = await provider.PollAsync();
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
        Assert.Equal("  no status reply", provider.Diagnostics[^1]);
        var refused = new BhBatch456Hid([RoccatInfo()], replies: [[], RoccatReply(3920)], writeResult: -1);
        found = await RunRoccat(refused);
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
        Assert.Single(refused.Replies);   // no reads after a refused write
    }

    [Fact]
    public async Task RoccatOtherCollectionsAreNotOpened()
    {
        var fake = new BhBatch456Hid([RoccatInfo(page: 0x000c), RoccatInfo(pid: 0x3a40)]);
        Assert.Empty(await RunRoccat(fake));
        Assert.Equal(0, fake.Opens);
    }

    // ---- MAONO PD200W ----------------------------------------------------------------------

    private static byte[] MaonoReply(int value = 64)
    {
        var b = new byte[11];
        b[0] = 0xc4; b[1] = 11; b[4] = 0x04;
        b[5] = 0x42; b[6] = 0x00; b[7] = (byte)value; b[8] = 0x00;
        int check = MaonoProvider.Checksum(b.AsSpan(0, 9));
        b[9] = (byte)(check & 0xff); b[10] = (byte)(check >> 8);
        return b;
    }

    private static HidDeviceInfo MaonoInfo() => Info(MaonoProvider.Vid, MaonoProvider.Pid, 0x000c, 1, iface: 3, path: "m");

    [Fact]
    public void MaonoRequestChecksum()
    {
        Assert.Equal(new byte[] { 0xc4, 9, 0, 0, 4, 0x42, 0, 0xed, 0xfe }, MaonoProvider.MakeRequest()[..9]);
        Assert.Equal(64, MaonoProvider.MakeRequest().Length);
    }

    [Fact]
    public async Task MaonoParseAndPoll()
    {
        Assert.Equal(64, MaonoProvider.ParseReply(MaonoReply(64)));
        var bad = MaonoReply(64);
        bad[9] ^= 0xff;
        Assert.Null(MaonoProvider.ParseReply(bad));
        var fake = new BhBatch456Hid([MaonoInfo()], replies: [[], MaonoReply(41)]);
        var found = await new MaonoProvider(fake, fake.Clock, new BhBatch456Caps(new(64, 64, 0))).PollAsync();
        Assert.Equal((41, false, true), (found[0].Level!.Value, found[0].ChargingKnown, found[0].Online));
        Assert.Equal(("maono:pd200w", "MAONO PD200W", "maono", "microphone"), (found[0].Key, found[0].Name, found[0].Source, found[0].Kind));
        Assert.Equal(MaonoProvider.MakeRequest(), Assert.Single(fake.Sent));
    }

    [Fact]
    public void MaonoOutOfRangeAndGarbageReplies()
    {
        Assert.Null(MaonoProvider.ParseReply(MaonoReply(101)));
        Assert.Null(MaonoProvider.ParseReply([]));
        Assert.Null(MaonoProvider.ParseReply([0xc4, 0x0b]));
        var wrongId = MaonoReply(50);
        wrongId[0] = 0xc5;
        Assert.Null(MaonoProvider.ParseReply(wrongId));
        var setReply = MaonoReply(50);
        setReply[4] = 0x03;
        Assert.Null(MaonoProvider.ParseReply(setReply));
    }

    [Fact]
    public async Task MaonoSilenceOrRefusedWriteIsOffline()
    {
        var silent = new BhBatch456Hid([MaonoInfo()]);
        var found = await new MaonoProvider(silent, silent.Clock).PollAsync();
        Assert.Equal(((int?)null, false, false), (found[0].Level, found[0].Online, found[0].ChargingKnown));
        var refused = new BhBatch456Hid([MaonoInfo()], replies: [[], MaonoReply(41)], writeResult: -1);
        found = await new MaonoProvider(refused, refused.Clock).PollAsync();
        Assert.Equal(((int?)null, false), (found[0].Level, found[0].Online));
    }

    [Fact]
    public async Task MaonoReceiverWithFeatureReportsIsNotOpened()
    {
        var fake = new BhBatch456Hid([MaonoInfo()], replies: [[], MaonoReply(41)]);
        Assert.Empty(await new MaonoProvider(fake, fake.Clock, new BhBatch456Caps(new(64, 64, 8))).PollAsync());
        Assert.Equal(0, fake.Opens);
    }
}
