using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardReceiversAdapters
{
    private static async Task<Scenario> RunAtkScenarioAsync(string sourceTest)
    {
        if (sourceTest.StartsWith("test_atk_rate_integration.", StringComparison.Ordinal)) return await RunAtkRateScenarioAsync(sourceTest);
        bool pending = sourceTest.StartsWith("test_pending_pr407.", StringComparison.Ordinal); string test = sourceTest.Split('.').Last();
        var f = new Fixture("atk_keyboard") { MockWire = pending }; f.Clock.Now = 0; f.Clock.Tick = true;
        var activity = new Activity(); var snapshots = new List<Snapshot>();
        AtkKeyboardProvider NewProvider() => new(f, f.Clock, activity, f.Clock.Monotonic, observationHooks: new(f.Found));
        var provider = NewProvider();
        Dictionary<string, object?> Default() => pending ? AtkEntry(path: "keyboard", pending: true) : AtkEntry();
        Dictionary<string, object?> Wired() => AtkEntry(0x5055, "ATK V75X", path: pending ? "cable" : "v75x-cable", pending: pending);
        f.Entries = [Default()];
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle = false)
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); Assert.Equal(f.Opens - f.FailedOpens, f.Closes);
            snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), oracle)); return result;
        }
        // Python logging calls real time when a query succeeds or pause state
        // changes. Frozen exporter rejects those OUTER calls. Execute them all;
        // Found hooks still capture actual helper returns before logging.
        if (pending)
        {
            switch (test)
            {
                case "test_vgn_synthetic_fixture_uses_existing_battery_command_and_activity_gate": var vgn = Assert.Single(await Poll()); Assert.Equal(("VGN N75 PRO", 59, false, true), (vgn.Name, vgn.Level, vgn.Charging, vgn.Online)); Assert.Equal(1, f.Writes); break;
                case "test_unknown_brand_or_vgn_on_cable_id_is_never_opened":
                    foreach (var e in new[] { AtkEntry(0x5055, path: "keyboard", pending: true), AtkEntry(product: "Unrelated keyboard", path: "keyboard", pending: true), AtkEntry(vid: 0x1234, path: "keyboard", pending: true), AtkEntry(product: 123, path: "keyboard", pending: true), AtkEntry(page: 1, usage: 6, path: "keyboard", pending: true) }) { f.Entries = [e]; await Poll(true); } break;
                case "test_idle_vgn_does_not_send_request": activity.IsActive = false; await Poll(); break;
                case "test_vgn_wireless_then_atk_cable_resets_name_and_level": Assert.Equal("VGN N75 PRO", Assert.Single(await Poll()).Name); f.Entries = [Wired()]; f.Level = 80; f.Charge = 1; var cable = Assert.Single(await Poll()); Assert.Equal(("ATK V75X", 80, true), (cable.Name, cable.Level, cable.Charging)); break;
                case "test_failed_atk_cable_never_relabels_vgn_cached_level": await Poll(); f.Entries = [Wired()]; f.Silent = true; var failed = Assert.Single(await Poll()); Assert.Equal("ATK V75X", failed.Name); Assert.False(failed.Online); Assert.Null(failed.Level); break;
                case "test_brand_change_on_same_path_clears_cache_and_refresh_throttle": await Poll(); f.Entries = [AtkEntry(product: AtkProduct, path: "keyboard", pending: true)]; f.Silent = true; await Poll(); break;
                case "test_same_atk_keyboard_retains_level_across_failed_cable_switch": f.Entries = [AtkEntry(product: AtkProduct, path: "keyboard", pending: true)]; await Poll(); f.Entries = [Wired()]; f.Silent = true; var retained = Assert.Single(await Poll()); Assert.Equal(("ATK V75X", 59, false), (retained.Name, retained.Level, retained.Online)); break;
                case "test_activity_paths_are_limited_to_selected_brand": f.Entries = [Default(), AtkEntry(page: 1, usage: 6, path: "vgn-keys", pending: true), AtkEntry(product: AtkProduct, page: 1, usage: 6, path: "atk-keys", pending: true)]; await Poll(); Assert.Equal("vgn-keys"u8.ToArray(), Assert.Single(activity.Paths)); break;
                case "test_brand_keys_are_distinct_and_failed_switches_cannot_reuse_cached_level":
                    foreach (var brands in new[] { (VgnProduct, AtkProduct), (AtkProduct, VgnProduct) }) { provider = NewProvider(); f.Entries = [AtkEntry(product: brands.Item1, path: "keyboard", pending: true)]; f.Silent = false; await Poll(); f.Entries = [AtkEntry(product: brands.Item2, path: "keyboard", pending: true)]; f.Silent = true; await Poll(); } break;
                case "test_atk_receiver_and_cable_keep_existing_key_and_single_selection": var receiver = AtkEntry(product: AtkProduct, path: "receiver", pending: true); f.Entries = [receiver]; await Poll(); f.Entries = [Default(), receiver, Wired()]; f.Silent = true; await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return new(snapshots, f.Helpers.ToArray());
        }
        switch (test)
        {
            case "test_poll_reports_keyboard_and_sends_only_one_battery_query": var reading = Assert.Single(await Poll()); Assert.Equal(("ATK V75X", 59, false, true), (reading.Name, reading.Level, reading.Charging, reading.Online)); Assert.Equal(1, f.Writes); break;
            case "test_cable_changes_update_the_existing_keyboard_status": f.Level = 60; f.Charge = 1; await Poll(); f.Level = 62; f.Charge = 0; f.Clock.Now += 300; await Poll(); break;
            case "test_other_collections_and_shared_vid_pid_keyboards_are_not_opened": f.Entries = [AtkEntry(page: 1, usage: 6, path: "typing"), AtkEntry(page: 0xffef, usage: 0, path: "other-vendor"), AtkEntry(product: "Rainy 75", path: "other-keyboard"), AtkEntry(pid: 0x5055, path: "wired"), AtkEntry()]; await Poll(); break;
            case "test_no_matching_receiver_produces_no_icon": foreach (var rows in new[] { Array.Empty<Dictionary<string, object?>>(), new[] { AtkEntry(product: "Rainy 75") }, new[] { AtkEntry(nullProduct: true) } }) { f.Entries = rows; await Poll(true); } break;
            case "test_stale_or_unrelated_reports_before_reply_are_skipped": f.Noise = [AtkReply(), [1, 0, 0, 0], []]; await Poll(); break;
            case "test_each_poll_uses_a_fresh_request_id_and_wraps_to_nonzero":
            case "test_each_due_poll_uses_a_fresh_request_id_and_wraps_to_nonzero":
                // Source seedFFFF and default0 are equivalent before modFFFF+1.
                await Poll(); f.Clock.Now += 300; await Poll(); break;
            case "test_silent_receiver_shows_unknown_offline_instead_of_zero": f.Silent = true; var silent = Assert.Single(await Poll()); Assert.Null(silent.Level); Assert.False(silent.Online); Assert.False(silent.PollingPaused); break;
            case "test_recovery_after_sleep_reads_a_fresh_level": f.Silent = true; await Poll(); f.Silent = false; f.Level = 58; f.Clock.Now += 30; await Poll(); break;
            case "test_typing_reuses_a_fresh_reading_for_refresh_period": Assert.Equal(59, Assert.Single(await Poll()).Level); f.Level = 58; for (int i = 0; i < 5; i++) { f.Clock.Now += 50; Assert.Equal(59, Assert.Single(await Poll(true)).Level); } f.Clock.Now += 50; Assert.Equal(58, Assert.Single(await Poll()).Level); Assert.Equal(2, f.Writes); break;
            case "test_failed_query_is_not_repeated_before_retry_gap": f.Silent = true; await Poll(); f.Silent = false; f.Clock.Now += 15; await Poll(true); f.Clock.Now += 30; await Poll(); break;
            case "test_malformed_battery_does_not_become_a_displayed_percentage": f.Level = 255; Assert.Null(Assert.Single(await Poll()).Level); break;
            case "test_io_failures_close_handle_and_produce_unknown": foreach (string error in new[] { "open", "write", "read" }) { f.Error = error; f.Clock.Now += 30; await Poll(error != "open"); } break;
            case "test_idle_poll_never_opens_receiver_and_retains_cached_level": await Poll(); activity.IsActive = false; for (int i = 0; i < 10; i++) await Poll(i != 0); break;
            case "test_startup_waits_for_typing_without_sending_a_query": activity.IsActive = false; Assert.True(Assert.Single(await Poll()).PollingPaused); Assert.Equal(0, f.Writes); break;
            case "test_listener_failure_does_not_fall_back_to_active_polling": activity.Started = false; Assert.True(Assert.Single(await Poll()).PollingPaused); Assert.Equal(0, f.Writes); break;
            case "test_disconnect_clears_cached_level": await Poll(); f.Entries = []; await Poll(true); f.Entries = [AtkEntry()]; activity.IsActive = false; await Poll(); break;
            case "test_cable_reads_every_poll_without_waiting_for_typing": f.Entries = [Wired()]; activity.IsActive = false; f.Level = 91; f.Charge = 1; for (int i = 0; i < 3; i++) await Poll(i != 0); break;
            case "test_cable_is_preferred_and_keeps_the_same_icon": await Poll(); f.Entries = [AtkEntry(), Wired()]; await Poll(true); break;
            case "test_unplugging_keeps_level_but_not_charging": f.Entries = [Wired()]; f.Level = 91; f.Charge = 1; await Poll(); f.Entries = [AtkEntry()]; activity.IsActive = false; await Poll(); break;
            case "test_silent_cable_shows_last_known_offline": f.Entries = [Wired()]; await Poll(); f.Silent = true; await Poll(true); break;
            case "test_other_keyboards_on_the_cable_id_are_not_opened": f.Entries = [AtkEntry(0x5055, "Rainy 75", path: "v75x-cable"), AtkEntry(0x5055, "ATK V75X", 1, 6, "v75x-cable")]; await Poll(true); break;
            case "test_missing_hid_library_is_harmless": f.MissingNative = true; await Poll(true); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new(snapshots, f.Helpers.ToArray());
    }
}
