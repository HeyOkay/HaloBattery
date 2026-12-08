using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;

namespace HaloBattery.Tests;

public sealed class RoyuanTests
{
    [Theory]
    [InlineData(0, false)] [InlineData(1, true)] [InlineData(100, true)] [InlineData(101, false)]
    public void RejectsZeroButAcceptsBothReportIdAndPayloadForms(byte level, bool accepted)
    {
        var r = RoyuanReply(level); if (accepted) { Assert.Equal(((int)level, true), RoyuanProvider.ParseStatus(r)); Assert.Equal(((int)level, true), RoyuanProvider.ParseStatus(r[1..])); } else Assert.Null(RoyuanProvider.ParseStatus(r));
        Assert.Null(RoyuanProvider.ParseStatus(r[..63])); Assert.Equal(F7Request(true), RoyuanProvider.StatusRequest());
    }
    [Fact]
    public async Task InterfaceTwoPreferredAndCablePresenceSuppliesChargingWithoutOpeningCable()
    {
        var a = Info(0x3151, 0x4011, iface: 1); var b = a with { Path = "b"u8.ToArray(), InterfaceNumber = 2 }; var cable = Info(0x3151, 0x4015, "c", page: 1);
        var s = new List<HidReplayStep> { Enum(0x3151, a, cable, b) }; F7Query(s, b, RoyuanReply(80), true); var t = new KeyboardTransactionsTransport(s);
        var r = Assert.Single(await new RoyuanProvider(t, t.Clock).PollAsync()); Assert.Equal(80, r.Level); Assert.True(r.Online); Assert.True(r.Charging); Assert.True(r.ChargingKnown); t.Complete();
    }
    [Fact]
    public async Task OfflineReplyUsesPreviousConfirmedLevelAndCableDoesNotMakeOfflineSampleTheNewCache()
    {
        var a = Info(0x3151, 0x4011); var cable = Info(0x3151, 0x4015, "c"); var s = new List<HidReplayStep> { Enum(0x3151, a) }; F7Query(s, a, RoyuanReply(60), true);
        s.Add(Enum(0x3151, a)); F7Query(s, a, RoyuanReply(99, false), true); s.Add(Enum(0x3151, a, cable)); F7Query(s, a, RoyuanReply(98, false), true); s.Add(Enum(0x3151, cable)); s.Add(Enum(0x3151));
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast();
        var off = Assert.Single(await p.PollAsync()); Assert.Equal(60, off.Level); Assert.False(off.Online); Assert.False(off.ChargingKnown);
        var wired = Assert.Single(await p.PollAsync()); Assert.Equal(98, wired.Level); Assert.True(wired.Online); Assert.True(wired.Charging); Assert.Equal(old, p.SnapshotLast());
        Assert.Equal(60, Assert.Single(await p.PollAsync()).Level); Assert.Empty(await p.PollAsync()); Assert.Equal(old, p.SnapshotLast()); t.Complete();
    }
    [Fact]
    public async Task CableWithoutHistoryStillEmitsUnknownLevelAndCacheExpiryIsStrict()
    {
        var a = Info(0x3151, 0x4011); var cable = Info(0x3151, 0x4015, "c"); var s = new List<HidReplayStep> { Enum(0x3151, cable), Enum(0x3151, a) }; F7Query(s, a, RoyuanReply(44), true); s.Add(Enum(0x3151, cable));
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); Assert.Null(Assert.Single(await p.PollAsync()).Level); await p.PollAsync();
        t.Clock.Milliseconds = 300019; Assert.Equal(44, p.KeptLevel()); t.Clock.Milliseconds = 300020; Assert.Null(p.KeptLevel()); var row = Assert.Single(await p.PollAsync()); Assert.True(row.Online); Assert.Null(row.Level); Assert.NotNull(p.SnapshotLast()); t.Complete();
    }
    [Fact]
    public async Task FeatureReadFailureResendsWhileRawSendFailureAborts()
    {
        var a = Info(0x3151, 0x4011); var t = new KeyboardTransactionsTransport([Open(a), Send(F7Request(true), result: -1), Feature() with { Failure = new IOException("busy") }, Send(F7Request(true)), Feature(RoyuanReply()), Close(), Open(a), Send(F7Request(true)) with { Failure = new IOException("write failed") }, Close()]);
        var p = new RoyuanProvider(t, t.Clock); Assert.Equal((96, true), await p.QueryAsync(a.Path)); Assert.Null(await p.QueryAsync(a.Path)); Assert.Equal(new double[] { 20, 20 }, t.Clock.Delays); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationAfterReadOrTimestampCannotReplaceOnlineHistory(bool timestamp)
    {
        var a = Info(0x3151, 0x4011); var s = new List<HidReplayStep> { Enum(0x3151, a) }; F7Query(s, a, RoyuanReply(30), true); s.Add(Enum(0x3151, a)); F7Query(s, a, RoyuanReply(90), true);
        var t = new KeyboardTransactionsTransport(s); var p = new RoyuanProvider(t, t.Clock); await p.PollAsync(); var old = p.SnapshotLast(); using var c = new CancellationTokenSource(); if (timestamp) t.Clock.OnTimeRead = c.Cancel; else t.AfterRead = c.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(c.Token)); Assert.Equal(old, p.SnapshotLast()); t.Complete();
    }
}
