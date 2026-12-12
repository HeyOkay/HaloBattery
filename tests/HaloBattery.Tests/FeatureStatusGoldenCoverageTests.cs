using HaloBattery.Tests.Golden;
using Xunit.Abstractions;

namespace HaloBattery.Tests;

public sealed class FeatureStatusGoldenCoverageTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task EntireMigratedCorpusIncludingFeatureStatusReplaysInBothOrders(bool reverse) =>
        await GoldenCoverageHarness.ReplayThroughAsync("FeatureStatus", reverse, output);

    // Most success polls were excluded when their diagnostics touched real time;
    // RedSquare's success also has a retained oracle. Replay all with independent
    // frames and clock, without inflating the 158 frozen golden records.
    [Theory]
    [InlineData("am_infinity", "test_receiver_reports_the_windows_frame")]
    [InlineData("am_infinity", "test_second_buffer_length_is_tried")]
    [InlineData("arbiter", "test_receiver")]
    [InlineData("gwolves", "test_receiver_issue_82")]
    [InlineData("gwolves", "test_hsk_pro_ace_issue_105")]
    [InlineData("machenike", "test_receiver_reading")]
    [InlineData("ninjutso_sora_v3", "test_battery_and_charging_are_read_with_two_commands")]
    [InlineData("ninjutso_sora_v3", "test_a_missing_charge_reply_leaves_the_level_valid_but_unknown")]
    [InlineData("ninjutso_sprime", "test_sora_receiver")]
    [InlineData("ninjutso_sprime", "test_sprime_cable")]
    [InlineData("redsquare", "test_the_keyboard_is_read_from_the_config_channel")]
    [InlineData("royal_kludge", "test_receiver_reading")]
    [InlineData("royal_kludge", "test_cable_is_charging")]
    public async Task OriginalPositiveSourceScenariosUseIndependentWireFixtures(string provider, string test)
    {
        var snapshots = await FeatureStatusAdapters.RunSourceScenarioAsync(provider, test);
        Assert.NotEmpty(snapshots);
        Assert.All(snapshots, snapshot => Assert.True(Assert.Single(snapshot.Statuses).Online));
    }

    [Fact]
    public async Task SoraOutOfRangeBatteryEndsExchangeBeforeCharging()
    {
        // providers/ninjutso_sora_v3.py:_query accepts the raw byte; _read rejects
        // 255 after that first reply. No retry or charging request follows.
        var snapshots = await FeatureStatusAdapters.RunSourceScenarioAsync("ninjutso_sora_v3", "source_edge_out_of_range_battery");
        Assert.False(Assert.Single(Assert.Single(snapshots).Statuses).Online);
    }
}
