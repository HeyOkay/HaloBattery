using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.MchoseTestWire;

namespace HaloBattery.Tests;

public sealed class MchoseV9Tests
{
    [Theory]
    [InlineData(0, 0, true)]
    [InlineData(100, 0, true)]
    [InlineData(46, 1, false)]
    [InlineData(46, 2, false)]
    [InlineData(46, 255, false)]
    public async Task OneSourced64ByteOutputThenInputUsesOnlyMeasuredStatusZeroCharging(int level, int state, bool charging)
    {
        var info = Info(0x291d, 0x385d, 0xff00, 1, product: " MCHOSE V9 PRO ");
        var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, Packet(64, 0x55, 0x65, (byte)level, (byte)state)), Close() };
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal("MCHOSE V9 PRO", status.Name);
        Assert.Equal("mchose_v9", status.Key); Assert.Equal("headset", status.Kind); Assert.Equal(new[] { 50d }, test.Clock.Delays); test.Complete();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-5)]
    public async Task RefusedOutputNeverRetries65BytesOrFeatureReports(int result)
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Result = result }, Close() };
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); Assert.Empty(test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task SourceAcceptsZeroWriteCountWithoutInventingAFullCountRequirement()
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Result = 0 }, Read(64, 500, [0x55, 0x65, 46, 0]), Close() };
        var test = new MchoseTestTransport(steps); Assert.Equal(46, Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync()).Level); test.Complete();
    }

    [Theory]
    [InlineData("write")]
    [InlineData("read")]
    public async Task IoErrorsCloseHandleAndNeverChangeTransport(string operation)
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Failure = operation == "write" ? new IOException("Incorrect function") : null } };
        if (operation == "read") steps.Add(Read(64, 500) with { Failure = new IOException("removed") }); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0x3837, 0x6008, 0xff90)]
    [InlineData(0x3837, 0x600a, 0xff90)]
    [InlineData(0x291d, 0x9999, 0xff90)]
    [InlineData(0x291d, 0x385d, 0x000b)]
    [InlineData(0x291d, 0x385d, 0x000c)]
    public async Task ForeignFamiliesOrAudioCollectionsAreNeverOpened(int vid, int pid, int page)
    {
        var hid = Substitute.For<IHidTransport>(); hid.Enumerate(0x291d, 0).Returns([Info(vid, pid, page, 1)]);
        Assert.Empty(await new MchoseV9Provider(hid).PollAsync()); Assert.Single(hid.ReceivedCalls());
    }

    [Fact]
    public async Task ThreeInputAttemptsHaveFiftyMillisecondPausesAndNoSecondWrite()
    {
        var info = Info(0x291d, 0x385d, 0xffff, 0); var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) };
        steps.AddRange(Enumerable.Range(0, 3).Select(_ => Read(64, 500))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); Assert.Equal(new[] { 50d, 50d, 50d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task EveryPollStartsAtFirstCollectionAndDoesNotReuseChargingOrSelectedPath()
    {
        var a = Info(0x291d, 0x385d, 0xff90, 1, path: "a", product: ""); var b = a with { Path = [98] };
        var steps = new List<HidReplayStep> { Enumerate(0x291d, a, b), Open(a, "a"), Send(Packet(64, 0x55, 0x65, 1), "a") with { Result = -1 }, Close("a"), Open(b, "b"), Send(Packet(64, 0x55, 0x65, 1), "b"), Read(64, 500, [0x55, 0x65, 60, 0], "b"), Close("b") };
        steps.AddRange(new[] { Enumerate(0x291d, a, b), Open(a), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, [0x55, 0x65, 46, 2]), Close() });
        var test = new MchoseTestTransport(steps); var provider = new MchoseV9Provider(test, test.Clock);
        var first = Assert.Single(await provider.PollAsync()); Assert.True(first.Charging); Assert.Equal("MCHOSE V9 Pro", first.Name);
        var second = Assert.Single(await provider.PollAsync()); Assert.False(second.Charging); Assert.Equal(46, second.Level); test.Complete();
    }

    [Fact]
    public async Task CancelledFinalReadClosesAndNextSilentPollHasNoCachedIcon()
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, [0x55, 0x65, 88, 0]), Close(), Enumerate(0x291d) };
        using var cancel = new CancellationTokenSource(); var test = new MchoseTestTransport(steps) { AfterRead = cancel.Cancel }; var provider = new MchoseV9Provider(test, test.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(cancel.Token)); test.AfterRead = null;
        Assert.Empty(await provider.PollAsync()); test.Complete();
    }

    [Fact]
    public void ParserRejectsShortForeignAndOutOfRangeRepliesWithoutPretendingReportIdZero()
    {
        Assert.Equal(Packet(64, 0x55, 0x65, 1), MchoseV9Provider.MakeRequest());
        Assert.Equal((0, 2), MchoseV9Provider.ParseStatus([0x55, 0x65, 0, 2]));
        Assert.Null(MchoseV9Provider.ParseStatus([0, 0x55, 0x65, 46, 0]));
        Assert.Null(MchoseV9Provider.ParseStatus([0x55, 0x65, 101, 0]));
        Assert.Null(MchoseV9Provider.ParseStatus([0x55, 0x11, 46, 0]));
        for (int length = 0; length < 4; length++) Assert.Null(MchoseV9Provider.ParseStatus(new byte[length]));
    }
}
