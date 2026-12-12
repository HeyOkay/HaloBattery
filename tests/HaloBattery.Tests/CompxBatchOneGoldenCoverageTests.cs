using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class CompxBatchOneGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingCompxBatchOneReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("CompxBatchOne", reverse, output);
}
