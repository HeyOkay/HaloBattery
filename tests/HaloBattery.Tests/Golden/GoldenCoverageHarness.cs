using System.Text.Json;
using Xunit.Abstractions;

namespace HaloBattery.Tests.Golden;

/// <summary>One adapter family: the provider modules it ports, its per-record adapters and its grouped scenarios.</summary>
public sealed record GoldenFamily(string Name, IReadOnlyList<string> Providers, Func<IEnumerable<IGoldenScenarioAdapter>> Create,
    Func<IReadOnlyList<GoldenObservation>, Task<IReadOnlyList<GoldenObservation>>>? ReplayGroups = null);

/// <summary>What a replay covered: the family records, the grouped ones and the per-record summary.</summary>
public sealed record GoldenReplayResult(IReadOnlyList<GoldenObservation> Records, IReadOnlyList<GoldenObservation> Grouped, GoldenCoverage Coverage);

/// <summary>A migration stage: the families its coverage test added to the migrated corpus.</summary>
public sealed record GoldenStage(string Name, IReadOnlyList<GoldenFamily> Families);

/// <summary>
/// The cumulative golden coverage replay behind every *GoldenCoverageTests class. A stage's test
/// replays every family up to and including that stage, in both orders. Record counts come from
/// the index; grouped counts come from GoldenExpectations; observations listed in
/// golden-pending.json are checked to still fail. The last stage covers the whole corpus: an
/// observation outside every family must be listed as pending.
/// </summary>
public static class GoldenCoverageHarness
{
    private static GoldenFamily Family(string name, IReadOnlyDictionary<string, int> counts, Func<IEnumerable<IGoldenScenarioAdapter>> create,
        Func<IReadOnlyList<GoldenObservation>, Task<IReadOnlyList<GoldenObservation>>>? groups = null) => new(name, counts.Keys.ToArray(), create, groups);

