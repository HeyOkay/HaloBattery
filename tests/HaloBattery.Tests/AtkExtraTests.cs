using HaloBattery.Core.Providers.Vendors;
using static HaloBattery.Tests.BhPortTransport;

namespace HaloBattery.Tests;

// tests/test_atk_extra.py (Python #575): Nano, Z87 and Mercury classes, plus edge cases
// required by AGENTS.md. The ZeroTest/ZeroReadTest classes exercise atk_bitmouse's ATK Zero
// helpers, which only the Pulsar provider calls; they belong with the Pulsar part of #575.
public sealed class AtkExtraTests
{
    [Fact]
    public void NanoLevelAndCharging() =>
        Assert.Equal((100, true), AtkExtraProvider.ParseNano([0x82, 0, 0, 0, 0, 0, 0, 0, 0xe4, 1, 0, 0, 0, 0, 0]));

    [Fact]
    public void NanoUnlinkedMouseIsIgnored() =>
        Assert.Null(AtkExtraProvider.ParseNano([0x82, 0, 0, 0, 0, 0, 0, 0, 60, 0, 0, 0, 0, 0, 0]));

    [Fact]
    public void NanoLeadingReportIdIsTolerated() =>
        Assert.Equal((50, false), AtkExtraProvider.ParseNano([0x00, 0x82, 0, 0, 0, 0, 0, 0, 0, 50, 1, 0, 0, 0, 0, 0]));

    [Theory]
    [InlineData(0x00)] [InlineData(0x80)] [InlineData(101)] [InlineData(0xff)]
    public void NanoRefusesZeroAndOutOfRangeLevels(byte raw) =>
        Assert.Null(AtkExtraProvider.ParseNano([0x82, 0, 0, 0, 0, 0, 0, 0, raw, 1, 0]));

    [Fact]
    public void NanoRefusesShortAndForeignReports()
    {
        Assert.Null(AtkExtraProvider.ParseNano([0x82, 0, 0, 0, 0, 0, 0, 0, 50, 1]));
        Assert.Null(AtkExtraProvider.ParseNano([0x83, 0, 0, 0, 0, 0, 0, 0, 50, 1, 0]));
        Assert.Null(AtkExtraProvider.ParseNano([]));
    }

    [Fact]
    public void Z87ChargingValues()
    {
        Assert.Equal((77, true), AtkExtraProvider.ParseZ87([0x04, 0x03, 0x00, 0x1a, 0, 0, 0, 0, 77, 1], 3));
        Assert.Equal((77, true), AtkExtraProvider.ParseZ87([0x04, 0x03, 0x00, 0x1a, 0, 0, 0, 0, 77, 2], 3));
        Assert.Equal((77, false), AtkExtraProvider.ParseZ87([0x04, 0x03, 0x00, 0x1a, 0, 0, 0, 0, 77, 0], 3));
    }

