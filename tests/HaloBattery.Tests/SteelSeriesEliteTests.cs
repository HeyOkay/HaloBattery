using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.SteelSeriesTestWire;

namespace HaloBattery.Tests;

public sealed class SteelSeriesEliteTests
{
    [Theory]
    [InlineData(0, 8, 0, false)]
    [InlineData(100, 2, 100, true)]
    [InlineData(101, 2, null, true)]
    [InlineData(255, 0, null, false)]
    public void DirectReplyKeepsPowerEvenWhenLevelIsInvalid(byte level, byte charge, int? expected, bool charging)
    {
        var r = Direct(level, 4, charge);
        Assert.Equal((expected, charging, 4), SteelSeriesEliteProvider.ParseReply(r));
        Assert.Null(SteelSeriesEliteProvider.ParseReply(r[..15]));
        r[0] = 0; Assert.Null(SteelSeriesEliteProvider.ParseReply(r));
    }
    [Theory]
    [InlineData(0, 8, 0, false)]
    [InlineData(100, 2, 100, true)]
    [InlineData(101, 2, null, false)]
    [InlineData(255, 8, null, false)]
    public void UnsolicitedBatteryChecksHeadsetNotSpare(byte value, byte charge, int? level, bool charging)
    {
        var r = Battery(value, charge); r[3] = 255;
        if (level is null) Assert.Null(SteelSeriesEliteProvider.Parse(r));
        else Assert.Equal(("battery", level.Value, charging), SteelSeriesEliteProvider.Parse(r));
        Assert.Null(SteelSeriesEliteProvider.Parse(r[..4])); r[0] = 6; Assert.Null(SteelSeriesEliteProvider.Parse(r));
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(4)] [InlineData(8)] [InlineData(255)]
    public void PowerFramesRetainUnknownStateRatherThanInventCharging(byte state) =>
        Assert.Equal(("power", (int)state, false), SteelSeriesEliteProvider.Parse(Power(state)));

