using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class LinksRetentionGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingLinksRetentionReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("LinksRetention", reverse, output);

    [Theory]
    [InlineData("hyperx_ngenuity", "test_the_haste_2_wireless_is_read")]
    [InlineData("hyperx_ngenuity", "test_the_millivolts_are_reported_in_the_diagnostic")]
    [InlineData("hyperx_ngenuity", "test_charging_and_full_both_mean_on_the_charger")]
    [InlineData("hyperx_ngenuity", "test_a_charger_error_shows_the_level_without_a_charging_state")]
    [InlineData("hyperx_ngenuity", "test_a_level_above_100_is_refused")]
    [InlineData("hyperx_ngenuity", "test_an_unrelated_input_frame_is_skipped")]
    [InlineData("hyperx_ngenuity", "test_no_reply_gives_no_device")]
    [InlineData("hyperx_ngenuity", "test_a_sleeping_mouse_keeps_its_reading_greyed")]
    [InlineData("hyperx_ngenuity", "test_the_other_pid_is_claimed_too")]
    [InlineData("jbl_hidv3", "test_reads_a_650_on_the_receiver")]
    [InlineData("jbl_hidv3", "test_cable_and_receiver_share_one_key_and_charging_wins")]
    [InlineData("jbl_hidv3", "test_no_answer_is_offline_and_keeps_last")]
    public async Task OriginalSourceScenariosExcludedByExporterStillExecute(string provider, string test)
    {
        Assert.NotEmpty(await LinksRetentionAdapters.RunSourceScenarioAsync(provider, test));
    }
}
