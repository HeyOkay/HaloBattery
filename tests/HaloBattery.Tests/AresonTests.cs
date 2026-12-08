using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.CompxBatchOneWire;

namespace HaloBattery.Tests;

public sealed class AresonTests
{
    [Theory]
    [InlineData(0, 0, 0, false)] [InlineData(10, 1, 100, true)] [InlineData(5, 255, 50, true)]
    [InlineData(11, 0, null, false)] [InlineData(255, 0, null, false)]
    public void ReplyUsesZeroToTenTenthsAndNonzeroCharge(byte raw, byte flag, int? expected, bool charging)
    {
        var r = AresonProvider.ParseReply(Areson(raw, flag)); if (expected is int value) Assert.Equal((value, charging), r); else Assert.Null(r);
        Assert.Equal(Request(), AresonProvider.BuildRequest());
    }
    [Fact]
    public void ParserRequiresReportNineStatusZeroChecksumAndMinimumSeventeenBytes()
    {
        var r = Areson(); Assert.Equal((80, false), AresonProvider.ParseReply([.. r, 255]));
        for (int length = 0; length < 17; length++) Assert.Null(AresonProvider.ParseReply(r[..length]));
        foreach (int i in new[] { 0, 1, 2 }) { var changed = r.ToArray(); changed[i] ^= 1; SumFrame(changed); Assert.Null(AresonProvider.ParseReply(changed)); }
        r[16] ^= 1; Assert.Null(AresonProvider.ParseReply(r));
    }
    [Theory]
    [InlineData(0xfa07)] [InlineData(0xfa08)]
    public async Task EligibleSplitCollectionsOpenReplyFirstAndCloseCommandFirst(int pid)
    {
        var cmd = Info(pid); var rep = ReplyInfo(pid); var t = new CompxBatchOneTransport([Enum(0x25a7, rep, cmd), Open(rep, "rep"), Open(cmd, "cmd"), Feature(), Read(Areson(8, 1)), Close("cmd"), Close("rep")]);
        t.Caps.Set(cmd, feature: 17); t.Caps.Set(rep, input: 17); var r = Assert.Single(await new AresonProvider(t, t.Clock, t.Caps).PollAsync());
        Assert.Equal(($"areson:{pid:x4}", 80, true, "2.4 GHz receiver", "mouse"), (r.Key, r.Level, r.Charging, r.Via, r.Kind)); t.Complete();
    }
    [Theory]
    [InlineData(0xfa7b)] [InlineData(0xfa7c)] [InlineData(0xfa7e)] [InlineData(0xffff)]
    public async Task OtherFamilyIdsNeverOpenEvenWhenBothCollectionsFit(int pid)
    {
        var cmd = Info(pid); var rep = ReplyInfo(pid); var t = new CompxBatchOneTransport([Enum(0x25a7, cmd, rep)]); t.Caps.Set(cmd, feature: 17); t.Caps.Set(rep, input: 17);
        Assert.Empty(await new AresonProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)]
    [InlineData(5)] [InlineData(6)] [InlineData(7)] [InlineData(8)]
    public async Task ExactInterfaceUsageAndKnownMinimumCapsAreRequiredBeforeOpen(int defect)
    {
        var cmd = Info(); var rep = ReplyInfo();
        if (defect == 2) cmd = cmd with { InterfaceNumber = 0 }; if (defect == 3) rep = rep with { InterfaceNumber = 0 };
        if (defect == 4) cmd = cmd with { UsagePage = 0xff03 }; if (defect == 5) cmd = cmd with { Usage = 1 };
        if (defect == 6) rep = rep with { UsagePage = 0xff02 }; if (defect == 7) rep = rep with { Usage = 1 };
        var t = new CompxBatchOneTransport([Enum(0x25a7, cmd, rep)]); t.Caps.Set(cmd, feature: defect == 0 ? 16 : 17); t.Caps.Set(rep, input: defect == 1 ? 16 : 17);
        if (defect == 8) t.Caps.Values[Convert.ToHexString(cmd.Path)] = null;
        Assert.Empty(await new AresonProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task TimeoutListensOnePointEightSecondsPerAttemptAndRetriesOnlyAfterTwoHundredMilliseconds()
    {
        var cmd = Info(); var rep = ReplyInfo(); var steps = new List<HidReplayStep> { Open(rep, "rep"), Open(cmd, "cmd"), Feature() };
        for (int i = 0; i < 8; i++) steps.Add(Read()); steps.Add(Feature()); for (int i = 0; i < 8; i++) steps.Add(Read()); steps.Add(Close("cmd")); steps.Add(Close("rep"));
        var t = new CompxBatchOneTransport(steps); Assert.Null(await new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path));
        Assert.Equal(new double[] { 200 }, t.Clock.Delays); Assert.Equal(4200, t.Clock.Milliseconds); t.Complete();
    }
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(16)]
    public async Task FeatureReturnCountIsIgnoredAndInputStillSuppliesLevel(int result)
    {
        var cmd = Info(); var rep = ReplyInfo(); var t = new CompxBatchOneTransport([Open(rep, "rep"), Open(cmd, "cmd"), Feature(result: result), Read(Areson()), Close("cmd"), Close("rep")]);
        Assert.Equal((80, false), await new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path)); t.Complete();
    }
    [Fact]
    public async Task FailedCommandOpenClosesOnlyAlreadyOwnedReplyHandle()
    {
        var cmd = Info(); var rep = ReplyInfo(); var t = new CompxBatchOneTransport([Open(rep, "rep"), Open(cmd, "cmd") with { Failure = new IOException("command gone") }, Close("rep")]);
        Assert.Null(await new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path)); t.Complete();
    }
    [Fact]
    public async Task ReadErrorAndCloseFaultRetireBothHandlesWithoutRetry()
    {
        var cmd = Info(); var rep = ReplyInfo(); var t = new CompxBatchOneTransport([Open(rep, "rep"), Open(cmd, "cmd"), Feature(), Read() with { Failure = new IOException("gone") }, Close("cmd") with { Failure = new IOException("close") }, Close("rep")]);
        Assert.Null(await new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterFinalInputOrLastCloseRejectsReadingAndClosesBoth(bool close)
    {
        var cmd = Info(); var rep = ReplyInfo(); var t = new CompxBatchOneTransport([Open(rep, "rep"), Open(cmd, "cmd"), Feature(), Read(Areson()), Close("cmd"), Close("rep")]);
        using var cancel = new CancellationTokenSource(); int closes = 0;
        if (close) t.AfterClose = () => { if (++closes == 2) cancel.Cancel(); }; else t.AfterRead = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path, cancel.Token)); t.Complete();
    }
    [Fact]
    public async Task CancelAfterOpeningReplyDoesNotOpenCommand()
    {
        var cmd = Info(); var rep = ReplyInfo(); var t = new CompxBatchOneTransport([Open(rep, "rep"), Close("rep")]); using var cancel = new CancellationTokenSource(); t.AfterOpen = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path, cancel.Token)); t.Complete();
    }
    [Fact]
    public async Task CancelDuringRetryPauseClosesBothWithoutSendingSecondFeature()
    {
        var cmd = Info(); var rep = ReplyInfo(); var steps = new List<HidReplayStep> { Open(rep, "rep"), Open(cmd, "cmd"), Feature() };
        for (int i = 0; i < 8; i++) steps.Add(Read()); steps.Add(Close("cmd")); steps.Add(Close("rep"));
        var t = new CompxBatchOneTransport(steps); using var cancel = new CancellationTokenSource(); t.Clock.AfterDelay = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new AresonProvider(t, t.Clock, t.Caps).ReadAsync(cmd.Path, rep.Path, cancel.Token)); t.Complete();
    }
}
