using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.ReceiverSelectorsTestWire;

namespace HaloBattery.Tests;

public sealed class IRocksTests
{
    [Theory]
    [InlineData(0, 0, 8)] [InlineData(100, 255, 9)] [InlineData(101, 1, 9)]
    public void PowerAllowsBothHeadersAndNonzeroStatusButStillChecksChecksumRangeAndCommand(byte level, byte flag, byte header)
    {
        var r = CompxReply(level, flag, header, status: 99); if (level <= 100) Assert.Equal(((int)level, flag != 0), IRocksProvider.ParsePower(r)); else Assert.Null(IRocksProvider.ParsePower(r));
        Assert.Null(IRocksProvider.ParsePower(r[..16])); r[16] ^= 1; Assert.Null(IRocksProvider.ParsePower(r)); Assert.Equal(CompxRequest(3), IRocksProvider.MakeRequest(3)); Assert.Equal(CompxRequest(), IRocksProvider.MakeRequest());
    }
    [Theory]
    [InlineData(0, 0, false)] [InlineData(1, 0, true)] [InlineData(2, 0, false)] [InlineData(1, 1, null)]
    public void OnlyOnlineStatusZeroAndValueOnePermitsPower(byte value, byte status, bool? expected) => Assert.Equal(expected, IRocksProvider.ParseOnline(CompxReply(value, command: 3, status: status)));
    [Fact]
    public async Task ReceiverOnlineBeforePowerWithSecondDrainAndCableSkipsOnlineEntirely()
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var s = new List<HidReplayStep>(); IRocksQuery(s, c, r, power: CompxReply(55)); IRocksQuery(s, c, r, check: false, power: CompxReply(75, 1)); var t = new KeyboardTransactionsTransport(s); var p = new IRocksProvider(t, t.Clock, t.Caps);
        var receiver = await p.QueryAsync([c, r], true); Assert.True(receiver.Online); Assert.Equal(CompxReply(55), receiver.Reply); var cable = await p.QueryAsync([c, r], false); Assert.Null(cable.Online); Assert.Equal(CompxReply(75, 1), cable.Reply); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Fact]
    public async Task OfflineOrRefusedOnlineQueryNeverReadsCachedPowerAndFirstEndpointsWin()
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var later = c with { Path = "later"u8.ToArray() }; var s = new List<HidReplayStep>(); IRocksQuery(s, c, r, online: false); var t = new KeyboardTransactionsTransport(s); var got = await new IRocksProvider(t, t.Clock, t.Caps).QueryAsync([c, later, r], true); Assert.False(got.Online); Assert.Null(got.Reply); t.Complete();
    }
    [Fact]
    public async Task MalformedNonemptyFramesPauseTwentyMillisecondsButEmptyBreaksWithoutDelay()
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var t = new KeyboardTransactionsTransport([Open(r, "r"), Open(c, "c"), Read(17, 30, id: "r"), Send(CompxRequest(3), "c"), Read(17, 500, [255], "r"), Read(17, 500, CompxReply(1, command: 3), "r"), Read(17, 30, id: "r"), Send(CompxRequest(), "c"), Read(17, 250, id: "r"), Close("r"), Close("c")]);
        var got = await new IRocksProvider(t, t.Clock, t.Caps).QueryAsync([c, r], true); Assert.True(got.Online); Assert.Null(got.Reply); Assert.Equal(new double[] { 20 }, t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task ReceiverGreyExpiresAt300AndRemovalClearsWhileSilentCableNeverGrey()
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var cc = IRocks("cc", 0xc010); var cr = IRocks("cr", 0xc010, true); var s = new List<HidReplayStep> { Enum(0x14a5, c, r, cc, cr) }; IRocksQuery(s, c, r, power: CompxReply(55, 1)); IRocksQuery(s, cc, cr, false, power: CompxReply(75, 1));
        s.Add(Enum(0x14a5, c, r, cc, cr)); IRocksQuery(s, c, r, online: false); IRocksQuery(s, cc, cr, false); s.Add(Enum(0x14a5, c, r)); IRocksQuery(s, c, r, online: false); s.Add(Enum(0x14a5));
        var t = new KeyboardTransactionsTransport(s) { AdvanceReadTime = false }; var p = new IRocksProvider(t, t.Clock, t.Caps); Assert.Equal(2, (await p.PollAsync()).Count); t.Clock.Milliseconds = 299999; var grey = Assert.Single(await p.PollAsync()); Assert.Equal("irocks:c009", grey.Key); Assert.True(grey.Charging); Assert.False(grey.Online); t.Clock.Milliseconds = 300000; Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Last); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterPowerReadOrFirstHandleCloseRollsBackCacheAndCleansBothHandles(bool close)
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var s = new List<HidReplayStep> { Enum(0x14a5, c, r) }; IRocksQuery(s, c, r, power: CompxReply(55)); s.Add(Enum(0x14a5, c, r)); IRocksQuery(s, c, r, power: CompxReply(90)); var t = new KeyboardTransactionsTransport(s); var p = new IRocksProvider(t, t.Clock, t.Caps); await p.PollAsync(); var old = p.SnapshotState().Last["irocks:c009"]; using var token = new CancellationTokenSource(); int reads = 0; if (close) t.AfterClose = token.Cancel; else t.AfterRead = () => { if (++reads == 4) token.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(token.Token)); Assert.Equal(old, p.SnapshotState().Last["irocks:c009"]); t.Complete();
    }
    [Fact]
    public async Task SecondOpenFailureClosesThePreviouslyAcquiredReaderWithoutSendingAnything()
    {
        var c = IRocks(); var r = IRocks("r", reply: true); var t = new KeyboardTransactionsTransport([Open(r, "r"), Open(c, "c") with { Failure = new IOException("second open failed") }, Close("r")]); var got = await new IRocksProvider(t, t.Clock, t.Caps).QueryAsync([c, r], true); Assert.Null(got.Online); Assert.Null(got.Reply); t.Complete();
    }
}
