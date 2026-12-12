using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class LofreeTests
{
    [Theory]
    [InlineData(0)] [InlineData(100)] [InlineData(101)]
    public async Task HyzenUsesTwoFullTransactionsAndAcceptsZeroButNotOverHundred(byte level)
    {
        var a = Info(0x388d, 0x25); var s = new List<HidReplayStep> { Open(a) }; Transaction(s, 0xaa, 7); Transaction(s, 0x1a, level); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); var got = await new LofreeProvider(t, t.Clock, t.Caps).QueryAsync(a.Path); Assert.Equal(level <= 100 ? (int?)level : null, got); Assert.Equal(600, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public async Task StartSilenceExhaustsSingleThreeSecondBudgetWithoutCommandOrEnd()
    {
        var a = Info(0x388d, 0x25); var s = new List<HidReplayStep> { Open(a), Write(LofreeFrame(1)) }; for (int i = 0; i < 30; i++) s.Add(Read(64, 100)); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); Assert.Null(await new LofreeProvider(t, t.Clock, t.Caps).QueryAsync(a.Path)); Assert.Equal(3000, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public async Task MissingCommandAnswerStillSendsEndButDoesNotExtendExpiredSharedBudget()
    {
        var a = Info(0x388d, 0x25); var s = new List<HidReplayStep> { Open(a), Write(LofreeFrame(1)), Read(64, 100, LofreeReply(1)), Write(LofreeFrame(0xaa)) };
        for (int i = 0; i < 29; i++) s.Add(Read(64, 100)); s.Add(Write(LofreeFrame(2))); s.Add(Close());
        var t = new KeyboardTransactionsTransport(s); Assert.Null(await new LofreeProvider(t, t.Clock, t.Caps).QueryAsync(a.Path)); Assert.Equal(3000, t.Clock.Milliseconds); t.Complete();
    }
    [Fact]
    public async Task WiredHyzenPresenceSuppressesReceiverAndOtherDialectStillEnumerates()
    {
        var s = new List<HidReplayStep> { Enum(0x388d, Info(0x388d, 0x25, page: 0xff1c, usage: 0x92), Info(0x388d, 0x24, "c"), Info(0x388d, 0x29, "x")) }; LofreeRemainingEnums(s);
        var t = new KeyboardTransactionsTransport(s); Assert.Empty(await new LofreeProvider(t, t.Clock, t.Caps).PollAsync()); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData("Flow100@Lofree", 0xff02, 2)] [InlineData("Apple Keyboard", 0xff02, 2)] [InlineData("AULA F108", 0xff02, 2)]
    [InlineData("2.4G Wireless Receiver", 1, 6)] [InlineData("2.4G Wireless Receiver", 0xff02, 1)]
    public void SharedFlowPidRequiresItsOwnProductAndVendorControl(string product, int page, int usage)
    {
        var d = Info(0x05ac, 0x24f, page: page, usage: usage, product: product); var t = new KeyboardTransactionsTransport([]);
        Assert.Null(new LofreeProvider(t, t.Clock, t.Caps).FlowPick([d], 0x05ac, 0x24f)); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(null, true)] [InlineData(17, true)] [InlineData(18, false)] [InlineData(64, false)]
    public void FlowExactOutputLengthAndMissingLengthAreCachedIncludingNone(int? length, bool accepted)
    {
        var d = Info(0x3554, 0xfa0a, page: 0xff02, usage: 2, product: "\u001c2.4G Wireleß Receiver\u001f"); var t = new KeyboardTransactionsTransport([]); if (length is int n) t.Caps.Set(d, output: n);
        var p = new LofreeProvider(t, t.Clock, t.Caps); Assert.Equal(accepted, p.FlowPick([d], d.VendorId, d.ProductId) is not null); t.Caps.Set(d, output: 100);
        Assert.Equal(length, p.FlowOutputLength(d.Path)); Assert.Single(t.Caps.Calls); Assert.Single(p.SnapshotState().Caps); t.Complete();
    }
    [Theory]
    [InlineData(0, 1)] [InlineData(100, 2)] [InlineData(101, 1)]
    public async Task FlowLiteralSeventeenByteCommandsDrainFirstAndChargeOnlyOnOne(byte level, byte charge)
    {
        var a = Info(0x3554, 0xfa0a); var s = new List<HidReplayStep>(); FlowQuery(s, a, level, charge); var t = new KeyboardTransactionsTransport(s);
        var got = await new LofreeProvider(t, t.Clock, t.Caps).FlowQueryAsync(a.Path); if (level <= 100) Assert.Equal(((int)level, charge == 1), got); else Assert.Null(got);
        Assert.Empty(t.Clock.Delays); Assert.Equal(FlowRequest(3), LofreeProvider.FlowRequest(3)); Assert.Equal(FlowRequest(4), LofreeProvider.FlowRequest(4)); t.Complete();
    }
    [Theory]
    [InlineData(0)] [InlineData(2)]
    public async Task FlowOnlineMustBeExactlyOneAndNeverGuessesBatteryAfterOffline(byte value)
    {
        var a = Info(0x3554, 0xfa0a); var t = new KeyboardTransactionsTransport([Open(a), Read(17, 30), Write(FlowRequest(3)), Read(17, 250, FlowReply(3, value)), Close()]);
        Assert.Null(await new LofreeProvider(t, t.Clock, t.Caps).FlowQueryAsync(a.Path)); t.Complete();
    }
    [Fact]
    public void FlowChecksumCommandStatusAndLengthAreCheckedButTrailingBytesAreIgnored()
    {
        var r = FlowReply(4); Assert.Equal(r, LofreeProvider.FlowParse([.. r, 255], 4)); Assert.Null(LofreeProvider.FlowParse(r[..16], 4)); Assert.Null(LofreeProvider.FlowParse(r, 3));
        r[16] ^= 1; Assert.Null(LofreeProvider.FlowParse(r, 4)); Assert.Null(LofreeProvider.FlowParse(FlowReply(4, status: 1), 4)); Assert.Null(LofreeProvider.Payload([3, 0]));
    }
    [Fact]
    public async Task FlowSkipsInvalidFramesUpToFourWithoutSleepOrUnboundedDraining()
    {
        var a = Info(0x3554, 0xfa0a); var s = new List<HidReplayStep> { Open(a) }; for (int i = 0; i < 4; i++) s.Add(Read(17, 30, [255])); s.Add(Write(FlowRequest(3)));
        for (int i = 0; i < 4; i++) s.Add(Read(17, 250, [255])); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); Assert.Null(await new LofreeProvider(t, t.Clock, t.Caps).FlowQueryAsync(a.Path)); Assert.Empty(t.Clock.Delays); t.Complete();
    }
    [Theory]
    [InlineData(0, 1, false)] [InlineData(1, 1, true)] [InlineData(100, 2, true)] [InlineData(101, 1, false)] [InlineData(50, 3, true)]
    public async Task AulaMouseUsesBatteryOnlyAndRejectsZeroWithSourceChargeFlags(byte level, byte charge, bool valid)
    {
        var a = Info(0x320f, 0x22b7); var s = new List<HidReplayStep> { Open(a) }; Transaction(s, 0x1a, level, charge); s.Add(Close()); var t = new KeyboardTransactionsTransport(s);
        var got = await new LofreeProvider(t, t.Clock, t.Caps).QueryMouseAsync(a.Path); if (valid) Assert.Equal(((int)level, charge is 1 or 2), got); else Assert.Null(got); t.Complete();
    }
    [Fact]
    public async Task AulaCableWinsAndEarlierLinkDownBeatStaysLatchedEvenAfterLaterUpBeat()
    {
        var a = Info(0x320f, 0x22a0, "a", 0xff1c, 0x92, product: "receiver"); var b = Info(0x320f, 0x22b7, "b", 0xff1c, 0x92, product: " cable ");
        var s = new List<HidReplayStep> { Enum(0x388d), Enum(0x05ac), Enum(0x3554), Enum(0x320f, a, b), Open(b), Write(LofreeFrame(1)), Read(64, 100, Beat(0)), Read(64, 100, Beat(255)), Read(64, 100, LofreeReply(1)), Write(LofreeFrame(0x1a)), Read(64, 100, LofreeReply(0x1a, 77, 2)), Write(LofreeFrame(2)), Read(64, 100, LofreeReply(2)), Close() };
        var t = new KeyboardTransactionsTransport(s); var p = new LofreeProvider(t, t.Clock, t.Caps); var r = Assert.Single(await p.PollAsync()); Assert.Equal("aula:mouse", r.Key); Assert.Equal("cable", r.Name); Assert.Equal(77, r.Level); Assert.True(r.Charging); Assert.False(r.Online); Assert.True(p.SnapshotState().LinkDown); t.Complete();
    }
    [Fact]
    public async Task CancelAfterFlowCloseRestoresBothExistingLinkLatchAndNewMetadataEntry()
    {
        var mouse = Info(0x320f, 0x22a0); var flow = Info(0x3554, 0xfa0a, "f", 0xff02, 2, product: "2.4G Wireless Receiver");
        var s = new List<HidReplayStep> { Open(mouse), Write(LofreeFrame(1)), Read(64, 100, Beat(0)), Read(64, 100, LofreeReply(1)), Write(LofreeFrame(0x1a)), Read(64, 100, LofreeReply(0x1a, 77)), Write(LofreeFrame(2)), Read(64, 100, LofreeReply(2)), Close(), Enum(0x388d), Enum(0x05ac), Enum(0x3554, flow) }; FlowQuery(s, flow);
        var t = new KeyboardTransactionsTransport(s); var p = new LofreeProvider(t, t.Clock, t.Caps); await p.QueryMouseAsync(mouse.Path); Assert.True(p.SnapshotState().LinkDown); using var c = new CancellationTokenSource(); t.AfterClose = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.True(p.SnapshotState().LinkDown); Assert.Empty(p.SnapshotState().Caps); t.Complete();
    }
}
