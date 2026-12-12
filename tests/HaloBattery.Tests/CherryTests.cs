using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class CherryTests
{
    private static HaloBattery.Core.Transport.HidDeviceInfo Device(int pid = 0xea, string path = "a") => Info(0x046a, pid, path, 0xff1c, 0x92);
    [Theory]
    [InlineData(0, 0, 0, false)] [InlineData(100, 255, 100, true)] [InlineData(101, 0, null, false)]
    public void ReplyAcceptsZeroAndNonzeroUsbPowerWithoutInventingChecksumGate(byte raw, byte power, int? expected, bool charging)
    {
        var reply = CherryReply(raw, power); reply[1] = 0xff; reply[2] = 0xff; var r = CherryProvider.ParseReply(reply);
        if (expected is int level) Assert.Equal((level, charging), r); else Assert.Null(r);
        Assert.Null(CherryProvider.ParseReply(reply[..9])); Assert.Equal(CherryRequest(), CherryProvider.BuildQuery());
    }
    [Theory]
    [InlineData(63, 64)] [InlineData(64, 63)] [InlineData(65, 64)] [InlineData(64, 65)] [InlineData(0, 0)]
    public async Task BothMetadataLengthsMustBeExactlySixtyFour(int input, int output)
    {
        var a = Device(); var t = new KeyboardTransactionsTransport([Enum(0x046a, a)]); t.Caps.Set(a, input, output);
        Assert.Empty(await new CherryProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task ProductNameIsUnrestrictedAndFirstAnswerUsesEnumerationOrderRatherThanCablePriority()
    {
        var a = Device() with { Product = "arbitrary" }; var b = Device(0xe3, "b"); var s = new List<HidReplayStep> { Enum(0x046a, a, b) }; CherryQuery(s, a, CherryReply(66));
        var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 64, 64); t.Caps.Set(b, 64, 64);
        var r = Assert.Single(await new CherryProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Equal((66, "2.4 GHz receiver"), (r.Level, r.Via)); t.Complete();
    }
    [Fact]
    public async Task TwoAttemptsUseFourHundredMillisecondWindowsAndOneHundredMillisecondRetryPause()
    {
        var a = Device(); var t = new KeyboardTransactionsTransport([Open(a), Write(CherryRequest()), Read(64, 250), Read(64, 250), Write(CherryRequest()), Read(64, 250), Read(64, 250), Close()]);
        Assert.Null(await new CherryProvider(t, t.Clock, t.Caps).QueryAsync(a.Path, a.ProductId)); Assert.Equal(1100, t.Clock.Milliseconds); Assert.Equal(new double[] { 100 }, t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task LastAnswerHasNoExpiryOrRemovalEvictionButOnlyEligibleSilentDeviceShowsGrey()
    {
        var a = Device(); var s = new List<HidReplayStep> { Enum(0x046a, a) }; CherryQuery(s, a, CherryReply(70, 1)); s.Add(Enum(0x046a));
        s.Add(Enum(0x046a, a)); s.Add(Open(a)); s.Add(Write(CherryRequest())); s.Add(Read(64, 250) with { Failure = new IOException("asleep") }); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 64, 64); var p = new CherryProvider(t, t.Clock, t.Caps); await p.PollAsync(); Assert.Empty(await p.PollAsync());
        t.Clock.Milliseconds += 1000000000; var grey = Assert.Single(await p.PollAsync()); Assert.Equal(70, grey.Level); Assert.True(grey.Charging); Assert.False(grey.Online); t.Complete();
    }
    [Fact]
    public async Task AKnownAnswerIsKeptForGoodPerPathLikeHidlist()
    {
        // hidlist.report_length (#687, 8155812b): a real HidP_GetCaps answer is cached per path for good.
        var a = Device(); var s = new List<HidReplayStep> { Enum(0x046a, a) }; CherryQuery(s, a, CherryReply()); s.Add(Enum(0x046a, a)); CherryQuery(s, a, CherryReply(70));
        var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 64, 64); var p = new CherryProvider(t, t.Clock, t.Caps); await p.PollAsync(); t.Caps.Set(a, 63, 64);
        Assert.Equal(70, Assert.Single(await p.PollAsync()).Level); Assert.Single(t.Caps.Calls); Assert.Equal((70, false), p.SnapshotLast()); t.Complete();
    }
    [Fact]
    public async Task AnUnknownLengthIsNotZeroAndTheKeyboardIsStillAsked()
    {
        // cherry.py (#687): length_is - only a known length other than 64 refuses the collection.
        var a = Device(); var s = new List<HidReplayStep> { Enum(0x046a, a) }; CherryQuery(s, a, CherryReply(55));
        var t = new KeyboardTransactionsTransport(s); t.Caps.Values[Convert.ToHexString(a.Path)] = null;
        Assert.Equal(55, Assert.Single(await new CherryProvider(t, t.Clock, t.Caps).PollAsync()).Level); t.Complete();
    }
    [Fact]
    public async Task RawWriteExceptionRetriesAndCancellationAfterDisposeDoesNotReplaceLast()
    {
        var a = Device(); var s = new List<HidReplayStep> { Enum(0x046a, a), Open(a), Write(CherryRequest()) with { Failure = new IOException("busy") }, Write(CherryRequest()), Read(64, 250, CherryReply(70)), Close() };
        s.Add(Enum(0x046a, a)); CherryQuery(s, a, CherryReply(90)); var t = new KeyboardTransactionsTransport(s); t.Caps.Set(a, 64, 64); var p = new CherryProvider(t, t.Clock, t.Caps); await p.PollAsync();
        using var cancel = new CancellationTokenSource(); t.AfterClose = cancel.Cancel; await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Equal((70, false), p.SnapshotLast()); t.Complete();
    }
}
