using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class AudioLinkStatesGoldenCoverageTests(ITestOutputHelper output)
{
    [Fact]
    public Task OriginalFractalRealClockCasesStillExecuteOutsideFrozenGoldenCount() => AudioLinkStatesAdapters.ReplayUnexportedFractalSourcesAsync();

    [Theory]
    [InlineData("test_poll_does_not_wait_for_the_headset")]
    [InlineData("test_level_heard_between_polls")]
    [InlineData("test_quiet_headset_keeps_the_last_level_greyed")]
    [InlineData("test_the_collection_stays_open_between_polls")]
    [InlineData("test_newest_level_wins")]
    [InlineData("test_power_report_explains_silence")]
    [InlineData("test_receiver_unplugged_and_back")]
    [InlineData("test_open_failure_is_reported")]
    [InlineData("test_reader_stops_when_the_receiver_is_gone")]
    [InlineData("test_probe_listens_on_its_first_poll")]
    public Task OriginalJblThreadCasesStillExecuteOutsideFrozenGoldenCount(string sourceTest) => AudioLinkStatesAdapters.ReplayUnexportedJblSourceAsync(sourceTest);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingAudioLinkStatesReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("AudioLinkStates", reverse, output);
}
