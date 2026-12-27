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

    [Theory]
    [InlineData(0x01, 1)]
    [InlineData(0x4f, 79)]
    [InlineData(0x64, 100)]
    public async Task AttackSharkG3ProReadsSingleFrameOnFa60AndRequiresTwoOnFa65(byte rawLevel, int expected)
    {
        var a = Inphic("status", 0xfa60);
        var s = new List<HidReplayStep> { Enum(0x1d57, a), Open(a), Read(100, 250, InphicFrame(0x0e, rawLevel, 1)), Close() };
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var r = Assert.Single(await new InphicProvider(t, t.Clock).PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)expected, false, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        t.Complete();

        var fa65 = Inphic("status", 0xfa65);
        var s65 = new List<HidReplayStep> { Enum(0x1d57, fa65), Open(fa65), Read(100, 250, InphicFrame(0x0e, rawLevel, 1)) };
        for (int i = 1; i < 12; i++) s65.Add(Read(100, 250));
        s65.Add(Close());
        s65.Add(Enum(0x1d57, fa65));
        s65.Add(Open(fa65));
        s65.Add(Read(100, 250, InphicFrame(0x0e, rawLevel, 1)));
        s65.Add(Close());
        var t65 = new KeyboardTransactionsTransport(s65) { AdvanceReadTime = false };
        var p65 = new InphicProvider(t65, t65.Clock);
        Assert.Empty(await p65.PollAsync());
        var r65 = Assert.Single(await p65.PollAsync());
        Assert.Equal(("inphic:fa65", "Attack Shark G3 Pro", (int?)expected, false, true), (r65.Key, r65.Name, r65.Level, r65.Charging, r65.Online));
        t65.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProLevelFromOneFa60ReceiverIsNotShownOnASilentReplacement()
    {
        // #872 review: 79 % read on receiver A; a different FA60 receiver B replaces it and has not
        // announced yet. A's level must not stay lit as B's; B's own first frame then shows.
        var a = Inphic("A", 0xfa60);
        var b = Inphic("B", 0xfa60);
        var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        Passive(s, a, 100, InphicFrame(0x0e, 0x4f, 1));
        s.Add(Enum(0x1d57, b));
        Passive(s, b, 100, attempts: 5);
        s.Add(Enum(0x1d57, b));
        Passive(s, b, 100, InphicFrame(0x0e, 0x3c, 1));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        Assert.Equal(79, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(a.Path, p.SnapshotState().LastFrame![0xfa60].Path);

        t.Clock.Milliseconds = 30000;
        Assert.Empty(await p.PollAsync());
        var cleared = p.SnapshotState();
        Assert.False(cleared.Last.ContainsKey(0xfa60));
        Assert.False(cleared.Owner.ContainsKey(0xfa60));

        t.Clock.Milliseconds = 60000;
        var own = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)60, false, true), (own.Key, own.Name, own.Level, own.Charging, own.Online));
        t.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProKeepsItsLevelWhileTheSameFa60ReceiverIsBrieflySilent()
    {
        // The positive side: the same receiver path, silent between ~4 s broadcasts, keeps the level lit.
        var a = Inphic("A", 0xfa60);
        var s = new List<HidReplayStep> { Enum(0x1d57, a) };
        Passive(s, a, 100, InphicFrame(0x0e, 0x4f, 1));
        s.Add(Enum(0x1d57, a));
        Passive(s, a, 100, attempts: 18);
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        Assert.Equal(79, Assert.Single(await p.PollAsync()).Level);
        t.Clock.Milliseconds = 30000;
        var kept = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", (int?)79, true), (kept.Key, kept.Level, kept.Online));
        t.Complete();
    }

    [Theory]
    [InlineData(0, 1, false, false)]
    [InlineData(101, 1, false, false)]
    [InlineData(0x64, 3, true, true)]
    [InlineData(0x64, 2, true, true)]
    public void AttackSharkG3ProParseFrameValidatesRangeAndFrozenChargingStates(byte rawLevel, byte sub, bool valid, bool charging)
    {
        foreach (ushort pid in new ushort[] { 0xfa60, 0x212c })
        {
            var models = InphicProvider.Pids[pid].Models;
            var got = InphicProvider.ParseFrame(InphicFrame(0x0e, rawLevel, sub), models);
            if (!valid) Assert.Null(got);
            else Assert.Equal(((int?)null, charging), got);
            Assert.Null(InphicProvider.ParseFrame([3, 0x0e, 0x40], models));
            Assert.Null(InphicProvider.ParseFrame([3, 0x0e, 0x41, 1, 0x50], models));
            Assert.Null(InphicProvider.ParseFrame([3, 0x0e, 0x43, 1, 0x50], models));
        }
        Assert.Null(InphicProvider.ParseFrame(InphicFrame(0xe5, 0x50, 1), InphicProvider.Pids[0x212c].Models));
        Assert.Null(InphicProvider.ParseFrame(InphicFrame(0x55, 0x50, 1), InphicProvider.Pids[0x212c].Models));
    }

    [Theory]
    [InlineData(3)]
    [InlineData(2)]
    public async Task AttackSharkG3ProCable212cFoldsOntoFa60KeepsWirelessLevelAndClearsChargingOnUnplug(byte sub)
    {
        var rx = Inphic("rx", 0xfa60);
        var cable = Inphic("cable", 0x212c);
        byte[] wireless = InphicFrame(0x0e, 0x4f, 1);
        byte[] wired = InphicFrame(0x0e, 0x64, sub);

        var s = new List<HidReplayStep> { Enum(0x1d57, rx), Open(rx), Read(100, 250, wireless), Close() };
        s.Add(Enum(0x1d57, rx, cable));
        Passive(s, rx, 100, attempts: 5);
        s.Add(Open(cable));
        for (int i = 0; i < 11; i++) s.Add(Read(100, 250));
        s.Add(Read(100, 250, wired));
        s.Add(Close());
        s.Add(Enum(0x1d57, rx));
        Passive(s, rx, 100, attempts: 18);

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        var first = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)79, false, true), (first.Key, first.Name, first.Level, first.Charging, first.Online));

        t.Clock.Milliseconds = 30000;
        var charging = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)79, true, true), (charging.Key, charging.Name, charging.Level, charging.Charging, charging.Online));
        Assert.Contains(p.Diagnostics, line => line.StartsWith("[Inphic] pid=212c 'Attack Shark G3 Pro'", StringComparison.Ordinal));

        t.Clock.Milliseconds = 60000;
        var unplugged = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)79, false, true), (unplugged.Key, unplugged.Name, unplugged.Level, unplugged.Charging, unplugged.Online));
        t.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProCable212cDoesNotInheritUnpluggedIn6DiagnosticsName()
    {
        var rx = Inphic("rx", 0xfa60);
        var cable = Inphic("cable", 0x212c);
        var s = new List<HidReplayStep> { Enum(0x1d57, rx), Open(rx), Read(100, 250, InphicFrame(0x41, 0x43, 1)), Close() };
        s.Add(Enum(0x1d57));
        s.Add(Enum(0x1d57, cable));
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        Assert.Equal("Inphic IN6", Assert.Single(await p.PollAsync()).Name);
        t.Clock.Milliseconds = 30000;
        Assert.Empty(await p.PollAsync());

        t.Clock.Milliseconds = 60000;
        var onCable = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)null, true), (onCable.Key, onCable.Name, onCable.Level, onCable.Charging));
        Assert.Contains(p.Diagnostics, line => line.StartsWith("[Inphic] pid=212c 'Attack Shark G3 Pro'", StringComparison.Ordinal));
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("pid=212c 'Inphic IN6'", StringComparison.Ordinal));
        t.Complete();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task MultiCableCollisionOnSilentOrAbsentFa60KeepsSeparateIconsAndSurvivesSingleUnplug(bool rxPresent)
    {
        var rx = Inphic("rx", 0xfa60);
        var fa41 = Inphic("fa41", 0xfa41);
        var cable = Inphic("cable", 0x212c);

        var s = new List<HidReplayStep> { rxPresent ? Enum(0x1d57, rx, fa41, cable) : Enum(0x1d57, fa41, cable) };
        if (rxPresent) Passive(s, rx, 100, attempts: 5);
        s.Add(Open(fa41));
        s.Add(Read(100, 250, InphicFrame(0x41, 0x3b, 3)));
        for (int i = 1; i < 5; i++) s.Add(Read(100, 250));
        s.Add(Close());
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());

        s.Add(rxPresent ? Enum(0x1d57, rx, cable) : Enum(0x1d57, cable));
        if (rxPresent) Passive(s, rx, 100, attempts: 5);
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        var both = await p.PollAsync();
        Assert.Equal(
            new[]
            {
                ("inphic:fa41", "Inphic IN6", (int?)null, true),
                ("inphic:212c", "Attack Shark G3 Pro", (int?)null, true)
            },
            both.Select(r => (r.Key, r.Name, r.Level, r.Charging)));

        t.Clock.Milliseconds = 30000;
        var afterUnplug = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)null, true), (afterUnplug.Key, afterUnplug.Name, afterUnplug.Level, afterUnplug.Charging));
        t.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProCable212cUnpluggedAloneDoesNotLeaveZombieRow()
    {
        var rx = Inphic("rx", 0xfa60);
        var cable = Inphic("cable", 0x212c);
        var s = new List<HidReplayStep> { Enum(0x1d57, rx, cable) };
        Passive(s, rx, 100, attempts: 5);
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());
        s.Add(Enum(0x1d57, rx));
        Passive(s, rx, 100, attempts: 5);

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        var charging = Assert.Single(await p.PollAsync());
        Assert.Equal(("inphic:fa60", "Attack Shark G3 Pro", (int?)null, true), (charging.Key, charging.Name, charging.Level, charging.Charging));

        t.Clock.Milliseconds = 30000;
        Assert.Empty(await p.PollAsync());
        Assert.Empty(p.SnapshotState().Last);
        t.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProAdaptiveFa60WindowUses18ReadsAndDropsBackOnCableOrSilence()
    {
        var rx = Inphic("rx", 0xfa60);
        var cable = Inphic("cable", 0x212c);
        var s = new List<HidReplayStep> { Enum(0x1d57, rx), Open(rx), Read(100, 250, InphicFrame(0x0e, 0x4f, 1)), Close() };

        s.Add(Enum(0x1d57, rx));
        s.Add(Open(rx));
        for (int i = 0; i < 17; i++) s.Add(Read(100, 250));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x4e, 1)));
        s.Add(Close());

        s.Add(Enum(0x1d57, rx, cable));
        Passive(s, rx, 100, attempts: 5);
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());

        s.Add(Enum(0x1d57, rx));
        Passive(s, rx, 100, attempts: 5);

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var p = new InphicProvider(t, t.Clock);

        Assert.Equal(79, Assert.Single(await p.PollAsync()).Level);

        t.Clock.Milliseconds = 10000;
        var eighteenth = Assert.Single(await p.PollAsync());
        Assert.Equal((78, true), (eighteenth.Level, eighteenth.Online));

        t.Clock.Milliseconds = 20000;
        var onCable = Assert.Single(await p.PollAsync());
        Assert.Equal((78, true), (onCable.Level, onCable.Charging));

        t.Clock.Milliseconds = 320000;
        Assert.Empty(await p.PollAsync());
        t.Complete();
    }

    [Fact]
    public async Task AttackSharkG3ProCable212cStaysSeparateWhenFa60ServesAnotherModelAndIgnoresOtherCodes()
    {
        var rx = Inphic("rx", 0xfa60);
        var cable = Inphic("cable", 0x212c);
        var s = new List<HidReplayStep> { Enum(0x1d57, rx, cable) };
        Passive(s, rx, 100, InphicFrame(0x55, 0x5f, 1), attempts: 1);
        s.Add(Open(cable));
        s.Add(Read(100, 250, InphicFrame(0x0e, 0x64, 3)));
        for (int i = 1; i < 12; i++) s.Add(Read(100, 250));
        s.Add(Close());

        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false };
        var rows = await new InphicProvider(t, t.Clock).PollAsync();
        Assert.Equal(
            new[] { ("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", (int?)95, false), ("inphic:212c", "Attack Shark G3 Pro", (int?)null, true) },
            rows.Select(r => (r.Key, r.Name, r.Level, r.Charging)));
        t.Complete();

        var onlyCable = new List<HidReplayStep> { Enum(0x1d57, cable) };
        Passive(onlyCable, cable, 100, InphicFrame(0x55, 0x5f, 1), attempts: 12);
        var t2 = new KeyboardTransactionsTransport(onlyCable) { AdvanceReadTime = false };
        Assert.Empty(await new InphicProvider(t2, t2.Clock).PollAsync());
        t2.Complete();
    }
}
