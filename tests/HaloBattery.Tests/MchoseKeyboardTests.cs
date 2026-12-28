using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.MchoseTestWire;

namespace HaloBattery.Tests;

public sealed class MchoseKeyboardTests
{
    [Theory]
    [InlineData("k99")]
    [InlineData("kb")]
    [InlineData("v9")]
    public async Task AuthoritativeVidAbsenceAvoidsHidApiAndNeverStartsActivity(string kind)
    {
        var native = Substitute.For<IHidTransport>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var transport = new HidEnumerationCache(native, presence); var activity = new MchoseFakeActivity();
        using var k99 = new MchoseK99Provider(transport, activity: activity);
        IDeviceProvider provider = kind switch { "k99" => k99, "kb" => new MchoseKbProvider(transport), _ => new MchoseV9Provider(transport) };
        Assert.Empty(await provider.PollAsync()); Assert.Empty(native.ReceivedCalls()); Assert.Equal(0, activity.Starts); Assert.Equal(0, transport.NativeEnumerations);
    }

    [Fact]
    public void KbWireIsTwentyBytesAndEveryNineteenByteTruncationIsRejected()
    {
        Assert.Equal(KbRequest(), MchoseKbProvider.Request()); var captured = KbReply();
        Assert.Equal((100, 1), MchoseKbProvider.ParseReply(captured));
        for (int length = 0; length < 20; length++) Assert.Null(MchoseKbProvider.ParseReply(captured[..length]));
        Assert.Null(MchoseKbProvider.ParseReply([.. captured, 0]));
        foreach (int index in new[] { 0, 1, 2, 3, 5, 19 }) { var corrupted = captured.ToArray(); corrupted[index] ^= 1; Assert.Null(MchoseKbProvider.ParseReply(corrupted)); }
        Assert.Null(MchoseKbProvider.ParseReply(KbReply(101)));
    }

    [Theory]
    [InlineData(0, false)]
    [InlineData(1, false)]
    [InlineData(0x10, true)]
    [InlineData(0x11, true)]
    [InlineData(0x20, null)]
    [InlineData(0xff, null)]
    public void KbChargingUsesOnlyHighNibble(int flags, bool? expected) => Assert.Equal(expected, MchoseKbProvider.ParseCharging(flags));

