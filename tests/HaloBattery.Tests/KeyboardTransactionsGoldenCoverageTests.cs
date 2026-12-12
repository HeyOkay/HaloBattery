using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class KeyboardTransactionsGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingKeyboardTransactionsReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("KeyboardTransactions", reverse, output);
}