    [Fact]
    public async Task SortedAllHandlesAreOpenedButOnlyVendorsWrittenAndEveryHandleReadInRound()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var c = Info(page: 0xc, path: "c");
        var excluded = Info(page: 0xffc0, iface: 4, path: "wrong-interface");
        var steps = new List<HidReplayStep> { Enum(c, b, excluded, a) };
        EliteOpen(steps, a, b, c);
        steps.Add(Write(Packet(64, 1, 0xb0), -1)); steps.Add(Write(Packet(64, 1, 0xb0), 0, "b"));
        steps.Add(Read(Power(2))); steps.Add(Read(Battery(40), "b")); steps.Add(Read(id: "c")); EliteClose(steps, a, b, c);
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesEliteProvider(t, t.Clock);
        var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("steelseries:2244", "Arctis Nova Elite", 40, true, true, "steelseries", "headset"), (r.Key, r.Name, r.Level, r.Charging, r.Online, r.Source, r.Kind));
        Assert.Equal(b.Path, p.SnapshotPaths()[0x2244]); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task CachedWriterFirstThenRefusalSkipsItAndRetriesOtherVendorOnlyOnce()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var steps = new List<HidReplayStep>();
        steps.Add(Enum(b, a)); EliteOpen(steps, a, b);
        steps.Add(Write(Packet(64, 1, 0xb0), -1)); steps.Add(Write(Packet(64, 1, 0xb0), id: "b"));
        steps.Add(Read(Direct())); steps.Add(Read(id: "b")); EliteClose(steps, a, b);
        steps.Add(Enum(a, b)); EliteOpen(steps, a, b);
        steps.Add(Write(Packet(64, 1, 0xb0), -1, "b")); steps.Add(Write(Packet(64, 1, 0xb0), 0));
        steps.Add(Read(Direct(45, 2))); steps.Add(Read(id: "b")); EliteClose(steps, a, b);
        steps.Add(Enum());
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesEliteProvider(t, t.Clock);
        Assert.Equal(31, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(b.Path, p.SnapshotPaths()[0x2244]);
        Assert.Equal(45, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(a.Path, p.SnapshotPaths()[0x2244]);
        Assert.Empty(await p.PollAsync()); Assert.Equal(a.Path, p.SnapshotPaths()[0x2244]); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task OnlyUnsolicitedOfflineStopsBeforeRemainingCollections(bool direct)
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var steps = new List<HidReplayStep> { Enum(a, b) };
        EliteOpen(steps, a, b); steps.Add(Write(Packet(64, 1, 0xb0)));
        steps.Add(Read(direct ? Direct(50, 1) : Power(1)));
        if (direct) steps.Add(Read(Battery(77), "b"));
        EliteClose(steps, a, b);
        var t = new SteelSeriesTestTransport(steps); Assert.Empty(await new SteelSeriesEliteProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task InvalidDirectLevelPreservesUnsolicitedLevelButStillUpdatesPower()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var steps = new List<HidReplayStep> { Enum(a, b) };
        EliteOpen(steps, a, b); steps.Add(Write(Packet(64, 1, 0xb0)));
        steps.Add(Read(Battery(67))); steps.Add(Read(Direct(255, 2, 2), "b")); EliteClose(steps, a, b);
        var t = new SteelSeriesTestTransport(steps); var r = Assert.Single(await new SteelSeriesEliteProvider(t, t.Clock).PollAsync());
        Assert.Equal(67, r.Level); Assert.True(r.Charging); t.Complete();
    }
    [Fact]
    public async Task RefusedOutputStillListensForUnsolicitedBatteryAndWaitsExactlyOneSecondForPower()
    {
        var a = Info(); var steps = new List<HidReplayStep> { Enum(a), Open(a), Mode(), Write(Packet(64, 1, 0xb0), -1), Read(Battery(66, 2)) };
        for (int i = 0; i < 100; i++) steps.Add(Read());
        steps.Add(Close());
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesEliteProvider(t, t.Clock);
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(66, r.Level); Assert.True(r.Charging);
        Assert.Equal(1000, t.Clock.Milliseconds); Assert.Equal(100, t.Clock.Delays.Count); Assert.All(t.Clock.Delays, d => Assert.Equal(10, d));
        Assert.Empty(p.SnapshotPaths()); t.Complete();
    }
    [Fact]
    public async Task OpenAndModeAndReadErrorsDoNotLoseOtherHandlesAndCloseFaultIsContained()
    {
        var bad = Info(path: "bad"); var a = Info(page: 0xff00); var b = Info(page: 0xc, path: "b");
        var steps = new List<HidReplayStep> { Enum(a, b, bad), Open(bad, "bad") with { Failure = new IOException("gone") }, Open(a), Mode() with { Failure = new NotSupportedException() }, Open(b, "b"), Mode("b"), Write(Packet(64, 1, 0xb0)) with { Failure = new IOException("refused") }, Read() with { Failure = new IOException("gone") }, Read(Direct(48), "b"), Close() with { Failure = new IOException("already gone") }, Close("b") };
        var t = new SteelSeriesTestTransport(steps); Assert.Equal(48, Assert.Single(await new SteelSeriesEliteProvider(t, t.Clock).PollAsync()).Level); t.Complete();
    }
    [Theory]
    [InlineData(0x2246)] [InlineData(0x2247)] [InlineData(0x2249)] [InlineData(0x2270)] [InlineData(0x22a1)]
    public async Task UnsourcedEliteProductIdsAreNeverOpened(int pid)
    {
        var t = new SteelSeriesTestTransport([Enum(Info(pid))]); Assert.Empty(await new SteelSeriesEliteProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task CancellationWhileOpeningSecondHandleClosesBothIncludingJustReturnedHandle()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); using var cancel = new CancellationTokenSource();
        var t = new SteelSeriesTestTransport([Enum(a, b), Open(a), Mode(), Open(b, "b"), Close(), Close("b")]);
        int opens = 0; t.AfterOpen = () => { if (++opens == 2) cancel.Cancel(); };
        var p = new SteelSeriesEliteProvider(t, t.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Empty(p.SnapshotPaths()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalReadOrFinalCloseCancellationPublishesNothingAndRollsBackNewWritePath(bool close)
    {
        var a = Info(); using var cancel = new CancellationTokenSource();
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Mode(), Write(Packet(64, 1, 0xb0)), Read(Direct()), Close(), Enum()]);
        if (close) t.AfterClose = cancel.Cancel; else t.AfterRead = cancel.Cancel;
        var p = new SteelSeriesEliteProvider(t, t.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Empty(p.SnapshotPaths());
        Assert.Empty(await p.PollAsync()); t.Complete();
    }
    [Fact]
    public async Task CancellationInSilentRoundClosesHandleAndDoesNotKeepWriter()
    {
        var a = Info(); using var cancel = new CancellationTokenSource();
        var t = new SteelSeriesTestTransport([Enum(a), Open(a), Mode(), Write(Packet(64, 1, 0xb0)), Read(), Close()]);
        t.Clock.AfterDelay = cancel.Cancel; var p = new SteelSeriesEliteProvider(t, t.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Empty(p.SnapshotPaths()); Assert.Single(t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task CancelledCachedRefusalRestoresOldWriterRatherThanCommittingReplacement()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var steps = new List<HidReplayStep>();
        steps.Add(Enum(a, b)); EliteOpen(steps, a, b); steps.Add(Write(Packet(64, 1, 0xb0))); steps.Add(Read(Direct())); steps.Add(Read(id: "b")); EliteClose(steps, a, b);
        steps.Add(Enum(a, b)); EliteOpen(steps, a, b); steps.Add(Write(Packet(64, 1, 0xb0), -1)); steps.Add(Write(Packet(64, 1, 0xb0), id: "b")); EliteClose(steps, a, b);
        var t = new SteelSeriesTestTransport(steps); var p = new SteelSeriesEliteProvider(t, t.Clock); await p.PollAsync();
        using var cancel = new CancellationTokenSource(); int writes = 0; t.AfterWrite = () => { if (++writes == 2) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Equal(a.Path, p.SnapshotPaths()[0x2244]); t.Complete();
    }
    [Fact]
    public async Task DirectOfflineCanBeOverriddenByPowerFrameLaterInSameRound()
    {
        var a = Info(); var b = Info(page: 0xff00, path: "b"); var steps = new List<HidReplayStep> { Enum(a, b) };
        EliteOpen(steps, a, b); steps.Add(Write(Packet(64, 1, 0xb0))); steps.Add(Read(Direct(50, 1))); steps.Add(Read(Power(8), "b")); EliteClose(steps, a, b);
        var t = new SteelSeriesTestTransport(steps); var r = Assert.Single(await new SteelSeriesEliteProvider(t, t.Clock).PollAsync());
        Assert.Equal(50, r.Level); Assert.False(r.Charging); t.Complete();
    }
}
