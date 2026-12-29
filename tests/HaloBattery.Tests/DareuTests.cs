using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

public sealed class DareuTests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 255)] [InlineData(101, 1)]
    public void HeaderNineStatusZeroChecksumAndLevelAreRequiredButChargingIsAnyNonzero(byte level, byte charge)
    {
        var r = CompxReply(level, charge); Assert.Equal(CompxRequest(), DareuProvider.MakeRequest()); if (level <= 100) Assert.Equal(((int)level, charge != 0), DareuProvider.ParsePower(r)); else Assert.Null(DareuProvider.ParsePower(r));
        Assert.Null(DareuProvider.ParsePower(r[..16])); Assert.Null(DareuProvider.ParsePower(CompxReply(header: 8))); Assert.Null(DareuProvider.ParsePower(CompxReply(status: 1))); r[16] ^= 1; Assert.Null(DareuProvider.ParsePower(r));
    }
    [Theory]
    [InlineData(0, 0)] [InlineData(9, 90)] [InlineData(10, 100)] [InlineData(11, -1)] [InlineData(90, -1)]
    public void TenthsScaleReadsZeroToTenAsPercentAndRefusesAnythingAbove(byte raw, int percent)
    {
        var parsed = DareuProvider.ParsePower(CompxReply(raw), 10);
        if (percent < 0) Assert.Null(parsed); else Assert.Equal((percent, false), parsed);
        Assert.Equal((90, false), DareuProvider.ParsePower(CompxReply(90)));
    }
    [Fact]
    public async Task KlimBlazeReceiverReadsTheLevelInTenthsFromTheReportersCollections()
    {
        // #899: the owner's 2.1.0 Diagnostics list 260d:1026 with ff01:0000, ff04:0002 and ff02:0002 among
        // its collections; their 1.17 patch read a raw 9 as 90 %.
        var c = Dareu(pid: 0x1026); var r = Dareu("r", 0x1026, reply: true); var other = Dareu("f", 0x1026) with { UsagePage = 0xff04 };
        var s = new List<HidReplayStep> { Enum(0x260d, r, other, c) }; DareuQuery(s, c, r, CompxReply(9, 1));
        var t = new KeyboardTransactionsTransport(s); var p = new DareuProvider(t, t.Clock, t.Caps);
        var row = Assert.Single(await p.PollAsync());
        Assert.Equal(("dareu:260d1026", "KLIM Blaze (2.4 GHz)", 90, true, true), (row.Key, row.Name, row.Level, row.Charging, row.Online));
        Assert.Contains("  level byte read x10 (0..10)", p.Diagnostics); t.Complete();
    }
    // #899: the owner's own replies from the test build: 90 % in its Diagnostics, 40 % from a direct HID read.
    [Theory]
    [InlineData("090400000002090000000000000000003D", 90)]
    [InlineData("0904000000020400000000000000000042", 40)]
    public void KlimBlazeOwnersRawRepliesReadInTensOfPercent(string hex, int level)
    {
        var reply = Convert.FromHexString(hex);
        Assert.Equal((level, false), DareuProvider.ParsePower(reply, DareuProvider.LevelScale[0x1026]));
        Assert.Equal((level / 10, false), DareuProvider.ParsePower(reply));
    }
    [Fact]
    public async Task KlimBlazeRawLevelAboveTenIsNoReadingWhileTheA950StillReadsPercent()
    {
        var c = Dareu(pid: 0x1026); var r = Dareu("r", 0x1026, reply: true);
        var s = new List<HidReplayStep> { Enum(0x260d, c, r), Open(r, "r"), Open(c, "c"), Read(17, 30, id: "r"), Send(CompxRequest(), "c"), Read(17, 250, CompxReply(50), "r"), Read(17, 250, id: "r"), Close("r"), Close("c") };
        var a = Dareu(); var ar = Dareu("r", reply: true); s.Add(Enum(0x260d, a, ar)); DareuQuery(s, a, ar, CompxReply(9));
        var t = new KeyboardTransactionsTransport(s); var p = new DareuProvider(t, t.Clock, t.Caps);
        Assert.Empty(await p.PollAsync()); Assert.Contains(p.Diagnostics, line => line.StartsWith("  reply 1: 0904", StringComparison.Ordinal));
        var row = Assert.Single(await p.PollAsync()); Assert.Equal(("dareu:260d1074", 9), (row.Key, row.Level)); t.Complete();
    }
    [Fact]
    public async Task SplitTransactionOpensReplyFirstDrainsThenFeaturesAndClosesReplyFirst()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var s = new List<HidReplayStep>(); DareuQuery(s, c, r, CompxReply(90)); var t = new KeyboardTransactionsTransport(s);
        Assert.Equal((90, false), await new DareuProvider(t, t.Clock, t.Caps).QueryAsync(c.Path, r.Path)); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task LastEndpointPerUsageWinsAndWrongFf04IsNeverQueried()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var later = c with { Path = "last"u8.ToArray() }; var s = new List<HidReplayStep> { Enum(0x260d, c, r, later, c with { Path = "wrong"u8.ToArray(), UsagePage = 0xff04 }) }; DareuQuery(s, later, r, CompxReply(90)); var t = new KeyboardTransactionsTransport(s); var row = Assert.Single(await new DareuProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Equal("dareu:260d1074", row.Key); t.Complete();
    }
    [Fact]
    public async Task CacheNeverExpiresWhileCompleteReceiverIsPresentButMissingCollectionClearsIt()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var s = new List<HidReplayStep> { Enum(0x260d, c, r) }; DareuQuery(s, c, r, CompxReply(90, 1)); s.Add(Enum(0x260d, c, r)); DareuQuery(s, c, r, null); s.Add(Enum(0x260d, c)); s.Add(Enum(0x260d, c, r)); DareuQuery(s, c, r, null);
        var t = new KeyboardTransactionsTransport(s); var p = new DareuProvider(t, t.Clock, t.Caps); await p.PollAsync(); t.Clock.Milliseconds += 1000000000; var grey = Assert.Single(await p.PollAsync()); Assert.Equal(90, grey.Level); Assert.True(grey.Charging); Assert.False(grey.Online); Assert.True(grey.WakeOnInput); Assert.True(grey.Asleep); Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync()); t.Complete();
    }
    [Fact]
    public async Task PartialSecondOpenFailureClosesOnlyAcquiredReplyHandle()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var t = new KeyboardTransactionsTransport([Open(r, "r"), Open(c, "c") with { Failure = new IOException("busy") }, Close("r")]); Assert.Null(await new DareuProvider(t, t.Clock, t.Caps).QueryAsync(c.Path, r.Path)); t.Complete();
    }
    [Fact]
    public async Task InvalidFramesUseFourReadBudgetWithoutDelayAndEmptyReplyStopsImmediately()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var s = new List<HidReplayStep> { Open(r, "r"), Open(c, "c") }; for (int i = 0; i < 4; i++) s.Add(Read(17, 30, [255], "r")); s.Add(Send(CompxRequest(), "c")); for (int i = 0; i < 4; i++) s.Add(Read(17, 250, CompxReply(status: 1), "r")); s.Add(Close("r")); s.Add(Close("c")); var t = new KeyboardTransactionsTransport(s); Assert.Null(await new DareuProvider(t, t.Clock, t.Caps).QueryAsync(c.Path, r.Path)); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task CancelAfterFinalCloseCannotReplaceLastAnswerOrAffectItsOwnedCaps()
    {
        var c = Dareu(); var r = Dareu("r", reply: true); var steps = new List<HidReplayStep> { Enum(0x260d, c, r) }; DareuQuery(steps, c, r, CompxReply(90)); steps.Add(Enum(0x260d, c, r)); DareuQuery(steps, c, r, CompxReply(99, 1)); var t = new KeyboardTransactionsTransport(steps); var p = new DareuProvider(t, t.Clock, t.Caps); await p.PollAsync(); var old = p.SnapshotState(); using var token = new CancellationTokenSource(); t.AfterClose = token.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(token.Token)); Assert.Equal(old.Last, p.SnapshotState().Last); Assert.Empty(p.SnapshotState().Caps); t.Complete();
    }
}
