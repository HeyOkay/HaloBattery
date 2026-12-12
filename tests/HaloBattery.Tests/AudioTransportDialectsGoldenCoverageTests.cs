using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class AudioTransportDialectsGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("test_unchanged_snapshot_with_no_new_interrupt_is_not_a_fresh_reading")]
    [InlineData("test_identical_battery_bytes_from_a_new_interrupt_remain_valid")]
    [InlineData("test_changed_known_snapshot_preserves_get_report_compatibility")]
    [InlineData("test_failed_prequery_snapshot_does_not_authorize_unproven_get_report")]
    [InlineData("test_prequery_interrupt_backlog_cannot_be_reused_as_the_response")]
    [InlineData("test_continuous_prequery_stream_is_bounded_and_defers_query")]
    [InlineData("test_bad_write_never_takes_a_stale_or_even_available_input")]
    [InlineData("test_read_disappearance_does_not_escape_or_keep_device_open")]
    [InlineData("test_zero_and_hundred_are_accepted_only_from_fresh_valid_reports")]
    [InlineData("test_wrong_recipient_role_status_and_garbage_are_not_levels")]
    public Task OriginalSkullcandyFreshnessCasesStillExecuteOutsideFrozenGoldenCount(string sourceTest) => AudioTransportDialectsAdapters.ReplayUnexportedSkullSourceAsync(sourceTest);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingAudioTransportDialectsReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("AudioTransportDialects", reverse, output);
}
