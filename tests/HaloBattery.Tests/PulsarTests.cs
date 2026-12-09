using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.PulsarTestWire;

namespace HaloBattery.Tests;

public sealed class PulsarTests
{
    [Fact]
    public async Task AuthoritativeAbsenceOfAllSevenTargetVidsMakesZeroHidApiOrMetadataCalls()
    {
        var native = Substitute.For<IHidTransport>(); var caps = Substitute.For<IGenericHidReportCaps>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" }); var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new PulsarProvider(cache, caps: caps).PollAsync()); Assert.Empty(native.ReceivedCalls()); Assert.Empty(caps.ReceivedCalls());
        Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(8, cache.AbsentSkips);
    }
    [Theory]
    [InlineData(null, 17, true)] [InlineData(17, 17, true)] [InlineData(16, 17, false)]
    [InlineData(65, null, false)] [InlineData(65, 65, true)]
    public void SelectorPrefersControlWhenItsLengthIsUnknownOrSeventeenThenUsesSourceFallback(int? controlLength, int? otherLength, bool expectedControl)
    {
        var a = Info(); var b = Info(path: "b", page: 0xc, usage: 1, iface: 0); var t = new PulsarTestTransport([]);
        t.Caps.Answers[Convert.ToHexString(a.Path)] = controlLength; t.Caps.Answers[Convert.ToHexString(b.Path)] = otherLength;
        var chosen = t.Provider().Pick([b, a]); Assert.Equal(expectedControl ? a : b, chosen);
        Assert.Equal(controlLength is null or 17 ? 1 : 2, t.Caps.Calls.Count); t.Complete();
    }
    [Fact]
    public void WithoutControlSourceCanSelectAnyInterfaceAndFallsBackEvenWhenAllMetadataLengthsAreWrong()
    {
        var a = Info(page: 0xc, usage: 1, iface: 9); var t = new PulsarTestTransport([]); var p = t.Provider();
        Assert.Equal(a, p.Pick([a])); Assert.Null(p.Pick([]));
        var b = a with { Path = "b"u8.ToArray() }; t.Caps.Answers[Convert.ToHexString(b.Path)] = 65; Assert.Equal(b, p.Pick([b])); t.Complete();
    }
    [Fact]
    public void CancelDuringSecondMetadataReadRestoresPreviouslyAddedCapsIncludingUnknown()
    {
        var a = Info(); var b = Info(path: "b", page: 0xff03); var t = new PulsarTestTransport([]); var p = t.Provider();
        p.Pick([Info(path: "seed")]); var before = p.SnapshotState(); t.Caps.Answers[Convert.ToHexString(a.Path)] = 16;
        using var cancel = new CancellationTokenSource(); int calls = 0; t.Caps.AfterGet = () => { if (++calls == 2) cancel.Cancel(); };
        Assert.ThrowsAny<OperationCanceledException>(() => p.Pick([a, b], cancel.Token)); EqualState(before, p.SnapshotState()); t.Complete();
    }
    [Fact]
    public async Task QueryFlushesAtMostFourStaleFramesThenWritesOnlySeventeenSourceBytes()
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a) }; for (int i = 0; i < 4; i++) steps.Add(Read(timeout: 30, reply: Power(99)));
        steps.Add(Write(PowerRequest())); steps.Add(Read(reply: Power(42))); steps.Add(Close());
        var t = new PulsarTestTransport(steps); Assert.Equal(Power(42), await t.Provider().QueryAsync(a.Path)); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task QueryStopsOnFirstEmptyButSkipsAtMostFourEventsWithTwentyMillisecondPauses(bool empty)
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a), Read(timeout: 30), Write(PowerRequest()) };
        if (empty) steps.Add(Read()); else for (int i = 0; i < 4; i++) steps.Add(Read(reply: Power(99, command: 0x0a))); steps.Add(Close());
        var t = new PulsarTestTransport(steps); Assert.Null(await t.Provider().QueryAsync(a.Path)); Assert.Equal(empty ? 0 : 4, t.Clock.Delays.Count); Assert.All(t.Clock.Delays, ms => Assert.Equal(20, ms)); t.Complete();
    }
    [Fact]
    public async Task WrongEventThenShortReplyThenPowerUsesSameSingleWrite()
    {
        var a = Info(); var t = new PulsarTestTransport([Open(a), Read(timeout: 30), Write(PowerRequest()), Read(reply: Power(99, command: 10)), Read(reply: [8, 4]), Read(reply: Power(0, 1)), Close()]);
        Assert.Equal(Power(0, 1), await t.Provider().QueryAsync(a.Path)); Assert.Equal(new double[] { 20, 20 }, t.Clock.Delays); t.Complete();
    }
    [Theory]
    [InlineData(0, false)] [InlineData(1, false)] [InlineData(2, true)] [InlineData(255, true)]
    public void ModelParserRequiresChecksumStatusZeroAndAtLeastTwoPayloadBytes(byte length, bool valid)
    {
        var reply = Model(length: length); Assert.Equal(valid ? (87, 26) : ((int, int)?)null, PulsarProvider.ParseModel(reply));
        Assert.Null(PulsarProvider.ParseModel(Model(status: 1))); Assert.Null(PulsarProvider.ParseModel(reply[..16]));
        if (valid) Assert.Equal((87, 26), PulsarProvider.ParseModel([.. reply, 255]));
    }
    [Fact]
    public async Task SharedReceiverModelIsAskedOnceAndAgainAfterUnplugWithNewMouseName()
    {
        var a = Info(0x3710, 0x5406); var steps = new List<HidReplayStep>();
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) { Query(steps, a, Power()); Query(steps, a, Model(), model: true); } });
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) Query(steps, a, Power(60)); });
        Poll(steps, []);
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) { Query(steps, a, Power(70)); Query(steps, a, Model(mid: 19), model: true); } });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); Assert.Equal("Pulsar X2N CrazyLight Mini (2.4 GHz)", Assert.Single(await p.PollAsync()).Name);
        Assert.Equal("Pulsar X2N CrazyLight Mini (2.4 GHz)", Assert.Single(await p.PollAsync()).Name);
        Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Models); Assert.Single(p.SnapshotState().Caps);
        Assert.Equal("Pulsar X3 CrazyLight Mini (2.4 GHz)", Assert.Single(await p.PollAsync()).Name); t.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task FailedOrUnknownModelIsCachedAsEmptyWithoutRetryWhileReceiverRemains(bool unknown)
    {
        var a = Info(0x3710, 0x5406); var steps = new List<HidReplayStep>();
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) { Query(steps, a, Power()); Query(steps, a, unknown ? Model(cid: 1) : null, model: true); } });
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) Query(steps, a, Power()); });
        var t = new PulsarTestTransport(steps); var p = t.Provider();
        for (int i = 0; i < 2; i++) Assert.Equal("Pulsar X2 CrazyLight Mini (2.4 GHz)", Assert.Single(await p.PollAsync()).Name);
        Assert.Equal("", p.SnapshotState().Models["pulsar:37105406"]); t.Complete();
    }
    [Fact]
    public async Task SleepingSharedReceiverHasNoModelQueryUntilFirstGoodPower()
    {
        var a = Info(0x3710, 0x5406); var steps = new List<HidReplayStep>(); Poll(steps, [a], (vid, sonix) => { if (vid == 0x3710 && !sonix) Query(steps, a, null); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Models); t.Complete();
    }
    [Theory]
    [InlineData(0x3554, 0xf58c)] [InlineData(0x373b, 0x1273)]
    public async Task OnlySourceMappedCableOverridesReceiverAndOffersAliasThenUnplugRestoresGreyReceiverName(int cableVid, int cablePid)
    {
        var a = Info(); var cable = Info(cableVid, cablePid, "cable"); var steps = new List<HidReplayStep>();
        Poll(steps, [cable, a], (vid, sonix) => { if (sonix) return; if (vid == 0x3554) Query(steps, a, Power(40)); if (vid == cableVid) Query(steps, cable, Power(60, 1), id: "cable"); });
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, a, null); });
        Poll(steps, [a], (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, a, Power(30)); }); Poll(steps, []);
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var wired = Assert.Single(await p.PollAsync()); Assert.Equal("pulsar:3554f58a", wired.Key); Assert.Equal(60, wired.Level); Assert.True(wired.Charging);
        Assert.Equal("pulsar:3554f58a", p.LegacyKeyAliases[$"pulsar:{cableVid:x4}{cablePid:x4}"]);
        t.Clock.WallOffset += 86400 * 100; var grey = Assert.Single(await p.PollAsync()); Assert.Equal(60, grey.Level); Assert.False(grey.Online); Assert.True(grey.WakeOnInput); Assert.False(grey.Charging); Assert.True(grey.Asleep);
        Assert.Equal("VXE R1 Pro / R1 Pro Max (2.4 GHz)", grey.Name); Assert.Empty(p.LegacyKeyAliases);
        Assert.True(p.SnapshotState().Last[grey.Key].Charging); Assert.Contains(grey.Key, p.SnapshotState().ViaCable);
        Assert.Equal(30, Assert.Single(await p.PollAsync()).Level); Assert.Empty(p.SnapshotState().ViaCable);
        Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Last); t.Complete();
    }
    [Fact]
    public async Task KeyboardKindSurvivesIndefiniteSleepAndUnknownPidNeverOpens()
    {
        var a = Info(pid: 0xfa09); var unknown = Info(pid: 0xffff, path: "unknown"); var steps = new List<HidReplayStep>();
        Poll(steps, [a, unknown], (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, a, Power(80)); });
        Poll(steps, [a, unknown], (vid, sonix) => { if (vid == 0x3554 && !sonix) Query(steps, a, null); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); Assert.Equal("keyboard", Assert.Single(await p.PollAsync()).Kind);
        t.Clock.WallOffset += 1e9; var grey = Assert.Single(await p.PollAsync()); Assert.Equal("keyboard", grey.Kind); Assert.False(grey.Online); Assert.True(grey.WakeOnInput); Assert.True(grey.Asleep); t.Complete();
    }
    [Fact]
    public async Task NearLinkReceiverUsesOnlyBitChannelAndNeverCompXFramesOrVoltageTail()
    {
        var a = Info(0x373b, 0x1216); var b = a with { Path = "b"u8.ToArray(), UsagePage = 0xff05, Usage = 1 }; var steps = new List<HidReplayStep>();
        Poll(steps, [a, b], (vid, sonix) => { if (vid == 0x373b && !sonix) BitQuery(steps, b, 90, 0, "b"); });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); var r = Assert.Single(await p.PollAsync()); Assert.Equal("pulsar:373b1216", r.Key); Assert.Equal(90, r.Level); Assert.False(r.Charging);
        Assert.DoesNotContain(p.Diagnostics, s => s.Contains("4284 mV", StringComparison.Ordinal) || s.Contains("48144 mV", StringComparison.Ordinal)); Assert.Single(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(0x5403, false)] [InlineData(0x3402, true)]
    public async Task SonixUsesSixtyFiveByteFeatureReportAndInterfaceThreeVendorCollection(int pid, bool wired)
    {
        var wrong = Info(0x3710, pid, "wrong", iface: 2); var standard = Info(0x3710, pid, "standard", page: 0xc, iface: 3); var a = Info(0x3710, pid, iface: 3); var steps = new List<HidReplayStep>();
        Poll(steps, [wrong, standard, a], (vid, sonix) => { if (sonix) SonixQuery(steps, a); });
        var t = new PulsarTestTransport(steps); var r = Assert.Single(await t.Provider().PollAsync()); Assert.Equal(73, r.Level); Assert.Equal(wired, r.Charging);
        Assert.Equal($"pulsar:3710{pid:x4}", r.Key); Assert.Equal(new double[] { 50 }, t.Clock.Delays); Assert.Empty(t.Caps.Calls); t.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(64, true)]
    public async Task SonixRejectsOnlyNegativeFeatureReturnAndAcceptsZeroOrShortCount(int count, bool accepted)
    {
        var a = Info(); var steps = new List<HidReplayStep> { Open(a), FeatureSend(count: count) };
        if (accepted) steps.Add(FeatureRead(Sonix(100))); steps.Add(Close());
        var t = new PulsarTestTransport(steps); Assert.Equal(accepted ? 100 : (int?)null, await t.Provider().QuerySonixAsync(a.Path)); Assert.Equal(accepted ? 1 : 0, t.Clock.Delays.Count); t.Complete();
    }
    [Theory]
    [InlineData(0, 0)] [InlineData(100, 100)] [InlineData(101, null)] [InlineData(255, null)]
    public void SonixParserNeedsCommandAndLevelButDoesNotInventChecksumOrReportIdChecks(byte raw, int? expected)
    {
        Assert.Equal(SonixRequest(), PulsarProvider.MakeSonixRequest()); Assert.Equal(ModelRequest(), PulsarProvider.MakeModelRequest());
        var r = Sonix(raw); r[0] = 255; Assert.Equal(expected, PulsarProvider.ParseSonixPower(r)); r[3] = 0; Assert.Null(PulsarProvider.ParseSonixPower(r));
        Assert.Null(PulsarProvider.ParseSonixPower(r[..7]));
    }
    [Fact]
    public async Task SonixHasNoAsleepCacheAndMissingInterfaceThreeNeverOpens()
    {
        var a = Info(0x3710, 0x5403, iface: 3); var steps = new List<HidReplayStep>();
        Poll(steps, [a], (vid, sonix) => { if (sonix) SonixQuery(steps, a); }); Poll(steps, [a], (vid, sonix) => { if (sonix) SonixQuery(steps, a, 255); }); Poll(steps, [a with { InterfaceNumber = 2 }]);
        var t = new PulsarTestTransport(steps); var p = t.Provider(); Assert.Single(await p.PollAsync()); Assert.Empty(await p.PollAsync()); Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotState().Last); t.Complete();
    }
    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public async Task QueryCancellationAfterFinalReadOrClosePublishesNothing(bool sonix, bool close)
    {
        var a = Info(); var steps = new List<HidReplayStep>(); if (sonix) SonixQuery(steps, a); else Query(steps, a, Power());
        var t = new PulsarTestTransport(steps); using var cancel = new CancellationTokenSource(); int reads = 0;
        if (close) t.AfterClose = cancel.Cancel; else t.AfterRead = () => { if (++reads == (sonix ? 1 : 2)) cancel.Cancel(); };
        var p = t.Provider(); await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => { if (sonix) await p.QuerySonixAsync(a.Path, cancel.Token); else await p.QueryAsync(a.Path, cancellationToken: cancel.Token); });
        Assert.Empty(p.SnapshotState().Last); t.Complete();
    }
    [Fact]
    public async Task SonixCancelDuringFiftyMillisecondPauseClosesWithoutReadingFeature()
    {
        var a = Info(); var t = new PulsarTestTransport([Open(a), FeatureSend(), Close()]); using var cancel = new CancellationTokenSource(); t.Clock.AfterDelay = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => t.Provider().QuerySonixAsync(a.Path, cancel.Token)); t.Complete();
    }
    [Fact]
    public async Task QueryReadErrorAndCloseErrorRetireDeviceAndDoNotPublishPower()
    {
        var a = Info(); var t = new PulsarTestTransport([Open(a), Read(timeout: 30), Write(PowerRequest()), Read() with { Failure = new IOException("gone") }, Close() with { Failure = new IOException("close") }]);
        Assert.Null(await t.Provider().QueryAsync(a.Path)); t.Complete();
    }
    internal static void EqualState(PulsarSnapshotState before, PulsarSnapshotState after)
    {
        Assert.Equal(before.Last.OrderBy(r => r.Key), after.Last.OrderBy(r => r.Key)); Assert.Equal(before.Models.OrderBy(r => r.Key), after.Models.OrderBy(r => r.Key));
        Assert.Equal(before.Aliases.OrderBy(r => r.Key), after.Aliases.OrderBy(r => r.Key)); Assert.Equal(before.ViaCable.Order(), after.ViaCable.Order()); Assert.Equal(before.Caps.OrderBy(r => r.Key), after.Caps.OrderBy(r => r.Key));
    }
    [Fact]
    public async Task LateCancellationAfterEarlierDevicesMutatedAllPollStateRestoresCompleteSnapshot()
    {
        var a = Info(); var cable = Info(pid: 0xf58c, path: "cable"); var model = Info(0x3710, 0x5406, "model"); var wired = Info(0x3710, 0x3510, "wired"); var steps = new List<HidReplayStep>();
        Poll(steps, [a, cable, model], (vid, sonix) =>
        {
            if (sonix) return;
            if (vid == 0x3554) { Query(steps, a, Power(40)); Query(steps, cable, Power(60, 1), id: "cable"); }
            if (vid == 0x3710) { Query(steps, model, Power(70), id: "model"); Query(steps, model, Model(), model: true, id: "model"); }
        });
        Poll(steps, [a, wired], (vid, sonix) =>
        {
            if (sonix) return;
            if (vid == 0x3554) Query(steps, a, Power(20));
            if (vid == 0x3710) { Query(steps, wired, Power(90, 1), id: "wired"); Query(steps, wired, Model(mid: 19), model: true, id: "wired"); }
        });
        var t = new PulsarTestTransport(steps); var p = t.Provider(); await p.PollAsync(); var before = p.SnapshotState();
        Assert.NotEmpty(before.Last); Assert.NotEmpty(before.Models); Assert.NotEmpty(before.Aliases); Assert.NotEmpty(before.ViaCable); Assert.Equal(3, before.Caps.Count);
        using var cancel = new CancellationTokenSource(); t.AfterEnumerate = vid => { if (vid == 0x33e4) cancel.Cancel(); };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); EqualState(before, p.SnapshotState()); t.Complete();
    }
}
