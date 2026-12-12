using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class ControllerStreamsGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData("test_steam.PollTest.test_a_live_slot_without_a_battery_waits_the_battery_window")]
    [InlineData("test_steam.PollTest.test_state_report_alone_shows_the_controller_without_a_level")]
    [InlineData("test_steam.PollTest.test_wireless_connect_alone_shows_the_controller")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_live_slots_share_one_window_instead_of_accumulating_five_seconds_each")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_busy_slot_does_not_delay_another_slots_ready_battery")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_nonblocking_setup_or_open_failure_closes_handle_and_keeps_other_reading")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_opening_other_handles_does_not_discard_already_queued_battery")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_disappearance_during_read_keeps_only_a_grey_last_known_value")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_report_budget_bounds_a_continuous_stream_and_keeps_ready_slot")]
    [InlineData("test_steam_recovery.SteamRecoveryTests.test_case_only_path_changes_and_changed_serial_do_not_change_endpoint_key")]
    public Task OriginalUnexportedSteamSchedulerCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalSteamSourceAsync(sourceTest);

    [Theory]
    [InlineData("test_queries_only_status_and_identity_and_skips_noise")]
    [InlineData("test_two_controllers_have_distinct_keys")]
    [InlineData("test_usb_battery_and_charging")]
    [InlineData("test_same_controller_keeps_key_across_usb_and_bluetooth")]
    [InlineData("test_duplicate_transports_prefer_usb_in_either_order")]
    [InlineData("test_missing_board_serial_uses_distinct_interface_fallbacks")]
    [InlineData("test_swapping_usb_pads_at_same_path_does_not_reuse_identity")]
    public Task OriginalUnexportedShieldIdentityCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalShieldSourceAsync(sourceTest);

    [Theory]
    [InlineData("test_keys_and_names_come_from_the_identity")]
    [InlineData("test_charging_is_reported_per_transmitter")]
    [InlineData("test_a_switched_off_transmitter_leaves_the_tray")]
    [InlineData("test_a_dropout_shorter_than_the_grace_keeps_the_icon")]
    [InlineData("test_the_grace_drops_the_transmitter_after_three_misses")]
    [InlineData("test_the_bitmask_is_read_from_the_frame")]
    [InlineData("test_a_stale_transmitter_is_dropped")]
    [InlineData("test_an_unknown_gauge_is_reported_as_unknown_not_as_full")]
    [InlineData("test_a_gauge_change_moves_the_level")]
    [InlineData("test_the_first_status_push_settles")]
    [InlineData("test_status_state_is_visible_before_signalling_the_waiting_poll")]
    public Task OriginalUnexportedDjiCacheCasesExecuteSeparately(string sourceTest) => ControllerStreamsAdapters.ReplayAdditionalDjiSourceAsync(sourceTest);

    [Theory]
    [InlineData("fragmented_push")]
    [InlineData("failed_open")]
    [InlineData("failed_read")]
    [InlineData("cancel_wait")]
    public Task DjiActualPassiveBulkSessionsAreScopedAndJoinBeforeReturning(string scenario) => ControllerStreamsAdapters.ReplayDjiBulkLifecycleAsync(scenario);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingControllerStreamsReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("ControllerStreams", reverse, output);
}
