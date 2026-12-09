using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioLinkTestWire;

namespace HaloBattery.Tests;

public sealed class FractalTests
{
    [Theory]
    [InlineData(0, 0, true)] [InlineData(100, 1, true)] [InlineData(101, 1, false)] [InlineData(67, 2, true)]
    public async Task CableUsesHeadsetOnlyAndChargingIsExactlyOne(byte level, byte power, bool valid)
    {
        var a = Fractal(cable: true); var t = new KeyboardTransactionsTransport([Open(a), Write(FractalRequest(0xf1)), Read(64, 250, FractalReply(level: level, charging: power)), Close()]); var got = await new FractalProvider(t, t.Clock, t.Caps).ReadAsync(a, true); if (valid) Assert.Equal(((int)level, power == 1), got); else Assert.Null(got); t.Complete();
    }
    [Fact]
    public async Task ReceiverMustLinkBeforeHeadsetRequestAndReturnsUnknownOfflineWhenNotLinked()
    {
        var a = Fractal(); var t = new KeyboardTransactionsTransport([Enum(0x36bc, a), Open(a), Write(FractalRequest(0x11)), Read(64, 250, FractalReply(0x11, linked: 0)), Close()]); t.Caps.Set(a, 64, 64); var r = Assert.Single(await new FractalProvider(t, t.Clock, t.Caps).PollAsync()); Assert.False(r.Online); Assert.Null(r.Level); t.Complete();
    }
    [Fact]
    public async Task EnumerationOrderWinsEvenWhenCableListedLaterAndRequestLengthUsesReadOnlyMetadata()
    {
        var a = Fractal(); var c = Fractal("c", true); var t = new KeyboardTransactionsTransport([Enum(0x36bc, a, c), Open(a), Write(FractalRequest(0x11, 48)), Read(64, 250, FractalReply(0x11)), Write(FractalRequest(0xf1, 48)), Read(64, 250, FractalReply(level: 67)), Close()]); t.Caps.Set(a, 24, 48); t.Caps.Set(c, 64, 64); var r = Assert.Single(await new FractalProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Equal("2.4 GHz dongle", r.Via); Assert.Equal(67, r.Level); Assert.Single(t.Caps.Calls); t.Complete();
    }
    [Theory]
    // Python 158408f1 (#656): 0/0 used to be "never opens"; a 0 length is now unknown (see
    // FractalReportLengthTests), so only a REPORTED short length, alone or beside an unknown one, skips.
    [InlineData(23, 64)] [InlineData(64, 3)] [InlineData(8, 0)] [InlineData(0, 3)]
    public async Task UndersizedInputOrOutputNeverOpens(int input, int output)
    {
        var a = Fractal(); var t = new KeyboardTransactionsTransport([Enum(0x36bc, a)]); t.Caps.Set(a, input, output); Assert.Empty(await new FractalProvider(t, t.Clock, t.Caps).PollAsync()); t.Complete();
    }
    [Fact]
    public async Task OneSecondListenBudgetSkipsUnrelatedRepliesAndClosesSilentCable()
    {
        var a = Fractal(cable: true); var s = new List<HidReplayStep> { Open(a), Write(FractalRequest(0xf1)) }; for (int n = 0; n < 4; n++) s.Add(Read(64, 250, n == 0 ? FractalReply(0x11) : null)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); Assert.Null(await new FractalProvider(t, t.Clock, t.Caps).ReadAsync(a, true)); Assert.Equal(1000, t.Clock.Milliseconds); Assert.Null(FractalProvider.ParseState(FractalReply()[..23], 0xf1)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterFinalReadOrDisposeRejectsLateReadingAndClosesHandle(bool close)
    {
        var a = Fractal(cable: true); var t = new KeyboardTransactionsTransport([Open(a), Write(FractalRequest(0xf1)), Read(64, 250, FractalReply()), Close()]); using var c = new CancellationTokenSource(); if (close) t.AfterClose = c.Cancel; else t.AfterRead = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new FractalProvider(t, t.Clock, t.Caps).ReadAsync(a, true, cancellationToken: c.Token)); t.Complete();
    }
}