    /// <summary>Stages in migration order; add a new stage or family at the end of its list.</summary>
    public static IReadOnlyList<GoldenStage> Stages { get; } =
    [
        new("WaveOne",
        [
            new("BaseWaveOne", ["__init__", "base"], BaseWaveOneAdapters.Create),
            new("ControllerWaveOne", ["xinput", "wgi", "beitong", "eightbitdo_ultimate2", "flydigi", "gamesir", "raikiri"], ControllerWaveOneAdapters.Create, ControllerWaveOneAdapters.ReplayGroupsAsync),
            new("OsWaveOne", ["hidlist", "bluetooth", "bluetooth_native", "phone_link"], OsWaveOneAdapters.Create, records => OsWaveOneAdapters.ReplayGroupsAsync(records)),
            new("VendorWaveOne", ["eightbitdo", "nintendo", "playstation"], VendorWaveOneAdapters.Create, VendorWaveOneAdapters.ReplayGroupsAsync),
        ]),
        new("Logitech",
        [
            new("LogitechHidpp", ["logitech"], LogitechHidppAdapters.Create, LogitechHidppAdapters.ReplayGroupsAsync),
            new("LogitechCenturion", ["logitech_centurion"], LogitechCenturionAdapters.Create, LogitechCenturionAdapters.ReplayGroupsAsync),
            new("LogitechG435", ["logitech_g435_rtk"], LogitechG435Adapters.Create, LogitechG435Adapters.ReplayGroupsAsync),
        ]),
        new("Razer",
        [
            new("RazerMain", ["razer", "blackshark", "blackshark2020", "blackshark_v3"], RazerMainAdapters.Create, RazerMainAdapters.ReplayGroupsAsync),
            new("RazerBarracuda", ["barracuda", "barracuda_x"], RazerBarracudaAdapters.Create, RazerBarracudaAdapters.ReplayGroupsAsync),
            new("RazerMtkV3XKraken", ["blackshark_mtk", "blackshark_v3x", "kraken_v4"], RazerMtkV3XKrakenAdapters.Create, RazerMtkV3XKrakenAdapters.ReplayGroupsAsync),
        ]),
        new("WLmouse", [new("WLmouse", ["wlmouse"], WLmouseAdapters.Create, WLmouseAdapters.ReplayGroupsAsync)]),
        new("FeatureStatus", [Family("FeatureStatus", FeatureStatusAdapters.Counts, FeatureStatusAdapters.Create, FeatureStatusAdapters.ReplayGroupsAsync)]),
        new("OutputInput", [Family("OutputInput", OutputInputAdapters.Counts, OutputInputAdapters.Create, OutputInputAdapters.ReplayGroupsAsync)]),
        new("LinksRetention", [Family("LinksRetention", LinksRetentionAdapters.Counts, LinksRetentionAdapters.Create, LinksRetentionAdapters.ReplayGroupsAsync)]),
        new("Corsair", [Family("Corsair", CorsairAdapters.Counts, CorsairAdapters.Create, CorsairAdapters.ReplayGroupsAsync)]),
        new("Mchose", [Family("Mchose", MchoseAdapters.Counts, MchoseAdapters.Create, MchoseAdapters.ReplayGroupsAsync)]),
        new("Asus", [Family("Asus", AsusAdapters.Counts, AsusAdapters.Create, AsusAdapters.ReplayGroupsAsync)]),
        new("SteelSeries", [Family("SteelSeries", SteelSeriesAdapters.Counts, SteelSeriesAdapters.Create, SteelSeriesAdapters.ReplayGroupsAsync)]),
        new("TurtleBeach", [Family("TurtleBeach", TurtleBeachAdapters.Counts, TurtleBeachAdapters.Create, TurtleBeachAdapters.ReplayGroupsAsync)]),
        new("Pulsar", [Family("Pulsar", PulsarAdapters.Counts, PulsarAdapters.Create, PulsarAdapters.ReplayGroupsAsync)]),
        new("CompxBatchOne", [Family("CompxBatchOne", CompxBatchOneAdapters.Counts, CompxBatchOneAdapters.Create, CompxBatchOneAdapters.ReplayGroupsAsync)]),
        new("HyperXBatchTwo", [Family("HyperXBatchTwo", HyperXBatchTwoAdapters.Counts, HyperXBatchTwoAdapters.Create, HyperXBatchTwoAdapters.ReplayGroupsAsync)]),
        new("KeyboardTransactions", [Family("KeyboardTransactions", KeyboardTransactionsAdapters.Counts, KeyboardTransactionsAdapters.Create, KeyboardTransactionsAdapters.ReplayGroupsAsync)]),
        new("KeyboardReceivers", [Family("KeyboardReceivers", KeyboardReceiversAdapters.Counts, KeyboardReceiversAdapters.Create, KeyboardReceiversAdapters.ReplayGroupsAsync)]),
        new("VendorReceiverSelectors", [Family("VendorReceiverSelectors", VendorReceiverSelectorsAdapters.Counts, VendorReceiverSelectorsAdapters.Create, VendorReceiverSelectorsAdapters.ReplayGroupsAsync)]),
        new("AudioLinkStates", [Family("AudioLinkStates", AudioLinkStatesAdapters.Counts, AudioLinkStatesAdapters.Create, AudioLinkStatesAdapters.ReplayGroupsAsync)]),
        new("AudioTransportDialects", [Family("AudioTransportDialects", AudioTransportDialectsAdapters.Counts, AudioTransportDialectsAdapters.Create, AudioTransportDialectsAdapters.ReplayGroupsAsync)]),
        new("ControllerStreams", [Family("ControllerStreams", ControllerStreamsAdapters.Counts, ControllerStreamsAdapters.Create, ControllerStreamsAdapters.ReplayGroupsAsync)]),
        new("AuroraSinowealth", [Family("AuroraSinowealth", AuroraSinowealthAdapters.Counts, AuroraSinowealthAdapters.Create, AuroraSinowealthAdapters.ReplayGroupsAsync)]),
        new("MouseActivity", [Family("MouseActivity", MouseActivityAdapters.Counts, MouseActivityAdapters.Create, MouseActivityAdapters.ReplayGroupsAsync)]),
        new("VendorMouseQueries", [Family("VendorMouseQueries", VendorMouseQueriesAdapters.Counts, VendorMouseQueriesAdapters.Create, VendorMouseQueriesAdapters.ReplayGroupsAsync)]),
        new("HeldStatefulMouse", [Family("HeldStatefulMouse", HeldStatefulMouseAdapters.Counts, HeldStatefulMouseAdapters.Create, HeldStatefulMouseAdapters.ReplayGroupsAsync)]),
        new("SingleModelReaders", [Family("SingleModelReaders", SingleModelReadersAdapters.Counts, SingleModelReadersAdapters.Create, SingleModelReadersAdapters.ReplayGroupsAsync)]),
        new("ReceiverPush", [Family("ReceiverPush", ReceiverPushAdapters.Counts, ReceiverPushAdapters.Create, ReceiverPushAdapters.ReplayGroupsAsync)]),
        new("SmallVendorReaders", [Family("SmallVendorReaders", SmallVendorReadersAdapters.Counts, SmallVendorReadersAdapters.Create, SmallVendorReadersAdapters.ReplayGroupsAsync)]),
    ];

    public static IReadOnlyList<GoldenFamily> FamiliesThrough(string stage)
    {
        int index = Stages.ToList().FindIndex(item => item.Name == stage);
        if (index < 0) throw new ArgumentException("Unknown golden stage: " + stage, nameof(stage));
        return Stages.Take(index + 1).SelectMany(item => item.Families).ToArray();
    }

    public static GoldenFamily Family(string name) => Stages.SelectMany(stage => stage.Families).Single(family => family.Name == name);

    /// <summary>Replays every family through <paramref name="stage"/>; returns the replayed records.</summary>
    public static Task<GoldenReplayResult> ReplayThroughAsync(string stage, bool reverse, ITestOutputHelper output) =>
        ReplayAsync(stage, FamiliesThrough(stage), stage == Stages[^1].Name, reverse, output);

