using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class OutputInputGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingOutputInputReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("OutputInput", reverse, output);

    [Theory]
    [InlineData("attackshark_r5", "test_level_and_charging")]
    [InlineData("attackshark_r5", "test_the_other_reply_layout_is_accepted")]
    [InlineData("attackshark_r5", "test_the_second_collection_is_tried")]
    [InlineData("attackshark_r5", "test_the_root_ffff0000_collection_is_included")]
    [InlineData("attackshark_r5", "test_no_reply_shows_nothing")]
    [InlineData("attackshark_r5", "test_invalid_full_report_cannot_publish_a_live_zero")]
    [InlineData("aula", "test_the_keyboard_gives_one_icon_on_its_receiver")]
    [InlineData("aula", "test_the_keyboard_disappearing_during_a_read_is_no_reading")]
    [InlineData("aula", "test_a_silent_keyboard_shows_nothing")]
    [InlineData("coolermaster", "test_mm712_on_the_dongle")]
    [InlineData("coolermaster", "test_mm731_cable")]
    [InlineData("coolermaster", "test_dongle_and_cable_merge_one_icon")]
    [InlineData("coolermaster", "test_no_answer_is_empty")]
    [InlineData("gs3075t", "test_the_keyboard_is_read_on_the_vendor_collection")]
    [InlineData("gs3075t", "test_a_silent_first_read_does_not_stop_a_later_answer")]
    [InlineData("gs3075t", "test_no_answer_reports_nothing")]
    [InlineData("gs3075t", "test_a_silent_keyboard_gets_one_write_per_poll")]
    [InlineData("hyperx_alpha2", "test_reads_the_level_from_the_controller_collection")]
    [InlineData("hyperx_alpha2", "test_survives_a_flooded_queue")]
    [InlineData("hyperx_alpha2", "test_drain_is_capped_and_the_reply_still_arrives")]
    public async Task OriginalSourceScenariosExcludedByExporterStillExecute(string provider, string test)
    {
        Assert.NotEmpty(await OutputInputAdapters.RunSourceScenarioAsync(provider, test));
    }
}