    [Fact]
    public void Z87SleepingAndWrongSequence()
    {
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 3, 0, 0xff], 3));
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 4, 0, 0x1a, 0, 0, 0, 0, 77, 0], 3));
    }

    [Fact]
    public void Z87RefusesOutOfRangeAndUnknownState()
    {
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 3, 0, 0x1a, 0, 0, 0, 0, 101, 0], 3));
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 3, 0, 0x1a, 0, 0, 0, 0, 50, 3], 3));
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 3, 0, 0x1a, 0, 1, 0, 0, 50, 0], 3));
        Assert.Null(AtkExtraProvider.ParseZ87([0x04, 3, 0, 0xff, 0, 0, 0, 0, 50, 0], 3));
        Assert.Equal((0, false), AtkExtraProvider.ParseZ87([0x04, 3, 0, 0x1a, 0, 0, 0, 0, 0, 0], 3));
        Assert.Equal((100, false), AtkExtraProvider.ParseZ87([0x00, 0x04, 0x01, 0x01, 0x1a, 0, 0, 0, 0, 100, 0], 0x0101));
    }

    private static byte[] MemoryReply(uint value)
    {
        var r = new byte[64]; r[0] = 0xaa; r[1] = 0x03; r[2] = 0x04;
        BitConverter.GetBytes(value).CopyTo(r, 3);   // little-endian on Windows
        return r;
    }

    private static byte[] Hello() { var r = new byte[64]; r[0] = 0xaa; r[1] = 0x01; r[5] = 0x07; return r; }

    [Fact]
    public async Task MercuryMailboxReadsPointerThenCapacity()
    {
        var t = new BhPortTransport();
        var dev = t.Device("path", featureReplies: [Hello(), MemoryReply(AtkExtraProvider.MercuryExpected), MemoryReply(90)]);
        Assert.Equal(90, await new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false).ReadMercuryAsync("path"u8.ToArray()));
        Assert.Equal(3, dev.Features.Count);
        Assert.Equal(AtkExtraProvider.MakeMercuryHello(), dev.Features[0]);
        Assert.Equal("aa030001040100fe94", Convert.ToHexString(dev.Features[1][..9]).ToLowerInvariant());
        Assert.Equal("aa030001040100fe78", Convert.ToHexString(dev.Features[2][..9]).ToLowerInvariant());
        Assert.All(dev.Features, f => Assert.Equal(64, f.Length));
        Assert.All(dev.FeatureGets, g => Assert.Equal((0xaa, 64), ((int)g.ReportId, g.Length)));
        Assert.Equal(new[] { 0.3, 0.3, 0.3 }, t.Clock.Delays);
        Assert.True(dev.Disposed);
    }

    [Fact]
    public async Task MercuryWrongPointerIsRejected()
    {
        var t = new BhPortTransport();
        var dev = t.Device("path", featureReplies: [Hello(), MemoryReply(0x0100fe00)]);
        Assert.Null(await new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic).ReadMercuryAsync("path"u8.ToArray()));
        Assert.Equal(2, dev.Features.Count);
    }

    [Fact]
    public async Task MercuryUnknownFirmwareAndOutOfRangeCapacityAreRejected()
    {
        var t = new BhPortTransport();
        var hello = Hello(); hello[5] = 0x08;
        t.Device("path", featureReplies: [hello]);
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Null(await provider.ReadMercuryAsync("path"u8.ToArray()));
        var second = Hello(); second[4] = 0x01; second[5] = 0x03;   // the other accepted firmware
        t.Device("path", featureReplies: [second, MemoryReply(AtkExtraProvider.MercuryExpected), MemoryReply(101)]);
        Assert.Null(await provider.ReadMercuryAsync("path"u8.ToArray()));
        t.Device("path", featureReplies: [second, MemoryReply(AtkExtraProvider.MercuryExpected), MemoryReply(0)]);
        Assert.Equal(0, await provider.ReadMercuryAsync("path"u8.ToArray()));
    }

    [Fact]
    public async Task PollReadsNanoMercuryAndZ87InSourceOrder()
    {
        const string mercuryPath = @"\\?\hid#vid_373b&pid_107c&mi_00&col02#x";
        var t = new BhPortTransport(
            Info(0x373b, AtkExtraProvider.Z87ProductId, "z87", 0xff1c, 0x0092, 2, "ATK Z87 Dongle "),
            Info(0x373b, AtkExtraProvider.MercuryProductId, mercuryPath.ToUpperInvariant(), 0xff22, 0x0001, 0),
            Info(0x373b, AtkExtraProvider.NanoProductId, "nano", 0xff10, 0x0001, 1));
        var nano = t.Device("nano", [[0x82, 0, 0, 0, 0, 0, 0, 0, 0x80 | 42, 1, 0]]);
        var mercury = t.Device(mercuryPath.ToUpperInvariant(), featureReplies: [Hello(), MemoryReply(AtkExtraProvider.MercuryExpected), MemoryReply(55)]);
        var z87 = t.Device("z87", [[0x04, 0x01, 0x00, 0x1a, 0, 0, 0, 0, 77, 0]]);
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false);
        var found = await provider.PollAsync();
        Assert.Equal(new[] { "atk:nano8k:1178", "atk:mercury:107c", "atk:z87:1012" }, found.Select(s => s.Key));
        Assert.Equal(("ATK 8K Nano mouse", 42, true, "mouse"), (found[0].Name, found[0].Level!.Value, found[0].Charging, found[0].Kind));
        Assert.Equal(("ATK Mercury I / M1", 55, false, false, "headset"), (found[1].Name, found[1].Level!.Value, found[1].Charging, found[1].ChargingKnown, found[1].Kind));
        Assert.Equal(("ATK Z87", 77, false, "keyboard"), (found[2].Name, found[2].Level!.Value, found[2].Charging, found[2].Kind));
        Assert.Equal(new byte[] { 0x00, 0x82, 0, 0, 0, 0, 0, 0, 0 }, Assert.Single(nano.Features));
        var request = Assert.Single(z87.Writes);
        Assert.Equal(65, request.Length);
        Assert.Equal(new byte[] { 0x00, 0x04, 0x01, 0x00, 0x1a }, request[..5]);
        Assert.True(nano.Disposed && mercury.Disposed && z87.Disposed);
        Assert.All(found, s => Assert.Equal("atk_extra", s.Source));
    }

    [Fact]
    public async Task Z87SequenceAdvancesEveryPollAndWraps()
    {
        var t = new BhPortTransport(Info(0x373b, AtkExtraProvider.Z87ProductId, "z87", 0xff1c, 0x0092, 2, "ATK Z87 Dongle"));
        var dev = t.Device("z87");
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { 1, 2 }, dev.Writes.Select(w => w[2] | (w[3] << 8)));
        Assert.Contains("[ATK Z87] no battery reply", provider.Diagnostics);
        Assert.Equal(new byte[] { 0x00, 0x04, 0xff, 0xff, 0x1a }, AtkExtraProvider.MakeZ87Request(0xffff)[..5]);
    }

    [Fact]
    public async Task UnmatchedCollectionsAreNeverOpened()
    {
        var t = new BhPortTransport(
            Info(0x373b, AtkExtraProvider.Z87ProductId, "z87", 0xff1c, 0x0092, 2, "ATK Z87"),
            Info(0x373b, AtkExtraProvider.MercuryProductId, "hid#mi_00&col01", 0xff22, 0x0001, 0),
            Info(0x373b, AtkExtraProvider.NanoProductId, "nano", 0xff10, 0x0002, 1));
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(t.Opened);
        Assert.Empty(provider.Diagnostics);
    }

    [Fact]
    public async Task DisappearingDevicesGiveNoStatus()
    {
        const string mercuryPath = "x&mi_00&col02";
        var t = new BhPortTransport(
            Info(0x373b, AtkExtraProvider.NanoProductId, "nano", 0xff10, 0x0001, 1),
            Info(0x373b, AtkExtraProvider.MercuryProductId, mercuryPath, 0xff22, 0x0001, 0),
            Info(0x373b, AtkExtraProvider.Z87ProductId, "z87", 0xff1c, 0x0092, 2, "ATK Z87 Dongle"));
        t.OpenFailure = new IOException("gone");
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { "[ATK Nano] query: gone", "[ATK Mercury] mailbox did not answer", "[ATK Z87] query: gone" }, provider.Diagnostics);
    }
}