    /// <summary>Replays only the named families, with the same checks as a stage.</summary>
    public static Task<GoldenReplayResult> ReplayFamiliesAsync(bool reverse, ITestOutputHelper output, params string[] families) =>
        ReplayAsync(string.Join("+", families), families.Select(Family).ToArray(), false, reverse, output);

    private static async Task<GoldenReplayResult> ReplayAsync(string stage, IReadOnlyList<GoldenFamily> families, bool wholeCorpus, bool reverse, ITestOutputHelper output)
    {
        // Discovery mode discovers across every family first, then still fails below.
        GoldenReplayResult result;
        using (GoldenPending.DeferDiscoveryFailure()) result = await ReplayDeferredAsync(stage, families, wholeCorpus, reverse, output);
        GoldenPending.FailIfDiscovering();
        return result;
    }

    private static async Task<GoldenReplayResult> ReplayDeferredAsync(string stage, IReadOnlyList<GoldenFamily> families, bool wholeCorpus, bool reverse, ITestOutputHelper output)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(GoldenIndex.VectorCount, corpus.Observations.Count);
        var counts = families.SelectMany(family => family.Providers).ToDictionary(provider => provider, GoldenIndex.Count, StringComparer.Ordinal);
        var records = corpus.Observations.Where(observation => counts.ContainsKey(observation.Provider)).ToArray();
        bool Owns(GoldenFamily family, GoldenObservation record) => family.Providers.Contains(record.Provider);
        foreach (var family in families)
            Assert.Equal(family.Providers.Sum(GoldenIndex.Count), records.Count(record => Owns(family, record)));
        Assert.Equal(counts.Values.Sum(), records.Length);
        Assert.Equal(records.Length, records.Select(record => record.Record.GetRawText()).Distinct(StringComparer.Ordinal).Count());
        if (reverse) Array.Reverse(records);

        var grouped = new List<GoldenObservation>();
        var groupedByFamily = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var family in families.Reverse())
        {
            if (family.ReplayGroups is null) continue;
            var groups = await family.ReplayGroups(records);
            groupedByFamily[family.Name] = groups.Count;
            Assert.True(GoldenExpectations.GroupedRecords.TryGetValue(family.Name, out int expected), "No GoldenExpectations.GroupedRecords entry for " + family.Name);
            Assert.Equal(expected, groups.Count);
            foreach (var (provider, count) in GoldenExpectations.GroupedRecordsByProvider)
                if (family.Providers.Contains(provider)) Assert.Equal(count, groups.Count(record => record.Provider == provider));
            grouped.AddRange(groups);
        }
        var groupSet = grouped.ToHashSet();
        Assert.Equal(grouped.Count, groupSet.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(families.SelectMany(family => family.Create()));
        var individual = records.Where(record => !groupSet.Contains(record)).ToArray();
        foreach (var family in families)
            Assert.Equal(family.Providers.Sum(GoldenIndex.Count) - groupedByFamily.GetValueOrDefault(family.Name), individual.Count(record => Owns(family, record)));
        foreach (var (provider, count) in GoldenExpectations.GroupedRecordsByProvider)
            if (counts.ContainsKey(provider)) Assert.Equal(GoldenIndex.Count(provider) - count, individual.Count(record => record.Provider == provider));
        if (GoldenPending.Discovering)
            foreach (var record in individual.Where(record => !GoldenPending.IsPending(record) && registry.Find(record) is null))
                GoldenPending.Discover(record, "no adapter");
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(individual);
        if (!GoldenPending.Discovering) Assert.Equal(0, coverage.Pending);
        Assert.Equal(records.Length, coverage.Replayed + coverage.Listed + coverage.Pending + grouped.Count);
        foreach (var (provider, expected) in counts) Assert.Equal(expected, records.Count(record => record.Provider == provider));

        var outside = corpus.Observations.Where(observation => !counts.ContainsKey(observation.Provider)).ToArray();
        if (wholeCorpus)
        {
            // The whole corpus: what no family ports must be listed as pending.
            if (GoldenPending.Discovering)
                foreach (var record in outside.Where(record => !GoldenPending.IsPending(record))) GoldenPending.Discover(record, "provider not ported");
            else Assert.All(outside, observation => Assert.True(GoldenPending.IsPending(observation), "Not ported and not pending: " + observation.Identity));
        }
        output.WriteLine($"{stage.ToUpperInvariant()}_MIGRATED_COVERAGE {JsonSerializer.Serialize(counts)}");
        output.WriteLine($"GROUPED_RECORDS {JsonSerializer.Serialize(groupedByFamily)}");
        output.WriteLine($"Unique migrated observations through {stage}: {coverage.Replayed + grouped.Count} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Count}; listed pending: {coverage.Listed}; outside these families: {outside.Length}; reversed: {reverse}.");
        return new(records, grouped, coverage);
    }
}
