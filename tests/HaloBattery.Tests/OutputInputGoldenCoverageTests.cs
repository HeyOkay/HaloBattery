using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class OutputInputGoldenCoverageTests(ITestOutputHelper output)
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
    public async Task EntireMigratedCorpusIncludingOutputInputReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var counts = PreviousCounts.Concat(FeatureStatusAdapters.Counts).Concat(OutputInputAdapters.Counts).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var records = corpus.Observations.Where(observation => counts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(16726, records.Count(record => PreviousCounts.ContainsKey(record.Provider)));
        Assert.Equal(158, records.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(385, records.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(17269, records.Length);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);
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
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).Concat(featureGroups).Concat(outputGroups).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()).Concat(FeatureStatusAdapters.Create()).Concat(OutputInputAdapters.Create()));
        var individual = records.Where(record => !groups.Contains(record)).ToArray();
        Assert.Equal(136, individual.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(329, individual.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(17269, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"OUTPUT_INPUT_MIGRATED_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"Unique migrated observations with OutputInput: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending later waves: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }

    [Theory]
    [InlineData("attackshark_r5", "test_level_and_charging")]
    [InlineData("attackshark_r5", "test_the_other_reply_layout_is_accepted")]
    [InlineData("attackshark_r5", "test_the_second_collection_is_tried")]
    [InlineData("attackshark_r5", "test_the_root_ffff0000_collection_is_included")]
    [InlineData("attackshark_r5", "test_no_reply_shows_nothing")]
    [InlineData("attackshark_r5", "test_invalid_full_report_cannot_publish_a_live_zero")]
    [InlineData("aula", "test_the_keyboard_gives_one_icon_on_its_receiver")]
    [InlineData("aula", "test_the_keyboard_disappearing_during_a_read_is_no_reading")]
    [InlineData("aula", "test_a_silent_keyboard_shows_nothing")]
    [InlineData("coolermaster", "test_mm712_on_the_dongle")]
    [InlineData("coolermaster", "test_mm731_cable")]
    [InlineData("coolermaster", "test_dongle_and_cable_merge_one_icon")]
    [InlineData("coolermaster", "test_no_answer_is_empty")]
    [InlineData("gs3075t", "test_the_keyboard_is_read_on_the_vendor_collection")]
    [InlineData("gs3075t", "test_a_silent_first_read_does_not_stop_a_later_answer")]
    [InlineData("gs3075t", "test_no_answer_reports_nothing")]
    [InlineData("gs3075t", "test_a_silent_keyboard_gets_one_write_per_poll")]
    [InlineData("hyperx_alpha2", "test_reads_the_level_from_the_controller_collection")]
    [InlineData("hyperx_alpha2", "test_survives_a_flooded_queue")]
    [InlineData("hyperx_alpha2", "test_drain_is_capped_and_the_reply_still_arrives")]
    public async Task OriginalSourceScenariosExcludedByExporterStillExecute(string provider, string test)
    {
        Assert.NotEmpty(await OutputInputAdapters.RunSourceScenarioAsync(provider, test));
    }
}
