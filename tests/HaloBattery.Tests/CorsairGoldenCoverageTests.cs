using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class CorsairGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingCorsairReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("Corsair", reverse, output);

    [Fact]
    public async Task AllSabreFailureSourceCallsExecuteEvenWhenOnlyWriteExceptionsHaveFrozenOracles()
    {
        var snapshots = await CorsairAdapters.RunSourceScenarioAsync("test_corsair.SabreV3PollTest.test_failed_or_short_write_and_read_error_close_without_other_commands");
        Assert.Equal(6, snapshots.Count);
        Assert.Equal(2, snapshots.Count(snapshot => snapshot.HasGoldenOracle));
        Assert.All(snapshots, snapshot => Assert.Empty(snapshot.Statuses));
    }
}
