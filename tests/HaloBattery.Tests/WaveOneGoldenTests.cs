using System.Text.Json;
using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class WaveOneGoldenTests(ITestOutputHelper output)
{
    private static readonly IReadOnlyDictionary<string, int> ExpectedCounts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["__init__"] = 0, ["base"] = 3414, ["hidlist"] = 53,
        ["bluetooth"] = 583, ["bluetooth_native"] = 6, ["xinput"] = 395, ["wgi"] = 127,
        ["beitong"] = 24, ["eightbitdo_ultimate2"] = 67, ["flydigi"] = 39,
        ["gamesir"] = 49, ["raikiri"] = 9, ["eightbitdo"] = 59,
        ["nintendo"] = 353, ["playstation"] = 976, ["phone_link"] = 255
    };

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllWaveOneObservationsReplayIndependentlyOfCorpusOrder(bool reverse)
    {
        var corpus = GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository());
        var records = corpus.Observations.Where(observation => ExpectedCounts.ContainsKey(observation.Provider)).ToArray();
        Assert.Equal(6409, records.Length);
        if (reverse) Array.Reverse(records);
        var grouped = (await ControllerWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await VendorWaveOneAdapters.ReplayGroupsAsync(records))
            .Concat(await OsWaveOneAdapters.ReplayGroupsAsync(records)).ToArray();
        // A group adapter returns original records only after independently reconstructing
        // the complete named Python scenario and comparing its deduplicated observations.
        var groupSet = grouped.ToHashSet();
        Assert.Equal(grouped.Length, groupSet.Count);
        Assert.All(grouped, observation => Assert.Contains(observation, records));
        var registry = GoldenAdapterRegistry.WaveOne();
        var remaining = records.Where(observation => !groupSet.Contains(observation)).ToArray();
        var coverage = await new GoldenReplayRunner(registry).ReplayAsync(remaining);
        Assert.Equal(0, coverage.Pending);
        Assert.Equal(6409, coverage.Replayed + grouped.Length);
        foreach (var (module, count) in ExpectedCounts)
        {
            var actual = records.Count(observation => observation.Provider == module);
            Assert.Equal(count, actual);
            output.WriteLine($"WAVE1 {module}: {actual} replayed; 0 pending");
        }
        output.WriteLine($"WAVE1_COVERAGE {JsonSerializer.Serialize(ExpectedCounts)}");
        output.WriteLine($"Wave 1 replayed: {coverage.Replayed + grouped.Length} / {corpus.Observations.Count}; group observations: {grouped.Length}; other waves pending: {corpus.Observations.Count - records.Length}; reversed: {reverse}.");
    }
}
