using HaloBattery.Core.Providers.Vendors;
using Xunit;
using static HaloBattery.Tests.HyperXTestWire;

namespace HaloBattery.Tests;

public sealed class HyperXCloud3STests
{
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)] [InlineData(255, null)]
    public void DirectAndNotificationBatteryFramesHaveSameRangeAndRequireSevenBytes(byte raw, int? expected)
    {
        var a = HyperXCloud3SProvider.Parse(Cloud3SReply(raw)); var b = HyperXCloud3SProvider.Parse(Note(raw));
        if (expected is int value) { Assert.Equal(("battery", value), a); Assert.Equal(a, b); } else { Assert.Null(a); Assert.Null(b); }
        Assert.Null(HyperXCloud3SProvider.Parse(Note(raw)[..6])); Assert.Equal(Cloud3SRequest(6), HyperXCloud3SProvider.MakeRequest(6));
    }
    [Theory]
    [InlineData(0, false)] [InlineData(1, true)] [InlineData(2, true)] [InlineData(3, null)] [InlineData(255, null)]
    public void ChargingFramesKeepRawErrorStateWhileFlagHelperRefusesToClaimIt(byte raw, bool? expected)
    { Assert.Equal(("charging", (int)raw), HyperXCloud3SProvider.Parse(Cloud3SReply(raw, 0x48))); Assert.Equal(("charging", (int)raw), HyperXCloud3SProvider.Parse(Note(raw, 10))); Assert.Equal(expected, HyperXCloud3SProvider.ChargingFlag(raw)); }
    [Fact]
    public async Task VendorFirstButConsumerCanTakeOutputAndRepliesCanArriveOnDifferentHandles()
    {
        var a = Info(0x02cc, "a"); var b = Info(0x02cc, "b", page: 0xffc0, usage: 0x202); var c = Info(0x02cc, "c", page: 0xc, iface: 0);
        var f = new HyperXTestFixture([Enum(0x03f0, c, b, a), Open(a), Mode(), Open(b, "b"), Mode("b") with { Failure = new NotSupportedException("optional") }, Open(c, "c"), Mode("c"),
            Write(Cloud3SRequest(6), -1), Write(Cloud3SRequest(6), -1, "b"), Write(Cloud3SRequest(6), 0, "c"), Read(64, 0), Read(64, 0, Note(90), "b"),
            Write(Cloud3SRequest(0x48), id: "c"), Read(64, 0, Cloud3SReply(2, 0x48)), Close(), Close("b"), Close("c")]);
        var p = new HyperXCloud3SProvider(f, f.Clock, f); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("hyperx:02cc", 90, true, "hyperx"), (r.Key, r.Level, r.Charging, r.Source)); Assert.Equal(c.Path, p.SnapshotPaths()[0x02cc]); f.Complete();
    }
    [Fact]
    public async Task CachedRefusalIsRetriedAgainInFallbackLoopAndPathSurvivesAbsence()
    {
        var a = Info(0x02cc, "a"); var b = Info(0x02cc, "b", page: 0xffc0); var s = new List<HyperXTestStep>();
        s.AddRange([Enum(0x03f0, a, b), Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Cloud3SRequest(6), -1), Write(Cloud3SRequest(6), 0, "b"), Read(64, 0, Cloud3SReply(40)), Write(Cloud3SRequest(0x48), id: "b"), Read(64, 0, Note(0, 10)), Close(), Close("b")]);
        s.AddRange([Enum(0x03f0, a, b), Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Cloud3SRequest(6), -1, "b"), Write(Cloud3SRequest(6), -1), Write(Cloud3SRequest(6), 0, "b"), Read(64, 0, Note(80)), Write(Cloud3SRequest(0x48), id: "b"), Read(64, 0, Cloud3SReply(1, 0x48)), Close(), Close("b"), Enum(0x03f0)]);
        var f = new HyperXTestFixture(s); var p = new HyperXCloud3SProvider(f, f.Clock, f); Assert.Equal(40, Assert.Single(await p.PollAsync()).Level);
        Assert.Equal(80, Assert.Single(await p.PollAsync()).Level); Assert.Empty(await p.PollAsync()); Assert.Equal(b.Path, p.SnapshotPaths()[0x02cc]); f.Complete();
    }
    [Fact]
    public async Task RefusedOutputNeverFallsBackToFeatureOrReadsUnsolicitedFrames()
    {
        var a = Info(0x02cc); var f = new HyperXTestFixture([Enum(0x03f0, a), Open(a), Mode(), Write(Cloud3SRequest(6), -1), Close()]);
        Assert.Empty(await new HyperXCloud3SProvider(f, f.Clock, f).PollAsync()); f.Complete();
    }
    [Fact]
    public async Task AcceptedSilentBatteryWaitsExactlyOneSecondAndSkipsChargeCommand()
    {
        var a = Info(0x02cc); var s = new List<HyperXTestStep> { Enum(0x03f0, a), Open(a), Mode(), Write(Cloud3SRequest(6)) };
        for (int i = 0; i < 100; i++) s.Add(Read(64, 0)); s.Add(Close());
        var f = new HyperXTestFixture(s); Assert.Empty(await new HyperXCloud3SProvider(f, f.Clock, f).PollAsync()); Assert.Equal(1000, f.Clock.Milliseconds); Assert.Equal(100, f.Clock.Delays.Count); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FinalReadOrFinalCloseCancelRollsBackSuccessfulWriterAndClosesAll(bool close)
    {
        var a = Info(0x02cc); var b = Info(0x02cc, "b", page: 0xffc0); using var cancel = new CancellationTokenSource();
        var s = new List<HyperXTestStep> { Enum(0x03f0, a, b), Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Cloud3SRequest(6)), Read(64, 0, Cloud3SReply(40)), Write(Cloud3SRequest(0x48)), Read(64, 0, Cloud3SReply(1, 0x48)), Close(), Close("b") };
        int index = close ? s.Count - 1 : s.Count - 3; s[index] = s[index] with { After = cancel.Cancel };
        var f = new HyperXTestFixture(s); var p = new HyperXCloud3SProvider(f, f.Clock, f);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Empty(p.SnapshotPaths()); f.Complete();
    }
    [Fact]
    public async Task CancellationDuringSecondOpenClosesBothIncludingJustReturnedHandle()
    {
        var a = Info(0x02cc); var b = Info(0x02cc, "b", page: 0xffc0); using var cancel = new CancellationTokenSource();
        var f = new HyperXTestFixture([Enum(0x03f0, a, b), Open(a), Mode(), Open(b, "b") with { After = cancel.Cancel }, Close("b"), Close()]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new HyperXCloud3SProvider(f, f.Clock, f).PollAsync(cancel.Token)); f.Complete();
    }
    [Fact]
    public async Task OneReadErrorDoesNotPreventOtherHandleAnswerAndCloseFaultDoesNotLeakRemainingHandle()
    {
        var a = Info(0x02cc); var b = Info(0x02cc, "b", page: 0xffc0);
        var f = new HyperXTestFixture([Enum(0x03f0, a, b), Open(a), Mode(), Open(b, "b"), Mode("b"), Write(Cloud3SRequest(6)), Read(64, 0) with { Failure = new IOException("gone") }, Read(64, 0, Note(90), "b"),
            Write(Cloud3SRequest(0x48)), Read(64, 0, Note(1, 10)), Close() with { Failure = new IOException("close") }, Close("b")]);
        var r = Assert.Single(await new HyperXCloud3SProvider(f, f.Clock, f).PollAsync()); Assert.Equal(90, r.Level); Assert.True(r.Charging); f.Complete();
    }
}
