using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

public sealed class InphicTests
{
    private static readonly int[] Family = [0x95, 0x90, 0x93, 0x99, 0x3f];
    private static readonly int[] Attack = [0x55, 0x10, 0x4e];
    [Theory]
    [InlineData(0, null)] [InlineData(1, 1)] [InlineData(100, 100)] [InlineData(101, null)]
    public void NormalLevelRangeExcludesZeroAndFamilyModelBytesCannotCrossReceivers(byte level, int? expected)
    {
        var r = InphicProvider.ParseFrame(InphicFrame(level: level), Family); if (expected is int value) Assert.Equal(((int?)value, false), r); else Assert.Null(r); Assert.Null(InphicProvider.ParseFrame(InphicFrame(), Attack)); Assert.Null(InphicProvider.ParseFrame(InphicFrame(0x55), Family)); Assert.Null(InphicProvider.ParseFrame([3, 0x95, 0x40], Family));
    }
    [Theory]
    [InlineData(0x95, 2, 100)] [InlineData(0x95, 3, null)] [InlineData(0x4e, 2, null)] [InlineData(0x4e, 3, null)] [InlineData(0x55, 2, 100)]
    public void X3MaxFullFlagMeansChargeOnlyWhileOtherModelsMeanHundred(byte model, byte sub, int? level) => Assert.Equal((level, true), InphicProvider.ParseFrame(InphicFrame(model, 67, sub), model is 0x95 ? Family : Attack));
    [Theory]
    [InlineData(0, 3, null, false)] [InlineData(1, 3, 10, true)] [InlineData(10, 1, 100, false)] [InlineData(11, 3, null, false)]
    public void R1UsesTenthsInBothIdleAndChargingFrames(byte raw, byte state, int? level, bool charging)
    { var got = InphicProvider.ParseFrame(InphicFrame(0x10, raw, state), Attack); if (level is int n) Assert.Equal(((int?)n, charging), got); else Assert.Null(got); }
    [Fact]
    public void CandidatesExcludeOsStreamsDeduplicatePathAndRankStatusBeforeVendorBeforeOther()
    {
        var a = Inphic("status"); var v = Inphic("vendor", page: 0xff00, usage: 1); var other = Inphic("other", page: 0xc, usage: 1); var duplicateUsage = Inphic("status2"); var k = Inphic("keys", page: 1, usage: 6); var m = Inphic("mouse", page: 1, usage: 2);
        Assert.Equal(new[] { a, duplicateUsage, v, other }, InphicProvider.Candidates([other, v, k, a, a, m, duplicateUsage]));
    }
    [Fact]
    public async Task ChargingOnlyThenLevelInsideSameWindowKeepsChargingAndRemembersBothFramesWithoutWrites()
    {
        var a = Inphic(); var t = new KeyboardTransactionsTransport([Open(a), Read(100, 250, InphicFrame(sub: 3)), Read(100, 250, InphicFrame(level: 67)), Close()]); var p = new InphicProvider(t, t.Clock);
        Assert.Equal(((int?)67, true), await p.ListenAsync(a, 12, Family, 0xfa65)); var state = p.SnapshotState(); Assert.Equal(2, state.History[0xfa65].Length); Assert.Equal(0x95, state.Model[0xfa65]); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task HistoryKeepsLastTwelveNonemptyFramesIncludingGarbageAndModelOnlyTracksAcceptedFrame()
    {
        var a = Inphic(); var s = new List<HidReplayStep> { Open(a) }; for (int i = 0; i < 13; i++) s.Add(Read(100, 250, [3, 0xff, 0x40, 1, (byte)i])); s.Add(Read(100, 250, InphicFrame(0x3f, 74))); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); var p = new InphicProvider(t, t.Clock);
        Assert.Equal(((int?)74, false), await p.ListenAsync(a, 14, Family, 0xfa65)); Assert.Equal(12, p.SnapshotState().History[0xfa65].Length); Assert.Equal(0x3f, p.SnapshotState().Model[0xfa65]); t.Complete();
    }
    [Fact]
    public async Task ObservedDeluxModelChangesDisplayNameAndAbsencePreservesChosenHistoryAndLast()
    {
        var a = Inphic(); var s = new List<HidReplayStep> { Enum(0x1d57, a) }; Passive(s, a, 100, InphicFrame(0x3f, 74)); s.Add(Enum(0x1d57)); s.Add(Enum(0x1d57, a)); Passive(s, a, 100, attempts: 12); var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock);
        Assert.Equal("Delux M900 Pro", Assert.Single(await p.PollAsync()).Name); var old = p.SnapshotState(); Assert.Empty(await p.PollAsync()); var kept = Assert.Single(await p.PollAsync()); Assert.Equal(74, kept.Level); Assert.True(kept.Online); Assert.Equal(old.Last[0xfa65], p.SnapshotState().Last[0xfa65]); Assert.Equal(old.Chosen[0xfa65], p.SnapshotState().Chosen[0xfa65]); t.Complete();
    }
    [Fact]
    public async Task MissedPushStaysOnlineBelow90ThenGreyBelow300AndNeverErasesLastAtExpiry()
    {
        var a = Inphic(); var s = new List<HidReplayStep> { Enum(0x1d57, a) }; Passive(s, a, 100, InphicFrame()); for (int i = 0; i < 4; i++) { s.Add(Enum(0x1d57, a)); Passive(s, a, 100, attempts: 12); } var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock); await p.PollAsync();
        t.Clock.Milliseconds = 89999; Assert.True(Assert.Single(await p.PollAsync()).Online); t.Clock.Milliseconds = 90000; Assert.False(Assert.Single(await p.PollAsync()).Online); t.Clock.Milliseconds = 299999; Assert.Equal(75, Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 300000; Assert.Empty(await p.PollAsync()); Assert.Single(p.SnapshotState().Last); t.Complete();
    }
    [Fact]
    public async Task InitialSweepUsesFullStatusBudgetAndShortFallbackThenBackoffKeepsListeningOnStatus()
    {
        var a = Inphic(); var v = Inphic("v", page: 0xff00, usage: 1); var s = new List<HidReplayStep> { Enum(0x1d57, v, a) }; Passive(s, a, 100, attempts: 12); Passive(s, v, 100, attempts: 2); s.Add(Enum(0x1d57, v, a)); Passive(s, a, 100, attempts: 12); s.Add(Enum(0x1d57, v, a)); Passive(s, a, 100, attempts: 12); Passive(s, v, 100, InphicFrame(level: 80));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock); Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 59999; Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 60000; Assert.Equal(80, Assert.Single(await p.PollAsync()).Level); Assert.Equal(v.Path, p.SnapshotState().Chosen[0xfa65]); t.Complete();
    }
    [Fact]
    public async Task CancellationAtFinalCloseRestoresAllSixStateDictionaries()
    {
        var a = Inphic(); var s = new List<HidReplayStep> { Enum(0x1d57, a) }; Passive(s, a, 100, InphicFrame()); s.Add(Enum(0x1d57, a)); Passive(s, a, 100, InphicFrame(0x3f, 99)); var t = new KeyboardTransactionsTransport(s); var p = new InphicProvider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotState(); using var c = new CancellationTokenSource(); t.AfterClose = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); var current = p.SnapshotState(); Assert.Equal(old.Last, current.Last); Assert.Equal(old.Charging, current.Charging); Assert.Equal(old.Chosen[0xfa65], current.Chosen[0xfa65]); Assert.Equal(old.History[0xfa65], current.History[0xfa65]); Assert.Equal(old.Swept, current.Swept); Assert.Equal(old.Model, current.Model); t.Complete();
    }
    [Fact]
    public async Task ChargingHeartbeatKeepsPriorLevelAndRefreshesFreshnessRatherThanFreezingOldTimestamp()
    {
        var a = Inphic(); var steps = new List<HidReplayStep> { Enum(0x1d57, a) }; Passive(steps, a, 100, InphicFrame()); steps.Add(Enum(0x1d57, a)); steps.Add(Open(a)); steps.Add(Read(100, 250, InphicFrame(sub: 3))); for (int n = 1; n < 12; n++) steps.Add(Read(100, 250)); steps.Add(Close()); steps.Add(Enum(0x1d57, a)); Passive(steps, a, 100, attempts: 12); var t = new KeyboardTransactionsTransport(steps) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock); await p.PollAsync(); t.Clock.Milliseconds = 80000; var charging = Assert.Single(await p.PollAsync()); Assert.Equal(75, charging.Level); Assert.True(charging.Charging); Assert.Equal(1080, p.SnapshotState().Last[0xfa65].When); t.Clock.Milliseconds = 120000; var kept = Assert.Single(await p.PollAsync()); Assert.Equal(75, kept.Level); Assert.True(kept.Online); Assert.True(kept.Charging); t.Complete();
    }
    [Fact]
    public async Task KnownQuietCollectionResweepsOnlyAt600SecondsAndCanMoveToVendorCollection()
    {
        var a = Inphic(); var v = Inphic("v", page: 0xff00, usage: 1); var steps = new List<HidReplayStep> { Enum(0x1d57, a, v) }; Passive(steps, a, 100, InphicFrame()); steps.Add(Enum(0x1d57, a, v)); Passive(steps, a, 100, attempts: 12); steps.Add(Enum(0x1d57, a, v)); Passive(steps, a, 100, attempts: 12); Passive(steps, v, 100, InphicFrame(level: 80)); var t = new KeyboardTransactionsTransport(steps) { AdvanceReadTime = false }; var p = new InphicProvider(t, t.Clock); await p.PollAsync(); t.Clock.Milliseconds = 599999; Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 600000; Assert.Equal(80, Assert.Single(await p.PollAsync()).Level); Assert.Equal(v.Path, p.SnapshotState().Chosen[0xfa65]); t.Complete();
    }
}
