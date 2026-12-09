using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardTransactionsAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations);
    private sealed record Scenario(IReadOnlyList<Snapshot> Polls, IReadOnlyList<JsonElement> Aliases);
    private static async Task<Scenario> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var polls = new List<Snapshot>(); var aliases = new List<JsonElement>(); var f = new Fixture(module);
        var keychron = module == "keychron" ? new KeychronProvider(f, f.Clock) : null;
        var royuan = module == "royuan" ? new RoyuanProvider(f, f.Clock) : null;
        async Task Poll(Dictionary<string, object?>[] rows, byte[][] replies, ushort vid, int featureResult = 64, bool featureError = false, string? failRead = null, bool openError = false)
        {
            f.Entries = new() { [vid] = rows }; f.Replies = new(replies); f.FeatureResult = featureResult; f.FeatureError = featureError; f.OpenError = openError; f.FailReadPaths.Clear(); if (failRead is not null) f.FailReadPaths.Add(failRead);
            f.Steps.Clear(); f.Enumerations.Clear();
            IReadOnlyList<DeviceStatus> result = module switch
            {
                "keychron" => await keychron!.PollAsync(),
                "royuan" => await royuan!.PollAsync(),
                "cherry" => await new CherryProvider(f, f.Clock, f).PollAsync(),
                "lofree" => await new LofreeProvider(f, f.Clock, f).PollAsync(),
                _ => throw new InvalidDataException(module)
            };
            if (module == "keychron") f.CaptureKeychronHelperReturns(keychron!);
            Assert.Equal(f.Opens - f.FailedOpens, f.Closes); polls.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations)));
        }
        void Alias() => aliases.Add(JsonSerializer.SerializeToElement(keychron!.LegacyKeyAliases));
        if (module == "keychron")
        {
            async Task Run(Dictionary<string, object?>[] rows, byte[][] replies, int feature = 64, bool error = false, string? failRead = null) => await Poll(rows, replies, 0x3434, feature, error, failRead);
            switch (test)
            {
                case "test_the_nape_pro_uses_its_vendor_collection_on_interface_1": await Run(Nape(), [KeychronReply(75)]); break;
                case "test_interface_4_still_wins_when_it_exists": await Run([Entry(0xd028, "iface1", 1, 0xffc1, 1), Entry(0xd028, "iface4", 4, 0xff00, 1)], [KeychronReply(42)]); break;
                case "test_a_rejected_feature_report_falls_back_to_output": await Run(Nape(), [KeychronReply(99)], -1); break;
                case "test_an_accepted_silent_feature_request_keeps_the_link_km_output_retry": await Run(Nape(), [[], KeychronReply(66, true)]); break;
                case "test_ffc1_wins_over_via_when_the_battery_page_is_last": var nape = Nape(); await Run([nape[2], nape[1]], [KeychronReply(100)]); break;
                case "test_a_silent_feature_fallback_keeps_both_receivers_independent": await Run(KeychronPair("receiver-a", "receiver-b"), [[], KeychronReply(80, true), KeychronReply(70)]); break;
                case "test_a_keyboard_only_receiver_is_never_opened": foreach (var rows in new[] { LinkKmOs(), new[] { LinkKmOs()[^1] } }) { await Run(rows, [KeychronReply(100)], error: true); Alias(); } break;
                case "test_an_unrelated_vendor_only_receiver_is_never_opened": await Run([Entry(0xd026, "via-if3", 3, 0xff60, 0x61), Entry(0xd028, "via-if4", 4, 0xff60, 0x61), Entry(0xd048, "vendor-if2", 2, 0xff00, 1)], [KeychronReply(100)], -1); break;
                case "test_the_output_retry_is_only_made_on_ffc1":
                    var m5 = new[] { Entry(0xd048, "m5-vendor", 4, 0xff00, 1) }; await Run(m5, [], -1); await Run(m5, [], error: true); await Run(m5, []); break;
                case "test_the_ultra_link_8k_battery_collection_keeps_the_output_retry": await Run([Entry(0xd028, "8k-keyboard", 0, 1, 6), Entry(0xd028, "8k-battery", 4, 0xffc1, 1)], [KeychronReply(99)], -1); break;
                case "test_both_receivers_are_queried_and_get_separate_icons": await Run(KeychronPair(), [KeychronReply(80), KeychronReply(70)]); break;
                case "test_the_link_km_keyboard_page_on_interface_4_is_never_queried": await Run(Nape().Append(Entry(0xd026, "nape-keyboard4", 4, 1, 6)).ToArray(), [KeychronReply(66)]); break;
                case "test_a_receivers_key_does_not_depend_on_who_answers": await Run(KeychronPair(), [KeychronReply(80), KeychronReply(70)]); await Run(KeychronPair(), [KeychronReply(79)]); await Run(KeychronPair(), [KeychronReply(78), KeychronReply(69)]); break;
                case "test_unplugging_one_receiver_does_not_rename_the_other":
                    var pair = KeychronPair("receiver-a", "receiver-b"); await Run(pair, [KeychronReply(80), KeychronReply(70)]); await Run([pair[0]], [KeychronReply(79)]); await Run(pair, [KeychronReply(78), KeychronReply(69)]); await Run([pair[1]], [KeychronReply(68)]); break;
                case "test_the_old_shared_key_moves_only_to_an_unambiguous_receiver":
                    var receivers = KeychronPair("receiver-a", "receiver-b"); await Run([receivers[0]], [KeychronReply(80)]); Alias(); await Run(receivers, [KeychronReply(80), KeychronReply(70)]); Alias(); await Run(receivers, [KeychronReply(80)]); Alias(); await Run([receivers[0]], []); Alias(); break;
                case "test_the_alias_passes_the_polling_runtime_checks": await Run(Nape(), [KeychronReply(75)]); Alias(); break;
                case "test_one_receiver_going_away_does_not_hide_the_other": await Run(KeychronPair(), [KeychronReply(64)], failRead: "r1"); break;
                case "test_no_reply_reports_nothing": await Run(Nape(), []); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else if (module == "royuan")
        {
            async Task Run(Dictionary<string, object?>[] rows, byte[][] replies, bool sendError = false, bool openError = false) => await Poll(rows, replies, 0x3151, featureError: sendError, openError: openError);
            switch (test)
            {
                case "test_the_keyboard_is_read_from_the_receiver_status": await Run([RoyuanEntry()], [RoyuanReply()]); break;
                case "test_the_interface_two_collection_is_tried_first": await Run([RoyuanEntry(iface: 1, path: "first"), RoyuanEntry(path: "second")], [RoyuanReply(77)]); break;
                case "test_another_collection_is_not_written": await Run([RoyuanEntry(usage: 1)], [RoyuanReply()]); break;
                case "test_another_product_is_ignored": await Run([RoyuanEntry(pid: 0x4012)], [RoyuanReply()]); break;
                case "test_the_cable_keyboard_marks_the_receiver_as_charging": await Run([RoyuanEntry(pid: 0x4015, path: "cable"), RoyuanEntry()], [RoyuanReply(81, false)]); break;
                case "test_an_offline_keyboard_keeps_the_last_level_greyed": await Run([RoyuanEntry()], [RoyuanReply(88)]); f.Clock.Now += 60; await Run([RoyuanEntry()], [RoyuanReply(88, false)]); break;
                case "test_the_greyed_level_expires": await Run([RoyuanEntry()], [RoyuanReply(88)]); f.Clock.Now += 301; await Run([RoyuanEntry()], []); break;
                case "test_a_silent_receiver_is_offline_without_a_level": await Run([RoyuanEntry()], []); break;
                case "test_a_send_error_does_not_raise": await Run([RoyuanEntry()], [], sendError: true); break;
                case "test_an_open_error_does_not_raise": await Run([RoyuanEntry()], [], openError: true); break;
                // test_device_560_royuan.py, 3151:5038 receiver and its 3151:5030 cable
                case "test_the_5038_receiver_is_read_with_the_same_request": await Run([RoyuanEntry(pid: 0x5038)], [RoyuanReply(80)]); break;
                case "test_both_receivers_are_read_with_their_own_keys": await Run([RoyuanEntry(pid: 0x5038, path: "a"), RoyuanEntry(path: "b")], [RoyuanReply(80), RoyuanReply(60)]); break;
                case "test_the_4015_cable_does_not_mark_the_5038_keyboard_as_charging": await Run([RoyuanEntry(pid: 0x4015, path: "cable"), RoyuanEntry(pid: 0x5038, path: "a")], [RoyuanReply(80)]); break;
                case "test_the_5030_cable_marks_the_5038_keyboard_as_charging_not_the_4011": await Run([RoyuanEntry(pid: 0x5030, path: "cable"), RoyuanEntry(pid: 0x5038, path: "a"), RoyuanEntry(path: "b")], [RoyuanReply(80), RoyuanReply(60)]); break;
                case "test_the_5038_level_is_not_shown_while_it_charges_on_its_cable": case "test_the_cable_state_renders_as_charging_not_as_a_lost_link":
                    await Run([RoyuanEntry(pid: 0x5030, path: "cable"), RoyuanEntry(pid: 0x5038, path: "a")], [RoyuanReply(63)]); break;
                case "test_a_charging_reading_is_never_the_5038_fallback_level":
                    var epomakerCable = new[] { RoyuanEntry(pid: 0x5030, path: "cable"), RoyuanEntry(pid: 0x5038, path: "a") };
                    await Run([RoyuanEntry(pid: 0x5038, path: "a")], [RoyuanReply(45)]); await Run(epomakerCable, [RoyuanReply(63)]); await Run(epomakerCable, []); await Run([RoyuanEntry(pid: 0x5038, path: "a")], []); break;
                case "test_the_4011_level_is_still_shown_on_its_cable": await Run([RoyuanEntry(pid: 0x4015, path: "cable"), RoyuanEntry()], [RoyuanReply(88)]); break;
                case "test_a_5030_cable_without_its_receiver_shows_nothing": await Run([RoyuanEntry(pid: 0x5030, path: "cable")], []); break;
                case "test_a_5030_cable_keeps_the_recent_level_when_the_receiver_is_unplugged": await Run([RoyuanEntry(pid: 0x5038, path: "a")], [RoyuanReply(80)]); await Run([RoyuanEntry(pid: 0x5030, path: "cable")], []); break;
                case "test_a_silent_5038_does_not_show_the_4011_keyboards_level": await Run([RoyuanEntry()], [RoyuanReply(96)]); await Run([RoyuanEntry(pid: 0x5038, path: "a")], []); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else if (module == "cherry")
        {
            Assert.Equal("test_wrong_collection_is_not_opened", test);
            var entry = Entry(0x00ea, "cherry-00ea", 0, 0xff1c, 0x92, 0x046a, "MX 3.0S"); entry.Remove("interface_number"); entry["input_report_byte_length"] = 63; entry["output_report_byte_length"] = 64; await Poll([entry], [], 0x046a); Assert.Empty(f.Steps);
        }
        else if (sourceTest.StartsWith("test_lofree.", StringComparison.Ordinal))
        {
            Dictionary<string, object?>[] entries = test switch { "test_on_the_cable_the_dongle_is_not_read" => HyzenEntries().Append(HyzenEntries(0x24)[3]).ToArray(), "test_the_cable_pid_itself_is_not_read" => [HyzenEntries(0x24)[3]], _ => throw new InvalidDataException(sourceTest) };
            await Poll(entries, [], 0x388d); Assert.Empty(f.Steps);
        }
        else
        {
            async Task Run(Dictionary<string, object?>[]? rows = null, ushort vid = 0x05ac, object? caps = null)
            { f.OutputLength = caps; await Poll(rows ?? FlowEntries(vid, vid == 0x3554 ? 0xfa0a : 0x024f), [], vid); }
            switch (test)
            {
                case "test_the_lite84_is_read": case "test_the_frames_follow_the_family_rule": case "test_only_the_control_collection_is_opened": await Run(); break;
                case "test_the_compx_vendor_id_dongle_is_read": f.FlowLevel = 64; f.FlowCharge = 0; await Run(vid: 0x3554); break;
                case "test_compxs_id_alone_is_not_enough": var compx = FlowEntries(0x3554, 0xfa0a); foreach (var e in compx) e["product_string"] = "CX Keyboard"; await Run(compx, 0x3554); break;
                case "test_an_apple_keyboard_with_the_same_id_is_never_written":
                    var apple = new[] { (0, 1, 6), (1, 1, 2), (1, 12, 1), (1, 1, 0x80) }.Select((x, n) => Entry(0x024f, $"apple-{n}-{x.Item2:x4}-{x.Item3:x4}", x.Item1, x.Item2, x.Item3, 0x05ac, "Apple Keyboard")).ToArray(); await Run(apple); break;
                case "test_incompatible_control_never_falls_back_to_unsourced_collections": foreach (object length in new object[] { 0, 9, 33, false, 17.0 }) await Run(caps: length); break;
                case "test_offline_keyboard_gives_no_icon_and_no_battery_request": f.FlowOnline = 0; await Run(); break;
                case "test_silent_dongle_times_out": f.Silent = true; await Run(); break;
                case "test_noise_and_a_broken_checksum_are_skipped": f.FlowLevel = 40; f.Noise = [FlowReply(0x0a, 3), FlowReply(4, 99, breakChecksum: true), FlowReply(4, 98, status: 2)]; await Run(); break;
                case "test_not_charging_is_reported": f.FlowCharge = 0; await Run(); break;
                case "test_level_out_of_range_is_refused": f.FlowLevel = 200; await Run(); break;
                case "test_exact_aula_sibling_with_unknown_caps_never_receives_flow_command": await Run(FlowEntries().Append(Entry(0x024f, "aula-control", 3, 0xff60, 0x61, 0x05ac, "F108Pro Dongle")).ToArray(), caps: 0); break;
                case "test_another_receiver_cannot_lend_its_alternate_collection": await Run(FlowEntries().Append(Entry(0x024f, "other-physical-receiver", 1, 0xff04, 2, 0x05ac, "2.4G Wireless Receiver")).ToArray(), caps: 9); break;
                case "test_shared_pid_control_shape_does_not_override_foreign_identity":
                    foreach (object? product in new object?[] { "F108Pro Dongle", "Apple Keyboard", "Other Receiver", "", null, 123 }) { var rows = FlowEntries(); foreach (var e in rows) e["product_string"] = product; await Run(rows); } break;
                case "test_unknown_caps_preserve_verified_flow_control": f.FlowLevel = 61; var verified = FlowEntries(); foreach (var e in verified) e["product_string"] = " 2.4G WIRELESS RECEIVER "; await Run(verified); break;
                case "test_wrong_vendor_or_product_never_receives_flow_command": foreach (var change in new[] { ("vendor_id", 0x1234), ("product_id", 0x024e) }) { var rows = FlowEntries(); foreach (var e in rows) e[change.Item1] = change.Item2; await Run(rows); } break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        return new(polls, aliases);
    }
}
