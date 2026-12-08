using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class LinksRetentionGoldenCoverageTests(ITestOutputHelper output)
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
    public async Task EntireMigratedCorpusIncludingLinksRetentionReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var counts = PreviousCounts.Concat(FeatureStatusAdapters.Counts).Concat(OutputInputAdapters.Counts).Concat(LinksRetentionAdapters.Counts).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
        var records = corpus.Observations.Where(observation => counts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(16726, records.Count(record => PreviousCounts.ContainsKey(record.Provider)));
        Assert.Equal(158, records.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(385, records.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(569, records.Count(record => LinksRetentionAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(17838, records.Length);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);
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
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).Concat(featureGroups).Concat(outputGroups).Concat(linksGroups).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()).Concat(FeatureStatusAdapters.Create()).Concat(OutputInputAdapters.Create()).Concat(LinksRetentionAdapters.Create()));
        var individual = records.Where(record => !groups.Contains(record)).ToArray();
        Assert.Equal(136, individual.Count(record => FeatureStatusAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(329, individual.Count(record => OutputInputAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(449, individual.Count(record => LinksRetentionAdapters.Counts.ContainsKey(record.Provider)));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(17838, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"LINKS_RETENTION_MIGRATED_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"Unique migrated observations with LinksRetention: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending later waves: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }

    [Theory]
    [InlineData("hyperx_ngenuity", "test_the_haste_2_wireless_is_read")]
    [InlineData("hyperx_ngenuity", "test_the_millivolts_are_reported_in_the_diagnostic")]
    [InlineData("hyperx_ngenuity", "test_charging_and_full_both_mean_on_the_charger")]
    [InlineData("hyperx_ngenuity", "test_a_charger_error_shows_the_level_without_a_charging_state")]
    [InlineData("hyperx_ngenuity", "test_a_level_above_100_is_refused")]
    [InlineData("hyperx_ngenuity", "test_an_unrelated_input_frame_is_skipped")]
    [InlineData("hyperx_ngenuity", "test_no_reply_gives_no_device")]
    [InlineData("hyperx_ngenuity", "test_a_sleeping_mouse_keeps_its_reading_greyed")]
    [InlineData("hyperx_ngenuity", "test_the_other_pid_is_claimed_too")]
    [InlineData("jbl_hidv3", "test_reads_a_650_on_the_receiver")]
    [InlineData("jbl_hidv3", "test_cable_and_receiver_share_one_key_and_charging_wins")]
    [InlineData("jbl_hidv3", "test_no_answer_is_offline_and_keeps_last")]
    public async Task OriginalSourceScenariosExcludedByExporterStillExecute(string provider, string test)
    {
        Assert.NotEmpty(await LinksRetentionAdapters.RunSourceScenarioAsync(provider, test));
    }
}
