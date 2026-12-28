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

    // ATK A98 Pro receiver 373B:1152. Real replies: 4F = 79 % (ferloom/Wireless-Device-Battery-Monitor
    // #581) and 5F = 95 % (read on hardware for this change).
    private static byte[] A98ProReply(int level, int charging = 0) { var r = new byte[32]; r[0] = 0x02; r[1] = 0x96; r[2] = 0x24; r[3] = (byte)level; r[4] = (byte)charging; return r; }
    private static HaloBattery.Core.Transport.HidDeviceInfo A98ProInfo(string path = "a98", int iface = 3, ushort page = 0xff60, ushort pid = AtkExtraProvider.A98ProProductId) =>
        Info(0x373b, pid, path, page, 0x0061, iface, "ATK A98 Pro");

    [Fact]
    public void A98ProLevelAndCharging()
    {
        Assert.Equal((79, false), AtkExtraProvider.ParseA98Pro(A98ProReply(0x4f)));
        Assert.Equal((95, false), AtkExtraProvider.ParseA98Pro(A98ProReply(0x5f)));
        Assert.Equal((95, true), AtkExtraProvider.ParseA98Pro([0x00, .. A98ProReply(0x5f, 1)]));
        Assert.Equal((1, false), AtkExtraProvider.ParseA98Pro(A98ProReply(1)));
        Assert.Equal((100, true), AtkExtraProvider.ParseA98Pro(A98ProReply(100, 2)));
    }

    [Fact]
    public void A98ProRefusesEchoOutOfRangeShortAndForeignReports()
    {
        Assert.Null(AtkExtraProvider.ParseA98Pro(AtkExtraProvider.MakeA98ProRequest()));   // an echo has level 0
        Assert.Null(AtkExtraProvider.ParseA98Pro(A98ProReply(101)));
        Assert.Null(AtkExtraProvider.ParseA98Pro(A98ProReply(0xff)));
        Assert.Null(AtkExtraProvider.ParseA98Pro([0x02, 0x96, 0x24, 50]));
        Assert.Null(AtkExtraProvider.ParseA98Pro([0x02, 0x96, 0x25, 50, 0]));
        Assert.Null(AtkExtraProvider.ParseA98Pro([]));
    }

    [Fact]
    public async Task A98ProReadsItsRawCollectionOnly()
    {
        var t = new BhPortTransport(A98ProInfo("tail", 4, 0xff59), A98ProInfo("other", 1), A98ProInfo("cable", pid: 0x1151), A98ProInfo());
        var dev = t.Device("a98", [[0x02, 0x01, 0, 0, 0], A98ProReply(0x5f)]);
        var s = Assert.Single(await new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false).PollAsync());
        Assert.Equal(("atk:a98pro:1152", "ATK A98 Pro", 95, false, true, true, "keyboard"), (s.Key, s.Name, s.Level!.Value, s.Charging, s.ChargingKnown, s.Online, s.Kind));
        Assert.Equal(new[] { "a98" }, t.Opened);
        Assert.Equal(new byte[] { 0x00, 0x02, 0x96, 0x24 }.Concat(new byte[29]), Assert.Single(dev.Writes));
        Assert.True(dev.Disposed);
    }

    [Fact]
    public async Task A98ProWaitsForTheSlowReplyOfAnIdleKeyboard()
    {
        var t = new BhPortTransport(A98ProInfo());
        t.Device("a98", [.. Enumerable.Repeat(Array.Empty<byte>(), 10), [0x02, 0x96, 0x46, 0, 0], A98ProReply(0x5f)]);
        // Each read takes 0.1 s, so the reply arrives after about 1 s, as measured.
        var s = Assert.Single(await new AtkExtraProvider(t, t.Clock, () => t.Clock.Now += 0.1).PollAsync());
        Assert.Equal((95, true, false), (s.Level!.Value, s.Online, s.Asleep));
    }

    [Fact]
    public async Task A98ProSilenceKeepsTheLevelGreyedForThirtyMinutes()
    {
        var t = new BhPortTransport(A98ProInfo());
        t.Device("a98", [A98ProReply(40, 1)]);
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.True(Assert.Single(await provider.PollAsync()).Charging);
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal((40, false, false, false, true), (asleep.Level!.Value, asleep.Online, asleep.Charging, asleep.ChargingKnown, asleep.Asleep));
        t.Clock.Now += AtkExtraProvider.A98ProAsleepKeepSeconds;
        Assert.Empty(await provider.PollAsync());
    }

    [Fact]
    public async Task A98ProHeldLevelIsDroppedWithItsReceiver()
    {
        var t = new BhPortTransport(A98ProInfo());
        t.Device("a98", [A98ProReply(40)]); t.Device("second");
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Single(await provider.PollAsync());
        t.Infos.Clear(); t.Infos.Add(A98ProInfo("second"));
        Assert.Empty(await provider.PollAsync());      // another receiver, silent
        t.Infos.Clear(); t.Infos.Add(A98ProInfo());
        Assert.Empty(await provider.PollAsync());      // the first one again: nothing was held
    }

    // #918 review: a near-miss collection listed BEFORE the right one, with a valid reply of its own. Readers take the
    // first match, so each case fails if its half of the collection gate (usage page, usage) is removed.
    [Theory]
    [InlineData(0xff59, 0x0061)]   // interface 3, the right usage, another page
    [InlineData(0xff60, 0x0062)]   // interface 3, the right page, another usage
    public async Task A98ProSkipsANearMissCollectionListedBeforeItsOwn(int page, int usage)
    {
        var t = new BhPortTransport(Info(0x373b, AtkExtraProvider.A98ProProductId, "near-miss", (ushort)page, (ushort)usage, 3, "ATK A98 Pro"), A98ProInfo());
        t.Device("near-miss", [A98ProReply(33, 1)]); t.Device("a98", [A98ProReply(0x5f)]);
        var s = Assert.Single(await new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic, nativeWriteErrorsAsNegative: false).PollAsync());
        Assert.Equal((95, false), (s.Level!.Value, s.Charging));
        Assert.Equal(new[] { "a98" }, t.Opened);
    }

    // #918 review: literal times, and a wall clock that jumps (a time sync or a manual change) while the monotonic
    // one runs on. A 60 s hold, or a hold timed on IClock.UnixSeconds, fails this.
    [Fact]
    public async Task A98ProHoldsThirtyMinutesOnTheMonotonicClockAndSaysSo()
    {
        var t = new BhPortTransport(A98ProInfo()); var wall = new BhPortClock();
        t.Device("a98", [A98ProReply(40, 1)]);
        var provider = new AtkExtraProvider(t, wall, t.Clock.Monotonic);
        Assert.True(Assert.Single(await provider.PollAsync()).Online);   // read at monotonic 0
        t.Clock.Now = 100; wall.Now = 86_400;                            // a day ahead on the wall clock
        var held = Assert.Single(await provider.PollAsync());
        Assert.Equal((40, false, true, false), (held.Level!.Value, held.Online, held.Asleep, held.ChargingKnown));
        Assert.Contains("[ATK A98 Pro] held 40% greyed as asleep (read 102 s ago)", provider.Diagnostics);
        t.Clock.Now = 1790; wall.Now = -86_400;                          // a day behind
        Assert.Equal(40, Assert.Single(await provider.PollAsync()).Level);
        Assert.Contains("[ATK A98 Pro] held 40% greyed as asleep (read 1792 s ago)", provider.Diagnostics);
        t.Clock.Now = 1805;
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[ATK A98 Pro] held 40% is 1807 s old, over the 30-minute hold: dropped", provider.Diagnostics);
        Assert.Empty(await provider.PollAsync());                        // nothing is held any more
        Assert.DoesNotContain(provider.Diagnostics, line => line.Contains("held", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A98ProSaysWhenItDropsTheLevelOfAMovedOrRemovedReceiver()
    {
        var t = new BhPortTransport(A98ProInfo());
        t.Device("a98", [A98ProReply(40)]); t.Device("second");
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Single(await provider.PollAsync());
        t.Infos.Clear(); t.Infos.Add(A98ProInfo("second"));
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("[ATK A98 Pro] the receiver of the held level is gone or moved: dropped", provider.Diagnostics);
        t.Infos.Clear(); t.Infos.Add(A98ProInfo()); t.Device("a98", [A98ProReply(41)]);
        Assert.Single(await provider.PollAsync());
        t.Infos.Clear();
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { "[ATK A98 Pro] the receiver of the held level is gone or moved: dropped" }, provider.Diagnostics);
    }

    [Fact]
    public async Task A98ProOpenFailureGivesNoStatus()
    {
        var t = new BhPortTransport(A98ProInfo()) { OpenFailure = new IOException("gone") };
        var provider = new AtkExtraProvider(t, t.Clock, t.Clock.Monotonic);
        Assert.Empty(await provider.PollAsync());
        Assert.Equal(new[] { "[ATK A98 Pro] query: gone" }, provider.Diagnostics);
    }
}
