using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using NSubstitute;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

public sealed class AtkKeyboardTests
{
    private static AtkKeyboardProvider Provider(KeyboardTransactionsTransport t, MchoseFakeActivity gate) => new(t, t.Clock, gate, () => t.Clock.Milliseconds / 1000d);
    [Theory]
    [InlineData(0, 0, true)] [InlineData(100, 1, true)] [InlineData(59, 2, true)] [InlineData(101, 0, false)] [InlineData(59, 3, false)]
    public void BatteryReplyMatchesSequenceCommandOffsetsAndSourcePowerStates(byte level, byte state, bool valid)
    {
        var r = AtkReply(level, state, 0x6a01); if (valid) Assert.Equal(((int)level, state is 1 or 2), AtkKeyboardProvider.BatteryReply(r, 0x6a01)); else Assert.Null(AtkKeyboardProvider.BatteryReply(r, 0x6a01));
        Assert.Null(AtkKeyboardProvider.BatteryReply(r, 0x6a02)); for (int n = 0; n < 10; n++) Assert.Null(AtkKeyboardProvider.BatteryReply(r[..n], 0x6a01));
        foreach (int i in new[] { 0, 3, 5, 6 }) { var bad = AtkReply(sequence: 0x6a01); bad[i] ^= 1; Assert.Null(AtkKeyboardProvider.BatteryReply(bad, 0x6a01)); }
    }
    [Theory]
    [InlineData(false, true)] [InlineData(true, false)]
    public async Task InactivityOrFailedListenerNeverFallsBackToActivePolling(bool active, bool started)
    {
        var a = Atk(); var t = new KeyboardTransactionsTransport([Enum(0x320f, a)]); var activity = new MchoseFakeActivity { IsActive = active, StartResult = started }; using var p = Provider(t, activity);
        var r = Assert.Single(await p.PollAsync()); Assert.True(r.PollingPaused); Assert.False(r.Online); Assert.Null(r.Level); Assert.True(activity.Closes > 0); t.Complete();
    }
    [Fact]
    public async Task ExactSingleBatteryRequestSkipsStaleFramesAndHoldsSuccessfulReceiverFor300Seconds()
    {
        var a = Atk(); var keys = a with { Path = "keys"u8.ToArray(), UsagePage = 1, Usage = 6 }; var s = new List<HidReplayStep> { Enum(0x320f, a, keys), Open(a), Write(AtkRequest()), Read(64, 100, AtkReply(sequence: 20)), Read(64, 100, AtkReply(60, 2)), Close(), Enum(0x320f, a, keys), Enum(0x320f, a, keys) }; AtkQuery(s, a, 62, sequence: 2);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var first = Assert.Single(await p.PollAsync()); Assert.Equal(60, first.Level); Assert.True(first.Charging); Assert.Equal(new[] { 300d }, activity.Held); Assert.Equal(keys.Path, Assert.Single(activity.Configured));
        t.Clock.Milliseconds = 299999; Assert.Equal(60, Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 300000; Assert.Equal(62, Assert.Single(await p.PollAsync()).Level); Assert.Equal(2, activity.Held.Count); t.Complete();
    }
    [Fact]
    public async Task FailedQueryUsesThirtySecondRetryAndDoesNotHoldActivity()
    {
        var a = Atk(); var s = new List<HidReplayStep> { Enum(0x320f, a), Open(a), Write(AtkRequest()), Read(64, 100) with { Failure = new IOException("busy") }, Close(), Enum(0x320f, a), Enum(0x320f, a) }; AtkQuery(s, a, 58, sequence: 2);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity); var unknown = Assert.Single(await p.PollAsync()); Assert.Null(unknown.Level); Assert.False(unknown.PollingPaused); Assert.False(unknown.WakeOnInput); Assert.Empty(activity.Held);
        t.Clock.Milliseconds = 29999; Assert.Null(Assert.Single(await p.PollAsync()).Level); t.Clock.Milliseconds = 30000; Assert.Equal(58, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task CableWinsWithoutActivityAndEveryPollReadsDespiteFreshReceiverCache()
    {
        var a = Atk(); var cable = Atk("c", true); var s = new List<HidReplayStep> { Enum(0x320f, a, cable) }; AtkQuery(s, cable, 91, 1); s.Add(Enum(0x320f, a, cable)); AtkQuery(s, cable, 92, 0, 2);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity { IsActive = false }; using var p = Provider(t, activity); Assert.Equal(91, Assert.Single(await p.PollAsync()).Level); Assert.Equal(92, Assert.Single(await p.PollAsync()).Level); Assert.Equal(0, activity.Starts); Assert.Empty(activity.Configured); t.Complete();
    }
    [Fact]
    public async Task CableToReceiverKeepsLevelButHidesChargeAndTimersWhilePaused()
    {
        var cable = Atk("c", true); var a = Atk(); var s = new List<HidReplayStep> { Enum(0x320f, cable) }; AtkQuery(s, cable, 91, 1); s.Add(Enum(0x320f, a)); var t = new KeyboardTransactionsTransport(s); var activity = new MchoseFakeActivity { IsActive = false }; using var p = Provider(t, activity);
        var first = Assert.Single(await p.PollAsync()); var idle = Assert.Single(await p.PollAsync()); Assert.Equal(first.Key, idle.Key); Assert.Equal(91, idle.Level); Assert.False(idle.Charging); Assert.False(idle.Online); Assert.True(idle.PollingPaused); Assert.Equal("", idle.Approx); t.Complete();
    }
    [Fact]
    public async Task SwitchingSupportedBrandOnSamePathNeverRelabelsOldLevelAndRemovalResetsIt()
    {
        var a = Atk(); var vgn = Atk(product: "VGN N75 PRO 2.4G Dongle"); var s = new List<HidReplayStep> { Enum(0x320f, a) }; AtkQuery(s, a, 91); s.Add(Enum(0x320f, vgn)); s.Add(Enum(0x320f)); s.Add(Enum(0x320f, a)); var t = new KeyboardTransactionsTransport(s); var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        await p.PollAsync(); activity.IsActive = false; var v = Assert.Single(await p.PollAsync()); Assert.Equal("atk_keyboard:320f:5088:vgn-n75-pro", v.Key); Assert.Equal("VGN N75 PRO", v.Name); Assert.Null(v.Level); Assert.Empty(await p.PollAsync()); Assert.Null(Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Theory]
    [InlineData("Rainy 75", 0x5088, 0xff1c, 0x92)] [InlineData("ATK V75X 2.4G Dongle", 0x5055, 0xff1c, 0x92)]
    [InlineData("ATK V75X", 0x5055, 1, 6)] [InlineData("VGN N75 PRO", 0x5055, 0xff1c, 0x92)]
    public async Task SharedPidsAndOtherCollectionsNeverBorrowAnAllowedKeyboardIdentity(string product, int pid, int page, int usage)
    {
        var a = Atk() with { Product = product, ProductId = (ushort)pid, UsagePage = (ushort)page, Usage = (ushort)usage }; var t = new KeyboardTransactionsTransport([Enum(0x320f, a)]); var activity = new MchoseFakeActivity(); using var p = Provider(t, activity); Assert.Empty(await p.PollAsync()); Assert.Equal(0, activity.Starts); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterReadOrHandleCloseRollsBackSequenceCacheTimersPathLabelAndRevision(bool close)
    {
        var a = Atk(); var b = Atk("b", true); var s = new List<HidReplayStep> { Enum(0x320f, a) }; AtkQuery(s, a, 59, 1); s.Add(Enum(0x320f, b)); AtkQuery(s, b, 90, 2, 2); s.Add(Enum(0x320f, b)); AtkQuery(s, b, 60, 0, 2);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity); await p.PollAsync(); var old = p.SnapshotState(); using var c = new CancellationTokenSource(); if (close) t.AfterClose = c.Cancel; else t.AfterRead = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); var current = p.SnapshotState(); Assert.Equal(old.Sequence, current.Sequence); Assert.Equal(old.Cached, current.Cached); Assert.Equal(old.Fresh, current.Fresh); Assert.Equal(old.Tried, current.Tried); Assert.Equal(old.Path, current.Path); Assert.Equal(old.Label, current.Label); Assert.Equal(old.Paused, current.Paused); Assert.Equal(old.Revision, current.Revision);
        t.AfterRead = null; t.AfterClose = null; Assert.Equal(60, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task WatchLeasePublishesPausedThenFreshOnWakeAndRejectsLateLeaseAfterCancel()
    {
        var a = Atk(); var s = new List<HidReplayStep> { Enum(0x320f, a), Enum(0x320f, a) }; AtkQuery(s, a, 64); var t = new KeyboardTransactionsTransport(s); var activity = new MchoseFakeActivity { IsActive = false }; using var p = Provider(t, activity); using var c = new CancellationTokenSource();
        var first = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously); var fresh = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watch = p.WatchAsync(update => { if (update.FreshKeys.Count == 0) first.TrySetResult(update); else fresh.TrySetResult(update); }, c.Token);
        Assert.True(Assert.Single((await first.Task.WaitAsync(TimeSpan.FromSeconds(3))).Statuses).PollingPaused); Assert.Equal(0, activity.Closes); Assert.True(Assert.Single(await p.PollAsync()).PollingPaused);
        activity.IsActive = true; activity.Signal(); var measured = await fresh.Task.WaitAsync(TimeSpan.FromSeconds(3)); Assert.Equal(64, Assert.Single(measured.Statuses).Level); Assert.Contains("atk_keyboard:320f:5088", measured.FreshKeys);
        c.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch); Assert.True(activity.Closes > 0); Assert.Equal(0, activity.Subscribers); t.Complete();
    }
    [Fact]
    public async Task SilentDirectReadUsesOneSecondMonotonicBudgetAndNeverResends()
    {
        var a = Atk(); var steps = new List<HidReplayStep> { Open(a), Write(AtkRequest()) }; for (int i = 0; i < 10; i++) steps.Add(Read(64, 100)); steps.Add(Close()); var t = new KeyboardTransactionsTransport(steps); using var p = Provider(t, new MchoseFakeActivity());
        Assert.Null(await p.ReadAsync(a.Path)); Assert.Equal(1000, t.Clock.Milliseconds); Assert.Equal(1, p.SnapshotState().Sequence); Assert.Equal(AtkRequest(65535), AtkKeyboardProvider.MakeRequest(65535)); t.Complete();
    }
    [Fact]
    public async Task CancelDuringFreshHoldRollsBackAlreadyAssignedCacheTimersSequenceAndRevision()
    {
        var a = Atk(); var steps = new List<HidReplayStep> { Enum(0x320f, a) }; AtkQuery(steps, a, 88, 1); steps.Add(Enum(0x320f, a)); AtkQuery(steps, a, 62, sequence: 1); var t = new KeyboardTransactionsTransport(steps); using var c = new CancellationTokenSource(); var gate = Substitute.For<IKeyboardActivityGate>(); gate.Start(Arg.Any<CancellationToken>()).Returns(true); gate.Active().Returns(true); bool cancelNow = true; gate.When(g => g.Hold(300)).Do(_ => { if (cancelNow) c.Cancel(); });
        using var p = new AtkKeyboardProvider(t, t.Clock, gate, () => t.Clock.Milliseconds / 1000d); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); var current = p.SnapshotState(); Assert.Equal(0, current.Sequence); Assert.Null(current.Cached); Assert.Null(current.Fresh); Assert.Null(current.Tried); Assert.Null(current.Path); Assert.Equal(0, current.Revision); gate.Received().Hold(0);
        cancelNow = false; Assert.Equal(62, Assert.Single(await p.PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task RealActivityGateStopsRequestsAtTenSecondsEvenWhenBatteryCacheIsFresh()
    {
        var a = Atk(); var keys = a with { Path = "typing"u8.ToArray(), UsagePage = 1, Usage = 6 }; var steps = new List<HidReplayStep> { Enum(0x320f, a, keys), Enum(0x320f, a, keys) }; AtkQuery(steps, a, 77); steps.Add(Enum(0x320f, a, keys)); var t = new KeyboardTransactionsTransport(steps) { AdvanceReadTime = false }; var listener = new ActivityListener(); using var gate = new KeyboardActivityGate(() => t.Clock.Milliseconds / 1000d, listener); using var p = new AtkKeyboardProvider(t, t.Clock, gate, () => t.Clock.Milliseconds / 1000d);
        Assert.True(Assert.Single(await p.PollAsync()).PollingPaused); gate.Observe(1, keys.Path); Assert.Equal(77, Assert.Single(await p.PollAsync()).Level); Assert.Equal(300, gate.NextWake); t.Clock.Milliseconds = 10000; var paused = Assert.Single(await p.PollAsync()); Assert.True(paused.PollingPaused); Assert.Equal(77, paused.Level); Assert.False(paused.Charging); Assert.False(paused.Online); t.Complete();
    }
    [Fact]
    public async Task GateCloseFailureCannotLeakPollSemaphoreOrCommitTheRejectedReading()
    {
        var a = Atk(); var steps = new List<HidReplayStep> { Enum(0x320f, a) }; AtkQuery(steps, a, 88); steps.Add(Enum(0x320f, a)); AtkQuery(steps, a, 62); var t = new KeyboardTransactionsTransport(steps); var gate = Substitute.For<IKeyboardActivityGate>(); gate.Start(Arg.Any<CancellationToken>()).Returns(true); gate.Active().Returns(true); bool fail = true; gate.When(g => g.Close()).Do(_ => { if (fail) throw new IOException("injected listener close failure"); }); using var p = new AtkKeyboardProvider(t, t.Clock, gate, () => t.Clock.Milliseconds / 1000d);
        await Assert.ThrowsAsync<IOException>(() => p.PollAsync()); Assert.Null(p.SnapshotState().Cached); Assert.Equal(0, p.SnapshotState().Sequence); fail = false; Assert.Equal(62, Assert.Single(await p.PollAsync().WaitAsync(TimeSpan.FromSeconds(2))).Level); t.Complete();
    }
    [Fact]
    public async Task WatchCleanupFailureStillClearsWatchingStateAndReleasesWatchAndPollGates()
    {
        var a = Atk(); var t = new KeyboardTransactionsTransport([Enum(0x320f, a), Enum(0x320f, a)]); var gate = Substitute.For<IKeyboardActivityGate>(); gate.Start(Arg.Any<CancellationToken>()).Returns(true); gate.Active().Returns(false); bool fail = true; gate.When(g => g.Close()).Do(_ => { if (fail) throw new IOException("injected watch close failure"); }); using var p = new AtkKeyboardProvider(t, t.Clock, gate); using var c = new CancellationTokenSource(); var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously); var watch = p.WatchAsync(_ => ready.TrySetResult(), c.Token);
        await ready.Task.WaitAsync(TimeSpan.FromSeconds(2)); c.Cancel(); await Assert.ThrowsAsync<IOException>(() => watch); fail = false; Assert.True(Assert.Single(await p.PollAsync().WaitAsync(TimeSpan.FromSeconds(2))).PollingPaused); t.Complete();
    }
    // #847 (Reccazr R66): its receiver reports only "Wireless Gaming Keyboard". The battery collection is picked past a
    // near-miss collection listed first (same product, usage 0x91), the owner's reply 04 01 00 1A .. 57 00 reads 87 %,
    // not charging, and the icon keeps the receiver's own name and key, not "Reccazr R66".
    [Fact]
    public async Task GenericWirelessGamingKeyboardReceiverIsReadUnderItsOwnName()
    {
        var keys = Atk("keys", product: "Wireless Gaming Keyboard") with { UsagePage = 1, Usage = 6 };
        var nearMiss = Atk("near", product: "Wireless Gaming Keyboard") with { Usage = 0x91 };
        var receiver = Atk("r66", product: "Wireless Gaming Keyboard");
        Assert.Equal(Convert.FromHexString("0401001A000000005700"), AtkReply(0x57, 0, 1)[..10]);
        var s = new List<HidReplayStep> { Enum(0x320f, keys, nearMiss, receiver) }; AtkQuery(s, receiver, 0x57);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("atk_keyboard:320f:5088:wireless-gaming-keyboard", "Wireless Gaming Keyboard", (int?)87, false), (status.Key, status.Name, status.Level, status.Charging));
        Assert.Equal(keys.Path, Assert.Single(activity.Configured)); t.Complete();
    }
    // A generic receiver listed first never takes the one read slot from a receiver with a brand name.
    [Fact]
    public async Task NamedReceiverIsReadBeforeAGenericWirelessGamingKeyboardReceiver()
    {
        var generic = Atk("generic", product: "Wireless Gaming Keyboard"); var atk = Atk("atk");
        var s = new List<HidReplayStep> { Enum(0x320f, generic, atk) }; AtkQuery(s, atk, 64);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var activity = new MchoseFakeActivity(); using var p = Provider(t, activity);
        var status = Assert.Single(await p.PollAsync());
        Assert.Equal(("atk_keyboard:320f:5088", "ATK V75X", (int?)64), (status.Key, status.Name, status.Level));
        Assert.Contains(p.Diagnostics, d => d.Contains("Wireless Gaming Keyboard receiver also connected", StringComparison.Ordinal)); t.Complete();
    }
    private sealed class ActivityListener : IKeyboardActivityListener
    {
        public bool Start(Action<int, string> observe, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return true; }
        public void Close() { }
        public void Dispose() { }
    }
}
