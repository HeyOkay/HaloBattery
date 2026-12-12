using System.Text.Json;
using System.Text.Json.Nodes;
using HaloBattery.Tests.Golden;

namespace HaloBattery.Tests;

public sealed class PulsarClockDependencyReplayTests
{
    private static GoldenObservation[] Records() => GoldenCorpus.Load(Path.Combine(AppContext.BaseDirectory, "golden"), ProviderContractTests.FindRepository())
        .Observations.Where(record => record.Provider == "pulsar" && record.Callable == "me5_awake_seconds").ToArray();

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllEightClockDependenciesAreConsumedByTheirOriginalProviderScenarios(bool reverse)
    {
        var records = Records();
        Assert.Equal(8, records.Length);
        Assert.Equal(8, records.Select(GoldenPending.Identity).Distinct(StringComparer.Ordinal).Count());
        Assert.Equal(6, records.Select(record => record.Test).Distinct(StringComparer.Ordinal).Count());
        Assert.All(records, record => Assert.False(GoldenPending.IsPending(record)));
        if (reverse) Array.Reverse(records);
        var replayed = await PulsarAdapters.ReplayGroupsAsync(records);
        Assert.Equal(records, replayed);
    }

    [Fact]
    public async Task ClockDependencyReplayRejectsAnAlteredGoldenClockValue()
    {
        var records = Records();
        var changed = JsonNode.Parse(records[0].Record.GetRawText())!.AsObject();
        changed["expected"]!["return"] = changed["expected"]!["return"]!.GetValue<double>() + 0.001;
        records[0] = new(JsonSerializer.SerializeToElement(changed));
        var failure = await Assert.ThrowsAnyAsync<Exception>(() => PulsarAdapters.ReplayGroupsAsync(records));
        Assert.Contains("not reproduced", failure.Message); // The fixture never echoes Expected as Actual.
    }
}
