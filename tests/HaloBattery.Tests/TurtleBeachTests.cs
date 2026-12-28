using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using NSubstitute;
using Xunit;
using static HaloBattery.Tests.TurtleBeachTestWire;

namespace HaloBattery.Tests;

public sealed class TurtleBeachTests
{
    [Fact]
    public async Task AuthoritativeVidAbsenceAvoidsEveryNativeAndSupplementalSessionCall()
    {
        var native = Substitute.For<IHidTransport>(); var sessions = Substitute.For<ITurtleBeachSessionFactory>(); var presence = Substitute.For<IHidPresenceSource>();
        presence.InterfacePaths().Returns(new HashSet<string> { @"\\?\hid#vid_dead&pid_beef#fixture" });
        var cache = new HidEnumerationCache(native, presence);
        Assert.Empty(await new TurtleBeachProvider(cache, sessions: sessions).PollAsync());
        Assert.Empty(native.ReceivedCalls()); Assert.Empty(sessions.ReceivedCalls()); Assert.Equal(0, cache.NativeEnumerations); Assert.Equal(1, cache.AbsentSkips);
    }
    [Fact]
    public void IdentityAllowlistsRemainTwelveKnownElevenEnabledAndOnlyFiveCoapTargets()
    {
        // 86c6c7b8 added the Stealth 700 Gen 3 PC transmitter 2262 to all three lists;
        // #856 added the PlayStation transmitter 226B ("Stealth 700P Gen 3") the same way.
        // #935 added the second Stealth 600X Gen 3 transmitter 223C: known, enabled, GSI only, never CoAP.
        // #919 added the Stealth Pro II PC charging dock 2287: known and enabled, never CoAP (merged with #939's 226B).
        Assert.Equal(new ushort[] { 0x229b, 0x229e, 0x2285, 0x2287, 0x2250, 0x2251, 0x2253, 0x2262, 0x226b, 0x225e, 0x2232, 0x223c }, TurtleBeachProvider.Known.Keys);
        Assert.Equal(new ushort[] { 0x223c, 0x2250, 0x2251, 0x2253, 0x225e, 0x2262, 0x226b, 0x2285, 0x2287, 0x229b, 0x229e }, TurtleBeachProvider.EnabledPids.Order());
        Assert.Equal(new ushort[] { 0x2250, 0x2251, 0x2253, 0x2262, 0x226b }, TurtleBeachProvider.CoapPids.Order());
        Assert.Equal("Turtle Beach Stealth 700 Gen 3 (PlayStation)", TurtleBeachProvider.Known[0x226b]);
        Assert.Equal(new ushort[] { 0x2232 }, TurtleBeachProvider.CoapFallbackPids);
        Assert.Equal(new ushort[] { 0x223c }, TurtleBeachProvider.GsiOnlyPids);
        // #939 review: the 226B gets #935's exact-collection gate too (no fallback), but keeps the CoAP read.
        // #919 review: so does the 2287 dock, which keeps the Stealth Pro II SInf/GSI reads.
        Assert.Equal(new ushort[] { 0x223c, 0x226b, 0x2287 }, TurtleBeachProvider.ExactCollectionPids.Order());
        Assert.Equal(new ushort[] { 0x2232, 0x223c, 0x225e }, TurtleBeachProvider.DualPids.Order());
    }
    [Theory]
    [InlineData(0xff13, 1)] [InlineData(0xff13, 2)] [InlineData(0xffff, 1)] [InlineData(0x000c, 1)]
    public async Task ReleaseHeld600XNeverOpensEvenWithVendorCollection(int page, int usage)
    {
        var f = new TurtleBeachTestFixture([Enum(Info(0x2232, page: page, usage: usage))]); var p = f.Provider();
        Assert.Empty(await p.PollAsync()); Assert.Empty(p.SnapshotLast()); Assert.Contains(p.Diagnostics, s => s.Contains("release hold", StringComparison.Ordinal)); f.Complete();
    }
    [Theory]
    [InlineData(0x2286)] [InlineData(0x2288)] [InlineData(0x2289)] [InlineData(0x229c)] [InlineData(0xffff)]
    public async Task UnknownNeighborIdsNeverReceiveRequests(int pid)
    { var f = new TurtleBeachTestFixture([Enum(Info(pid))]); Assert.Empty(await f.Provider().PollAsync()); f.Complete(); }
    [Theory]
    [InlineData(0)] [InlineData(1)] [InlineData(2)]
    public async Task VendorSelectionPrefersExactThenSamePageThenOtherVendorButNeverStandard(int choice)
    {
        var standard = Info(path: "standard", page: 0xc); var other = Info(path: "other", page: 0xff00); var same = Info(path: "same", usage: 2); var exact = Info(path: "exact");
        var offered = choice == 0 ? new[] { standard, other, same, exact } : choice == 1 ? [standard, other, same] : new[] { standard, other };
        var chosen = choice == 0 ? exact : choice == 1 ? same : other; var steps = new List<TurtleBeachTestStep> { Enum(offered) }; SinfSuccess(steps, chosen, 0);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync()); Assert.Equal(0, r.Level); Assert.True(r.Online); f.Complete();
    }
    [Fact]
    public async Task KnownHeadsetWithoutVendorCollectionsStaysVisibleWithoutOpeningAnything()
    {
        var f = new TurtleBeachTestFixture([Enum(Info(page: 0xc))]); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Null(r.Level); Assert.True(r.Online); Assert.False(r.ChargingKnown); f.Complete();
    }
    [Fact]
    public async Task SessionOpenerCanReturnFragmentedRecordAndAvoidsEveryLaterAsk()
    {
        var a = Info(); var fragments = Frames("""{"OR":"GSI","KVP":{"220":"renamed long headset title","240":"100","250":"1"}}""");
        var steps = new List<TurtleBeachTestStep> { Enum(a), Open(a), Write(SInf()), Input(fragments[0]), Input(), Input(fragments[1]), Close() };
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealthpro2", "Turtle Beach Stealth Pro II", 100, true, true), (r.Key, r.Name, r.Level, r.Charging, r.Online));
        Assert.Equal(new double[] { 60, 60, 60 }, f.Clock.Delays); f.Complete();
    }
    [Theory]
    [InlineData(false, 31)] [InlineData(true, 32)]
    public async Task SilentConfirmedAtlasUsesOnlySinfGsiFreshWithSourceReadBudgets(bool payload, int count)
    {
        var a = Info(0x225e); var steps = new List<TurtleBeachTestStep> { Enum(a) }; SinfSilent(steps, a, payload);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal("turtlebeach:atlasair", r.Key); Assert.Null(r.Level); Assert.True(r.Online); Assert.False(r.ChargingKnown);
        Assert.Equal(count, f.Clock.Delays.Count); Assert.All(f.Clock.Delays, ms => Assert.Equal(60, ms)); f.Complete();
    }
    [Fact]
    public async Task FreshTokenAfterSilentAsksCanReturnBatteryAndOnlyChangesItsTwoSourceTokenBytes()
    {
        var a = Info(); var steps = new List<TurtleBeachTestStep> { Open(a), Write(SInf()) };
        for (int i = 0; i < 10; i++) steps.Add(Input()); steps.Add(Write(Gsi())); for (int i = 0; i < 16; i++) steps.Add(Input());
        steps.Add(Write(Gsi(true))); steps.Add(Input(Status(77, false)[0])); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); var r = await f.Provider().ReadSinfAsync(a.Path);
        Assert.Equal(((int?)77, (string?)null, (bool?)false), r); Assert.Equal(27, f.Clock.Delays.Count); f.Complete();
    }
    [Theory]
    [InlineData(-1)] [InlineData(0)] [InlineData(61)]
    public async Task SinfRequiresFullWriteAndSkipsReadsForRejectedOrShortWrites(int returned)
    {
        var a = Info(); var f = new TurtleBeachTestFixture([Open(a), Write(SInf(), returned), Write(Gsi(), returned), Write(Gsi(true), returned), Close()]);
        Assert.Equal(((int?)null, (string?)null, (bool?)null), await f.Provider().ReadSinfAsync(a.Path)); Assert.Empty(f.Clock.Delays); f.Complete();
    }
    [Fact]
    public async Task SinfWriteExceptionAbortsButInputExceptionOnlyMovesToNextSourceAsk()
    {
        var a = Info(); var f = new TurtleBeachTestFixture([Open(a), Write(SInf()) with { Failure = new IOException("gone") }, Close(), Open(a), Write(SInf()), Input() with { Failure = new IOException("read") }, Write(Gsi()), Input(Status(86, true)[0]), Close()]);
        var p = f.Provider(); Assert.Null((await p.ReadSinfAsync(a.Path)).Level); Assert.Equal(86, (await p.ReadSinfAsync(a.Path)).Level);
        Assert.Equal(new double[] { 60, 60 }, f.Clock.Delays); f.Complete();
    }
    [Theory]
    [InlineData(0x2250)] [InlineData(0x2251)] [InlineData(0x2253)]
    public async Task Stealth700UsesExactCoapDrainEnablePauseDrainGetAndAlwaysUnknownCharging(int pid)
    {
        var a = Info(pid, product: "  Stealth 700X Gen 3  "); var steps = new List<TurtleBeachTestStep> { Enum(a) }; CoapSuccess(steps, a, 100);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal(("turtlebeach:stealth700", "Stealth 700X Gen 3", 100, false, false), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown));
        Assert.Equal(new double[] { 300, 30 }, f.Clock.Delays); f.Complete();
    }
    [Theory]
    [InlineData("Stealth 700P Gen 3", "Stealth 700P Gen 3")] [InlineData("", "Turtle Beach Stealth 700 Gen 3 (PlayStation)")]
    public async Task Issue856PlayStationTransmitterTakesTheSameTwoCoapWritesOnItsVendorCollection(string product, string expectedName)
    {
        // #856 reporter's layout for 10F5:226B: both collections on interface 3, the consumer 000C:0001 one
        // listed FIRST, so the near-miss collection precedes the FF13:0001 one the tunnel must use.
        HidDeviceInfo Collection(string path, int page) =>
            new(Encoding.UTF8.GetBytes(path), 0x10f5, 0x226b, "SN", 0, "Turtle Beach Corp", product, (ushort)page, 1, 3);
        var consumer = Collection("226b-consumer", 0x000c); var vendor = Collection("226b-vendor", 0xff13);
        var steps = new List<TurtleBeachTestStep> { Enum(consumer, vendor) }; CoapSuccess(steps, vendor, 70);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal(("turtlebeach:stealth700", expectedName, 70, true, false), (r.Key, r.Name, r.Level, r.Online, r.ChargingKnown));
        Assert.DoesNotContain(p.Diagnostics, line => line.Contains("not a known model", StringComparison.Ordinal));
        Assert.Equal(new double[] { 300, 30 }, f.Clock.Delays); f.Complete();
    }
    [Theory]
    [InlineData(-1, false)] [InlineData(0, true)] [InlineData(61, true)]
    public async Task CoapRejectsOnlyNegativeWriteAndAcceptsZeroOrShortCount(int returned, bool accepted)
    {
        var a = Info(); var steps = new List<TurtleBeachTestStep> { Open(a) };
        for (int i = 0; i < 5; i++) steps.Add(Input() with { Failure = new IOException("drain failure ignored") });
        steps.Add(Write(CoapEnable(), returned));
        if (accepted) { for (int i = 0; i < 5; i++) steps.Add(Input()); steps.Add(Write(CoapGet(), returned)); steps.Add(Input(Status(60, true)[0])); }
        steps.Add(Close()); var f = new TurtleBeachTestFixture(steps); var r = await f.Provider().ReadCoapAsync(a.Path);
        Assert.Equal(accepted ? 60 : (int?)null, r.Level); Assert.Null(r.Charging); Assert.Equal(accepted ? 2 : 0, f.Clock.Delays.Count); f.Complete();
    }
    [Fact]
    public async Task CoapSilentWindowIsThirtyReadsAndDoesNotInventARecordOrCharge()
    {
        var a = Info(); var steps = new List<TurtleBeachTestStep> { Open(a) }; for (int i = 0; i < 5; i++) steps.Add(Input()); steps.Add(Write(CoapEnable()));
        for (int i = 0; i < 5; i++) steps.Add(Input()); steps.Add(Write(CoapGet())); for (int i = 0; i < 30; i++) steps.Add(Input()); steps.Add(Close());
        var f = new TurtleBeachTestFixture(steps); Assert.Equal(((int?)null, (string?)null, (bool?)null), await f.Provider().ReadCoapAsync(a.Path));
        Assert.Equal(1200, f.Clock.Milliseconds); Assert.Equal(31, f.Clock.Delays.Count); f.Complete();
    }
    [Fact]
    public async Task Experimental600FallbackIsExplicitAndOrdinaryPollRemainsHeld()
    {
        var a = Info(0x2232); var steps = new List<TurtleBeachTestStep> { Enum(a) }; SinfSilent(steps, a); CoapSuccess(steps, a, 60); steps.Add(Enum(a));
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); var r = Assert.Single(await p.PollExperimentalAsync(true));
        Assert.Equal("turtlebeach:stealth600x", r.Key); Assert.Equal(60, r.Level); Assert.False(r.ChargingKnown);
        Assert.Empty(await p.PollAsync()); f.Complete();
    }
    [Fact]
    public async Task FamilyAggregationSortsPidAndKeepsChargingWithFirstSourceThatHasLevel()
    {
        var xbox = Info(0x2285, path: "xbox"); var tx = Info(path: "tx"); var cable = Info(0x229e, path: "cable");
        var steps = new List<TurtleBeachTestStep> { Enum(cable, tx, xbox) }; SinfSilent(steps, xbox); SinfSuccess(steps, tx, 40, false); SinfSuccess(steps, cable, 80, true);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal("Turtle Beach Stealth Pro II Xbox", r.Name); Assert.Equal(40, r.Level); Assert.False(r.Charging); Assert.True(r.ChargingKnown); f.Complete();
    }
    [Theory]
    [InlineData(0, false)] [InlineData(48, false)] [InlineData(100, true)]
    public async Task PcChargingDockUsesTheStealthProIiExchangeAndIcon(int level, bool charging)
    {
        var dock = Info(0x2287, path: "dock"); var steps = new List<TurtleBeachTestStep> { Enum(Info(0x2287, path: "media", page: 0xc), dock) }; SinfSuccess(steps, dock, level, charging);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal((TurtleBeachProvider.FamilyKey, "Turtle Beach Stealth Pro II PC", (int?)level, charging, true, true), (r.Key, r.Name, r.Level, r.Charging, r.ChargingKnown, r.Online)); f.Complete();
    }
    [Fact]
    public async Task PcChargingDockWithTheHeadsetOffKeepsTheLevelOffline()
    {
        var dock = Info(0x2287, path: "dock"); var steps = new List<TurtleBeachTestStep> { Enum(dock) }; SinfSuccess(steps, dock, 45, false); steps.Add(Enum(dock)); SinfSilent(steps, dock);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); Assert.True(Assert.Single(await p.PollAsync()).Online);
        var off = Assert.Single(await p.PollAsync()); Assert.Equal((45, false), (off.Level!.Value, off.Online)); f.Complete();
    }
    // #919 review: the dock gets the exact-collection gate the 223C (#935) and 226B (#939) have. A valid SInf reply is
    // queued for the near-miss collection, so a dock that fell back to it would read 77 % and consume those steps.
    private static HidDeviceInfo DockCollection(string path, int page, int usage = 1, int iface = 3) =>
        new(Encoding.UTF8.GetBytes(path), 0x10f5, 0x2287, "SN", 0, "Turtle Beach Corp", "USB fixture", (ushort)page, (ushort)usage, iface);
    [Theory]
    [InlineData(0xffc0, 1, 3)]   // another vendor page (the older ids' second fallback)
    [InlineData(0xff13, 2, 3)]   // same page, other usage (the older ids' first fallback)
    [InlineData(0xff13, 1, 2)]   // the right usage on the wrong interface
    public async Task PcChargingDockNearMissCollectionGetsNoOpenAndNoSinf(int page, int usage, int iface)
    {
        var nearMiss = DockCollection("dock-near-miss", page, usage, iface); var unused = new List<TurtleBeachTestStep>();
        SinfSuccess(unused, nearMiss, 77, true);
        var f = new TurtleBeachTestFixture([Enum(DockCollection("dock-consumer", 0x000c), nearMiss), .. unused]);
        var p = f.Provider(); var r = Assert.Single(await p.PollAsync());
        Assert.Equal((TurtleBeachProvider.FamilyKey, (int?)null, false), (r.Key, r.Level, r.ChargingKnown));
        Assert.Contains("    no FF13:0001 control collection on interface 3 (not writing to any other collection)", p.Diagnostics);
        f.CompleteLeaving(unused);
    }
    [Fact]
    public async Task PcChargingDockIsReadOnItsControlCollectionPastNearMissesListedBeforeIt()
    {
        // Every near miss comes first: a pick that ignored the interface would open the FF13:0001 one on interface 2.
        var vendor = DockCollection("dock-vendor", 0xff13);
        var steps = new List<TurtleBeachTestStep> { Enum(DockCollection("dock-consumer", 0x000c), DockCollection("dock-if2", 0xff13, iface: 2),
            DockCollection("dock-usage2", 0xff13, usage: 2), DockCollection("dock-ffc0", 0xffc0), vendor) };
        SinfSuccess(steps, vendor, 52, false);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync());
        Assert.Equal((TurtleBeachProvider.FamilyKey, (int?)52, false, true), (r.Key, r.Level, r.Charging, r.ChargingKnown)); f.Complete();
    }
    [Fact]
    public async Task PcChargingDockWithoutARecordHasNoLevel()
    {
        var dock = Info(0x2287, path: "dock"); var steps = new List<TurtleBeachTestStep> { Enum(dock) }; SinfSilent(steps, dock);
        var f = new TurtleBeachTestFixture(steps); var r = Assert.Single(await f.Provider().PollAsync()); Assert.Null(r.Level); Assert.False(r.ChargingKnown); f.Complete();
    }
    [Fact]
    public async Task PresentSilentKeepsLevelGreyBeforeThreeHundredSecondsButRemovalDoesNotClearCache()
    {
        var a = Info(0x225e); var steps = new List<TurtleBeachTestStep> { Enum(a) }; SinfSuccess(steps, a, 78, true); steps.Add(Enum());
        steps.Add(Enum(a)); SinfSilent(steps, a); steps.Add(Enum(a)); SinfSilent(steps, a);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); Assert.True(Assert.Single(await p.PollAsync()).Online); long stored = f.Clock.Milliseconds;
        f.Clock.Milliseconds = stored + 100000; Assert.Empty(await p.PollAsync()); Assert.Single(p.SnapshotLast());
        f.Clock.Milliseconds = stored + 299000 - 1860; var grey = Assert.Single(await p.PollAsync()); Assert.Equal(78, grey.Level); Assert.False(grey.Online); Assert.True(grey.Charging);
        // #957 review: the held charging flag expires with the held level; at 300 s charging is unknown, not the old "charging".
        f.Clock.Milliseconds = stored + 300000 - 1860; var expired = Assert.Single(await p.PollAsync()); Assert.Null(expired.Level); Assert.True(expired.Online);
        Assert.Equal((false, false), (expired.Charging, expired.ChargingKnown));
        Assert.Equal(78, p.SnapshotLast()["turtlebeach:atlasair"].Level); f.Complete();
    }
    // #957 review: a 2287 dock whose headset was charging, then went silent. Within 300 s the greyed hold keeps the level
    // and its charging flag (unchanged); past it the old flag used to come back as Online, no level, Charging, which
    // "Hide disconnected devices" admitted, so the switched-off headset reappeared as charging with no new report.
    // Now the row is the dock's "no link" state (charging unknown): hidden with the setting on, shown without charging off.
    [Fact]
    public async Task PcChargingDockChargingThenSilentPastTheHoldIsHiddenNotCharging()
    {
        var dock = Info(0x2287, path: "dock"); var steps = new List<TurtleBeachTestStep> { Enum(dock) }; SinfSuccess(steps, dock, 60, true);
        steps.Add(Enum(dock)); SinfSilent(steps, dock); steps.Add(Enum(dock)); SinfSilent(steps, dock);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider();
        var live = Assert.Single(await p.PollAsync()); Assert.Equal((60, true, true), (live.Level!.Value, live.Charging, live.Online)); long stored = f.Clock.Milliseconds;
        var hide = new HaloBattery.Tray.Shell.TrayPreferences(new System.Text.Json.Nodes.JsonObject { ["hide_disconnected"] = true });
        var show = new HaloBattery.Tray.Shell.TrayPreferences(new System.Text.Json.Nodes.JsonObject());
        var placeholder = new HaloBattery.Core.Abstractions.DeviceStatus("app", "No devices found", Online: false);
        f.Clock.Milliseconds = stored + 299000 - 1860; var grey = Assert.Single(await p.PollAsync());
        Assert.Equal((TurtleBeachProvider.FamilyKey, (int?)60, false, true, true), (grey.Key, grey.Level, grey.Online, grey.Charging, grey.ChargingKnown));
        Assert.Empty(HaloBattery.Tray.Shell.TrayApplication.DrawnRows(hide, new(), [grey], placeholder: null));
        f.Clock.Milliseconds = stored + 301000 - 1860; var expired = Assert.Single(await p.PollAsync());
        Assert.Equal((TurtleBeachProvider.FamilyKey, (int?)null, true, false, false), (expired.Key, expired.Level, expired.Online, expired.Charging, expired.ChargingKnown));
        Assert.Empty(HaloBattery.Tray.Shell.TrayApplication.DrawnRows(hide, new(), [expired], placeholder: null));
        Assert.Equal([placeholder], HaloBattery.Tray.Shell.TrayApplication.DrawnRows(hide, new(), [expired], () => placeholder));
        var drawn = Assert.Single(HaloBattery.Tray.Shell.TrayApplication.DrawnRows(show, new(), [expired], () => placeholder)); Assert.Same(expired, drawn);
        var icon = show.RenderOptions(drawn, 32, false, 0.5); Assert.Equal((false, 0d), (icon.Charging, icon.AnimationPhase));
        Assert.Equal("no link (off or asleep)", new HaloBattery.Core.Localization.Localizer().DeviceState(drawn)); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancelAfterFinalInputOrCloseDoesNotPublishOrReplacePriorCachedAnswer(bool close)
    {
        var a = Info(0x225e); using var cancel = new CancellationTokenSource(); var steps = new List<TurtleBeachTestStep> { Enum(a) }; SinfSuccess(steps, a, 40, false);
        steps.Add(Enum(a)); SinfSuccess(steps, a, 90, true);
        int cancelAt = steps.Count - (close ? 1 : 2); steps[cancelAt] = steps[cancelAt] with { After = cancel.Cancel };
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); await p.PollAsync(); var before = p.SnapshotLast()["turtlebeach:atlasair"];
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token)); Assert.Equal(before, p.SnapshotLast()["turtlebeach:atlasair"]); f.Complete();
    }
    [Theory]
    [InlineData(false)] [InlineData(true)]
    public async Task CancellationDuringSinfOrCoapPauseClosesSessionBeforeAnotherRead(bool coap)
    {
        var a = Info(); using var cancel = new CancellationTokenSource(); var steps = new List<TurtleBeachTestStep> { Open(a) };
        if (coap) { for (int i = 0; i < 5; i++) steps.Add(Input()); steps.Add(Write(CoapEnable())); } else steps.Add(Write(SInf()));
        steps.Add(Close()); var f = new TurtleBeachTestFixture(steps); f.Clock.AfterDelay = cancel.Cancel; var p = f.Provider();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => coap ? p.ReadCoapAsync(a.Path, cancel.Token) : p.ReadSinfAsync(a.Path, cancel.Token));
        Assert.Empty(p.SnapshotLast()); f.Complete();
    }
    [Fact]
    public async Task CancellationAfterOpenAndCloseFailureStillRetiresHandleWithoutLateAnswer()
    {
        var a = Info(); using var cancel = new CancellationTokenSource();
        var f = new TurtleBeachTestFixture([Open(a) with { After = cancel.Cancel }, Close() with { Failure = new IOException("already gone") }]);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.Provider().ReadSinfAsync(a.Path, cancel.Token)); f.Complete();
    }
    [Fact]
    public async Task CancellationWhileStampingFreshAnswerRollsBackCacheBeforePublication()
    {
        var a = Info(0x225e); using var cancel = new CancellationTokenSource(); var steps = new List<TurtleBeachTestStep> { Enum(a) }; SinfSuccess(steps, a, 40, false);
        steps.Add(Enum(a)); SinfSuccess(steps, a, 90, true);
        var f = new TurtleBeachTestFixture(steps); var p = f.Provider(); await p.PollAsync(); var before = p.SnapshotLast()["turtlebeach:atlasair"];
        // SInf's bounded read loops use only Delay. The next time read is the
        // actual cache timestamp, so cancellation lands during its assignment.
        f.Clock.OnTimeRead = cancel.Cancel;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => p.PollAsync(cancel.Token));
        Assert.Equal(before, p.SnapshotLast()["turtlebeach:atlasair"]); f.Complete();
    }
}
