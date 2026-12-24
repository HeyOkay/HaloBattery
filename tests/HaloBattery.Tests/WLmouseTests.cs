using System.Text;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;
using HaloBattery.Tests.Golden;
using static HaloBattery.Tests.Golden.WLmouseAdapters;

namespace HaloBattery.Tests;

public sealed class WLmouseTests(Xunit.Abstractions.ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllUniqueObservationsReplayWithCompleteIndependentSourceScenarios(bool reverse)
    {
        // Record and group counts: GoldenIndex and GoldenExpectations; pending ones: golden-pending.json.
        var result = await GoldenCoverageHarness.ReplayFamiliesAsync(reverse, output, "WLmouse");
        Assert.Equal(GoldenIndex.CallableCounts("wlmouse"), result.Records.GroupBy(record => record.Callable).ToDictionary(group => group.Key, group => group.Count()));
        Assert.Equal(GoldenExpectations.GroupedTests["WLmouse"], result.Grouped.Select(record => record.Test).Distinct().Count());
    }

    [Theory]
    [InlineData("test_each_listed_pid_receives_only_the_documented_query")]
    [InlineData("test_an_unknown_pid_with_a_convincing_name_receives_no_feature_request")]
    [InlineData("test_a_known_pid_on_another_collection_receives_no_feature_request")]
    [InlineData("test_cable_feature_reply_shows_charging_without_a_heartbeat")]
    [InlineData("test_charging_cable_wins_and_unplug_returns_to_the_receiver_with_one_icon")]
    [InlineData("test_an_excluded_feature_collection_can_still_supply_a_passive_heartbeat")]
    [InlineData("test_an_unknown_pid_can_still_supply_a_passive_heartbeat_without_queries")]
    [InlineData("test_no_receiver_costs_nothing")]
    [InlineData("test_a_silent_receiver_is_walked_every_fifth_poll")]
    [InlineData("test_a_reading_keeps_the_rate_and_a_stale_one_backs_off")]
    [InlineData("test_the_backoff_ends_when_the_mouse_answers_again")]
    [InlineData("test_a_new_device_is_walked_at_once")]
    public Task CompletePythonPollScenarioRetainsItsAdditionalAssertions(string scenario) => RunSourceScenarioAsync(scenario);

    [Fact]
    public void ConstructionAndDiagnosticsHaveNoIo()
    {
        var transport = new MockHidTransport([]); var provider = new WLmouseProvider(transport);
        Assert.Equal("wlmouse", provider.Name); Assert.Empty(provider.Diagnostics); Assert.Equal(Query(), WLmouseProvider.BuildQuery()); transport.AssertComplete();
    }

    [Theory]
    [InlineData(0)]
    [InlineData(100)]
    public void ParsersAcceptBoundariesAndBothReportIdLayouts(int level)
    {
        foreach (byte header in new byte[] { 0xa1, 0xa2 })
        {
            var feature = Feature((byte)level, 7); feature[0] = header;
            Assert.Equal((level, true), WLmouseProvider.ParseFeature(feature));
            Assert.Equal((level, true), WLmouseProvider.ParseFeature([0, ..feature]));
        }
        Assert.Equal((level, false), WLmouseProvider.ParseHeartbeat(Heartbeat((byte)level)));
        Assert.Equal((level, true), WLmouseProvider.ParseHeartbeat([0, 3, 0, (byte)level, 1]));
    }

    [Fact]
    public void TruncatedGarbageAndOutOfRangeRepliesNeverBecomeReadings()
    {
        var feature = Feature(50); var heartbeat = Heartbeat(50);
        for (int length = 0; length < 8; length++) Assert.Null(WLmouseProvider.ParseFeature(feature.AsSpan(0, length)));
        for (int length = 0; length < 4; length++) Assert.Null(WLmouseProvider.ParseHeartbeat(heartbeat.AsSpan(0, length)));
        foreach (byte invalid in new byte[] { 101, 255 })
        {
            Assert.Null(WLmouseProvider.ParseFeature(Feature(invalid))); Assert.Null(WLmouseProvider.ParseHeartbeat(Heartbeat(invalid)));
        }
        Assert.Null(WLmouseProvider.ParseFeature(new byte[65])); Assert.Null(WLmouseProvider.ParseHeartbeat([2, 0, 90, 0]));
        Assert.Equal((96, true), WLmouseProvider.ParseFeature(Convert.FromHexString("00A100020200830160000000")));
        // The source tests only these marker positions, not all intervening bytes.
        Assert.Equal((48, false), WLmouseProvider.ParseFeature([0xa1, 0xee, 0xee, 2, 0, 0x83, 0, 48]));
    }

    [Theory]
    [InlineData(0xa887)]
    [InlineData(0xa868)]
    [InlineData(0xa880)]
    [InlineData(0xa881)]
    [InlineData(0xa870)]
    [InlineData(0xa871)]
    public void FeatureGateRequiresExactCollectionAndRejectsMissingUsage(int pid)
    {
        Assert.True(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, 0));
        Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, null));
        Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, null, 0));
        Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xffff, 1));
        Assert.False(WLmouseProvider.IsFeatureCollection((ushort)pid, 0xff00, 0));
        Assert.False(WLmouseProvider.IsFeatureCollection(0xa882, 0xffff, 0));
    }

    [Fact]
    public async Task TheBeastXProReceiverLayoutFrom720GetsOneQueryOnFfff0000()
    {
        // Every collection #720's 1.18.0 diagnostics list for 36A7:A870. 1.18.0 sent the
        // query to none of them (A870 was not listed) and the vendor pages it listens on
        // stayed silent, so nothing was shown. Only interface 2 ffff:0000 may be asked.
        (int Iface, ushort Page, ushort Usage)[] layout =
            [(0, 0x0001, 0x0002), (1, 0x000c, 0x0001), (1, 0x0001, 0x0080), (1, 0xffa0, 0x0001),
             (1, 0xffff, 0x0001), (1, 0x0001, 0x0006), (2, 0xffff, 0x0000)];
        var fixture = new Fixture(); var pucks = new Dictionary<(int, ushort, ushort), Puck>();
        foreach (var (iface, page, usage) in layout)
        {
            var info = Entry(0xa870, iface, page, usage, "WLMOUSE BEAST X PRO 8K RECEIVER");
            info = info with { Path = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(info.Path) + $"&{page:x4}{usage:x4}") };
            pucks[(iface, page, usage)] = fixture.Add(info, new() { Feature = Feature(64) });
        }
        var status = Assert.Single(await new WLmouseProvider(fixture, fixture.Clock).PollAsync());
        Reading([status], 64, false, true); Assert.Equal("WLmouse Beast X Pro", status.Name);
        Assert.Equal([(2, (ushort)0xffff, (ushort)0)], pucks.Where(pair => pair.Value.Sent.Count != 0).Select(pair => pair.Key));
        Assert.Equal(Query(), Assert.Single(pucks[(2, 0xffff, 0)].Sent)); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task BeastXProReceiverAndCableShareOneIcon()
    {
        // #720: A870 receiver and A871 cable (WL MOUSE HUB "BEAST X PRO"); the charging cable wins.
        var fixture = new Fixture();
        var receiver = Entry(0xa870, 2, product: "WLMOUSE BEAST X PRO 8K RECEIVER"); var cable = Entry(0xa871, 2, product: "WLMOUSE BEAST X PRO");
        var radio = fixture.Add(receiver, new() { Feature = Feature(64) });
        var usb = new Puck { Feature = Feature(66, 1) }; fixture.Pucks[Encoding.ASCII.GetString(cable.Path)] = usb;
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        var wireless = Assert.Single(await provider.PollAsync()); Reading([wireless], 64, false, true); Assert.Equal("WLmouse Beast X Pro", wireless.Name);
        fixture.Entries = [receiver, cable];
        var charging = Assert.Single(await provider.PollAsync()); Reading([charging], 66, true, true); Assert.Equal("WLmouse Beast X Pro", charging.Name);
        Assert.Single(radio.Sent); // the cable is charging: the receiver is skipped
        fixture.Entries = [receiver];
        var back = Assert.Single(await provider.PollAsync()); Reading([back], 64, false, true); Assert.Equal("WLmouse Beast X Pro", back.Name);
        Assert.Equal(2, radio.Sent.Count); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Theory]
    [InlineData(0xa881, 0xa880)]
    [InlineData(0xa861, 0xa860)]
    [InlineData(0xa871, 0xa870)]
    [InlineData(0xa879, 0xa878)]
    [InlineData(0xa884, 0xa883)]
    [InlineData(0xa869, 0xa868)]
    [InlineData(0xa886, 0xa885)]
    public async Task ValidWiredBatterySampleSkipsItsReceiverEvenAtFullCharge(int wired, int receiver)
    {
        var fixture = new Fixture();
        var radio = fixture.Add(Entry((ushort)receiver), new() { Feature = Feature(90, 1) });
        var cable = fixture.Add(Entry((ushort)wired), new() { Feature = Feature(100) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        Reading(await provider.PollAsync(), 100, false, true);
        Assert.Empty(radio.Sent);
        Assert.Single(cable.Sent);
        Assert.Equal(1, fixture.Opens);
    }

    [Fact]
    public async Task MalformedCableStillFallsBackToRadioAndAnotherModelIsNotSuppressed()
    {
        var fixture = new Fixture();
        var radio = fixture.Add(Entry(0xa880), new() { Feature = Feature(64) });
        var cable = fixture.Add(Entry(0xa881), new() { Feature = Feature(101) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        Reading(await provider.PollAsync(), 64, false, true);
        Assert.Single(radio.Sent);
        cable.Feature = Feature(65);
        var other = fixture.Add(Entry(0xa870), new() { Feature = Feature(80, 1) });
        Reading(await provider.PollAsync(), 80, true, true);
        Assert.Single(radio.Sent);
        Assert.Single(other.Sent);
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task FeatureOnlyMetadataSleepsWithoutShortOrInputReadsAndWakeRecovers()
    {
        var fixture = new Fixture(); var puck = fixture.Add(Entry(), new() { Feature = NativeFeature(80), Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        Reading(await provider.PollAsync(), 80, false, true);
        puck.Feature = new byte[65]; Reading(await provider.PollAsync(), 80, false, false);
        Assert.Equal(0, puck.InputReads); Assert.All(puck.FeatureLengths, length => Assert.Equal(65, length));
        Assert.Equal(16, puck.FeatureReads); Assert.Equal(fixture.Opens, fixture.Closes);
        puck.Feature = NativeFeature(79); Reading(await provider.PollAsync(), 79, false, true); Assert.Equal(fixture.Opens, fixture.Closes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("reply:", StringComparison.Ordinal));
    }

    [Fact]
    public async Task TwentyLongIdleWakeCyclesRetireEveryOpenedHandle()
    {
        var fixture = new Fixture(); var puck = fixture.Add(Entry(), new() { Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        for (int cycle = 0; cycle < 20; cycle++)
        {
            puck.Feature = NativeFeature((byte)(80 - cycle)); Reading(await provider.PollAsync(), 80 - cycle, false, true);
            fixture.Clock.Now += 1800; puck.Feature = new byte[65]; Assert.Empty(await provider.PollAsync());
            Assert.Equal(fixture.Opens, fixture.Closes);
        }
        Assert.Equal(0, puck.InputReads); Assert.NotEmpty(puck.FeatureLengths); Assert.All(puck.FeatureLengths, length => Assert.Equal(65, length));
        // Fake native completions and ten simulated hours are not hardware endurance.
    }

    [Fact]
    public async Task CachedZeroRemainsGreyBeforeThreeHundredSecondsAndExpiresAtBoundary()
    {
        var fixture = new Fixture(); var puck = fixture.Add(Entry(), new() { Feature = Feature(0), Caps = new(0, 0, 65) });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        Reading(await provider.PollAsync(), 0, false, true); var lastAt = fixture.Clock.Now;
        puck.Feature = null; fixture.Clock.Now = lastAt + 299;
        Reading(await provider.PollAsync(), 0, false, false);
        fixture.Clock.Now = lastAt + 300; Assert.Empty(await provider.PollAsync());
        Assert.Equal(fixture.Opens, fixture.Closes); Assert.Equal(0, puck.InputReads);
    }

    [Fact]
    public async Task OptionalCapsFallbackRunsAfterOpenAndNativeCapsTakePrecedence()
    {
        var fixture = new Fixture(); var info = Entry(); var puck = fixture.Add(info, new() { Feature = NativeFeature(80) });
        var caps = new Caps(() => { Assert.True(fixture.Opens > fixture.Closes); return new(0, 0, 65); });
        var provider = new WLmouseProvider(fixture, fixture.Clock, caps);
        Reading(await provider.PollAsync(), 80, false, true); Assert.Equal(1, caps.Calls);
        puck.Caps = new(0, 0, 65); await provider.PollAsync(); Assert.Equal(1, caps.Calls);
        Assert.Null(await provider.ReadFeatureAsync(Encoding.ASCII.GetBytes("absent"))); Assert.Equal(1, caps.Calls);
        Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task UnavailableCapsPreserveLegacyReadVariantsWithoutInventingMetadata()
    {
        var fixture = new Fixture(); var info = Entry(); var puck = fixture.Add(info, new() { Feature = NativeFeature(80), LegacyOnly64 = true });
        var provider = new WLmouseProvider(fixture, fixture.Clock, new Caps(() => throw new IOException("metadata unavailable")));
        Reading(await provider.PollAsync(), 80, false, true); Assert.Equal(new[] { 65, 64 }, puck.FeatureLengths);
        Assert.Contains(provider.Diagnostics, line => line.Contains("report lengths unavailable", StringComparison.Ordinal)); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task PassiveFallbackListensOnAtMostTwoVendorCollectionsForTwoSecondsTotal()
    {
        var fixture = new Fixture();
        var first = fixture.Add(Entry(0xa882, 0, 0xff00)); var second = fixture.Add(Entry(0xa882, 1, 0xff01));
        var ignored = fixture.Add(Entry(0xa882, 2, 0xffff)); ignored.Beats.Enqueue(Heartbeat(91));
        var provider = new WLmouseProvider(fixture, fixture.Clock); var before = fixture.Clock.Now;
        Assert.Empty(await provider.PollAsync()); Assert.InRange(fixture.Clock.Now - before, 2, 2.05);
        Assert.True(first.InputReads > 0); Assert.True(second.InputReads > 0); Assert.Equal(0, ignored.InputReads); Assert.Empty(ignored.Sent); Assert.Equal(2, fixture.Closes);
    }

    [Fact]
    public async Task ErrorPathsRemainBoundedAndCloseEverySuccessfullyOpenedHandle()
    {
        var fixture = new Fixture(); var info = Entry(); var puck = fixture.Add(info, new() { FailFeature = true, FailRead = true, FailSend = true, FailClose = true });
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Equal(30, puck.FeatureReads); Assert.Equal(1, puck.InputReads); Assert.Equal(2, fixture.Opens); Assert.Equal(2, fixture.Closes);
        Assert.Contains(provider.Diagnostics, line => line.Contains("send:", StringComparison.Ordinal)); Assert.Contains(provider.Diagnostics, line => line.Contains("close:", StringComparison.Ordinal));
        puck.FailFeature = puck.FailRead = puck.FailSend = puck.FailClose = false; puck.Feature = Feature(62);
        Reading(await provider.PollAsync(), 62, false, true); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task CancellationDuringFeatureOrPassiveReadClosesHandleAndDoesNotPoisonNextPoll(bool passive)
    {
        var fixture = new Fixture(); var info = Entry(usage: passive ? (ushort)1 : (ushort)0); var puck = fixture.Add(info);
        using var stop = new CancellationTokenSource(); fixture.Clock.OnDelay = _ => stop.Cancel();
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(stop.Token));
        Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
        fixture.Clock.OnDelay = null; puck.Feature = Feature(50); puck.Beats.Enqueue(Heartbeat(50));
        Reading(await provider.PollAsync(), 50, false, true); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task CancellationAfterFeatureCompletionCannotPublishOrCacheAReading()
    {
        var fixture = new Fixture(); var puck = fixture.Add(Entry(), new() { Feature = Feature(50), Caps = new(0, 0, 65) });
        using var stop = new CancellationTokenSource(); puck.OnFeature = () => stop.Cancel();
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.PollAsync(stop.Token)); Assert.Equal(fixture.Opens, fixture.Closes);
        puck.OnFeature = null; puck.Feature = null; Assert.Empty(await provider.PollAsync()); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    [Fact]
    public async Task EnumerationFailureAndOpenFailureDoNotInventCacheAndCanRecover()
    {
        var fixture = new Fixture { FailEnumeration = true }; var provider = new WLmouseProvider(fixture, fixture.Clock);
        Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens); Assert.Contains(provider.Diagnostics, line => line.Contains("enumerate:", StringComparison.Ordinal));
        fixture.FailEnumeration = false; var info = Entry(); fixture.Entries = [info]; Assert.Empty(await provider.PollAsync()); Assert.Equal(0, fixture.Opens);
        fixture.Pucks[Encoding.ASCII.GetString(info.Path)] = new() { Feature = Feature(38) }; Reading(await provider.PollAsync(), 38, false, true); Assert.Equal(fixture.Opens, fixture.Closes);
    }

    private sealed class Caps(Func<HidReportLengths?> read) : IWLmouseReportCaps
    {
        public int Calls;
        public HidReportLengths? GetReportLengths(byte[] path) { Calls++; return read(); }
    }
}
