using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using static HaloBattery.Tests.MchoseTestWire;

namespace HaloBattery.Tests;

public sealed class MchoseV9Tests
{
    [Theory]
    [InlineData(0, 0x00, true, true, false)]
    [InlineData(100, 0x00, true, true, false)] // External power over receiver (PR #248 / #326); Halo shows 100% charging as Full
    [InlineData(46, 0x01, false, false, false)]
    [InlineData(80, 0x02, false, true, false)]   // Real dongle capture: 55 65 50 02
    [InlineData(90, 0x02, false, true, false)]   // Real dongle capture: 55 65 5a 02
    [InlineData(80, 0x03, true, true, false)]    // Real wired capture:  55 65 50 03
    [InlineData(100, 0x04, true, true, true)]    // MCHOSE HUB BLK decoder: 0x04 = full
    [InlineData(46, 0xff, false, false, false)]
    public async Task OneSourced64ByteOutputThenInputDecodesStatusCodes(int level, int state, bool charging, bool chargingKnown, bool full)
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1, product: " MCHOSE V9 PRO ");
        var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, Packet(64, 0x55, 0x65, (byte)level, (byte)state)), Close() };
        var test = new MchoseTestTransport(steps); var status = Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync());
        Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal(chargingKnown, status.ChargingKnown); Assert.Equal(full, status.Full);
        Assert.Equal("MCHOSE V9 Pro", status.Name); Assert.Equal("mchose_v9", status.Key); Assert.Equal("headset", status.Kind);
        Assert.Equal(new[] { 50d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task ReceiverUsesOnlyFf90UsageOneWhenPresentEvenWhenSilent()
    {
        var ff82 = Info(0x291d, 0x385d, 0xff82, 1, iface: 0, path: "ff82", product: "MCHOSE V9 PRO");
        var ff21 = Info(0x291d, 0x385d, 0xff21, 1, iface: 0, path: "ff21", product: "MCHOSE V9 PRO");
        var ff90 = Info(0x291d, 0x385d, 0xff90, 1, iface: 0, path: "ff90", product: "MCHOSE V9 PRO");
        var ff22 = Info(0x291d, 0x385d, 0xff22, 1, iface: 0, path: "ff22", product: "MCHOSE V9 PRO");
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0d8c),
            Enumerate(0x291d, ff82, ff21, ff90, ff22),
            Open(ff90, "ff90-on"),
            Send(Packet(64, 0x55, 0x65, 1), "ff90-on"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x02), "ff90-on"),
            Close("ff90-on"),
            // Headset powered off: FF90:0001 times out, sibling FF82/FF21/FF22 are never opened.
            Enumerate(0x0d8c),
            Enumerate(0x291d, ff82, ff21, ff90, ff22),
            Open(ff90, "ff90-off"),
            Send(Packet(64, 0x55, 0x65, 1), "ff90-off"),
            Read(64, 500, id: "ff90-off"),
            Read(64, 500, id: "ff90-off"),
            Read(64, 500, id: "ff90-off"),
            Close("ff90-off"),
        };
        var test = new MchoseTestTransport(steps);
        var provider = new MchoseV9Provider(test, test.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro", (int?)80, false, true, false, "headset"),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Full, status.Kind));
        Assert.Empty(await provider.PollAsync());
        test.Complete();
    }

    [Fact]
    public async Task WiredUsbAnswersBeforeReceiverAndUsesOnlyExactProductAndFf90UsageOne()
    {
        var wiredFf82 = Info(0x0d8c, 0x0343, 0xff82, 1, iface: 0, path: "wired-ff82", product: "MCHOSE V9 PRO HEADSET");
        var wiredFf90 = Info(0x0d8c, 0x0343, 0xff90, 1, iface: 0, path: "wired-ff90", product: "MCHOSE V9 PRO HEADSET");
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0d8c, wiredFf82, wiredFf90),
            Open(wiredFf90, "wired"),
            Send(Packet(64, 0x55, 0x65, 1), "wired"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x03), "wired"),
            Close("wired"),
        };
        var test = new MchoseTestTransport(steps);
        var status = Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro (wired)", (int?)80, true, true, false, "headset"),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Full, status.Kind));
        test.Complete();
    }

    [Theory]
    [InlineData("USB Audio Device")]
    [InlineData("C-Media USB Headset")]
    [InlineData("MCHOSE V9 PRO")]
    [InlineData("")]
    public async Task WiredCmediaIdWithOtherProductStringIsNeverOpened(string product)
    {
        var foreignWired = Info(0x0d8c, 0x0343, 0xff90, 1, iface: 0, path: "other-cmedia", product: product);
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0d8c, foreignWired),
            Enumerate(0x291d),
        };
        var test = new MchoseTestTransport(steps);
        Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync());
        test.Complete();
    }

    [Fact]
    public async Task SilentWiredUsbFallsBackToReceiver()
    {
        var wired = Info(0x0d8c, 0x0343, 0xff90, 1, iface: 0, path: "wired", product: "MCHOSE V9 PRO HEADSET");
        var dongle = Info(0x291d, 0x385d, 0xff90, 1, iface: 0, path: "dongle", product: "MCHOSE V9 PRO");
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0d8c, wired),
            Open(wired, "wired"),
            Send(Packet(64, 0x55, 0x65, 1), "wired"),
            Read(64, 500, id: "wired"),
            Read(64, 500, id: "wired"),
            Read(64, 500, id: "wired"),
            Close("wired"),
            Enumerate(0x291d, dongle),
            Open(dongle, "dongle"),
            Send(Packet(64, 0x55, 0x65, 1), "dongle"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x5a, 0x02), "dongle"),
            Close("dongle"),
        };
        var test = new MchoseTestTransport(steps);
        var status = Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro", (int?)90, false, true, false),
            (status.Key, status.Name, status.Level, status.Charging, status.ChargingKnown, status.Full));
        test.Complete();
    }

    [Fact]
    public async Task AsleepWiredReplyChecksReceiverFirstAndFallsBackToCachedGreyOnlyWhenReceiverIsSilent()
    {
        var wired = Info(0x0d8c, 0x0343, 0xff90, 1, iface: 0, path: "wired", product: "MCHOSE V9 PRO HEADSET");
        var dongle = Info(0x291d, 0x385d, 0xff90, 1, iface: 0, path: "dongle", product: "MCHOSE V9 PRO");
        var steps = new List<HidReplayStep>
        {
            // Poll 1: seed a recent live reading from the receiver (80%).
            Enumerate(0x0d8c),
            Enumerate(0x291d, dongle),
            Open(dongle, "p1-dongle"),
            Send(Packet(64, 0x55, 0x65, 1), "p1-dongle"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x02), "p1-dongle"),
            Close("p1-dongle"),
            // Poll 2: wired answers 0x1A (asleep), receiver answers live 85% -> live receiver wins.
            Enumerate(0x0d8c, wired),
            Open(wired, "p2-wired"),
            Send(Packet(64, 0x55, 0x65, 1), "p2-wired"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p2-wired"),
            Close("p2-wired"),
            Enumerate(0x291d, dongle),
            Open(dongle, "p2-dongle"),
            Send(Packet(64, 0x55, 0x65, 1), "p2-dongle"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x55, 0x02), "p2-dongle"),
            Close("p2-dongle"),
            // Poll 3: wired answers 0x1A and receiver is silent -> fall back to cached 85% greyed row.
            Enumerate(0x0d8c, wired),
            Open(wired, "p3-wired"),
            Send(Packet(64, 0x55, 0x65, 1), "p3-wired"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p3-wired"),
            Close("p3-wired"),
            Enumerate(0x291d, dongle),
            Open(dongle, "p3-dongle"),
            Send(Packet(64, 0x55, 0x65, 1), "p3-dongle"),
            Read(64, 500, id: "p3-dongle"),
            Read(64, 500, id: "p3-dongle"),
            Read(64, 500, id: "p3-dongle"),
            Close("p3-dongle"),
        };
        var test = new MchoseTestTransport(steps);
        var provider = new MchoseV9Provider(test, test.Clock);

        var seed = Assert.Single(await provider.PollAsync());
        Assert.Equal((80, true, false), (seed.Level, seed.Online, seed.Asleep));

        test.Clock.Milliseconds += 60_000;
        var liveReceiver = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro", (int?)85, true, false, true, false, false),
            (liveReceiver.Key, liveReceiver.Name, liveReceiver.Level, liveReceiver.Online,
             liveReceiver.Charging, liveReceiver.ChargingKnown, liveReceiver.Full, liveReceiver.Asleep));

        test.Clock.Milliseconds += 60_000;
        var fallbackAsleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro (wired)", (int?)85, false, false, false, true),
            (fallbackAsleep.Key, fallbackAsleep.Name, fallbackAsleep.Level, fallbackAsleep.Online,
             fallbackAsleep.Charging, fallbackAsleep.Full, fallbackAsleep.Asleep));
        Assert.Contains("  -> mchose_v9 asleep (status=0x1a); keeping 85% greyed", provider.Diagnostics);
        test.Complete();
    }

    [Fact]
    public async Task SleepStatus1AKeepsLastLiveReadingGreyedAndNeverInventsZeroWithoutPriorReading()
    {
        var ff90 = Info(0x291d, 0x385d, 0xff90, 1, iface: 0, path: "ff90", product: "MCHOSE V9 PRO");
        var steps = new List<HidReplayStep>
        {
            // Poll 1: asleep with no prior live reading -> show nothing (do not emit 0%).
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p1"), Send(Packet(64, 0x55, 0x65, 1), "p1"), Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p1"), Close("p1"),
            // Poll 2: live reading 80% discharging.
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p2"), Send(Packet(64, 0x55, 0x65, 1), "p2"), Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x02), "p2"), Close("p2"),
            // Poll 3: asleep with 0% byte within 300 s -> keep last 80% greyed out, asleep, not charging.
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p3"), Send(Packet(64, 0x55, 0x65, 1), "p3"), Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p3"), Close("p3"),
            // Poll 4: asleep after 300 s -> kept reading expires.
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p4"), Send(Packet(64, 0x55, 0x65, 1), "p4"), Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p4"), Close("p4"),
            // Poll 5: fresh live reading 80% discharging.
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p5"), Send(Packet(64, 0x55, 0x65, 1), "p5"), Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x02), "p5"), Close("p5"),
            // Poll 6: dongle unplugged -> cache cleared immediately.
            Enumerate(0x0d8c), Enumerate(0x291d),
            // Poll 7: dongle replugged while headset still asleep -> no stale icon.
            Enumerate(0x0d8c), Enumerate(0x291d, ff90),
            Open(ff90, "p7"), Send(Packet(64, 0x55, 0x65, 1), "p7"), Read(64, 500, Packet(64, 0x55, 0x65, 0x00, 0x1a), "p7"), Close("p7"),
        };
        var test = new MchoseTestTransport(steps);
        var provider = new MchoseV9Provider(test, test.Clock);

        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  -> mchose_v9 asleep (status=0x1a); no prior reading", provider.Diagnostics);

        var live = Assert.Single(await provider.PollAsync());
        Assert.Equal((80, true, false, false), (live.Level, live.Online, live.Charging, live.Asleep));

        test.Clock.Milliseconds += 100_000;
        var asleep = Assert.Single(await provider.PollAsync());
        Assert.Equal(("mchose_v9", "MCHOSE V9 Pro", (int?)80, false, false, false, true),
            (asleep.Key, asleep.Name, asleep.Level, asleep.Online, asleep.Charging, asleep.Full, asleep.Asleep));
        Assert.Contains("  -> mchose_v9 asleep (status=0x1a); keeping 80% greyed", provider.Diagnostics);

        test.Clock.Milliseconds += 200_000;
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  -> mchose_v9 asleep (status=0x1a); prior 80% expired", provider.Diagnostics);

        Assert.Equal(80, Assert.Single(await provider.PollAsync()).Level);
        Assert.Empty(await provider.PollAsync());
        Assert.Empty(await provider.PollAsync());
        Assert.Contains("  -> mchose_v9 asleep (status=0x1a); no prior reading", provider.Diagnostics);
        test.Complete();
    }

    [Fact]
    public async Task EnumerateErrorOnWiredStillPollsReceiver()
    {
        var dongle = Info(0x291d, 0x385d, 0xff90, 1, iface: 0, path: "dongle", product: "MCHOSE V9 PRO");
        var steps = new List<HidReplayStep>
        {
            Enumerate(0x0d8c) with { Failure = new IOException("bus busy") },
            Enumerate(0x291d, dongle),
            Open(dongle, "dongle"),
            Send(Packet(64, 0x55, 0x65, 1), "dongle"),
            Read(64, 500, Packet(64, 0x55, 0x65, 0x50, 0x02), "dongle"),
            Close("dongle"),
        };
        var test = new MchoseTestTransport(steps);
        var provider = new MchoseV9Provider(test, test.Clock);
        var status = Assert.Single(await provider.PollAsync());
        Assert.Equal(80, status.Level);
        Assert.Contains("enumerate(0d8c): bus busy", provider.Diagnostics);
        test.Complete();
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(-5)]
    public async Task RefusedOutputNeverRetries65BytesOrFeatureReports(int result)
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Result = result }, Close() };
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); Assert.Empty(test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task SourceAcceptsZeroWriteCountWithoutInventingAFullCountRequirement()
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Result = 0 }, Read(64, 500, [0x55, 0x65, 46, 2]), Close() };
        var test = new MchoseTestTransport(steps); Assert.Equal(46, Assert.Single(await new MchoseV9Provider(test, test.Clock).PollAsync()).Level); test.Complete();
    }

    [Theory]
    [InlineData("write")]
    [InlineData("read")]
    public async Task IoErrorsCloseHandleAndNeverChangeTransport(string operation)
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) with { Failure = operation == "write" ? new IOException("Incorrect function") : null } };
        if (operation == "read") steps.Add(Read(64, 500) with { Failure = new IOException("removed") }); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); test.Complete();
    }

    [Theory]
    [InlineData(0x3837, 0x6008, 0xff90, 1, "MCHOSE V9 PRO")]
    [InlineData(0x3837, 0x600a, 0xff90, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x9999, 0xff90, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0x000b, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xff00, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xffff, 0, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xff82, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xff21, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xff22, 1, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0xff90, 2, "MCHOSE V9 PRO")]
    [InlineData(0x291d, 0x385d, 0x000c, 1, "MCHOSE V9 PRO")]
    [InlineData(0x0d8c, 0x9999, 0xff90, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0x000b, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0x000c, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0xff82, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0xff21, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0xff22, 1, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0xff90, 2, "MCHOSE V9 PRO HEADSET")]
    [InlineData(0x0d8c, 0x0343, 0xff90, 1, "Other C-Media Headset")]
    public async Task ForeignFamiliesOrAudioCollectionsAreNeverOpened(int vid, int pid, int page, int usage, string product)
    {
        var hid = Substitute.For<IHidTransport>();
        var entry = Info(vid, pid, page, usage, product: product);
        hid.Enumerate(0x0d8c, 0).Returns(vid == 0x0d8c ? [entry] : []);
        hid.Enumerate(0x291d, 0).Returns(vid != 0x0d8c ? [entry] : []);
        Assert.Empty(await new MchoseV9Provider(hid).PollAsync());
        hid.DidNotReceiveWithAnyArgs().OpenPath(default!);
        Assert.Equal(2, hid.ReceivedCalls().Count());
    }

    [Fact]
    public async Task ThreeInputAttemptsHaveFiftyMillisecondPausesAndNoSecondWrite()
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)) };
        steps.AddRange(Enumerable.Range(0, 3).Select(_ => Read(64, 500))); steps.Add(Close());
        var test = new MchoseTestTransport(steps); Assert.Empty(await new MchoseV9Provider(test, test.Clock).PollAsync()); Assert.Equal(new[] { 50d, 50d, 50d }, test.Clock.Delays); test.Complete();
    }

    [Fact]
    public async Task EveryPollStartsAtFirstCollectionAndDoesNotReuseChargingOrSelectedPath()
    {
        var a = Info(0x291d, 0x385d, 0xff90, 1, path: "a", product: ""); var b = a with { Path = [98] };
        var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, a, b), Open(a, "a"), Send(Packet(64, 0x55, 0x65, 1), "a") with { Result = -1 }, Close("a"), Open(b, "b"), Send(Packet(64, 0x55, 0x65, 1), "b"), Read(64, 500, [0x55, 0x65, 60, 3], "b"), Close("b") };
        steps.AddRange(new[] { Enumerate(0x0d8c), Enumerate(0x291d, a, b), Open(a), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, [0x55, 0x65, 46, 2]), Close() });
        var test = new MchoseTestTransport(steps); var provider = new MchoseV9Provider(test, test.Clock);
        var first = Assert.Single(await provider.PollAsync()); Assert.True(first.Charging); Assert.Equal("MCHOSE V9 Pro", first.Name);
        var second = Assert.Single(await provider.PollAsync()); Assert.False(second.Charging); Assert.Equal(46, second.Level); test.Complete();
    }

    [Fact]
    public async Task CancelledFinalReadClosesAndNextSilentPollHasNoCachedIcon()
    {
        var info = Info(0x291d, 0x385d, 0xff90, 1); var steps = new List<HidReplayStep> { Enumerate(0x0d8c), Enumerate(0x291d, info), Open(info), Send(Packet(64, 0x55, 0x65, 1)), Read(64, 500, [0x55, 0x65, 88, 2]), Close(), Enumerate(0x0d8c), Enumerate(0x291d) };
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
        Assert.True(MchoseV9Provider.IsAllowed(Info(0x291d, 0x385d, 0xff90, 1)));
        Assert.True(MchoseV9Provider.IsAllowed(Info(0x0d8c, 0x0343, 0xff90, 1, product: "MCHOSE V9 PRO HEADSET")));
        Assert.False(MchoseV9Provider.IsAllowed(Info(0x0d8c, 0x0343, 0xff90, 1, product: "USB Audio Device")));
        Assert.False(MchoseV9Provider.IsAllowed(Info(0x0d8c, 0x9999, 0xff90, 1, product: "MCHOSE V9 PRO HEADSET")));
        Assert.False(MchoseV9Provider.IsAllowed(Info(0x291d, 0x9999, 0xff90, 1)));
    }
}
