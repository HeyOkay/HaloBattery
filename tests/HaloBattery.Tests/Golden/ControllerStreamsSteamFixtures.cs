using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class ControllerStreamsAdapters
{
    private sealed record Snapshot(string Callable, IReadOnlyList<WireStep> Steps, JsonElement Result, JsonElement Enumerations, bool HasGoldenOracle);
    private static Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string test) => module switch { "steam" => RunSteamSourceAsync(test), "shield" => RunShieldSourceAsync(test), "dji" => RunDjiSourceAsync(test), _ => throw new InvalidDataException(test) };
    private static async Task<Snapshot> Poll(Fixture f, IDeviceProvider provider, bool oracle = true)
    {
        f.Steps.Clear(); f.Enumerations.Clear(); f.Clock.Sleeps.Clear(); var statuses = await provider.PollAsync(); Assert.Equal(f.Opens, f.Closes);
        return new(provider.GetType().Name + ".poll", f.Steps.ToArray(), JsonSerializer.SerializeToElement(statuses.Select(VendorWaveOneAdapters.Status).ToArray()), JsonSerializer.SerializeToElement(f.Enumerations), oracle);
    }
    private static async Task<IReadOnlyList<Snapshot>> RunSteamSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("steam"); var provider = new SteamProvider(f, f.Clock, monotonicSeconds: f.Clock.Monotonic); var results = new List<Snapshot>();
        async Task PollOne(bool oracle = true) => results.Add(await Poll(f, provider, oracle));
        Puck Set(JsonElement entry, IEnumerable<object?>? frames = null, byte[]? endless = null)
        { var puck = new Puck(frames) { Endless = endless }; f.Devices[PathHex(entry)] = puck; return puck; }
        IReadOnlyDictionary<string, string> Aliases()
        {
            var aliases = provider.LegacyKeyAliases; results.Add(new("SteamProvider.legacy_key_aliases", [], JsonSerializer.SerializeToElement(aliases), JsonSerializer.SerializeToElement(Array.Empty<object>()), true)); return aliases;
        }
        if (sourceTest.StartsWith("test_steam_recovery.", StringComparison.Ordinal))
        {
            f.AdvanceFrames = true;
            var a = RecoveryEntry("puck-a"); var b = RecoveryEntry("puck-b");
            byte[] awake = SteamBattery(1, 95, 12), charged = SteamBattery(4, 100, 12), state = [0x42, 0, 0, 0];
            void Observe(params JsonElement[] entries) { f.Entries = entries; f.Devices.Clear(); Set(a, new object?[] { awake }); Set(b, new object?[] { charged }); }
            switch (test)
            {
                case "test_wired_usb_uses_only_known_vendor_collection_and_preserves_protocol":
                    var usb = RecoveryEntry("usb", 0x1302, 0);
                    f.Entries = [usb, RecoveryEntry("bt", 0x1303, -1), RecoveryEntry("old", 0x1142), RecoveryEntry("unknown", 0x9999), RecoveryEntry("other-vendor", vid: 0x1234), RecoveryEntry("control", 0x1302, 0, usage: 2), RecoveryEntry("keyboard", 0x1302, 0, 1, 6), RecoveryEntry("bt-interface", 0x1302, -1), Change(RecoveryEntry("bt-bus", 0x1302, 0), "bus_type", 2)];
                    foreach (var e in f.Entries) Set(e, new object?[] { awake }); await PollOne(false); Assert.Single(results[^1].Result.EnumerateArray()); Assert.Equal(1, f.Devices.Values.Count(p => p.Reads > 0)); Aliases(); break;
                case "test_same_model_same_slot_and_duplicate_serials_remain_independent_and_stable":
                    Observe(a, b); await PollOne(false); Observe(b, a); await PollOne(false); Observe(a); await PollOne(false); Aliases(); Assert.Single(provider.SnapshotState().Last); break;
                case "test_singleton_legacy_alias_is_cached_copied_and_retires_after_ambiguity":
                    Observe(a); await PollOne(false); var copy = Aliases(); if (copy is IDictionary<string, string> mutable) mutable.Clear(); else new Dictionary<string, string>(copy).Clear(); Assert.Single(Aliases());
                    Observe(a, b); await PollOne(false); Assert.Empty(Aliases()); Observe(a); await PollOne(false); Assert.Empty(Aliases()); break;
                case "test_slot_capacity_bounds_cache_to_selected_endpoints":
                    var entries = Enumerable.Range(0, 17).Select(n => RecoveryEntry("puck-" + n)).ToArray(); f.Entries = entries.Reverse().ToArray(); foreach (var e in entries) Set(e, new object?[] { awake });
                    var seed = entries.ToDictionary(e => "steam:1304:2:path-" + SteamProvider.Endpoint(Bytes(e.GetProperty("path"))), _ => (Level: 95, Charging: false)); var snapshot = provider.SnapshotState(); provider.RestoreState(new(seed, snapshot.Aliases, snapshot.Ambiguous)); await PollOne(false);
                    Assert.Equal(16, provider.SnapshotState().Last.Count); Assert.Equal(16, f.Devices.Values.Count(p => p.Reads > 0)); Assert.Empty(Aliases()); break;
                case "test_live_slots_share_one_window_instead_of_accumulating_five_seconds_each":
                    f.Entries = new[] { 2, 3, 4, 5 }.Select(i => RecoveryEntry("puck", iface: i)).ToArray(); foreach (var e in f.Entries) Set(e, new object?[] { state }); double start = f.Clock.Now; await PollOne(false); Assert.Equal(4, results[^1].Result.GetArrayLength()); Assert.InRange(f.Clock.Now - start, 4.9, 5.02); break;
                case "test_busy_slot_does_not_delay_another_slots_ready_battery":
                case "test_report_budget_bounds_a_continuous_stream_and_keeps_ready_slot":
                    a = RecoveryEntry(test.Contains("report_budget", StringComparison.Ordinal) ? "busy" : "a"); b = RecoveryEntry(test.Contains("report_budget", StringComparison.Ordinal) ? "ready" : "b"); f.Entries = [a, b]; var busy = Set(a, endless: state); var ready = Set(b, new object?[] { charged });
                    double begun = f.Clock.Now; if (test.Contains("report_budget", StringComparison.Ordinal)) provider = new(f, f.Clock, monotonicSeconds: f.Clock.Monotonic, maxReports: 3); await PollOne(false); Assert.Equal(1, ready.Reads); Assert.True(ready.FirstReadAt is double at && at - begun < .01); Assert.True(f.Clock.Now - begun <= 5.02); if (test.Contains("report_budget", StringComparison.Ordinal)) Assert.Equal(3, busy.Reads); break;
                case "test_nonblocking_setup_or_open_failure_closes_handle_and_keeps_other_reading":
                    foreach (bool open in new[] { false, true }) { a = RecoveryEntry("failed"); b = RecoveryEntry("healthy"); f.Entries = [a, b]; f.Devices.Clear(); var failed = Set(a, new object?[] { awake }); failed.OpenError = open; failed.NonblockingError = !open; Set(b, new object?[] { charged }); await PollOne(false); Assert.Equal(0, failed.Reads); }
                    break;
                case "test_opening_other_handles_does_not_discard_already_queued_battery":
                    a = RecoveryEntry("a"); b = RecoveryEntry("b"); f.Entries = [a, b]; Set(a, new object?[] { awake }).OpenDelay = .3; Set(b, new object?[] { charged }).OpenDelay = .3; await PollOne(false); Assert.Equal(2, results[^1].Result.GetArrayLength()); break;
                case "test_disappearance_during_read_keeps_only_a_grey_last_known_value":
                    a = RecoveryEntry("puck"); f.Entries = [a]; Set(a, new object?[] { awake }); await PollOne(false); Set(a, new object?[] { state, new IOException("unplugged during read") }); await PollOne(false); var grey = results[^1].Result[0].GetProperty("fields"); Assert.Equal(95, grey.GetProperty("level").GetInt32()); Assert.False(grey.GetProperty("online").GetBoolean()); break;
                case "test_case_only_path_changes_and_changed_serial_do_not_change_endpoint_key":
                    a = RecoveryEntry("puck"); f.Entries = [a]; Set(a, new object?[] { awake }); await PollOne(false); b = Change(Change(a, "path", EncodedBytes(Bytes(a.GetProperty("path")).Select(x => x is >= 97 and <= 122 ? (byte)(x - 32) : x).ToArray())), "serial_number", null); f.Entries = [b]; Set(b, new object?[] { charged }); await PollOne(false); Assert.Equal(results[0].Result[0].GetProperty("fields").GetProperty("key").GetString(), results[1].Result[0].GetProperty("fields").GetProperty("key").GetString()); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return results;
        }
        var entry = ClassicEntry(); f.Entries = [entry]; Puck puck;
        switch (test)
        {
            case "test_battery_gives_an_icon_and_writes_nothing": Set(entry, new object?[] { SteamBattery(1, 75) }); await PollOne(); break;
            case "test_the_battery_is_waited_for_past_the_short_window": f.AdvanceFrames = true; Set(entry, Enumerable.Repeat<object?>(SteamState(), 400).Append(SteamBattery(2, 80))); await PollOne(); break;
            case "test_a_live_slot_without_a_battery_waits_the_battery_window": f.AdvanceFrames = true; Set(entry, Enumerable.Repeat<object?>(SteamState(), 4)); await PollOne(false); break;
            case "test_state_report_alone_shows_the_controller_without_a_level": Set(entry, new object?[] { SteamState(), SteamState() }); await PollOne(false); break;
            case "test_wireless_connect_alone_shows_the_controller": Set(entry, new object?[] { SteamWireless(2) }); await PollOne(false); break;
            case "test_a_quiet_slot_does_not_wait_the_battery_window": f.AdvanceFrames = true; Set(entry); await PollOne(); break;
            case "test_a_disconnect_ends_the_read_before_the_battery_window": f.AdvanceFrames = true; Set(entry, new object?[] { SteamWireless(2), SteamWireless(1) }); await PollOne(); break;
            case "test_charging_and_charging_done": var second = ClassicEntry(iface: 3); f.Entries = [entry, second]; Set(entry, new object?[] { SteamBattery(2, 40) }); Set(second, new object?[] { SteamBattery(4, 100) }); await PollOne(); break;
            case "test_the_confirming_frames_from_58": f.AdvanceFrames = true; Set(entry, Enumerable.Repeat<object?>(SteamState(), 200).Append(SteamBattery(1, 95))); await PollOne(); f.AdvanceFrames = false; Set(entry, new object?[] { SteamBattery(4, 100) }); await PollOne(); break;
            case "test_disconnect_removes_the_icon_and_clears_the_value": puck = Set(entry, new object?[] { SteamBattery(1, 80) }); await PollOne(); puck.Frames = new(new object?[] { SteamWireless(1) }); await PollOne(false); await PollOne(); break;
            case "test_silent_slot_keeps_the_last_value_greyed_without_a_timer": Set(entry, new object?[] { SteamBattery(1, 80) }); await PollOne(); await PollOne(); f.Clock.Now += 6 * 3600; await PollOne(); break;
            case "test_a_puck_that_leaves_clears_the_kept_value": Set(entry, new object?[] { SteamBattery(1, 80) }); await PollOne(); f.Entries = []; await PollOne(); f.Entries = [entry]; Set(entry); await PollOne(); break;
            case "test_refused_level_shows_the_controller_without_a_level": Set(entry, new object?[] { SteamBattery(1, 150) }); await PollOne(); break;
            case "test_a_vendor_collection_with_another_usage_still_listens": f.Entries = [ClassicEntry(usage: 2)]; Set(entry, new object?[] { SteamBattery(1, 66) }); await PollOne(); break;
            case "test_the_gamepad_face_is_the_last_resort": f.Entries = [ClassicEntry(page: 1, usage: 5)]; Set(entry, new object?[] { SteamBattery(1, 42) }); await PollOne(); break;
            case "test_a_puck_without_a_usable_collection_lists_what_it_has": f.Entries = [ClassicEntry(iface: 3, page: 1, usage: 2), ClassicEntry(iface: 3, page: 1, usage: 6)]; await PollOne(); break;
            case "test_only_the_slot_collections_are_opened": f.Entries = [ClassicEntry(0x1142), ClassicEntry(iface: 1), ClassicEntry(iface: 6), ClassicEntry(iface: 3, page: 1, usage: 2), ClassicEntry(iface: 3, page: 1, usage: 6), ClassicEntry(iface: 6, usage: 2)]; await PollOne(); break;
            case "test_two_controllers_are_two_icons": var nereid = ClassicEntry(0x1305, 4); f.Entries = [entry, nereid]; Set(entry, new object?[] { SteamBattery(1, 80) }); Set(nereid, new object?[] { SteamState(), SteamBattery(2, 30) }); await PollOne(); break;
            case "test_diagnostics_count_the_reports": Set(entry, new object?[] { SteamState(), SteamState(), SteamBattery(1, 60) }); await PollOne(); break;
            case "test_unopenable_slot_is_tolerated": f.Entries = [entry, ClassicEntry(iface: 3)]; Set(entry, new object?[] { SteamBattery(1, 50) }); await PollOne(); break;
            case "test_no_hid_module_is_no_crash": provider = new(f, f.Clock, transportAvailable: false); await PollOne(); break;
            case "test_the_read_stops_at_the_battery_report": f.AdvanceFrames = true; puck = Set(entry, Enumerable.Repeat<object?>(SteamState(), 3).Append(SteamBattery(1, 64)), SteamState()); await PollOne(); Assert.Equal(4, puck.Reads); break;
            default: throw new InvalidDataException(sourceTest);
        }
        if (test is "test_a_live_slot_without_a_battery_waits_the_battery_window" or "test_state_report_alone_shows_the_controller_without_a_level" or "test_wireless_connect_alone_shows_the_controller")
        {
            Assert.Equal(1, results[^1].Result.GetArrayLength()); var pending = results[^1].Result[0].GetProperty("fields"); Assert.Equal(JsonValueKind.Null, pending.GetProperty("level").ValueKind); Assert.True(pending.GetProperty("online").GetBoolean()); Assert.Equal("state.pending", pending.GetProperty("ui_message").GetString()); Assert.InRange(f.Clock.Now - 1000, 4.9, 5.02);
        }
        return results;
    }
    public static async Task ReplayAdditionalSteamSourceAsync(string test)
    { var snapshots = await RunSteamSourceAsync(test); Assert.NotEmpty(snapshots); }
}
