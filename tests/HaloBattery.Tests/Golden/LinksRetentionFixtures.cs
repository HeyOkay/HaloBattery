using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class LinksRetentionAdapters
{
    internal sealed record Snapshot(IReadOnlyList<WireStep> Steps, JsonElement Entries, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);

    /// <summary>Source fixtures supply every response, clock, initial state and explicit source call ordinal.</summary>
    internal static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string name, string test)
    {
        var fixture = new Fixture(name);
        var provider = new GenericHidProtocolProvider(name, fixture, fixture.Clock, fixture,
            name == "hyperx_alpha_wireless" ? fixture.Clock.AlphaMonotonic : null);
        var snapshots = new List<Snapshot>();
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle = true)
        {
            fixture.Steps.Clear(); fixture.Enumerations = 0;
            var statuses = await provider.PollAsync();
            Assert.Equal(1, fixture.Enumerations); Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), JsonSerializer.SerializeToElement(fixture.Entries), statuses, fixture.EnumerationContext(), oracle));
            return statuses;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        void NoIo(IReadOnlyList<DeviceStatus> statuses, bool empty = true) { if (empty) Assert.Empty(statuses); Assert.Empty(fixture.Steps); }
        Puck Quantum(params (byte Id, object[] Values)[] replies)
        {
            Set(Q350Entry()); fixture.Caps["jbl-350"] = new(0, 0, 2);
            var puck = fixture.Add("jbl-350"); foreach (var (id, values) in replies) puck.Features[id] = new(values); return puck;
        }
        Puck Ngen(int pid = 0xd97, params byte[][] replies)
        {
            Set(NgenuityEntries(pid)); fixture.Clock.AdvanceDelays = true;
            return fixture.Add(PathOf(fixture.Entries[2]), replies);
        }
        void Nzxt(bool cable = false, byte[][]? post = null, byte[][]? pre = null)
        {
            Set(NzxtEntries(cable));
            foreach (var entry in fixture.Entries)
            {
                var puck = fixture.Add(PathOf(entry), (int)entry["usage_page"]! == 0xffca ? post ?? [NzxtAck(), NzxtReply()] : []);
                puck.Pre = new(pre ?? []);
            }
        }
        void NzxtBoth(Func<bool, byte[][]> responses)
        {
            Set(NzxtEntries(true).Concat(NzxtEntries()).ToArray());
            foreach (var entry in fixture.Entries) fixture.Add(PathOf(entry), responses((int)entry["product_id"]! == 0x2129));
        }
        Puck Urx(bool safety = false, params byte[][] replies)
        {
            var entry = UrxEntry(safety ? "core75" : "via", safety); Set(entry); return fixture.Add(PathOf(entry), replies);
        }
        Puck Vaxee(int battery = 17, int charging = 0, bool cable = false)
        {
            var entry = VaxeeEntry(cable); Set(entry); var puck = fixture.Add(PathOf(entry)); puck.Battery = battery; puck.Charging = charging; return puck;
        }

        switch (name, test)
        {
            // test_device_pr318_hyperx_alpha_wireless: FakeDongle constructs replies on write.
            case ("hyperx_alpha_wireless", _):
                Set(AlphaEntry(), AlphaEntry(true)); var alpha = fixture.Add(AlphaPath);
                switch (test)
                {
                    case "test_other_pids_are_ignored": Set(AlphaEntry(pid: 0x08be)); break;
                    case "test_without_the_vendor_collection_nothing_is_written": Set(AlphaEntry(true)); break;
                    case "test_open_failure_gives_no_icon": alpha.OpenError = true; alpha.OpenUntraced = true; break;
                    case "test_write_minus_one_is_a_failed_send_not_an_offline_headset": alpha.WriteOutcome = JsonSerializer.SerializeToElement(-1); break;
                    case "test_write_that_raises_is_a_failed_send": alpha.WriteError = true; alpha.WriteUntraced = true; break;
                    case "test_unknown_charging_value_counts_as_not_charging": alpha.Charging = 7; alpha.Level = 55; break;
                    case "test_charging_shows_level_and_flag": alpha.Charging = 1; alpha.Level = 40; break;
                    case "test_charging_without_a_level_reply_keeps_the_icon_online": alpha.Charging = 1; alpha.Silent.Add(0xb); break;
                    case "test_headset_off_gives_a_grey_icon": alpha.Connected = false; break;
                    case "test_no_reply_to_the_connection_query_gives_a_grey_icon": alpha.Silent.Add(3); break;
                    case "test_connected_but_no_level_and_not_charging_is_grey": alpha.Silent.Add(0xb); break;
                    case "test_level_above_100_is_not_shown": alpha.Level = 200; break;
                    case "test_unsolicited_frames_before_the_reply_are_skipped": alpha.Level = 77; alpha.Noise = [AlphaReply(0x25, 12), AlphaReply(0x26, 1), AlphaReply(0x23, 1)]; break;
                    case "test_connected_headset_reads_level": case "test_only_the_vendor_collection_is_opened": case "test_requests_go_out_as_31_byte_output_reports_in_order": break;
                    default: throw new InvalidDataException("Unknown Alpha source fixture: " + test);
                }
                var alphaStatuses = await Poll();
                if (test == "test_open_failure_gives_no_icon") { Assert.Empty(alphaStatuses); Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.FailedOpens); }
                if (test == "test_write_that_raises_is_a_failed_send") { Assert.Empty(alphaStatuses); Assert.Equal(1, fixture.Writes); Assert.Equal(0, fixture.InputReads); }
                break;

            // test_device_pr346_hyperx_cloud_flight: one request, one fixed read, no fabricated charge level.
            case ("hyperx_cloud_flight", _):
                int flightPid = test == "test_reads_older_receiver_collection" ? 0x16c4 : 0x1723;
                Set(FlightEntry(flightPid, test == "test_wrong_collection_is_not_written" ? 0xff00 : flightPid == 0x16c4 ? 0xff53 : 0xff90));
                if (test is not ("test_reads_older_receiver_collection" or "test_reads_new_receiver_collection" or "test_wrong_collection_is_not_written" or "test_no_reply_does_not_create_a_reading" or "test_charging_status_keeps_the_icon_without_a_fake_level")) throw new InvalidDataException(test);
                fixture.Add("cloud-flight").Repeat = test == "test_no_reply_does_not_create_a_reading" ? [] : FlightReply(test == "test_charging_status_keeps_the_icon_without_a_fake_level" ? 0x100c : 3800);
                await Poll(); break;

            // test_hyperx_ngenuity: all success scenarios touch real sleep/time and were not frozen as polls.
            case ("hyperx_ngenuity", "test_a_dongle_without_the_vendor_collection_is_reported_not_queried"):
                Set(NgenuityEntries(vendor: false)); NoIo(await Poll()); break;
            case ("hyperx_ngenuity", "test_the_haste_2_wireless_is_read"):
            case ("hyperx_ngenuity", "test_the_millivolts_are_reported_in_the_diagnostic"):
                Ngen(0xd97, NgenuityLink(), NgenuityBattery()); Reading(await Poll(), "hyperx_ngenuity:0d97", 62); break;
            case ("hyperx_ngenuity", "test_charging_and_full_both_mean_on_the_charger"):
                foreach (byte status in new byte[] { 1, 2 }) { Ngen(0xd97, NgenuityLink(), NgenuityBattery(80, status)); Reading(await Poll(), "hyperx_ngenuity:0d97", 80, true); } break;
            case ("hyperx_ngenuity", "test_a_charger_error_shows_the_level_without_a_charging_state"):
                Ngen(0xd97, NgenuityLink(), NgenuityBattery(70, 3)); Assert.False(Reading(await Poll(), "hyperx_ngenuity:0d97", 70).ChargingKnown); break;
            case ("hyperx_ngenuity", "test_a_level_above_100_is_refused"):
                Ngen(0xd97, NgenuityLink(), NgenuityBattery(150)); Assert.Empty(await Poll()); break;
            case ("hyperx_ngenuity", "test_an_unrelated_input_frame_is_skipped"):
                Ngen(0xd97, NgenuityLink(), Pad([0x45, 2, 0], 64), NgenuityBattery(42)); Reading(await Poll(), "hyperx_ngenuity:0d97", 42); break;
            case ("hyperx_ngenuity", "test_no_reply_gives_no_device"):
                Ngen(); Assert.Empty(await Poll()); break;
            case ("hyperx_ngenuity", "test_a_sleeping_mouse_keeps_its_reading_greyed"):
                var sleepingNgen = Ngen(0xd97, NgenuityLink(), NgenuityBattery(55)); Reading(await Poll(), "hyperx_ngenuity:0d97", 55);
                sleepingNgen.Responses.Clear(); { var kept = Reading(await Poll(), "hyperx_ngenuity:0d97", 55, online: false); Assert.True(kept.WakeOnInput); Assert.True(kept.Asleep); } break;
            case ("hyperx_ngenuity", "test_the_other_pid_is_claimed_too"):
                Ngen(0xf98, NgenuityLink(), NgenuityBattery(33)); Reading(await Poll(), "hyperx_ngenuity:0f98", 33); break;

            // test_device_wdbm_jbl_hidv3: metadata comes from each source fixture before opening.
            case ("jbl_hidv3", "test_only_ff12_with_a_long_enough_feature_is_opened"):
                Set(JblEntry(page: 1)); fixture.Caps["jbl-219a"] = new(64, 0, 11); NoIo(await Poll());
                Set(JblEntry()); fixture.Caps["jbl-219a"] = new(64, 0, 10); NoIo(await Poll()); break;
            case ("jbl_hidv3", "test_unlisted_pid_is_not_claimed"):
                Set(JblEntry(0x2088)); fixture.Caps["jbl-2088"] = new(64, 0, 11); NoIo(await Poll()); break;
            case ("jbl_hidv3", "test_reads_a_650_on_the_receiver"):
                Set(JblEntry(0x2125)); fixture.Caps["jbl-2125"] = new(64, 0, 11); fixture.Add("jbl-2125", [], JblReply(67));
                Assert.Equal("2.4 GHz receiver", Reading(await Poll(), "jbl:650", 67).Via); break;
            case ("jbl_hidv3", "test_cable_and_receiver_share_one_key_and_charging_wins"):
                Set(JblEntry(0x2125), JblEntry(0x2126)); fixture.Caps["jbl-2125"] = new(64, 0, 11); fixture.Caps["jbl-2126"] = new(64, 0, 11);
                fixture.Add("jbl-2125", [], JblReply(60)); fixture.Add("jbl-2126", JblReply(0x80 | 60)); Reading(await Poll(), "jbl:650", 60, true); break;
            case ("jbl_hidv3", "test_no_answer_is_offline_and_keeps_last"):
                Set(JblEntry()); fixture.Caps["jbl-219a"] = new(64, 0, 11); fixture.Add("jbl-219a", JblReply(44)); Reading(await Poll(), "jbl:850", 44);
                fixture.Add("jbl-219a"); Reading(await Poll(), "jbl:850", 44, online: false); break;

            // test_device_454_jbl_quantum350: exact feature pairs, retries and link-off short circuit.
            case ("jbl_quantum350", "test_reads_link_then_level"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 55 }])); Reading(await Poll(), "jbl:206b", 55); break;
            case ("jbl_quantum350", "test_zero_and_hundred_are_real_levels"):
                foreach (byte level in new byte[] { 0, 100 }) { Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, level }])); Reading(await Poll(), "jbl:206b", level); } break;
            case ("jbl_quantum350", "test_headset_off_does_not_read_the_level"):
                Quantum((0x68, [new byte[] { 0x68, 0 }])); Reading(await Poll(), "jbl:206b", null, online: false); break;
            case ("jbl_quantum350", "test_headset_off_keeps_the_last_level_offline"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 60 }])); Reading(await Poll(), "jbl:206b", 60);
                Quantum((0x68, [new byte[] { 0x68, 0 }])); Reading(await Poll(), "jbl:206b", 60, online: false); break;
            case ("jbl_quantum350", "test_only_the_interface_3_generic_desktop_collection_is_opened"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 50 }])); Set(Q350Entry(iface: 0, page: 12, usage: 1), Q350Entry()); Reading(await Poll(), "jbl:206b", 50); break;
            case ("jbl_quantum350", "test_windows_hidapi_without_feature_length_is_still_read"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 95 }])); fixture.Caps.Clear(); Reading(await Poll(), "jbl:206b", 95); break;
            case ("jbl_quantum350", "test_a_reported_short_feature_length_is_skipped"):
                Quantum(); fixture.Caps["jbl-350"] = new(0, 0, 1); NoIo(await Poll()); break;
            case ("jbl_quantum350", "test_wrong_pid_is_not_claimed"):
                Set(Q350Entry(0x2088)); NoIo(await Poll()); break;
            case ("jbl_quantum350", "test_mismatched_or_short_feature_reply_is_not_a_level"):
                foreach (var reply in new byte[][] { [], [0x49], [0x68, 60], [0x49, 60, 0] })
                { Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [reply, reply])); Reading(await Poll(), "jbl:206b", null, online: false); } break;
            case ("jbl_quantum350", "test_level_above_100_is_refused"):
                Quantum((0x68, [new byte[] { 0x68, 1 }, new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 101 }, new byte[] { 0x49, 101 }])); Reading(await Poll(), "jbl:206b", null, online: false); break;
            case ("jbl_quantum350", "test_read_errors_do_not_escape"):
                Quantum((0x68, [new IOException("unplugged")])); Reading(await Poll(), "jbl:206b", null, online: false); break;
            case ("jbl_quantum350", "test_no_answer_then_retry"):
                Quantum((0x68, [new byte[] { 0x68, 1 }, new byte[] { 0x68, 1 }]), (0x49, [Array.Empty<byte>(), new byte[] { 0x49, 42 }])); Reading(await Poll(), "jbl:206b", 42); break;
            // 652f8e25: the 360 / 610 / 810 on interface 5 (same path and feature length as entry()).
            case ("jbl_quantum350", "test_the_360_uses_interface_5_generic_desktop"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 46 }])); Set(Q350Entry(0x2115, 5, 1, 1));
                Assert.Equal("JBL Quantum 360 Wireless", Reading(await Poll(), "jbl:2115", 46).Name); break;
            case ("jbl_quantum350", "test_the_610_and_810_accept_any_collection_on_interface_5"):
                foreach (var (pid, model) in new[] { (0x205c, "JBL Quantum 610 Wireless"), (0x2069, "JBL Quantum 810 Wireless") })
                {
                    Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 62 }])); Set(Q350Entry(pid, 5, 0xff13, 1));
                    Assert.Equal(model, Reading(await Poll(), $"jbl:{pid:x4}", 62).Name);
                }
                break;
            case ("jbl_quantum350", "test_a_610_collection_on_another_interface_is_not_opened"):
                Quantum((0x68, [new byte[] { 0x68, 1 }]), (0x49, [new byte[] { 0x49, 62 }])); Set(Q350Entry(0x205c, 3, 0xff13, 1)); NoIo(await Poll()); break;

            // test_nzxt.py: separate pre/post queues persist across handles; source sleep is a no-op.
            case ("nzxt", "test_the_captured_mouse_is_read_and_the_request_is_sent"):
                Nzxt(); Reading(await Poll(), "nzxt:2101", 76); break;
            case ("nzxt", "test_the_charging_cable_reads_as_charging"):
                Nzxt(post: [NzxtAck(), NzxtReply(77, true)]); Reading(await Poll(), "nzxt:2101", 77, true); break;
            case ("nzxt", "test_the_wired_mouse_reads_too"):
                Nzxt(true, [NzxtAck(), NzxtReply(84, cable: true)]); Reading(await Poll(), "nzxt:2101", 84, true); break;
            case ("nzxt", "test_both_ids_at_once_are_one_icon_preferring_charging"):
                NzxtBoth(cable => [NzxtAck(), cable ? NzxtReply(84, cable: true) : NzxtReply()]); Reading(await Poll(), "nzxt:2101", 84, true); break;
            case ("nzxt", "test_one_silent_id_does_not_add_a_greyed_twin"):
                NzxtBoth(cable => cable ? [NzxtAck(), NzxtReply(77, true)] : []); Reading(await Poll(), "nzxt:2101", 77, true);
                NzxtBoth(cable => cable ? [NzxtAck(), NzxtReply(77, true)] : []); Reading(await Poll(), "nzxt:2101", 77, true); break;
            case ("nzxt", "test_both_silent_keeps_one_greyed_icon"):
                NzxtBoth(cable => cable ? [] : [NzxtAck(), NzxtReply()]); Reading(await Poll(), "nzxt:2101", 76);
                NzxtBoth(_ => []); Reading(await Poll(), "nzxt:2101", 76, online: false); break;
            case ("nzxt", "test_the_ack_is_skipped_and_junk_ignored"):
                var junk = NzxtReply(); junk[2] = 0x90; Nzxt(post: [NzxtAck(), junk, NzxtReply(77)]); Reading(await Poll(), "nzxt:2101", 77); break;
            case ("nzxt", "test_a_stale_frame_is_drained_before_the_request"):
                Nzxt(post: [NzxtAck(), NzxtReply()], pre: [NzxtReply(77)]); Reading(await Poll(), "nzxt:2101", 76); break;
            case ("nzxt", "test_a_refused_write_reports_itself"):
                Nzxt(); fixture.PuckAt("dev-1-ffca-1").WriteError = true; Assert.Empty(await Poll()); break;
            case ("nzxt", "test_a_write_that_fails_with_minus_one_reports_itself"):
                Nzxt(); fixture.PuckAt("dev-1-ffca-1").WriteOutcome = JsonSerializer.SerializeToElement(-1); Assert.Empty(await Poll()); break;
            case ("nzxt", "test_no_reply_gives_nothing"):
                Nzxt(post: [NzxtAck()]); Assert.Empty(await Poll()); break;
            case ("nzxt", "test_silence_keeps_the_last_level_greyed_out"):
                Nzxt(); Reading(await Poll(), "nzxt:2101", 76); fixture.Clock.Now += 60; Nzxt(post: []); Reading(await Poll(), "nzxt:2101", 76, online: false); break;
            case ("nzxt", "test_silence_after_the_keep_window_drops_the_device"):
                Nzxt(); Reading(await Poll(), "nzxt:2101", 76); fixture.Clock.Now += 301; Nzxt(post: []); Assert.Empty(await Poll()); break;
            case ("nzxt", "test_no_dongle_gives_nothing"):
                Set(); NoIo(await Poll()); break;
            case ("nzxt", "test_the_keyboard_id_is_not_claimed"):
                Nzxt(); Set(fixture.Entries.Append(Entry(0x2131, "dev-kb", 0xffca, 1, 1, "NZXT KEYBOARD")).ToArray()); Reading(await Poll(), "nzxt:2101", 76); break;
            case ("nzxt", "test_the_answered_collection_is_tried_first_next_poll"):
                Nzxt(post: []); var second = new Dictionary<string, object?>(fixture.Entries[1]) { ["path"] = EncodedBytes(System.Text.Encoding.ASCII.GetBytes("dev-b"), "bytes"), ["interface_number"] = 3 };
                Set(fixture.Entries.Append(second).ToArray()); fixture.Add("dev-b", NzxtAck(), NzxtReply()); Reading(await Poll(), "nzxt:2101", 76);
                Reading(await Poll(), "nzxt:2101", 76, online: false); break;

            // test_urx.py and test_urx_target_safety.py: rejected identities never reuse cache or open data handles.
            case ("urx", "test_the_keyboard_is_read_from_its_via_channel"):
                Urx(false, UrxReply()); Assert.False(Reading(await Poll(), "urx:3002", 76).ChargingKnown); break;
            case ("urx", "test_another_channel_is_not_opened"):
                var channel = UrxEntry("vendor"); channel["interface_number"] = 2; channel["usage_page"] = 0xff00; channel["usage"] = 1; Set(channel);
                NoIo(await Poll(), empty: false); break;
            case ("urx", "test_silence_keeps_the_last_level_greyed"):
                var silentUrx = Urx(false, UrxReply()); Reading(await Poll(), "urx:3002", 76); silentUrx.Responses.Clear(); fixture.Clock.Now += 30;
                Reading(await Poll(), "urx:3002", 76, online: false); fixture.Clock.Now += 301; Reading(await Poll(), "urx:3002", null, online: false); break;
            case ("urx", "test_the_evo75_on_the_same_ids_is_not_claimed"):
                var evo = UrxEntry(); evo.Remove("vendor_id"); evo["product_string"] = "EVO75 2.4G"; Set(evo); NoIo(await Poll()); break;
            case ("urx", "test_a_3002_receiver_without_a_product_string_gets_no_query"):
                foreach (string? product in new string?[] { "", null }) { var entry = UrxEntry(); entry.Remove("vendor_id"); entry["product_string"] = product; Set(entry); NoIo(await Poll()); } break;
            case ("urx", "test_no_receiver_reports_nothing"):
                Set(); NoIo(await Poll()); break;
            case ("urx", "test_wrong_identity_and_collections_do_no_io"):
                foreach (var change in UrxInvalidIdentities()) { var entry = UrxEntry("core75", true); foreach (var pair in change) entry[pair.Key] = pair.Value; Set(entry); NoIo(await Poll(), empty: false); } break;
            case ("urx", "test_evo_unknown_and_partial_names_never_create_a_device_or_cached_status"):
                // The Python test seeds _last directly. A real valid warmup here
                // establishes the same necessary state through the provider itself.
                foreach (object? product in new object?[] { "EVO75 2.4G", "URX", "Core75", "URX Core65 Wireless", "Other Core75", "URX Core75 Wireless SE", "", null, 75 })
                { Urx(true, UrxReply()); Reading(await Poll(false), "urx:3002", 76); fixture.Entries[0]["product_string"] = product; NoIo(await Poll()); } break;
            case ("urx", "test_rejected_evo_cannot_reuse_a_previously_read_core75_cache"):
                // index.rejected_calls excludes source calls 1 and 3 because their
                // diagnostics use the real clock. Execute all; only ordinal 2 has
                // a frozen poll oracle. The source ordinals are fixed here.
                Urx(true, UrxReply()); Reading(await Poll(false), "urx:3002", 76);
                fixture.Entries[0]["product_string"] = "EVO75 2.4G"; NoIo(await Poll());
                Urx(true); Assert.False(Reading(await Poll(false), "urx:3002", 76, online: false).ChargingKnown); break;
            case ("urx", "test_refused_and_short_writes_do_not_read"):
                foreach (string outcome in new[] { "-1", "0", "1", "32", "34", "null", "true", "33.0", "OSError" })
                {
                    var puck = Urx(true, UrxReply());
                    if (outcome == "OSError") puck.WriteError = true; else puck.WriteOutcome = JsonDocument.Parse(outcome).RootElement.Clone();
                    Reading(await Poll(), "urx:3002", null, online: false);
                }
                Assert.Equal(0, fixture.InputReads); break;

            // test_vaxee.py: the source fake's sleep does not advance its explicit clock.
            case ("vaxee", "test_dongle_is_read"):
            case ("vaxee", "test_request_frame"):
                Vaxee(); Reading(await Poll(), "vaxee", 85); break;
            case ("vaxee", "test_charging_and_five_percent_steps"):
                Vaxee(20, 7); Reading(await Poll(), "vaxee", 100, true); break;
            case ("vaxee", "test_battery_boundaries"):
                foreach (int battery in new[] { 0, 20 }) { Vaxee(battery); Reading(await Poll(), "vaxee", battery * 5); } break;
            case ("vaxee", "test_invalid_battery_is_refused_without_a_cached_reading"):
                foreach (int battery in new[] { 21, 255 }) { Vaxee(battery); Assert.Empty(await Poll()); } break;
            case ("vaxee", "test_invalid_battery_keeps_only_the_valid_cache_then_recovers"):
                var invalidVaxee = Vaxee(); Reading(await Poll(), "vaxee", 85); invalidVaxee.Battery = 255; fixture.Clock.Now += 30;
                Reading(await Poll(), "vaxee", 85, online: false); fixture.Clock.Now += 300; Assert.Empty(await Poll());
                invalidVaxee.Battery = 0; Reading(await Poll(), "vaxee", 0); break;
            case ("vaxee", "test_cable_is_asked_first_and_wins"):
            case ("vaxee", "test_a_charging_dongle_reading_beats_an_idle_cable_one"):
                var dongle = Vaxee(14, test == "test_cable_is_asked_first_and_wins" ? 0 : 1);
                var cable = fixture.Add("cable-1"); cable.Battery = 15; cable.Charging = test == "test_cable_is_asked_first_and_wins" ? 1 : 0;
                Set(VaxeeEntry(), VaxeeEntry(true));
                Reading(await Poll(), "vaxee", cable.Charging == 1 ? 75 : 70, true); break;
            case ("vaxee", "test_sleeping_mouse_keeps_its_last_reading_greyed"):
                var sleepingVaxee = Vaxee(); Reading(await Poll(), "vaxee", 85); sleepingVaxee.Answer = false; fixture.Clock.Now += 30;
                Reading(await Poll(), "vaxee", 85, online: false); break;
            case ("vaxee", "test_greyed_reading_expires_after_asleep_keep"):
                var expiringVaxee = Vaxee(); Reading(await Poll(), "vaxee", 85); expiringVaxee.Answer = false; fixture.Clock.Now += 301; Assert.Empty(await Poll()); break;
            case ("vaxee", "test_removed_receiver_drops_the_last_reading"):
                var removedVaxee = Vaxee(); Reading(await Poll(), "vaxee", 85); Set(); NoIo(await Poll()); Set(VaxeeEntry()); removedVaxee.Answer = false; Assert.Empty(await Poll()); break;
            case ("vaxee", "test_other_usage_pages_are_ignored"):
                Set(VaxeeEntry(page: 0xff02)); NoIo(await Poll()); break;
            default: throw new InvalidDataException("Unreconstructed links/retention source fixture: " + name + "." + test);
        }
        // Supplemental source calls have no frozen poll oracle, but their positive
        // exchanges still assert the exact sequence and source pacing independently.
        if (name == "hyperx_ngenuity" && test != "test_a_dongle_without_the_vendor_collection_is_reported_not_queried")
        {
            Assert.All(fixture.Clock.Delays, delay => Assert.Equal(0.010, delay));
            foreach (var snapshot in snapshots.Where(snapshot => snapshot.Statuses.Any(status => status.Online)))
            {
                var expected = new List<HidReplayOperation> { HidReplayOperation.OpenPath, HidReplayOperation.Write, HidReplayOperation.Read, HidReplayOperation.Write, HidReplayOperation.Read };
                if (test == "test_an_unrelated_input_frame_is_skipped") expected.Add(HidReplayOperation.Read);
                expected.Add(HidReplayOperation.Close); Assert.Equal(expected, snapshot.Steps.Select(step => step.Operation));
            }
        }
        if (name == "jbl_hidv3" && test == "test_reads_a_650_on_the_receiver")
            Assert.Equal(new[] { HidReplayOperation.OpenPath, HidReplayOperation.SendFeatureReport, HidReplayOperation.Read, HidReplayOperation.Read, HidReplayOperation.Close }, Assert.Single(snapshots).Steps.Select(step => step.Operation));
        if (name == "jbl_hidv3" && test == "test_cable_and_receiver_share_one_key_and_charging_wins")
            Assert.Equal(new[] { HidReplayOperation.OpenPath, HidReplayOperation.SendFeatureReport, HidReplayOperation.Read, HidReplayOperation.Read, HidReplayOperation.Close,
                HidReplayOperation.OpenPath, HidReplayOperation.SendFeatureReport, HidReplayOperation.Read, HidReplayOperation.Close }, Assert.Single(snapshots).Steps.Select(step => step.Operation));
        if (name == "jbl_hidv3" && test == "test_no_answer_is_offline_and_keeps_last")
            Assert.Equal(new[] { HidReplayOperation.OpenPath, HidReplayOperation.SendFeatureReport, HidReplayOperation.Read, HidReplayOperation.Close }, snapshots[0].Steps.Select(step => step.Operation));
        return snapshots;
    }
    private static DeviceStatus Reading(IReadOnlyList<DeviceStatus> statuses, string key, int? level, bool charging = false, bool online = true)
    {
        var status = Assert.Single(statuses); Assert.Equal(key, status.Key); Assert.Equal(level, status.Level);
        Assert.Equal(charging, status.Charging); Assert.Equal(online, status.Online); Assert.False(status.PollingStale); Assert.False(status.PollingPaused); return status;
    }
    private static Dictionary<string, object?>[] UrxInvalidIdentities() =>
    [
        new() { ["vendor_id"] = 0x1234 }, new() { ["product_id"] = 0x3130 }, new() { ["vendor_id"] = null },
        new() { ["product_id"] = "0x3002" }, new() { ["interface_number"] = 2 }, new() { ["interface_number"] = null },
        new() { ["interface_number"] = JsonDocument.Parse("1.0").RootElement.Clone() },
        new() { ["usage_page"] = 0xff00 }, new() { ["usage"] = 0x60 }
    ];
}
