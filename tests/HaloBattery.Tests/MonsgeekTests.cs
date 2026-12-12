using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class MonsgeekTests
{
    [Theory]
    [InlineData(0, 1, 0, true)] [InlineData(100, 3, 0, true)] [InlineData(101, 1, 0, false)]
    [InlineData(80, 2, 0, false)] [InlineData(80, 1, 1, false)]
    public void KeyboardLinkAndTypeGateDoNotValidateUnusedMouseOrHeader(byte level, byte kind, byte link, bool accepted)
    {
        var r = MonsReply(level, kind, link, 255); r[0] = 0xff; r[1] = 0xaa;
        if (accepted) Assert.Equal(((int)level, 255, (int)kind), MonsgeekProvider.ParseStatus(r)); else Assert.Null(MonsgeekProvider.ParseStatus(r));
        Assert.Null(MonsgeekProvider.ParseStatus(r[..8]));
        Assert.Equal(F7Request(), MonsgeekProvider.MakeRequest(0x5026)); Assert.Equal(F7Request(true), MonsgeekProvider.MakeRequest(0x5006));
    }
    [Fact]
    public async Task ResendsAfterFeatureReadErrorAndAcceptsRawNegativeSendWithoutInterruptReads()
    {
        var a = Info(0x3151, 0x5006); var t = new KeyboardTransactionsTransport([Open(a), Send(F7Request(true), result: -1), Feature() with { Failure = new IOException("busy") }, Send(F7Request(true)), Feature(MonsReply(0)), Close()]);
        Assert.Equal((0, 100, 1), await new MonsgeekProvider(t, t.Clock).QueryAsync(a.Path, a.ProductId)); Assert.Equal(new double[] { 20, 20 }, t.Clock.Delays); t.Complete();
    }
    [Fact]
    public async Task FirstValidCollectionPerPidWinsButFailedEarlierCollectionDoesNotSuppressIt()
    {
        var a = Info(0x3151, 0x5026, "a", iface: 7); var b = a with { Path = "b"u8.ToArray(), Product = "\u001c Named board \u001f" }; var c = Info(0x3151, 0x5006, "c");
        var s = new List<HidReplayStep> { Enum(0x3151, a, b, b, c), Open(a), Send(F7Request()) with { Failure = new IOException("gone") }, Close() }; F7Query(s, b, MonsReply(54)); F7Query(s, c, MonsReply(99), true);
        var t = new KeyboardTransactionsTransport(s); var rows = await new MonsgeekProvider(t, t.Clock).PollAsync(); Assert.Equal(2, rows.Count); Assert.Equal("Named board", rows[0].Name); Assert.All(rows, r => { Assert.True(r.Online); Assert.False(r.ChargingKnown); Assert.Equal("keyboard", r.Kind); }); t.Complete();
    }
    [Fact]
    public async Task AbsentDeviceRemainsGreyStrictlyBelowFiveMinutesAndExpiredEntryIsRetainedInternally()
    {
        var a = Info(0x3151, 0x5026); var s = new List<HidReplayStep> { Enum(0x3151, a) }; F7Query(s, a, MonsReply(42)); s.Add(Enum(0x3151)); s.Add(Enum(0x3151));
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock); await p.PollAsync(); var saved = p.SnapshotLast()["monsgeek:5026"];
        t.Clock.Milliseconds = 300019; var grey = Assert.Single(await p.PollAsync()); Assert.Equal(42, grey.Level); Assert.False(grey.Online);
        t.Clock.Milliseconds = 300020; Assert.Empty(await p.PollAsync()); Assert.Equal(saved, p.SnapshotLast()["monsgeek:5026"]); t.Complete();
    }
    [Fact]
    public async Task ForeignVendorWiredPidAndWrongUsageNeverOpen()
    {
        var t = new KeyboardTransactionsTransport([Enum(0x3151, Info(1, 0x5026), Info(0x3151, 0x502f), Info(0x3151, 0x5026, page: 1), Info(0x3151, 0x5006, usage: 1))]);
        Assert.Empty(await new MonsgeekProvider(t, t.Clock).PollAsync()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAtTimestampOrFinalCloseRestoresPriorCache(bool close)
    {
        var a = Info(0x3151, 0x5026); var s = new List<HidReplayStep> { Enum(0x3151, a) }; F7Query(s, a, MonsReply(30)); s.Add(Enum(0x3151, a)); F7Query(s, a, MonsReply(90));
        var t = new KeyboardTransactionsTransport(s); var p = new MonsgeekProvider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast()["monsgeek:5026"]; using var c = new CancellationTokenSource();
        if (close) t.AfterClose = c.Cancel; else t.Clock.OnTimeRead = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(old, p.SnapshotLast()["monsgeek:5026"]); t.Complete();
    }
}
