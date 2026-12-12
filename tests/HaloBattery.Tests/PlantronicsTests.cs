using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Tests.Golden;
using Xunit;
using static HaloBattery.Tests.KeyboardTransactionsWire;
using static HaloBattery.Tests.AudioDialectTestWire;

namespace HaloBattery.Tests;

public sealed class PlantronicsTests
{
    [Theory]
    [InlineData(0, 11, 0)] [InlineData(7, 11, 70)] [InlineData(1, 4, 33)] [InlineData(254, 255, 100)] [InlineData(7, 1, null)] [InlineData(11, 11, null)]
    public void BatteryUsesCountIncludingZeroAndIntegerFloorWithoutInventingTalkTimeLevel(byte raw, byte count, int? expected)
    {
        var r = PolyReply(3, 10, 26, level: raw, count: count, charge: 255); var got = PlantronicsProvider.ParseBattery(r); if (expected is int n) Assert.Equal((n, true), got); else Assert.Null(got); for (int length = 0; length < 14; length++) Assert.Null(PlantronicsProvider.ParseBattery(r[..length])); Assert.Equal(PolyFrame(), PlantronicsProvider.Frame(1, 1, 2)); Assert.Equal(PolyFrame(2, 10, 26), PlantronicsProvider.Frame(2, 10, 26));
    }
    [Fact]
    public async Task ExactAttachSequenceAndCatalogueSkippingUseOnlySourceNudgeHelloHelloGet()
    {
        var a = Poly(); var t = new KeyboardTransactionsTransport([Open(a), Write([6, 1]), Write(PolyFrame(address: 0)), Read(64, 1000, [7, 2, 0, 1]), Read(64, 1000, PolyReply(address: 0)), Write(PolyFrame()), Read(64, 1000, PolyReply()), Write(PolyFrame(2, 10, 26)), Read(64, 1000, PolyReply(3, 10, 26)), Close()]); Assert.Equal((70, false), await new PlantronicsProvider(t, t.Clock).QueryAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task NudgeExceptionAndMissingDongleAckDoNotBlockConfirmedHeadsetBatteryQuery()
    {
        var a = Poly(); var t = new KeyboardTransactionsTransport([Open(a), Write([6, 1]) with { Failure = new IOException("nudge unsupported") }, Write(PolyFrame(address: 0)), Read(64, 1000), Write(PolyFrame()), Read(64, 1000, PolyReply()), Write(PolyFrame(2, 10, 26)), Read(64, 1000, PolyReply(3, 10, 26, charge: 1)), Close()]); Assert.Equal((70, true), await new PlantronicsProvider(t, t.Clock).QueryAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task MissingHeadsetHelloAckNeverSendsBatteryGet()
    {
        var a = Poly(); var t = new KeyboardTransactionsTransport([Open(a), Write([6, 1]), Write(PolyFrame(address: 0)), Read(64, 1000, PolyReply(address: 0)), Write(PolyFrame()), Read(64, 1000), Close()]); Assert.Null(await new PlantronicsProvider(t, t.Clock).QueryAsync(a.Path)); t.Complete();
    }
    [Fact]
    public async Task VendorCollectionIsRequiredButInterfaceThreeIsNotPinnedAndSortedLowerInterfaceWins()
    {
        var a = Poly(); var earlier = Poly("earlier", iface: 1); var s = new List<HidReplayStep> { Enum(0x047f, a with { Path = "foreign"u8.ToArray(), UsagePage = 0xffa0 }, a, earlier) }; PolyQuery(s, earlier, 4); var t = new KeyboardTransactionsTransport(s); var r = Assert.Single(await new PlantronicsProvider(t, t.Clock).PollAsync()); Assert.Equal(40, r.Level); Assert.Equal("plantronics:02f7", r.Key); t.Complete();
    }
    [Fact]
    public async Task EachHelloHasSixteenReadBoundAndNoBatteryCacheOnLaterSilence()
    {
        var a = Poly(); var s = new List<HidReplayStep> { Enum(0x047f, a) }; PolyQuery(s, a); s.Add(Enum(0x047f, a)); s.Add(Open(a)); s.Add(Write([6, 1])); s.Add(Write(PolyFrame(address: 0))); for (int n = 0; n < 16; n++) s.Add(Read(64, 1000, [255])); s.Add(Write(PolyFrame())); s.Add(Read(64, 1000)); s.Add(Close()); var t = new KeyboardTransactionsTransport(s); var p = new PlantronicsProvider(t, t.Clock); Assert.Equal(70, Assert.Single(await p.PollAsync()).Level); Assert.Empty(await p.PollAsync()); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterBatteryReadOrCloseRejectsLateReadingAndAlwaysCloses(bool close)
    {
        var a = Poly(); var s = new List<HidReplayStep>(); PolyQuery(s, a); var t = new KeyboardTransactionsTransport(s); using var c = new CancellationTokenSource(); int reads = 0; if (close) t.AfterClose = c.Cancel; else t.AfterRead = () => { if (++reads == 3) c.Cancel(); }; await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new PlantronicsProvider(t, t.Clock).QueryAsync(a.Path, c.Token)); t.Complete();
    }
}
