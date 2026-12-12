using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class PulsarAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private sealed record Scenario(IReadOnlyList<Snapshot> Polls, IReadOnlyList<CallSnapshot> Calls);
    private static async Task<Scenario> RunSourceScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var fixture = new Fixture(); var polls = new List<Snapshot>(); var calls = new List<CallSnapshot>();
        var provider = new PulsarProvider(fixture, fixture.Clock, new NoMetadata(), monotonic: () => fixture.Mono ?? fixture.Clock.Now, awakeSeconds: () => fixture.Awake);
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle)
        {
            fixture.Steps.Clear(); fixture.Enumerations.Clear(); var statuses = await provider.PollAsync(); Assert.Equal(fixture.Opens, fixture.Closes);
            polls.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(fixture.Enumerations), oracle)); return statuses;
        }
        void Buses(params Bus[] buses) { fixture.Buses.Clear(); fixture.Buses.AddRange(buses); }
        void Aliases() => calls.Add(Call("PulsarProvider.legacy_key_aliases", new { }, provider.LegacyKeyAliases));
        // test_pulsar.py me5_session (#607/#651): fresh fake buses for each poll, time.time()
        // 1700000000 + s, time.monotonic() 1000 + s and me5_awake_seconds() 700 + awake.
        async Task<(int? Level, bool Charging)?> Me5(double seconds, byte[]? receiver = null, byte[]? cable = null, double? awake = null)
        {
            var buses = new List<Bus>();
            if (receiver is not null) buses.Add(new Bus(0x3554, 0xf5bc, [receiver]));
            if (cable is not null) buses.Add(new Bus(0x3554, 0xfb2d, [cable]));
            Buses([.. buses]); fixture.Clock.Now = 1700000000 + seconds; fixture.Mono = 1000 + seconds; fixture.Awake = 700 + (awake ?? seconds);
            var devices = await Poll(true);
            if (buses.Count == 0) { Assert.Empty(devices); return null; }
            var device = Assert.Single(devices); Assert.True(device.Online); Assert.Equal("pulsar:3554f5bc", device.Key); return (device.Level, device.Charging);
        }
        static (int?, bool)? Seen(int level, bool charging) => (level, charging);
        switch (test)
        {
            case "test_me5_charge_advances_only_after_a_tick_and_with_a_sufficient_gap":
            {
                Assert.Equal(Seen(5, false), await Me5(0, receiver: Reply(5, 0, 3390)));
                // 3540 mV maps to a target of 16: eleven points ahead of 5, ten ahead of 6.
                var plug = Reply(15, 1, 3540);
                Assert.Equal(Seen(5, true), await Me5(1, cable: plug)); Assert.Equal(Seen(5, true), await Me5(10.9, cable: plug));
                Assert.Equal(Seen(6, true), await Me5(11, cable: plug)); Assert.Equal(Seen(6, true), await Me5(21, cable: plug)); break;
            }
            case "test_me5_high_charge_uses_five_minute_ticks_until_full_is_confirmed":
            {
                Assert.Equal(Seen(84, false), await Me5(0, receiver: Reply(84, 0, 4030)));
                var plug = Reply(95, 1, 4201);
                Assert.Equal(Seen(84, true), await Me5(1, cable: plug)); Assert.Equal(Seen(85, true), await Me5(11, cable: plug)); Assert.Equal(Seen(86, true), await Me5(21, cable: plug));
                for (int seconds = 51; seconds < 321; seconds += 30) Assert.Equal(Seen(86, true), await Me5(seconds, cable: plug));
                Assert.Equal(Seen(86, true), await Me5(320.9, cable: plug)); Assert.Equal(Seen(87, true), await Me5(321, cable: plug));
                Assert.Equal(Seen(100, true), await Me5(322, cable: Reply(100, 1, 4110))); break;
            }
            case "test_me5_replug_starts_from_last_wireless_poll":
            {
                Assert.Equal(Seen(5, false), await Me5(0, receiver: Reply(5, 0, 3400)));
                var plug = Reply(15, 1, 3850);
                Assert.Equal(Seen(5, true), await Me5(1, cable: plug));
                Assert.Equal(Seen(6, true), await Me5(11, receiver: Reply(30, 0, 3720), cable: plug));
                Assert.Equal(Seen(23, false), await Me5(12, receiver: Reply(23, 0, 3660)));
                Assert.Equal(Seen(23, true), await Me5(13, receiver: Reply(30, 0, 3720), cable: plug)); break;
            }
            case "test_me5_already_charging_at_startup_uses_single_report_estimate":
                Assert.Equal(Seen(15, true), await Me5(0, cable: Reply(15, 1, 3850))); break;
            case "test_me5_stale_wireless_level_is_not_used_to_seed_a_charge":
                Assert.Equal(Seen(5, false), await Me5(0, receiver: Reply(5, 0, 3400)));
                Assert.Equal(Seen(80, true), await Me5(601, cable: Reply(80, 1, 4030))); break;
            case "test_me5_remembers_recent_level_when_receiver_is_removed_before_usb":
                Assert.Equal(Seen(15, false), await Me5(0, receiver: Reply(15, 0, 3540))); Assert.Null(await Me5(5));
                Assert.Equal(Seen(15, true), await Me5(20, cable: Reply(95, 1, 4164))); break;
            case "test_me5_sleep_does_not_advance_charge_until_ten_seconds_awake":
            {
                var plug = Reply(95, 1, 4200); await Me5(0, receiver: Reply(5, 0, 3400));
                Assert.Equal(Seen(5, true), await Me5(1, cable: plug)); Assert.Equal(Seen(5, true), await Me5(3601, cable: plug, awake: 1));
                Assert.Equal(Seen(5, true), await Me5(3610, cable: plug, awake: 10)); Assert.Equal(Seen(6, true), await Me5(3611, cable: plug, awake: 11)); break;
            }
            case "test_me5_reports_full_on_first_poll_after_sleep":
                Assert.Equal(Seen(60, false), await Me5(0, receiver: Reply(60, 0, 3960))); Assert.Equal(Seen(60, true), await Me5(1, cable: Reply(95, 1, 4200)));
                Assert.Equal(Seen(100, true), await Me5(7201, cable: Reply(100, 1, 4197), awake: 1)); break;
            case "test_me5_awake_five_minute_polls_account_for_elapsed_ticks":
            {
                var plug = Reply(75, 1, 4000);   // target 75, so the fast rise holds at 65
                Assert.Equal(Seen(5, false), await Me5(0, receiver: Reply(5, 0, 3400))); Assert.Equal(Seen(5, true), await Me5(1, cable: plug));
                Assert.Equal(Seen(35, true), await Me5(302, cable: plug)); Assert.Equal(Seen(65, true), await Me5(603, cable: plug)); Assert.Equal(Seen(65, true), await Me5(904, cable: plug)); break;
            }
            case "test_the_r1_pro_max_on_its_cable_is_read":
                Buses(new Bus(0x3554, 0xf58c, [Reply(54, 1, 4020)])); var wired = Assert.Single(await Poll(false)); Assert.Equal("pulsar:3554f58a", wired.Key); Assert.Equal(54, wired.Level); Assert.True(wired.Charging); Aliases(); break;
            case "test_the_r1_pro_max_on_its_atk_cable_id_is_read":
                Buses(new Bus(0x373b, 0x1273, [CableReply])); var atk = Assert.Single(await Poll(false)); Assert.Equal("pulsar:3554f58a", atk.Key); Assert.Equal(40, atk.Level); Assert.True(atk.Charging); Aliases(); break;
            case "test_the_cable_and_the_receiver_are_one_icon":
                var dongle = new Bus(0x3554, 0xf58a, [Reply(25, 0, 3658)]); Buses(dongle); Assert.Equal(25, Assert.Single(await Poll(false)).Level);
                foreach (var (vid, pid) in new[] { (0x373b, 0x1273), (0x3554, 0xf58c) })
                {
                    Buses(dongle, new(vid, pid, [CableReply])); var cable = Assert.Single(await Poll(false)); Assert.Equal(40, cable.Level); Assert.True(cable.Charging); Assert.True(cable.Online);
                    Buses(dongle); var kept = Assert.Single(await Poll(false)); Assert.Equal(40, kept.Level); Assert.False(kept.Charging); Assert.False(kept.Online); Assert.Equal("VXE R1 Pro / R1 Pro Max (2.4 GHz)", kept.Name); Aliases(); Assert.Empty(provider.LegacyKeyAliases);
                }
                Buses(new Bus(0x3554, 0xf58a, [Reply(39, 0, 3770)])); Assert.Equal(39, Assert.Single(await Poll(false)).Level);
                Buses(new Bus(0x3554, 0xf58a, [Reply(25, 0, 3658)]), new(0x373b, 0x1273, [CableReply])); var combined = Assert.Single(await Poll(false)); Assert.Equal(40, combined.Level); Assert.True(combined.Charging); break;
            case "test_a_mouse_that_stops_answering_keeps_its_reading_greyed":
            case "test_the_kept_reading_does_not_expire_while_the_receiver_is_present":
            case "test_an_unplugged_receiver_is_not_kept":
            case "test_the_diagnostic_says_the_reading_is_kept":
                bool charging = test == "test_a_mouse_that_stops_answering_keeps_its_reading_greyed";
                var receiver = new Bus(0x3554, 0xf58a, [Reply(64, charging ? 1 : 0, charging ? 4020 : 0)]); Buses(receiver);
                fixture.Clock.Now = 1000; var fresh = Assert.Single(await Poll(true)); Assert.Equal(64, fresh.Level); Assert.True(fresh.Online); Assert.False(fresh.WakeOnInput);
                fixture.Clock.Now = test == "test_the_kept_reading_does_not_expire_while_the_receiver_is_present" ? 4600 : test == "test_an_unplugged_receiver_is_not_kept" ? 1005 : 1060;
                if (test == "test_an_unplugged_receiver_is_not_kept") { receiver.Collections.Clear(); Assert.Empty(await Poll(true)); }
                else
                {
                    var idle = Assert.Single(await Poll(true)); Assert.Equal(64, idle.Level); Assert.False(idle.Online); Assert.True(idle.WakeOnInput);
                    // #569: a kept reading is a sleeping device; it never keeps the charging flag (#109).
                    Assert.False(idle.Charging); Assert.True(idle.Asleep);
                    if (test == "test_the_diagnostic_says_the_reading_is_kept") Assert.Contains(provider.Diagnostics, line => line.Contains("greyed", StringComparison.Ordinal));
                }
                break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new(polls, calls);
    }
}
