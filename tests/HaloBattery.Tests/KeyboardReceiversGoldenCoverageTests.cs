using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class KeyboardReceiversGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingKeyboardReceiversReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("KeyboardReceivers", reverse, output);
}
