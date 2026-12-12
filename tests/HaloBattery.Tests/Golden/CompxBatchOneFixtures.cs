using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class CompxBatchOneAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var fixture = new Fixture(module == "areson"); var snapshots = new List<Snapshot>();
        if (module == "areson")
        {
            Assert.Equal("test_wrong_collections_not_opened", test); fixture.Entries = AresonEntries();
            var provider = new AresonProvider(fixture, fixture.Clock, fixture); Assert.Empty(await provider.PollAsync()); Assert.Empty(fixture.Steps);
            snapshots.Add(new([], [], fixture.EnumerationContext(), true)); return snapshots;
        }
        var r11 = new AttackSharkR11Provider(fixture, fixture.Clock, fixture);
        async Task<IReadOnlyList<DeviceStatus>> Poll(byte[][] replies, double at = 1000, bool oracle = true, Dictionary<string, object?>[]? entries = null, bool failOpen = false)
        {
            fixture.Clock.Now = at; fixture.Entries = entries ?? R11Entries(); fixture.Replies = new(replies); fixture.Asked = false; fixture.FailOpen = failOpen; fixture.Steps.Clear();
            var result = await r11.PollAsync(); Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), result.ToArray(), fixture.EnumerationContext(), oracle)); return result;
        }
        async Task StartHold()
        { Assert.Equal(100, Assert.Single(await Poll([Frame(100, false)])).Level); var held = Assert.Single(await Poll([Frame(95, true)])); Assert.Equal(100, held.Level); Assert.True(held.Charging); }
        switch (test)
        {
            case "test_no_dongle_no_icon": Assert.Empty(await Poll([], entries: [])); break;
            case "test_another_compx_pid_is_not_claimed": Assert.Empty(await Poll([Frame(85, true)], entries: R11Entries(0xfb09))); Assert.Empty(fixture.Steps); break;
            case "test_no_ff02_collection_is_reported_not_guessed": Assert.Empty(await Poll([Frame(85, true)], entries: R11Entries().Where(e => (int)e["usage_page"]! != 0xff02).ToArray())); Assert.Empty(fixture.Steps); break;
            case "test_a_dongle_that_cannot_be_opened_does_not_crash": Assert.Empty(await Poll([], failOpen: true)); break;
            case "test_a_silent_dongle_with_no_history_shows_nothing": Assert.Empty(await Poll([])); break;
            case "test_a_fresh_reply_after_a_long_gap_starts_a_new_session":
                await StartHold(); var fresh = Assert.Single(await Poll([Frame(20, true)], 1331)); Assert.Equal(20, fresh.Level); break;
            case "test_a_fresh_reply_beyond_the_tolerance_uses_its_own_level":
                await StartHold(); var beyond = Assert.Single(await Poll([Frame(20, true)], 1330.001)); Assert.Equal(20, beyond.Level); break;
            case "test_expired_no_reply_drops_the_held_charging_level":
                await StartHold(); Assert.Empty(await Poll([], 1301)); Assert.Equal(20, Assert.Single(await Poll([Frame(20, true)], 1301)).Level); break;
            case "test_silence_expiry_does_not_borrow_the_fresh_reply_tolerance":
                await StartHold(); Assert.Empty(await Poll([], 1300.001)); Assert.Equal(20, Assert.Single(await Poll([Frame(20, true)], 1310)).Level); break;
            case "test_the_greyed_level_expires":
                Assert.Equal(85, Assert.Single(await Poll([Frame(85, true)])).Level); Assert.Empty(await Poll([], 1301)); break;
            case "test_a_silent_poll_at_exactly_asleep_keep_keeps_the_greyed_level":
                await Poll([Frame(85, true)]); var idle = Assert.Single(await Poll([], 1300)); Assert.Equal(85, idle.Level); Assert.False(idle.Online); Assert.True(idle.WakeOnInput); break;
            case "test_the_hold_survives_the_normal_quiet_poll_gap":
                await StartHold(); Assert.Equal(100, Assert.Single(await Poll([Frame(95, true)], 1300)).Level); break;
            case "test_quiet_poll_completion_delays_preserve_the_charging_hold":
                foreach (double gap in new[] { 300.001, 300.1, 301.0, 310.0, 330.0 })
                { r11 = new(fixture, fixture.Clock, fixture); await StartHold(); Assert.Equal(100, Assert.Single(await Poll([Frame(95, true)], 1000 + gap)).Level); }
                break;
            case "test_receiver_loss_drops_the_held_charging_level":
                // The source uses real time for successful reads, so its first,
                // second and fourth poll are rejected by Recorder.profile. The
                // empty-topology call returns before time.time and is retained.
                await Poll([Frame(100, false)], oracle: false); Assert.Equal(100, Assert.Single(await Poll([Frame(95, true)], oracle: false)).Level);
                Assert.Empty(await Poll([], entries: [])); Assert.Equal(20, Assert.Single(await Poll([Frame(20, true)], oracle: false)).Level); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return snapshots;
    }
}
