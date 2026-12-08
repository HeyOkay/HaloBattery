using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class FeatureStatusGoldenCoverageTests(ITestOutputHelper output)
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
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingFeatureStatusReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var counts = PreviousCounts.Concat(FeatureStatusAdapters.Counts).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var records = corpus.Observations.Where(observation => counts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(16726, records.Count(record => PreviousCounts.ContainsKey(record.Provider)));
        Assert.Equal(158, records.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(16884, records.Length);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);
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
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).Concat(featureGroups).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()).Concat(FeatureStatusAdapters.Create()));
        var individual = records.Where(record => !groups.Contains(record)).ToArray();
        Assert.Equal(136, individual.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(16884, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"FEATURE_STATUS_MIGRATED_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"Unique migrated observations with FeatureStatus: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending later waves: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }

    // Most success polls were excluded when their diagnostics touched real time;
    // RedSquare's success also has a retained oracle. Replay all with independent
    // frames and clock, without inflating the 158 frozen golden records.
    [Theory]
    [InlineData("am_infinity", "test_receiver_reports_the_windows_frame")]
    [InlineData("am_infinity", "test_second_buffer_length_is_tried")]
    [InlineData("arbiter", "test_receiver")]
    [InlineData("gwolves", "test_receiver_issue_82")]
    [InlineData("gwolves", "test_hsk_pro_ace_issue_105")]
    [InlineData("machenike", "test_receiver_reading")]
    [InlineData("ninjutso_sora_v3", "test_battery_and_charging_are_read_with_two_commands")]
    [InlineData("ninjutso_sora_v3", "test_a_missing_charge_reply_leaves_the_level_valid_but_unknown")]
    [InlineData("ninjutso_sprime", "test_sora_receiver")]
    [InlineData("ninjutso_sprime", "test_sprime_cable")]
    [InlineData("redsquare", "test_the_keyboard_is_read_from_the_config_channel")]
    [InlineData("royal_kludge", "test_receiver_reading")]
    [InlineData("royal_kludge", "test_cable_is_charging")]
    public async Task OriginalPositiveSourceScenariosUseIndependentWireFixtures(string provider, string test)
    {
        var snapshots = await FeatureStatusAdapters.RunSourceScenarioAsync(provider, test);
        Assert.NotEmpty(snapshots);
        Assert.All(snapshots, snapshot => Assert.True(Assert.Single(snapshot.Statuses).Online));
    }

    [Fact]
    public async Task SoraOutOfRangeBatteryEndsExchangeBeforeCharging()
    {
        // providers/ninjutso_sora_v3.py:_query accepts the raw byte; _read rejects
        // 255 after that first reply. No retry or charging request follows.
        var snapshots = await FeatureStatusAdapters.RunSourceScenarioAsync("ninjutso_sora_v3", "source_edge_out_of_range_battery");
        Assert.False(Assert.Single(Assert.Single(snapshots).Statuses).Online);
    }
}
