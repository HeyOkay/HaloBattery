using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class ControllerStreamsGoldenCoverageTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, int> PreviousCounts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["__init__"] = 0, ["base"] = 3414, ["hidlist"] = 53,
        ["bluetooth"] = 583, ["bluetooth_native"] = 6, ["xinput"] = 395, ["wgi"] = 127,
        ["beitong"] = 24, ["eightbitdo_ultimate2"] = 67, ["flydigi"] = 39,
        ["gamesir"] = 49, ["raikiri"] = 9, ["eightbitdo"] = 59,
        ["nintendo"] = 353, ["playstation"] = 976, ["phone_link"] = 255,
        ["logitech"] = 5414, ["logitech_centurion"] = 1686, ["logitech_g435_rtk"] = 60,
        ["razer"] = 744, ["blackshark"] = 39, ["blackshark2020"] = 1551,
        ["blackshark_v3"] = 261, ["barracuda"] = 42, ["barracuda_x"] = 120,
        ["blackshark_mtk"] = 50, ["blackshark_v3x"] = 160, ["kraken_v4"] = 74, ["wlmouse"] = 116
    };

    [Theory]
    [InlineData("test_steam.PollTest.test_a_live_slot_without_a_battery_waits_the_battery_window")]
    [InlineData("test_steam.PollTest.test_state_report_alone_shows_the_controller_without_a_level")]
    [InlineData("test_steam.PollTest.test_wireless_connect_alone_shows_the_controller")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_live_slots_share_one_window_instead_of_accumulating_five_seconds_each")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_busy_slot_does_not_delay_another_slots_ready_battery")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_nonblocking_setup_or_open_failure_closes_handle_and_keeps_other_reading")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_opening_other_handles_does_not_discard_already_queued_battery")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_disappearance_during_read_keeps_only_a_grey_last_known_value")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_report_budget_bounds_a_continuous_stream_and_keeps_ready_slot")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_case_only_path_changes_and_changed_serial_do_not_change_endpoint_key")]
    public Task OriginalUnexportedSteamSchedulerCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalSteamSourceAsync(sourceTest);

    [Theory]
    [InlineData("test_queries_only_status_and_identity_and_skips_noise")]
    [InlineData("test_two_controllers_have_distinct_keys")]
    [InlineData("test_usb_battery_and_charging")]
    [InlineData("test_same_controller_keeps_key_across_usb_and_bluetooth")]
    [InlineData("test_duplicate_transports_prefer_usb_in_either_order")]
    [InlineData("test_missing_board_serial_uses_distinct_interface_fallbacks")]
    [InlineData("test_swapping_usb_pads_at_same_path_does_not_reuse_identity")]
    public Task OriginalUnexportedShieldIdentityCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalShieldSourceAsync(sourceTest);

    [Theory]
    [InlineData("test_keys_and_names_come_from_the_identity")]
    [InlineData("test_charging_is_reported_per_transmitter")]
    [InlineData("test_a_switched_off_transmitter_leaves_the_tray")]
    [InlineData("test_a_dropout_shorter_than_the_grace_keeps_the_icon")]
    [InlineData("test_the_grace_drops_the_transmitter_after_three_misses")]
    [InlineData("test_the_bitmask_is_read_from_the_frame")]
    [InlineData("test_a_stale_transmitter_is_dropped")]
    [InlineData("test_an_unknown_gauge_is_reported_as_unknown_not_as_full")]
    [InlineData("test_a_gauge_change_moves_the_level")]
    [InlineData("test_the_first_status_push_settles")]
    [InlineData("test_status_state_is_visible_before_signalling_the_waiting_poll")]
    public Task OriginalUnexportedDjiCacheCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalDjiSourceAsync(sourceTest);

    [Theory]
    [InlineData("fragmented_push")]
    [InlineData("failed_open")]
    [InlineData("failed_read")]
    [InlineData("cancel_wait")]
    public Task DjiActualPassiveBulkSessionsAreScopedAndJoinBeforeReturning(string scenario) => ControllerStreamsAdapters.ReplayDjiBulkLifecycleAsync(scenario);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingControllerStreamsReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var counts = PreviousCounts.Concat(FeatureStatusAdapters.Counts).Concat(OutputInputAdapters.Counts).Concat(LinksRetentionAdapters.Counts).Concat(CorsairAdapters.Counts).Concat(MchoseAdapters.Counts).Concat(AsusAdapters.Counts).Concat(SteelSeriesAdapters.Counts).Concat(TurtleBeachAdapters.Counts).Concat(PulsarAdapters.Counts).Concat(CompxBatchOneAdapters.Counts).Concat(HyperXBatchTwoAdapters.Counts).Concat(KeyboardTransactionsAdapters.Counts).Concat(KeyboardReceiversAdapters.Counts).Concat(VendorReceiverSelectorsAdapters.Counts).Concat(AudioLinkStatesAdapters.Counts).Concat(AudioTransportDialectsAdapters.Counts).Concat(ControllerStreamsAdapters.Counts).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var records = corpus.Observations.Where(observation => counts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(16726, records.Count(record => PreviousCounts.ContainsKey(record.Provider)));
        Assert.Equal(158, records.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(385, records.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(569, records.Count(record => LinksRetentionAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(678, records.Count(record => CorsairAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(672, records.Count(record => MchoseAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(1013, records.Count(record => AsusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(930, records.Count(record => SteelSeriesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(1045, records.Count(record => TurtleBeachAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(873, records.Count(record => PulsarAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(57, records.Count(record => CompxBatchOneAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(327, records.Count(record => HyperXBatchTwoAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(481, records.Count(record => KeyboardTransactionsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(415, records.Count(record => KeyboardReceiversAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(731, records.Count(record => VendorReceiverSelectorsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(234, records.Count(record => AudioLinkStatesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(344, records.Count(record => AudioTransportDialectsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(357, records.Count(record => ControllerStreamsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(25995, records.Length);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);
        var streamGroups = await ControllerStreamsAdapters.ReplayGroupsAsync(records);
        Assert.Equal(43, streamGroups.Count);
        var dialectGroups = await AudioTransportDialectsAdapters.ReplayGroupsAsync(records);
        Assert.Equal(56, dialectGroups.Count);
        var audioGroups = await AudioLinkStatesAdapters.ReplayGroupsAsync(records);
        Assert.Equal(25, audioGroups.Count);
        var vendorReceiverSelectorsGroups = await VendorReceiverSelectorsAdapters.ReplayGroupsAsync(records);
        Assert.Equal(82, vendorReceiverSelectorsGroups.Count);
        var keyboardReceiversGroups = await KeyboardReceiversAdapters.ReplayGroupsAsync(records);
        Assert.Equal(201, keyboardReceiversGroups.Count);
        var keyboardTransactionsGroups = await KeyboardTransactionsAdapters.ReplayGroupsAsync(records);
        Assert.Equal(71, keyboardTransactionsGroups.Count);
        var hyperXBatchTwoGroups = await HyperXBatchTwoAdapters.ReplayGroupsAsync(records);
        Assert.Equal(53, hyperXBatchTwoGroups.Count);
        var compxBatchOneGroups = await CompxBatchOneAdapters.ReplayGroupsAsync(records);
        Assert.Equal(47, compxBatchOneGroups.Count);
        var pulsarGroups = await PulsarAdapters.ReplayGroupsAsync(records);
        Assert.Equal(41, pulsarGroups.Count);
        var turtleBeachGroups = await TurtleBeachAdapters.ReplayGroupsAsync(records);
        Assert.Equal(28, turtleBeachGroups.Count);
        var steelSeriesGroups = await SteelSeriesAdapters.ReplayGroupsAsync(records);
        Assert.Equal(70, steelSeriesGroups.Count);
        Assert.Equal(23, steelSeriesGroups.Count(record => record.Provider == "steelseries"));
        Assert.Equal(47, steelSeriesGroups.Count(record => record.Provider == "steelseries_elite"));
        var asusGroups = await AsusAdapters.ReplayGroupsAsync(records);
        Assert.Equal(434, asusGroups.Count);
        var mchoseGroups = await MchoseAdapters.ReplayGroupsAsync(records);
        Assert.Equal(186, mchoseGroups.Count);
        var corsairGroups = await CorsairAdapters.ReplayGroupsAsync(records);
        Assert.Equal(44, corsairGroups.Count);
        var linksGroups = await LinksRetentionAdapters.ReplayGroupsAsync(records);
        Assert.Equal(120, linksGroups.Count);
        var outputGroups = await OutputInputAdapters.ReplayGroupsAsync(records);
        Assert.Equal(56, outputGroups.Count);
        var featureGroups = await FeatureStatusAdapters.ReplayGroupsAsync(records);
        Assert.Equal(22, featureGroups.Count);
        var grouped = (await ControllerWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await VendorWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await OsWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechHidppAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechCenturionAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechG435Adapters.ReplayGroupsAsync(records))
            .Concat(await RazerMainAdapters.ReplayGroupsAsync(records))
            .Concat(await RazerBarracudaAdapters.ReplayGroupsAsync(records))
            .Concat(await RazerMtkV3XKrakenAdapters.ReplayGroupsAsync(records))
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).Concat(featureGroups).Concat(outputGroups).Concat(linksGroups).Concat(corsairGroups).Concat(mchoseGroups).Concat(asusGroups).Concat(steelSeriesGroups).Concat(turtleBeachGroups).Concat(pulsarGroups).Concat(compxBatchOneGroups).Concat(hyperXBatchTwoGroups).Concat(keyboardTransactionsGroups).Concat(keyboardReceiversGroups).Concat(vendorReceiverSelectorsGroups).Concat(audioGroups).Concat(dialectGroups).Concat(streamGroups).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()).Concat(FeatureStatusAdapters.Create()).Concat(OutputInputAdapters.Create()).Concat(LinksRetentionAdapters.Create()).Concat(CorsairAdapters.Create()).Concat(MchoseAdapters.Create()).Concat(AsusAdapters.Create()).Concat(SteelSeriesAdapters.Create()).Concat(TurtleBeachAdapters.Create()).Concat(PulsarAdapters.Create()).Concat(CompxBatchOneAdapters.Create()).Concat(HyperXBatchTwoAdapters.Create()).Concat(KeyboardTransactionsAdapters.Create()).Concat(KeyboardReceiversAdapters.Create()).Concat(VendorReceiverSelectorsAdapters.Create()).Concat(AudioLinkStatesAdapters.Create()).Concat(AudioTransportDialectsAdapters.Create()).Concat(ControllerStreamsAdapters.Create()));
        var individual = records.Where(record => !groups.Contains(record)).ToArray();
        Assert.Equal(136, individual.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(329, individual.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(449, individual.Count(record => LinksRetentionAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(634, individual.Count(record => CorsairAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(486, individual.Count(record => MchoseAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(579, individual.Count(record => AsusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(860, individual.Count(record => SteelSeriesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(693, individual.Count(record => record.Provider == "steelseries"));
        Assert.Equal(167, individual.Count(record => record.Provider == "steelseries_elite"));
        Assert.Equal(1017, individual.Count(record => TurtleBeachAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(832, individual.Count(record => PulsarAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(10, individual.Count(record => CompxBatchOneAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(274, individual.Count(record => HyperXBatchTwoAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(410, individual.Count(record => KeyboardTransactionsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(214, individual.Count(record => KeyboardReceiversAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(649, individual.Count(record => VendorReceiverSelectorsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(209, individual.Count(record => AudioLinkStatesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(288, individual.Count(record => AudioTransportDialectsAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(314, individual.Count(record => ControllerStreamsAdapters.Counts.ContainsKey(record.Provider)));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(25995, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"CONTROLLER_STREAMS_MIGRATED_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"Unique migrated observations with controller streams: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending later waves: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }

}