    [Theory]
    [InlineData(0x2001, 0, 1, false, true)]
    [InlineData(0x2004, 100, 0x10, true, true)]
    [InlineData(0x2004, 50, 0x20, false, false)]
    public async Task KbExactRequestHandlesBoundaryLevelsAndUnknownCharging(int pid, int level, int flags, bool charging, bool known)
    {
        var info = Info(0x41e4, pid, 0xff02, 2); var steps = KbStart(info);
        steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply((byte)level, (byte)flags))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseKbProvider(test, test.Clock).PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal(known, status.ChargingKnown); Assert.True(status.WakeOnInput); test.Complete();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(0)]
    [InlineData(19)]
    [InlineData(21)]
    public async Task KbPartialOrRefusedWriteDoesNotConsumeStaleInput(int result)
    {
        var steps = KbStart(Info(0x41e4, 0x2001, 0xff02, 2)); steps.Add(Send(KbRequest()) with { Result = result }); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Null(Assert.Single(await new MchoseKbProvider(test, test.Clock).PollAsync()).Level); test.Complete();
    }

    [Theory]
    [InlineData(0x5253, 0x2001, 0xff02, 2, 1)]
    [InlineData(0x41e4, 0x2002, 0xff02, 2, 1)]
    [InlineData(0x41e4, 0x2001, 0xff04, 2, 1)]
    [InlineData(0x41e4, 0x2001, 0xff02, 1, 1)]
    [InlineData(0x41e4, 0x2001, 0xff02, 2, 2)]
    public async Task KbOnlyExactModelAndCollectionCanOpenAHandle(int vid, int pid, int page, int usage, int iface)
    {
        // mchose_kb.py enumerates its VENDORS in sorted order: the Compx id 3554, then 41E4
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x3554, 0).Returns([]); hid.Enumerate(0x41e4, 0).Returns([Info(vid, pid, page, usage, iface)]);
        _ = await new MchoseKbProvider(hid).PollAsync();
        Assert.Equal(new object[] { (ushort)0x3554, (ushort)0x41e4 }, hid.ReceivedCalls().Select(call => { Assert.Equal(nameof(IHidTransport.Enumerate), call.GetMethodInfo().Name); return call.GetArguments()[0]!; }));
    }

    // test_device_pr352_mchose_kb.py: G75 Pro on the shared Compx receiver 3554:FA09 (#612, #636)
    private static HidDeviceInfo G75(int page = 0xff02) => Info(0x3554, 0xfa09, page, 2, path: "kb-1-ff02-02");
    private sealed class Lengths(int? output) : HaloBattery.Core.Providers.Generic.IGenericHidReportCaps
    {
        public int Calls;
        public HidReportLengths? Get(byte[] path) { Calls++; return output is int value ? new(0, value, 0) : null; }
    }
    private static List<HidReplayStep> G75Start() => [Enumerate(0x3554, G75()), Enumerate(0x41e4), Open(G75()), Mode()];

    [Fact]
    public async Task AnAulaF87ProOnItsCableShowsItsLevelAndCharging()
    {
        // #360: an AULA F87 Pro on the same 3554:FA09 receiver, captured on its charging cable
        // with test build 2: 0x52 = 82 % with the charge nibble 1 (flags 0x10). That build showed
        // "no link", so this replay checks the frame decodes as level + charging; the charging
        // icon itself was confirmed in a later pre-release run (73 %, comment 7624421451).
        var captured = Convert.FromHexString("134a0100025210" + new string('0', 24) + "c2"); Assert.Equal(KbReply(0x52, 0x10), captured);
        var steps = G75Start(); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, captured)); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseKbProvider(test, test.Clock, new Lengths(20)).PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Compx 2.4 GHz keyboard", (int?)82, true, true, true), (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Online)); test.Complete();
    }

    [Fact]
    public async Task G75ProOnTheCompxReceiverIsReadAndNamedAfterTheReceiver()
    {
        var captured = Convert.FromHexString("134a0100022f01" + new string('0', 24) + "90"); Assert.Equal(KbReply(0x2f), captured);
        var steps = G75Start(); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, captured)); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseKbProvider(test, test.Clock, new Lengths(20)).PollAsync());
        Assert.Equal(("mchose_kb:3554fa09", "Compx 2.4 GHz keyboard", (int?)47, false, true, "keyboard"), (status.Key, status.Name, status.Level, status.Charging, status.Online, status.Kind)); test.Complete();
    }

    [Fact]
    public async Task SilentCompxReceiverGetsNoGhostIconButAKnownLevelStaysGreyed()
    {
        var test = new MchoseTestTransport([.. G75Start(), .. KbSilent(), Close()]);
        Assert.Empty(await new MchoseKbProvider(test, test.Clock, new Lengths(20)).PollAsync()); test.Complete();
        var steps = G75Start(); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(0x2f))); steps.Add(Close()); steps.AddRange(G75Start()); steps.AddRange(KbSilent()); steps.Add(Close());
        var asleep = new MchoseTestTransport(steps); var provider = new MchoseKbProvider(asleep, asleep.Clock, new Lengths(20));
        Assert.Equal(47, Assert.Single(await provider.PollAsync()).Level);
        var greyed = Assert.Single(await provider.PollAsync()); Assert.Equal(("mchose_kb:3554fa09", (int?)47, false), (greyed.Key, greyed.Level, greyed.Online)); asleep.Complete();
    }

    [Theory]
    [InlineData(17)] [InlineData(null)] [InlineData(0)] [InlineData(64)]
    public async Task AnAulaFa09CollectionIsNeverWrittenTo(int? length)
    {
        var lengths = new Lengths(length); var test = new MchoseTestTransport([Enumerate(0x3554, G75()), Enumerate(0x41e4)]); var provider = new MchoseKbProvider(test, test.Clock, lengths);
        Assert.Empty(await provider.PollAsync()); Assert.Contains(provider.Diagnostics, line => line.Contains("nothing sent", StringComparison.Ordinal)); Assert.Equal(1, lengths.Calls); test.Complete();
    }

    [Fact]
    public async Task TheLengthGateDoesNotApplyToMchoseReceivers()
    {
        var info = Info(0x41e4, 0x2001, 0xff02, 2); var lengths = new Lengths(null);
        var steps = KbStart(info); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(0x2a, 0))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseKbProvider(test, test.Clock, lengths).PollAsync());
        Assert.Equal(("mchose_kb:2001", (int?)42), (status.Key, status.Level)); Assert.Equal(0, lengths.Calls); test.Complete();
    }

    [Fact]
    public async Task KbReadExceptionRetriesWholeQueryOnSameHandleAndCloses()
    {
        var steps = KbStart(Info(0x41e4, 0x2001, 0xff02, 2)); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100) with { Failure = new IOException("transient") });
        steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(42))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Equal(42, Assert.Single(await new MchoseKbProvider(test, test.Clock).PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task KbCacheIsIndefiniteAndOfflineChargingKnowledgeReturnsToSourceDefault()
    {
        var good = Info(0x41e4, 0x2001, 0xff02, 2); var wrong = good with { UsagePage = 1 };
        var steps = KbStart(good); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(42, 0x20))); steps.Add(Close());
        steps.AddRange(KbEnumerate()); steps.AddRange(KbEnumerate(wrong));
        var test = new MchoseTestTransport(steps); var provider = new MchoseKbProvider(test, test.Clock);
        Assert.False(Assert.Single(await provider.PollAsync()).ChargingKnown); Assert.Empty(await provider.PollAsync()); test.Clock.Milliseconds += 9_000_000;
        var stale = Assert.Single(await provider.PollAsync()); Assert.Equal(42, stale.Level); Assert.False(stale.Online); Assert.True(stale.ChargingKnown); Assert.False(stale.Charging); test.Complete();
    }

    [Fact]
    public async Task KbAnySuccessfulModelSuppressesOfflineFallbackForOtherSilentModels()
    {
        var a = Info(0x41e4, 0x2001, 0xff02, 2); var b = Info(0x41e4, 0x2004, 0xff02, 2, path: "g98");
        var steps = KbStart(a); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(90))); steps.Add(Close());
        steps.AddRange(KbEnumerate(a with { UsagePage = 1 }, b)); steps.Add(Open(b)); steps.Add(Mode()); steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(25))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var provider = new MchoseKbProvider(test, test.Clock); await provider.PollAsync();
        var result = Assert.Single(await provider.PollAsync()); Assert.Equal("mchose_kb:2004", result.Key); Assert.Equal(25, result.Level); test.Complete();
    }

    [Fact]
    public async Task KbCancelledFinalReplyCannotPopulateOfflineCache()
    {
        var info = Info(0x41e4, 0x2001, 0xff02, 2); var steps = KbStart(info);
        steps.Add(Send(KbRequest())); steps.Add(Read(20, 100, KbReply(77))); steps.Add(Close()); steps.AddRange(KbEnumerate(info with { UsagePage = 1 }));
        using var cancel = new CancellationTokenSource(); var test = new MchoseTestTransport(steps) { AfterRead = cancel.Cancel }; var provider = new MchoseKbProvider(test, test.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Null(Assert.Single(await provider.PollAsync()).Level); test.Complete();
    }

    [Fact]
    public void K99RequestAndGlwChecksumSizeOffsetRulesAreSourceExact()
    {
        Assert.Equal(GlwRequest(), MchoseK99Provider.WireRequest()); Assert.Equal(GlwRequest()[1..], MchoseK99Provider.MakeRequest());
        Assert.Equal((0, false, 0), MchoseK99Provider.ParseReply(GlwReply(0)));
        Assert.Equal((100, true, 228), MchoseK99Provider.ParseReply(GlwReply(100, true, reportId: true)));
        Assert.Equal((41, false, 41), MchoseK99Provider.ParseReply(GlwReply(41, size: 33)));
        Assert.Null(MchoseK99Provider.ParseReply(GlwReply(101))); Assert.Null(MchoseK99Provider.ParseReply(GlwReply(size: 32)));
        var reply = GlwReply(); reply[3] ^= 255; Assert.Null(MchoseK99Provider.ParseReply(reply));
        reply = GlwReply(); reply[5] = 1; Assert.Null(MchoseK99Provider.ParseReply(reply));
        for (int length = 0; length < 64; length++) Assert.Null(MchoseK99Provider.ParseReply(GlwReply()[..length]));
    }

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, false)]
    public async Task K99InactiveOrUnavailableActivityPausesWithoutOpeningHid(bool active, bool started)
    {
        var info = Info(0x3837, 0x3033, 1, 0); var test = new MchoseTestTransport([Enumerate(0x3837, info)]);
        var gate = new MchoseFakeActivity { IsActive = active, StartResult = started }; using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        var status = Assert.Single(await provider.PollAsync()); Assert.True(status.PollingPaused); Assert.False(status.ChargingKnown); Assert.False(status.Online); Assert.Null(status.Level);
        Assert.Equal(1, gate.Starts); Assert.True(gate.Closes > 0); test.Complete();
    }

    [Fact]
    public async Task K99PrimaryCollectionWinsAndActivityIncludesAllMatchingPidPaths()
    {
        var alternate = Info(0x3837, 0x3033, 0xff31, 0x74, path: "alternate"); var primary = Info(0x3837, 0x3033, 1, 0, path: "primary");
        var steps = new List<HidReplayStep> { Enumerate(0x3837, alternate, primary), Open(primary), Mode(), Send(GlwRequest()), Read(65, 250, GlwReply(90, true)), Close() };
        var test = new MchoseTestTransport(steps); var gate = new MchoseFakeActivity(); using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        var status = Assert.Single(await provider.PollAsync()); Assert.Equal(90, status.Level); Assert.True(status.Charging); Assert.Equal(new[] { 300d }, gate.Held); Assert.Equal(2, gate.Configured.Length); test.Complete();
    }

    [Fact]
    public async Task K99FreshCacheSendsNoRequestFor299SecondsThenRefreshesAt300()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = Start(0x3837, info); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(90))); steps.Add(Close());
        steps.Add(Enumerate(0x3837, info)); steps.AddRange(Start(0x3837, info)); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(42))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var gate = new MchoseFakeActivity(); using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        await provider.PollAsync(); test.Clock.Milliseconds = 299_999; Assert.Equal(90, Assert.Single(await provider.PollAsync()).Level);
        test.Clock.Milliseconds = 300_000; Assert.Equal(42, Assert.Single(await provider.PollAsync()).Level); Assert.Equal(2, gate.Held.Count); test.Complete();
    }

    [Fact]
    public async Task K99PausedCacheRetainsLevelButHidesChargeAndChargingKnowledge()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = Start(0x3837, info); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(90, true))); steps.Add(Close()); steps.Add(Enumerate(0x3837, info));
        var test = new MchoseTestTransport(steps); var gate = new MchoseFakeActivity(); using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        await provider.PollAsync(); gate.IsActive = false; var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(90, status.Level); Assert.False(status.Charging); Assert.False(status.ChargingKnown); Assert.False(status.Online); Assert.True(status.PollingPaused); test.Complete();
    }

    [Fact]
    public async Task K99ReceiverPluggedBackInOnTheSamePathDoesNotReuseTypingFromBeforeTheUnplug()
    {
        // #952 review (the Lofree Hyzen's gap, shared here): Close alone kept the paths and the last activity, so the
        // same receiver plugged back in counted typing from before the unplug and showed its cached level as live.
        var info = Info(0x3837, 0x3033, 1, 0); var steps = Start(0x3837, info); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(90))); steps.Add(Close());
        steps.Add(Enumerate(0x3837)); steps.Add(Enumerate(0x3837, info));
        var test = new MchoseTestTransport(steps); using var gate = new KeyboardActivityGate(() => test.Clock.MonotonicSeconds, new IdleListener());
        using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        gate.Configure(new[] { "fixture" }); gate.Observe(1, "fixture");
        Assert.Equal(90, Assert.Single(await provider.PollAsync()).Level);
        gate.Observe(1, "fixture");
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(gate.Paths); Assert.Null(gate.LastActivity); Assert.Null(gate.NextWake);
        var replugged = Assert.Single(await provider.PollAsync());
        Assert.Equal((false, true), (replugged.Online, replugged.PollingPaused));
        test.Complete();
    }
    private sealed class IdleListener : IKeyboardActivityListener
    {
        public bool Start(Action<int, string> observe, CancellationToken token = default) { token.ThrowIfCancellationRequested(); return true; }
        public void Close() { }
        public void Dispose() { }
    }

    [Fact]
    public async Task K99FailureRetryUsesThirtySecondsAndThreeSourceRequests()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = Start(0x3837, info);
        for (int i = 0; i < 3; i++) { steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250)); } steps.Add(Close()); steps.Add(Enumerate(0x3837, info));
        steps.AddRange(Start(0x3837, info)); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(55))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var gate = new MchoseFakeActivity(); using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        Assert.Null(Assert.Single(await provider.PollAsync()).Level); Assert.Equal(new[] { 30d, 30d, 30d }, test.Clock.Delays);
        test.Clock.Milliseconds = 29_999; Assert.Null(Assert.Single(await provider.PollAsync()).Level);
        test.Clock.Milliseconds = 30_000; Assert.Equal(55, Assert.Single(await provider.PollAsync()).Level); test.Complete();
    }

    [Fact]
    public async Task K99CancelledFinalReadRollsBackCacheAndRetryStateAndClosesGateAndDataHandle()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = Start(0x3837, info); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(88))); steps.Add(Close());
        steps.AddRange(Start(0x3837, info)); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(42))); steps.Add(Close());
        using var cancel = new CancellationTokenSource(); var test = new MchoseTestTransport(steps) { AfterRead = cancel.Cancel }; var gate = new MchoseFakeActivity();
        using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Equal(42, Assert.Single(await provider.PollAsync()).Level); Assert.True(gate.Closes >= 2); Assert.Equal(new[] { 300d }, gate.Held); test.Complete();
    }

    [Fact]
    public async Task K99WatchLeasePublishesPausedThenFreshOnWakeAndClosesOnCancellation()
    {
        var info = Info(0x3837, 0x3033, 1, 0); var steps = new List<HidReplayStep> { Enumerate(0x3837, info) };
        steps.AddRange(Start(0x3837, info)); steps.Add(Send(GlwRequest())); steps.Add(Read(65, 250, GlwReply(64))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); var gate = new MchoseFakeActivity { IsActive = false };
        using var provider = new MchoseK99Provider(test, test.Clock, gate, () => test.Clock.MonotonicSeconds); using var cancel = new CancellationTokenSource();
        var first = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        var measured = new TaskCompletionSource<BackgroundDeviceUpdate>(TaskCreationOptions.RunContinuationsAsynchronously);
        var watch = provider.WatchAsync(update => { if (update.FreshKeys.Count == 0) first.TrySetResult(update); else measured.TrySetResult(update); }, cancel.Token);
        var paused = await first.Task.WaitAsync(TimeSpan.FromSeconds(3)); Assert.True(Assert.Single(paused.Statuses).PollingPaused); Assert.Empty(paused.FreshKeys); Assert.Equal(0, gate.Closes);
        Assert.True(Assert.Single(await provider.PollAsync()).PollingPaused); // read existing watch snapshot, no second enumeration
        gate.IsActive = true; gate.Signal(); var fresh = await measured.Task.WaitAsync(TimeSpan.FromSeconds(3));
        Assert.Equal(64, Assert.Single(fresh.Statuses).Level); Assert.Contains("mchose_k99:3033", fresh.FreshKeys);
        cancel.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => watch);
        Assert.True(gate.Closes > 0); Assert.Equal(0, gate.Subscribers); test.Complete();
    }
}
