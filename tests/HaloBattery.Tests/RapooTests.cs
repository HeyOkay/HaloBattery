using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

public sealed class RapooTests
{
    [Theory]
    [InlineData(0, 1, true)] [InlineData(100, 2, true)] [InlineData(101, 1, false)] [InlineData(50, 0, false)] [InlineData(50, 3, false)]
    public void KeyboardBdReportKeepsOnlyDocumentedStateAndLevelFields(byte level, byte state, bool valid)
    {
        // Report 07 reads state 3 as charging and level 0 as no level since the BatteryTray port
        // (BatteryTrayRapooXentaTests); the keyboard's BD 01 report keeps these rules.
        var bdFrame = RapooFrame(level, state, true); if (valid) Assert.Equal(((int?)level, state == 2), RapooProvider.ParseReport(bdFrame)); else Assert.Null(RapooProvider.ParseReport(bdFrame));
        foreach (bool bd in new[] { false, true }) Assert.Null(RapooProvider.ParseReport(RapooFrame(level, state, bd)[..8]));
        Assert.Null(RapooProvider.ParseReport(Vt9()));
    }
    [Theory]
    [InlineData(7)] [InlineData(8)] [InlineData(32)] [InlineData(64)]
    public void OldVt9AcceptsOnlySevenBytePayloadWithZeroOnlyPaddingUpToCaller64Bound(int length)
    {
        var r = Packet(length, Vt9()); Assert.Equal((100, false), RapooProvider.ParseVt9Pro(r)); if (length > 7) { r[^1] = 1; Assert.Null(RapooProvider.ParseVt9Pro(r)); } Assert.Null(RapooProvider.ParseVt9Pro(Packet(65, Vt9()))); Assert.Null(RapooProvider.ParseVt9Pro(RapooFrame())); Assert.Null(RapooProvider.ParseVt9Pro(RapooFrame(bd: true)));
    }
    [Fact]
    public void CandidatesDeduplicateUsageRatherThanPathAndPrioritizeTwoThenEThenOtherVendor()
    {
        var a = Rapoo(); var e = Rapoo("e", usage: 0xe); var other = Rapoo("o", usage: 0xf); var consumer = Rapoo("consumer", page: 0xc, usage: 1); var duplicate = Rapoo("duplicate"); var mouse = Rapoo("m", page: 1, usage: 2); var key = Rapoo("k", page: 1, usage: 6);
        Assert.Equal(new[] { a, e, other, consumer }, RapooProvider.Candidates([consumer, other, e, mouse, a, key, duplicate]));
    }
    [Theory]
    [InlineData(0x1413, false)] [InlineData(0x185a, true)]
    public async Task PassiveListenerUsesOnlyFamilyParserAndBoundsSixteenOldVersusTwelveNewReads(int pid, bool old)
    {
        var a = Rapoo(pid: pid); var s = new List<HidReplayStep> { Open(a), Read(64, 250, old ? RapooFrame() : Vt9()) }; for (int i = 1; i < (old ? 16 : 12); i++) s.Add(Read(64, 250)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        Assert.Null(await new RapooProvider(t, t.Clock).ListenAsync(a.Path, old ? 16 : 12, old)); Assert.Equal(new double[] { 20 }, t.Clock.Delays); t.Complete();
    }
    [Theory]
    [InlineData(2, 0xff00, 2, 0x24ae)] [InlineData(1, 0xc, 1, 0x24ae)] [InlineData(1, 0xff00, 0xf, 0x24ae)] [InlineData(1, 0xff00, 2, 0x1234)]
    public async Task OldVt9OnlyDumpedVendorEndpointsOnInterfaceOneAreEligible(int iface, int page, int usage, int vid)
    {
        var a = Rapoo(pid: 0x185a, iface: iface, page: page, usage: usage) with { VendorId = (ushort)vid }; var t = new KeyboardTransactionsTransport([Enum(0x24ae, a)]); Assert.Empty(await new RapooProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task CableAndReceiverMergeByChargingWhileOldReceiverUsesIndependentKeyAndParser()
    {
        var recv = Rapoo(); var cable = Rapoo("c", 0x4613); var old = Rapoo("old", 0x185a); var keyboard = Rapoo("k", 0x1924); var s = new List<HidReplayStep> { Enum(0x24ae, old, cable, recv, keyboard) }; Passive(s, recv, 64, RapooFrame(90)); Passive(s, cable, 64, RapooFrame(80, 2)); Passive(s, keyboard, 64, RapooFrame(84, bd: true)); Passive(s, old, 64, Vt9()); var t = new KeyboardTransactionsTransport(s);
        var rows = await new RapooProvider(t, t.Clock).PollAsync(); Assert.Equal(3, rows.Count); var mouse = Assert.Single(rows, r => r.Key == "rapoo:1413"); Assert.Equal(80, mouse.Level); Assert.True(mouse.Charging); Assert.Equal("keyboard", Assert.Single(rows, r => r.Key == "rapoo:4824").Kind); Assert.Equal(100, Assert.Single(rows, r => r.Key == "rapoo:185a").Level); t.Complete();
    }
    [Fact]
    public async Task Gen2AbsenceKeepsGreyUntilStrict300ButOldAbsenceClearsLastChosenAndQuietImmediately()
    {
        var gen = Rapoo(); var old = Rapoo("old", 0x185a); var s = new List<HidReplayStep> { Enum(0x24ae, gen, old) }; Passive(s, gen, 64, RapooFrame(84, 2)); Passive(s, old, 64, Vt9()); s.Add(Enum(0x24ae)); s.Add(Enum(0x24ae));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new RapooProvider(t, t.Clock); await p.PollAsync(); t.Clock.Milliseconds = 299999; var grey = Assert.Single(await p.PollAsync()); Assert.Equal("rapoo:1413", grey.Key); Assert.False(grey.Charging); Assert.False(grey.Online); Assert.True(grey.Asleep); Assert.True(grey.WakeOnInput); var state = p.SnapshotState(); Assert.False(state.Last.ContainsKey("rapoo:185a")); Assert.False(state.Chosen.ContainsKey(0x185a)); Assert.False(state.Quiet.ContainsKey(0x185a)); t.Clock.Milliseconds = 300000; Assert.Empty(await p.PollAsync()); Assert.True(p.SnapshotState().Last.ContainsKey("rapoo:1413")); t.Complete();
    }
    [Fact]
    public async Task QuietUnlearnedReceiverScansThreeCollectionsInitiallyThenOnlyFirstUntilFifthQuietPoll()
    {
        var a = Rapoo(); var b = Rapoo("b", usage: 0xe); var c = Rapoo("c", usage: 0xf); var extra = Rapoo("d", usage: 0x10); var s = new List<HidReplayStep>();
        for (int poll = 0; poll < 6; poll++) { s.Add(Enum(0x24ae, extra, c, b, a)); Passive(s, a, 64, attempts: 12); if (poll is 0 or 5) { Passive(s, b, 64, attempts: 4); Passive(s, extra, 64, attempts: 4); } }
        var t = new KeyboardTransactionsTransport(s); var p = new RapooProvider(t, t.Clock); for (int i = 0; i < 6; i++) Assert.Empty(await p.PollAsync()); Assert.Equal(6, p.SnapshotState().Quiet[0x1413]); t.Complete();
    }
    [Fact]
    public async Task LearnedSecondCollectionIsListenedToAloneWithFullBudgetOnNextPoll()
    {
        var a = Rapoo(); var b = Rapoo("b", usage: 0xe); var s = new List<HidReplayStep> { Enum(0x24ae, a, b) }; Passive(s, a, 64, attempts: 12); Passive(s, b, 64, RapooFrame(84)); s.Add(Enum(0x24ae, a, b)); Passive(s, b, 64, attempts: 12); var t = new KeyboardTransactionsTransport(s); var p = new RapooProvider(t, t.Clock); await p.PollAsync(); var grey = Assert.Single(await p.PollAsync()); Assert.False(grey.Online); Assert.Equal(b.Path, p.SnapshotState().Chosen[0x1413]); t.Complete();
    }
    [Fact]
    public async Task CancelAfterCloseRestoresLastChosenQuietAndMetaIncludingNewLogicalKeyboard()
    {
        var a = Rapoo(); var b = Rapoo("b", 0x1924); var s = new List<HidReplayStep> { Enum(0x24ae, a) }; Passive(s, a, 64, RapooFrame()); s.Add(Enum(0x24ae, b)); Passive(s, b, 64, RapooFrame(90, 2, true)); var t = new KeyboardTransactionsTransport(s); var p = new RapooProvider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotState(); using var token = new CancellationTokenSource(); t.AfterClose = token.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(token.Token)); var current = p.SnapshotState(); Assert.Equal(old.Last, current.Last); Assert.Equal(old.Chosen[0x1413], current.Chosen[0x1413]); Assert.False(current.Chosen.ContainsKey(0x1924)); Assert.Equal(old.Quiet, current.Quiet); Assert.Equal(old.Meta, current.Meta); t.Complete();
    }
}
