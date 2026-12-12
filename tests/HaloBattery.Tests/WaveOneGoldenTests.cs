using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class WaveOneGoldenTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AllWaveOneObservationsReplayIndependentlyOfCorpusOrder(bool reverse)
    {
        // A group adapter returns original records only after independently reconstructing
        // the complete named Python scenario and comparing its deduplicated observations.
        // Module counts come from GoldenIndex; listed pending observations must still fail.
        var result = await GoldenCoverageHarness.ReplayThroughAsync("WaveOne", reverse, output);
        var modules = GoldenCoverageHarness.FamiliesThrough("WaveOne").SelectMany(family => family.Providers).ToArray();
        foreach (var module in modules)
        {
            var actual = result.Records.Count(observation => observation.Provider == module);
            Assert.Equal(GoldenIndex.Count(module), actual);
            output.WriteLine($"WAVE1 {module}: {actual} observations; {result.Records.Count(observation => observation.Provider == module && GoldenPending.IsPending(observation))} listed pending");
        }
    }
}
