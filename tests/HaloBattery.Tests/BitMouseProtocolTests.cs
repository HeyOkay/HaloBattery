using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

public sealed class BitMouseProtocolTests
{
    [Fact]
    public void BothVendorRequestsAreExactlySixtyFourBytesAndHaveMatchingPayloadLengths()
    {
        Assert.Equal(BitRequest(), BitMouseProtocol.MakeRequest(7)); Assert.Equal(BitRequest(true), BitMouseProtocol.MakeRequest(15));
        Assert.Equal(0x7d, BitMouseProtocol.MakeRequest(7)[1]); Assert.Equal(0x85, BitMouseProtocol.MakeRequest(15)[1]);
        Assert.All(BitMouseProtocol.MakeRequest(7)[8..], value => Assert.Equal(0, value));
    }
    [Theory]
    [InlineData(0)] [InlineData(5)] [InlineData(0x3b)] [InlineData(255)]
    public void SequenceAndTargetAreNotChargeOrVoltageAndTailIsNeverPayload(byte sequence)
    {
        var r = BitReply(90, sequence: sequence); r[4] = 255;
        Assert.Equal(90, BitMouseProtocol.ParseReply(r, 7)); Assert.Null(BitMouseProtocol.ParseReply(r, 15));
        r[6] = 0; Assert.Null(BitMouseProtocol.ParseReply(r, 7));
        r[6] = 2; Assert.Equal(90, BitMouseProtocol.ParseReply(r[..8], 7));
    }
    [Fact]
    public void ParserRejectsOnlySourcedEnvelopeErrorAndCommandGuards()
    {
        var r = BitReply(255); Assert.Equal(255, BitMouseProtocol.ParseReply(r, 7));
        for (int n = 0; n < 8; n++) Assert.Null(BitMouseProtocol.ParseReply(r[..n], 7));
        foreach (int i in new[] { 0, 1, 2, 5 }) { var changed = r.ToArray(); changed[i] = 255; Assert.Null(BitMouseProtocol.ParseReply(changed, 7)); }
    }
    [Fact]
    public void SelectorRequiresExactFf05UsageOneWithoutAnyFallback()
    {
        var wrong = Info(0x373b, 0x1216, page: 0xff02, usage: 2); var channel = wrong with { Path = "b"u8.ToArray(), UsagePage = 0xff05, Usage = 1 };
        Assert.Null(BitMouseProtocol.Pick([wrong, wrong with { UsagePage = 0xff05, Usage = 2 }])); Assert.Equal(channel, BitMouseProtocol.Pick([wrong, channel]));
    }
    [Fact]
    public async Task FourStaleFramesAreFlushedThenBatteryAndChargeHaveIndependentLiteralCommands()
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a) };
        for (int i = 0; i < 4; i++) steps.Add(Read(64, 30, BitReply(99)));
        steps.Add(Write(BitRequest())); steps.Add(Read(64, 100, BitReply(40, sequence: 0x3b)));
        steps.Add(Write(BitRequest(true))); steps.Add(Read(64, 100, BitReply(1, 15))); steps.Add(Close());
        var t = new PulsarTestTransport(steps); var r = await new BitMouseProtocol(t, t.Clock, monotonic: () => t.Clock.MonotonicSeconds).ReadPowerAsync(a.Path);
        Assert.Equal((40, true), r); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(101)] [InlineData(255)]
    public async Task InvalidBatteryNeverAsksCharging(byte level)
    {
        var a = Info(); var t = new PulsarTestTransport([Open(a), Read(64, 30), Write(BitRequest()), Read(64, 100, BitReply(level)), Close()]);
        Assert.Null(await new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path)); t.Complete();
    }
    [Theory]
    [InlineData(0, false)] [InlineData(1, true)] [InlineData(2, false)] [InlineData(255, false)]
    public async Task ChargeIsOnlyCommandFifteenValueOne(byte flag, bool charging)
    {
        var a = Info(); var steps = new List<HidReplayStep>(); BitQuery(steps, a, 100, flag);
        var t = new PulsarTestTransport(steps); Assert.Equal((100, charging), await new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task BatteryTimeoutUsesMonotonicSevenHundredMillisecondsDespiteWallClockJumps()
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a), Read(64, 30), Write(BitRequest()) };
        for (int i = 0; i < 7; i++) steps.Add(Read(64, 100)); steps.Add(Close());
        var t = new PulsarTestTransport(steps); t.Clock.MonotonicMilliseconds = -30; t.AfterRead = () => t.Clock.WallOffset += 10000;
        Assert.Null(await new BitMouseProtocol(t, t.Clock, monotonic: () => t.Clock.MonotonicSeconds).ReadPowerAsync(a.Path));
        Assert.Equal(700, t.Clock.MonotonicMilliseconds); t.Complete();
    }
    [Fact]
    public async Task MissingChargeReplyKeepsBatteryAndDoesNotInterpretSequenceAsCharge()
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a), Read(64, 30), Write(BitRequest()), Read(64, 100, BitReply(90, sequence: 0x3b)), Write(BitRequest(true)) };
        for (int i = 0; i < 7; i++) steps.Add(Read(64, 100)); steps.Add(Close());
        var t = new PulsarTestTransport(steps); t.Clock.MonotonicMilliseconds = -130;
        Assert.Equal((90, false), await new BitMouseProtocol(t, t.Clock, monotonic: () => t.Clock.MonotonicSeconds).ReadPowerAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task WrongCommandReportIsSkippedUntilMatchingBatteryReply()
    {
        var a = Info(); var t = new PulsarTestTransport([Open(a), Read(64, 30), Write(BitRequest()), Read(64, 100, BitReply(1, 15)), Read(64, 100, BitReply(75)), Write(BitRequest(true)), Read(64, 100, BitReply(0, 15)), Close()]);
        Assert.Equal((75, false), await new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task RawWriteOrReadErrorAbortsAndClosesWithoutRetry(bool read)
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a), Read(64, 30) };
        steps.Add(Write(BitRequest()) with { Failure = read ? null : new IOException("write") });
        if (read) steps.Add(Read(64, 100) with { Failure = new IOException("read") }); steps.Add(Close());
        var t = new PulsarTestTransport(steps); Assert.Null(await new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task DirectHelperRejectsCancellationAfterLastReadOrDuringFinalDispose(bool close)
    {
        var a = Info(); var steps = new List<HidReplayStep>(); BitQuery(steps, a, 90, 1);
        var t = new PulsarTestTransport(steps); using var cancel = new CancellationTokenSource(); int reads = 0;
        if (close) t.AfterClose = cancel.Cancel; else t.AfterRead = () => { if (++reads == 3) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path, cancellationToken: cancel.Token)); t.Complete();
    }
    [Fact]
    public async Task CancellationAfterOpenClosesJustReturnedDevice()
    {
        var a = Info(); using var cancel = new CancellationTokenSource(); var t = new PulsarTestTransport([Open(a), Close()]) { AfterOpen = cancel.Cancel };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new BitMouseProtocol(t, t.Clock).ReadPowerAsync(a.Path, cancellationToken: cancel.Token)); t.Complete();
    }
}
