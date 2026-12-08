using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class WLmouseGoldenCoverageTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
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
    public async Task EntireMigratedCorpusIncludingWLmouseReplaysInBothOrders(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        Assert.Equal(28659, corpus.Observations.Count);
        var records = corpus.Observations.Where(observation => Counts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(16726, records.Length);
        if (reverse) Array.Reverse(records);
        var grouped = (await ControllerWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await VendorWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await OsWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechHidppAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechCenturionAdapters.ReplayGroupsAsync(records))
            .Concat(await LogitechG435Adapters.ReplayGroupsAsync(records))
            .Concat(await RazerMainAdapters.ReplayGroupsAsync(records))
            .Concat(await RazerBarracudaAdapters.ReplayGroupsAsync(records))
            .Concat(await RazerMtkV3XKrakenAdapters.ReplayGroupsAsync(records))
            .Concat(await WLmouseAdapters.ReplayGroupsAsync(records)).ToArray();
        var groups = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groups.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = new GoldenAdapterRegistry(BaseWaveOneAdapters.Create()
            .Concat(ControllerWaveOneAdapters.Create()).Concat(OsWaveOneAdapters.Create())
            .Concat(VendorWaveOneAdapters.Create()).Concat(LogitechHidppAdapters.Create())
            .Concat(LogitechCenturionAdapters.Create()).Concat(LogitechG435Adapters.Create())
            .Concat(RazerMainAdapters.Create()).Concat(RazerBarracudaAdapters.Create())
            .Concat(RazerMtkV3XKrakenAdapters.Create()).Concat(WLmouseAdapters.Create()));
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(records.Where(record => !groups.Contains(record)));
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(16726, coverage.Replayed + grouped.Length);
        foreach (var (provider, expected) in Counts)
            Assert.Equal(expected, records.Count(record => record.Provider == provider));
        output.WriteLine($"WLMOUSE_MIGRATED_COVERAGE {JsonSerializer.Serialize(Counts)}");
        output.WriteLine($"Unique migrated observations with WLmouse: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; individual: {coverage.Replayed}; grouped: {grouped.Length}; pending later waves: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }
}
