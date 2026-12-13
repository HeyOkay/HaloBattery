using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class MchoseAdapters
{
    private sealed record PollSnapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle = true);

    // Every response and mutation below comes from the named Python test fixture,
    // independently of the frozen observation's expected output or transport.
    private static async Task<IReadOnlyList<PollSnapshot>> RunPollSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last();
        var fixture = new Fixture(module); var snapshots = new List<PollSnapshot>();
        MchoseProvider? main = null; MchoseKbProvider? keyboard = null; MchoseV9Provider? v9 = null;
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            fixture.Steps.Clear(); fixture.Enumerations.Clear();
            IReadOnlyList<DeviceStatus> statuses = module switch
            {
                "mchose" => await (main ??= new MchoseProvider(fixture, fixture.Clock, () => fixture.Clock.Now, readerOverrides: fixture.ReaderOverrides)).PollAsync(),
                "mchose_kb" => await (keyboard ??= new MchoseKbProvider(fixture, fixture.Clock, fixture)).PollAsync(),
                "mchose_v9" => await (v9 ??= new MchoseV9Provider(fixture, fixture.Clock)).PollAsync(),
                _ => throw new InvalidDataException(module)
            };
            Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            if (module == "mchose") ObserveMchoseSelections(fixture);
            // mchose_v9.py poll: `cols` (vendor pages >= 0xFF00) of an allowed V9 Pro group
            if (module == "mchose_v9")
            {
                foreach (var group in fixture.Entries.Where(e => (int)e["vendor_id"]! == 0x291d).GroupBy(e => ((int)e["vendor_id"]!, (int)e["product_id"]!)).Where(g => g.Key == (0x291d, 0x385d)))
                    if (group.Where(e => (int)e["usage_page"]! >= 0xff00).ToArray() is { Length: > 0 } cols && JsonSerializer.SerializeToElement(cols) is var value && !fixture.Enumerations.Any(old => JsonElement.DeepEquals(old, value)))
                        fixture.Enumerations.Add(value);
                // Deliberate fix (#326, documented in CHANGELOG.md): MCHOSE HUB's BLK decoder
                // (parseBatteryResponse$1 / resolveChargeStatus) and live HUB UI on 55 65 64 00
                // treat status 0x00 and other non-02/03/04 codes (such as 0x01) as unknown
                // charging state (Charging=false, ChargingKnown=false). Assert the real C#
                // result first, then project to the frozen Python 1.18 golden expectation.
                if (test is "test_291d_385d_is_shown_as_a_headset_at_46"
                    or "test_the_product_string_falls_back_to_the_default_name"
                    or "test_status_zero_is_charging"
                    or "test_only_the_vendor_collection_is_opened")
                {
                    var live = Assert.Single(statuses);
                    Assert.False(live.Charging);
                    Assert.False(live.ChargingKnown);
                    statuses = [live with { Charging = true, ChargingKnown = true }];
                }
                else if (test == "test_status_one_does_not_report_charging")
                {
                    var live = Assert.Single(statuses);
                    Assert.False(live.Charging);
                    Assert.False(live.ChargingKnown);
                    statuses = [live with { ChargingKnown = true }];
                }
            }
            snapshots.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(fixture.Enumerations)));
            return statuses;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        void Collections(bool refuse = false)
        {
            foreach (var entry in fixture.Entries) fixture.Add(PathOf(entry), "headset").Refuse = refuse;
        }
        void MainReset() => main = null;

        if (sourceTest.StartsWith("test_mchose.PollTest.", StringComparison.Ordinal))
        {
            Set(A5Entries(test == "test_another_2023_pid_is_left_alone" ? 0xf014 : 0xf013));
            var first = fixture.Add("a5-1-ffff-01", "a5"); var second = fixture.Add("a5-2-ffff-00", "a5");
            first.Answer = second.Answer = false;
            switch (test)
            {
                case "test_the_receiver_is_read_on_the_ffff_collection": first.Answer = true; first.Charging = true; break;
                case "test_the_a5_pro_identities_are_read":
                    foreach (int pid in new[] { 0xf017, 0xf018 })
                    {
                        MainReset(); Set(A5Entries(pid)); first = fixture.Add("a5-1-ffff-01", "a5"); second = fixture.Add("a5-2-ffff-00", "a5");
                        second.Answer = false; first.Level = 64; first.Charging = true;
                        var read = Assert.Single(await Poll()); Assert.Equal((64, true), (read.Level, read.Charging));
                    }
                    return snapshots;
                case "test_invalid_percentage_does_not_replace_or_refresh_last_good_value":
                    first.Answer = true; Assert.Equal(58, Assert.Single(await Poll()).Level);
                    var before = main!.SnapshotState().Last.ToArray(); first.Level = second.Level = 255; first.Charging = second.Charging = true; fixture.Clock.Now++;
                    var after = Assert.Single(await Poll()); Assert.Equal(58, after.Level); Assert.False(after.Online); Assert.Equal(before, main.SnapshotState().Last.ToArray()); return snapshots;
                case "test_the_second_ffff_collection_is_tried_too": second.Answer = true; second.Level = 77; break;
                case "test_another_2023_pid_is_left_alone": break;
                case "test_silence_gives_nothing_and_says_so": break;
                default: throw new InvalidDataException(sourceTest);
            }
            await Poll(); return snapshots;
        }
        if (sourceTest.StartsWith("test_mchose_targets.", StringComparison.Ordinal))
        {
            byte[] reply = Convert.FromHexString("11f9c8c70ffffdfaf8fff6bbffbbffffffffffffff");
            switch (test)
            {
                case "test_keyboard_v7_and_unknown_3837_identities_are_never_opened":
                    Set(Descriptor(0x3033, "keyboard-ff70", 3, 0xff70, 0x71), Descriptor(0x3033, "keyboard-ff31", 2, 0xff31, 0x74), Descriptor(0x1016, "v7-config"), Descriptor(0x1016, "v7-ff60", 3, 0xff60, 0x61), Descriptor(0x9999, "unknown-model")); break;
                case "test_known_pid_with_wrong_usage_or_interface_has_no_vendor_fallback":
                    Set(Descriptor(0x100b, "wrong-interface", 1), Descriptor(0x100b, "wrong-usage", 2, 0xff01, 2), Descriptor(0x100b, "sibling-ff0b", 2, 0xff0b, 0x104), Descriptor(0x100b, "wrong-ff70", 3, 0xff70, 0x71), Descriptor(0x100b, "wrong-ff31", 2, 0xff31, 0x74), Descriptor(0x100a, "pro-wrong-usage", 2, 0xff01, 2), Descriptor(0x100a, "pro-sibling-ff0b", 2, 0xff0b, 0x104), Descriptor(0x4018, "wired-wrong-usage", 2, 0xff01, 2)); break;
                case "test_exact_100b_collection_gets_only_the_existing_status_frame":
                    Set(Descriptor(0x100b, "keyboard", 0, 1, 6), Descriptor(0x100b, "sibling-ff0b", 2, 0xff0b, 0x104), Descriptor(0x100b, "wrong-ff31", 2, 0xff31, 0x74), Descriptor(0x100b, "allowed")); break;
                case "test_the_a7_v2_pro_answers_the_same_status_frame": Set(Descriptor(0x100a, "pro-sibling-ff0b", 2, 0xff0b, 0x104), Descriptor(0x100a, "allowed")); break;
                case "test_the_a7_v2_pro_on_its_cable_reports_charging": Set(Descriptor(0x4018, "allowed")); reply = Convert.FromHexString("11f9c8c7e7bffad5fdfbffaafeaaffff"); break;
                case "test_other_3837_products_do_not_hide_the_sourced_mouse": Set(Descriptor(0x3033, "keyboard-ff70", 3, 0xff70, 0x71), Descriptor(0x1016, "v7-config"), Descriptor(0x100b, "allowed")); break;
                case "test_5253_family_still_uses_its_existing_path": Set(Descriptor(0x1020, "allowed", vid: 0x5253)); reply = Convert.FromHexString("11f9acadcefffdfaf8fff6bbffbbffffffffffffff"); break;
                case "test_the_dongle_and_the_cable_share_one_icon":
                    Set(Descriptor(0x100a, "dongle"), Descriptor(0x4018, "cable"));
                    fixture.ReaderOverrides = new() { Collection = (path, _) =>
                    {
                        bool silent = Encoding.ASCII.GetString(path) == "dongle";
                        fixture.OverrideRead(path, silent ? null : Tuple(85, 1, 0x4018, 0));
                        return Task.FromResult<(int, int, int, int)?>(silent ? null : (85, 1, 0x4018, 0));
                    } }; break;
                case "test_a_device_that_vanishes_mid_read_does_not_hide_the_others":
                    Set(Descriptor(0x100a, "gone"), Descriptor(0x1020, "other", vid: 0x5253));
                    fixture.ReaderOverrides = new() { Collection = (path, _) =>
                    {
                        if (Encoding.ASCII.GetString(path) == "gone") { fixture.OverrideRead(path, error: true); throw new IOException("Source disconnect"); }
                        fixture.OverrideRead(path, Tuple(68, false, 0x31, 9)); return Task.FromResult<(int, int, int, int)?>((68, 0, 0x31, 9));
                    } }; break;
                case "test_confirmed_3837_headset_pair_keeps_its_separate_reader":
                    Set(Descriptor(0x6008, "dongle", 0, 0xff00), Descriptor(0x600a, "headset", 0, 0xff90));
                    var calls = new List<(string, int)>();
                    fixture.ReaderOverrides = new() { Headset = (path, pid, _) => { calls.Add((Encoding.ASCII.GetString(path), pid)); return Task.FromResult<(int?, bool)?>((90, false)); }, Collection = (_, _) => throw new InvalidOperationException("Audio received mouse frame") };
                    var audio = Assert.Single(await Poll()); Assert.Equal("headset", audio.Kind); Assert.Equal(new[] { ("dongle", 0x6008), ("headset", 0x600a) }, calls); Assert.Empty(fixture.Steps); return snapshots;
                default: throw new InvalidDataException(sourceTest);
            }
            fixture.Add("allowed", "status").Fixed = reply;
            await Poll(); return snapshots;
        }
        if (sourceTest.StartsWith("test_device_pr215_mchose.HeadsetTest.", StringComparison.Ordinal))
        {
            bool x9 = test.Contains("x9", StringComparison.Ordinal) || test == "test_a_second_ff90_collection_is_never_written_to";
            Set(x9 ? X9Entries() : HeadsetEntries(test != "test_the_status_channel_answers_when_the_audio_frame_is_silent"));
            Collections(!x9);
            if (x9)
            {
                var puck = fixture.At("x9-ff90");
                switch (test)
                {
                    case "test_the_x9_reads_the_measured_reply": puck.Replies.Enqueue(Status55Reply(40)); break;
                    case "test_the_x9_is_only_sent_the_blk_battery_read_on_ff90": break;
                    case "test_a_second_ff90_collection_is_never_written_to":
                        var extra = new Dictionary<string, object?>(X9Entries()[0]) { ["usage_page"] = 0xff90, ["usage"] = 2, ["path"] = EncodedBytes(Encoding.ASCII.GetBytes("x9-ff90-2")) };
                        Set(new[] { extra }.Concat(X9Entries()).ToArray()); Collections(); foreach (var entry in fixture.Entries) fixture.At(PathOf(entry)).Replies.Enqueue(Status55Reply(40)); break;
                    case "test_the_x9_charging_full_and_level_bounds":
                        foreach (var (level, state) in new[] { (0, 2), (100, 4), (64, 3) }) { MainReset(); Collections(); fixture.At("x9-ff90").Replies.Enqueue(Status55Reply(level, state)); Assert.Equal(level, Assert.Single(await Poll()).Level); }
                        return snapshots;
                    case "test_an_asleep_x9_shows_nothing": puck.Replies.Enqueue(Status55Reply(0, 26)); break;
                    case "test_short_garbage_and_out_of_range_x9_replies_are_refused":
                        byte[][] bads = [[0x55, 0x65, 0x28], [0x55, 0x66, 0x28, 2], [0x41, 0x65, 0x28, 2], Enumerable.Repeat((byte)255, 64).ToArray(), Status55Reply(101), Status55Reply(state: 0)];
                        foreach (var bad in bads) { MainReset(); Collections(); var target = fixture.At("x9-ff90"); target.Replies.Enqueue(bad); target.Replies.Enqueue(bad); Assert.Empty(await Poll()); }
                        return snapshots;
                    case "test_an_x9_unplugged_mid_poll_does_not_stop_the_poll":
                        Set(X9Entries().Concat(HeadsetEntries()).ToArray()); Collections(true); fixture.At("x9-ff90").Refuse = false; fixture.At("x9-ff90").ReadError = true;
                        fixture.At("dongle-0-ff00").Refuse = false; fixture.At("dongle-0-ff00").Replies.Enqueue(AudioReply(55)); break;
                    case "test_an_x9_that_cannot_be_opened_shows_nothing": puck.OpenError = true; break;
                    case "test_a_charging_x9_keeps_its_level_greyed_and_its_cable_is_never_opened":
                        puck.Replies.Enqueue(Status55Reply(40)); await Poll(); fixture.Clock.Now += 60;
                        Set(X9Entries().Concat(X9Entries(true)).ToArray()); Collections(); foreach (var entry in fixture.Entries.Where(entry => (int)entry["product_id"]! == 0x6044)) { var target = fixture.At(PathOf(entry)); target.Replies.Enqueue(Status55Reply(state: 3)); target.Replies.Enqueue(Status55Reply(state: 3)); }
                        var cached = Assert.Single(await Poll()); Assert.Equal(40, cached.Level); Assert.False(cached.Online); return snapshots;
                    case "test_the_x9_cable_alone_is_left_alone": Set(X9Entries(true)); Collections(); break;
                    default: throw new InvalidDataException(sourceTest);
                }
            }
            else
            {
                string target = test == "test_a_refusing_collection_does_not_stop_the_next" ? "head-0-ff82" : test == "test_the_dongle_alone_works_on_its_own_page" ? "dongle-0-ff00" : "head-0-ff90";
                if (test == "test_the_status_channel_answers_when_the_audio_frame_is_silent") Collections();
                var puck = fixture.At(target); puck.Refuse = false;
                switch (test)
                {
                    case "test_only_the_two_status_requests_are_ever_written": puck.Replies.Enqueue(AudioReply()); puck.Replies.Enqueue(AudioReply()); break;
                    case "test_the_headset_answers_one_icon_named_for_the_product": puck.Replies.Enqueue(AudioReply()); break;
                    case "test_a_refusing_collection_does_not_stop_the_next": puck.Replies.Enqueue(AudioReply(42)); break;
                    case "test_the_status_channel_answers_when_the_audio_frame_is_silent": puck.Replies.Enqueue([]); puck.Replies.Enqueue([]); puck.Replies.Enqueue(Status55Reply(77, 3)); break;
                    case "test_the_dongle_alone_works_on_its_own_page": puck.Replies.Enqueue(AudioReply(55)); break;
                    case "test_an_asleep_headset_shows_nothing_until_it_has_been_heard": puck.Replies.Enqueue(AudioReply(sleep: 0)); break;
                    case "test_silence_keeps_the_last_level_greyed_out":
                        puck.Replies.Enqueue(AudioReply(90)); await Poll(); fixture.Clock.Now += 60; Collections(); var cached = Assert.Single(await Poll()); Assert.Equal(90, cached.Level); Assert.False(cached.Online); return snapshots;
                    default: throw new InvalidDataException(sourceTest);
                }
            }
            await Poll(); return snapshots;
        }
        if (module == "mchose_kb")
        {
            Set(KeyboardEntries());
            switch (test)
            {
                case "test_another_mchose_vendor_id_is_left_alone": Set(KeyboardEntries(0x5253)); break;
                case "test_only_the_sourced_product_and_exact_command_collection_are_written":
                    foreach (var change in new[] { ("product_id", 0x2002), ("usage_page", 0xff04), ("usage", 1), ("interface_number", 2) })
                    {
                        keyboard = null; Set(KeyboardEntries().Select(entry => new Dictionary<string, object?>(entry) { [change.Item1] = change.Item2 }).ToArray()); await Poll(); Assert.Empty(fixture.Steps);
                    }
                    return snapshots;
                case "test_short_or_refused_writes_do_not_consume_a_stale_input_reply":
                    foreach (int? sent in new int?[] { -1, 0, 19, null })
                    {
                        keyboard = null; var puck = fixture.Add("kb-1-ff02-02", "kb"); puck.WriteOutcome = JsonSerializer.SerializeToElement(sent); var status = Assert.Single(await Poll()); Assert.Null(status.Level); Assert.False(status.Online); Assert.Equal(0, puck.Reads);
                    }
                    return snapshots;
                case "test_an_aula_fa09_collection_is_never_written_to":
                    foreach (int? length in new int?[] { 17, null, 0, 64 })
                    { keyboard = null; fixture.KbOutputLength = length; Set(KeyboardEntries(0x3554, 0xfa09)); Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); }
                    return snapshots;
                case "test_other_compx_receivers_are_left_alone":
                    foreach (var (vid, pid) in new[] { (0x3554, 0xfa0a), (0x3554, 0xf508), (0x41e4, 0xfa09) })
                    { keyboard = null; Set(KeyboardEntries(vid, pid)); Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); }
                    return snapshots;
                default: throw new InvalidDataException(sourceTest);
            }
            await Poll(); return snapshots;
        }
        if (module == "mchose_v9")
        {
            Set(V9Entry()); var puck = fixture.Add("v9", "v9"); puck.Fixed = V9Reply();
            switch (test)
            {
                case "test_291d_385d_is_shown_as_a_headset_at_46": Set(V9Entry(product: "MCHOSE V9 PRO")); break;
                case "test_the_product_string_falls_back_to_the_default_name": break;
                case "test_status_zero_is_charging": break;
                case "test_status_one_does_not_report_charging": puck.Fixed = V9Reply(1); break;
                case "test_status_two_does_not_report_charging": puck.Fixed = V9Reply(2); break;
                case "test_a_non_vendor_collection_is_never_written": Set(V9Entry("audio", 0xb)); break;
                case "test_only_the_vendor_collection_is_opened": Set(V9Entry("audio", 0xb), V9Entry("vendor")); fixture.Add("audio", "v9").Fixed = V9Reply(); fixture.Add("vendor", "v9").Fixed = V9Reply(); break;
                case "test_a_product_outside_the_allowlist_is_left_alone": Set(V9Entry("other", pid: 0x9999)); break;
                case "test_no_reply_is_no_icon": puck.Fixed = null; break;
                case "test_disappearance_during_read_never_changes_transport": puck.ReadError = true; break;
                case "test_disappearance_before_open_sends_no_reports": Set(V9Entry("gone")); break;
                case "test_an_unrelated_write_error_is_not_retried_as_a_feature_report": puck.WriteMode = "raise"; break;
                case "test_failed_output_reports_never_retry_as_feature_reports":
                    foreach (string mode in new[] { "raise", "-1", "valueerror" })
                    foreach (string error in new[] { "WriteFile: (0x00000001) Incorrect function.", "device disconnected", "access denied" })
                    {
                        // Error text is source input but omitted by the frozen oracle;
                        // all nine source calls execute, with three distinct wire keys.
                        _ = error; v9 = null; var target = fixture.Add("v9", "v9"); target.Fixed = V9Reply(); target.WriteMode = mode; Assert.Empty(await Poll()); Assert.Equal(0, target.Reads);
                    }
                    return snapshots;
                default: throw new InvalidDataException(sourceTest);
            }
            await Poll(); return snapshots;
        }
        if (test == "test_the_mouse_provider_leaves_a_v9_alone")
        { Set(Entry(0x291d, 0x385d, "hs", 0, 0xff90, 1, "MCHOSE V9 Pro")); Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); return snapshots; }
        throw new InvalidDataException(sourceTest);
    }
}
