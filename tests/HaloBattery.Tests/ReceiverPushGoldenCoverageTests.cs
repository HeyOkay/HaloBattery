using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class ReceiverPushGoldenCoverageTests(ITestOutputHelper output)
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
    public async Task EntireFrozenCorpusIncludingReceiverPushReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var counts = PreviousCounts.Concat(FeatureStatusAdapters.Counts).Concat(OutputInputAdapters.Counts).Concat(LinksRetentionAdapters.Counts).Concat(CorsairAdapters.Counts).Concat(MchoseAdapters.Counts).Concat(AsusAdapters.Counts).Concat(SteelSeriesAdapters.Counts).Concat(TurtleBeachAdapters.Counts).Concat(PulsarAdapters.Counts).Concat(CompxBatchOneAdapters.Counts).Concat(HyperXBatchTwoAdapters.Counts).Concat(KeyboardTransactionsAdapters.Counts).Concat(KeyboardReceiversAdapters.Counts).Concat(VendorReceiverSelectorsAdapters.Counts).Concat(AudioLinkStatesAdapters.Counts).Concat(AudioTransportDialectsAdapters.Counts).Concat(ControllerStreamsAdapters.Counts).Concat(AuroraSinowealthAdapters.Counts).Concat(MouseActivityAdapters.Counts).Concat(VendorMouseQueriesAdapters.Counts).Concat(HeldStatefulMouseAdapters.Counts).Concat(ReceiverPushAdapters.Counts).ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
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
        Assert.Equal(685, records.Count(record => AuroraSinowealthAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(341, records.Count(record => MouseActivityAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(68, records.Count(record => VendorMouseQueriesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(1247, records.Count(record => HeldStatefulMouseAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(323, records.Count(record => ReceiverPushAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(28659, records.Length);
        Assert.Equal(0, corpus.Observations.Count - records.Length);
        Assert.Equal(115, counts.Count);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);
        var receiverPushGroups = await ReceiverPushAdapters.ReplayGroupsAsync(records);
        Assert.Equal(62, receiverPushGroups.Count);
        var heldStatefulGroups = await HeldStatefulMouseAdapters.ReplayGroupsAsync(records);
        Assert.Equal(17, heldStatefulGroups.Count);
        var vendorMouseGroups = await VendorMouseQueriesAdapters.ReplayGroupsAsync(records);
        Assert.Equal(6, vendorMouseGroups.Count);
        var mouseActivityGroups = await MouseActivityAdapters.ReplayGroupsAsync(records);
        Assert.Equal(35, mouseActivityGroups.Count);
        var auroraGroups = await AuroraSinowealthAdapters.ReplayGroupsAsync(records);
        Assert.Equal(136, auroraGroups.Count);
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
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).Concat(featureGroups).Concat(outputGroups).Concat(linksGroups).Concat(corsairGroups).Concat(mchoseGroups).Concat(asusGroups).Concat(steelSeriesGroups).Concat(turtleBeachGroups).Concat(pulsarGroups).Concat(compxBatchOneGroups).Concat(hyperXBatchTwoGroups).Concat(keyboardTransactionsGroups).Concat(keyboardReceiversGroups).Concat(vendorReceiverSelectorsGroups).Concat(audioGroups).Concat(dialectGroups).Concat(streamGroups).Concat(auroraGroups).Concat(mouseActivityGroups).Concat(vendorMouseGroups).Concat(heldStatefulGroups).Concat(receiverPushGroups).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()).Concat(FeatureStatusAdapters.Create()).Concat(OutputInputAdapters.Create()).Concat(LinksRetentionAdapters.Create()).Concat(CorsairAdapters.Create()).Concat(MchoseAdapters.Create()).Concat(AsusAdapters.Create()).Concat(SteelSeriesAdapters.Create()).Concat(TurtleBeachAdapters.Create()).Concat(PulsarAdapters.Create()).Concat(CompxBatchOneAdapters.Create()).Concat(HyperXBatchTwoAdapters.Create()).Concat(KeyboardTransactionsAdapters.Create()).Concat(KeyboardReceiversAdapters.Create()).Concat(VendorReceiverSelectorsAdapters.Create()).Concat(AudioLinkStatesAdapters.Create()).Concat(AudioTransportDialectsAdapters.Create()).Concat(ControllerStreamsAdapters.Create()).Concat(AuroraSinowealthAdapters.Create()).Concat(MouseActivityAdapters.Create()).Concat(VendorMouseQueriesAdapters.Create()).Concat(HeldStatefulMouseAdapters.Create()).Concat(ReceiverPushAdapters.Create()));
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
        Assert.Equal(549, individual.Count(record => AuroraSinowealthAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(306, individual.Count(record => MouseActivityAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(62, individual.Count(record => VendorMouseQueriesAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(1230, individual.Count(record => HeldStatefulMouseAdapters.Counts.ContainsKey(record.Provider)));
        Assert.Equal(261, individual.Count(record => ReceiverPushAdapters.Counts.ContainsKey(record.Provider)));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(28659, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"RECEIVER_PUSH_COMPLETE_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"Unique migrated observations with Stage 4B protocols: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }

}





