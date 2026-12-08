using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.KeyboardReceiversTestWire;

namespace HaloBattery.Tests;

public sealed class AttackSharkX66Tests
{
    [Theory]
    [InlineData(0)] [InlineData(100)] [InlineData(101)]
    public void TruncatedTailWithoutChecksumIsAcceptedButPrefixLevelAndMinimumLengthAreChecked(byte level)
    {
        Assert.Equal(SonixRequest(), AttackSharkX66Provider.MakeRequest()); Assert.Equal(level <= 100 ? (int?)level : null, AttackSharkX66Provider.ParseReply(new byte[] { 0x20, 1, 0, level, 255 }));
        Assert.Equal(level <= 100 ? (int?)level : null, AttackSharkX66Provider.ParseReply(SonixReply(level))); Assert.Null(AttackSharkX66Provider.ParseReply([0x20, 1, 0, level]));
    }
    [Fact]
    public async Task SilenceUsesExactlyOneWriteEightReadsAndNoResendOrDelay()
    {
        var a = X66(); var s = new List<HidReplayStep> { Open(a), Write(SonixRequest()) }; for (int i = 0; i < 8; i++) s.Add(Read(33, 300)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        Assert.Null(await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); Assert.Empty(t.Clock.Delays); Assert.Equal(2400, t.Clock.Milliseconds); t.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(32, true)]
    public async Task NegativeRefusesButZeroAndShortNonnegativeWritesStillRead(int count, bool accepted)
    {
        var a = X66(); var s = new List<HidReplayStep> { Open(a), Write(SonixRequest(), result: count) }; if (accepted) s.Add(Read(33, 300, SonixReply(64))); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        Assert.Equal(accepted ? 64 : (int?)null, await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task ReadErrorsConsumeAttemptAndContinueWithoutRewriting()
    {
        var a = X66(); var t = new KeyboardTransactionsTransport([Open(a), Write(SonixRequest()), Read(33, 300) with { Failure = new IOException("busy") }, Read(33, 300, [0xff]), Read(33, 300, SonixReply(64)), Close()]);
        Assert.Equal(64, await new AttackSharkX66Provider(t, t.Clock).AskAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task CaseInsensitiveSubstringDoesNotRequireInterfaceThreeAndFirstValidCollectionWins()
    {
        var a = X66() with { InterfaceNumber = 7, Product = "keyboard x66 alias" }; var b = X66("b"); var s = new List<HidReplayStep> { Enum(0x0c45, X66("bad") with { Product = "OTHER" }, a, b) }; X66Query(s, a, 62); var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new AttackSharkX66Provider(t, t.Clock).PollAsync()); Assert.Equal(62, r.Level); Assert.Equal("attackshark", r.Source); Assert.False(r.ChargingKnown); Assert.True(r.WakeOnInput); t.Complete();
    }
    [Fact]
    public async Task AbsenceRetainsHistoryButOnlyPresentSilentReceiverShowsItStrictlyBelow300Seconds()
    {
        var a = X66(); var s = new List<HidReplayStep> { Enum(0x0c45, a) }; X66Query(s, a, 62); s.Add(Enum(0x0c45)); for (int i = 0; i < 2; i++) { s.Add(Enum(0x0c45, a)); s.Add(Open(a)); s.Add(Write(SonixRequest(), result: -1)); s.Add(Close()); }
        var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); Assert.Empty(await p.PollAsync()); t.Clock.Milliseconds = 300299;
        var r = Assert.Single(await p.PollAsync()); Assert.Equal(62, r.Level); Assert.False(r.Online); Assert.True(r.WakeOnInput); t.Clock.Milliseconds = 300300; r = Assert.Single(await p.PollAsync()); Assert.Null(r.Level); Assert.False(r.WakeOnInput); t.Complete();
    }
    [Fact]
    public async Task CancellationAfterCloseDoesNotReplaceKeptHistory()
    {
        var a = X66(); var s = new List<HidReplayStep> { Enum(0x0c45, a) }; X66Query(s, a, 62); s.Add(Enum(0x0c45, a)); X66Query(s, a, 90); var t = new KeyboardTransactionsTransport(s); var p = new AttackSharkX66Provider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast(); using var c = new CancellationTokenSource(); t.AfterClose = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(old, p.SnapshotLast()); t.Complete();
    }
}
