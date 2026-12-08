using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class CorsairAdapters
{
    internal sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);

    /// <summary>Named Python fixtures supply every input; Expected and recorded transport are never execution inputs.</summary>
    internal static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last();
        var fixture = new Fixture(); var snapshots = new List<Snapshot>();
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool diagnostic = false, bool oracle = true)
        {
            fixture.Steps.Clear(); fixture.Enumerations = 0;
            var provider = new CorsairProvider(fixture, fixture.Clock, fixture, fixture.Clock.Tick);
            var statuses = diagnostic ? await provider.PollDiagnosticAsync(allowSoftwareModeWrites: true) : await provider.PollAsync();
            Assert.Equal(1, fixture.Enumerations); Assert.Equal(fixture.Opens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), statuses, fixture.EnumerationContext(), oracle));
            return statuses;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        void None(IReadOnlyList<DeviceStatus> statuses) => Assert.Empty(statuses);

        if (sourceTest.StartsWith("test_device_pr176_corsair.VoidPollTest.", StringComparison.Ordinal))
        {
            // FakeClock resets for every source self.poll, and every observation
            // of monotonic advances by .3s. No real clock or environment is used.
            Set(LegacyEntries()); fixture.Clock.MonotonicStep = 0.3;
            var puck = fixture.Add("void-iface4-0001", "legacy", LegacyBattery(553)); puck.Heartbeat = Heartbeat();
            bool diagnostic = IsDiagnosticSourceFixture(sourceTest);
            switch (test)
            {
                case "test_missing_control_collection_never_opens_unrelated_hid_in_probe_or_poll":
                    foreach (bool probe in new[] { false, true })
                    foreach (var (iface, page, usage) in new[] { (3, 0xff42, 1), (4, 0xff42, 2), (4, 1, 2), (4, 0xff13, 1) })
                    {
                        fixture.Clock.Now = 1000; Set(Entry(0x2a08, "unrelated", iface, page, usage));
                        None(await Poll(probe)); Assert.Empty(fixture.Steps);
                    }
                    return snapshots;
                case "test_control_usage_is_selected_even_when_notice_channel_comes_first": Set(LegacyEntries().Reverse().ToArray()); break;
                case "test_silence_gives_no_reading_and_the_plain_note": puck.Heartbeat = null; break;
                case "test_a_receiver_that_wants_the_65_byte_shape_falls_back": puck.RidOnly = true; break;
                case "test_the_probe_still_returns_a_level_when_the_device_answers": puck.Replies = new([LegacyBattery(120)]); break;
                case "test_the_probe_logs_the_writes_the_timings_and_the_junk_frame":
                    var junk = Pad([1, 1, 6], 32); puck.Replies = new([junk, junk, junk]); break;
                case "test_a_listen_frame_is_logged_with_its_clock":
                    puck.Heartbeat = null; puck.Replies.Clear(); puck.Listen.Enqueue(Pad([3, 1, 0, 0xf, 0, 0x29, 2], 64)); break;
                case "test_the_probe_logs_caps_for_every_collection":
                    puck.Heartbeat = null; puck.Replies.Clear(); fixture.Caps["void-iface4-0001"] = new(64, 65, 65);
                    fixture.Caps["void-iface4-0002"] = null; fixture.Caps["void-iface3-ff13"] = new(64, 0, 32); break;
                case "test_probe_never_writes_to_notice_channel_or_caps_sized_frame":
                    puck.RefuseAll = true; puck.Heartbeat = null; puck.Replies.Clear();
                    fixture.Caps["void-iface4-0001"] = new(64, 63, 65); fixture.Caps["void-iface4-0002"] = new(64, 65, 65); break;
                case "test_a_refused_heartbeat_write_is_said_to_be_refused": puck.RefuseAll = true; puck.Heartbeat = null; puck.Replies.Clear(); break;
                case "test_the_frames_go_out_in_the_shape_windows_accepts":
                case "test_the_level_is_read_and_the_tray_windows_stay_short":
                case "test_the_normal_poll_never_asks_for_caps": break;
                default: throw new InvalidDataException("Unknown legacy source fixture: " + sourceTest);
            }
            if (diagnostic && test is not ("test_the_probe_logs_caps_for_every_collection" or "test_probe_never_writes_to_notice_channel_or_caps_sized_frame"))
                foreach (var entry in fixture.Entries) fixture.Caps[PathOf(entry)] = new(64, 65, 65);
            var result = await Poll(diagnostic);
            if (test == "test_the_normal_poll_never_asks_for_caps") Assert.Empty(fixture.CapsReads);
            if (!diagnostic) Assert.All(fixture.Steps.Where(step => step.Operation == HidReplayOperation.Write), step =>
            {
                var packet = step.Request!; var payload = packet.Length == 65 ? packet[1..] : packet;
                Assert.Equal(2, payload[2]); // Never software mode during an ordinary poll.
            });
            if (test == "test_the_probe_still_returns_a_level_when_the_device_answers") Reading(result, "corsair:2a08", 12);
            return snapshots;
        }
        if (sourceTest.StartsWith("test_device_void_elite.VoidEliteTest.", StringComparison.Ordinal))
        {
            Set(VoidEntries()); var puck = fixture.Add("vendor", "void", VoidReply());
            switch (test)
            {
                case "test_missing_vendor_pair_never_writes_to_other_collections":
                    foreach (var (page, usage) in new[] { (12, 1), (0xff00, 1), (0xffc5, 2) })
                    { Set(Entry(0xa55, "other", 3, page, usage, "Hid Interface", false)); None(await Poll()); Assert.Empty(fixture.Steps); }
                    return snapshots;
                case "test_silent_vendor_pair_never_falls_back_to_sibling_usage":
                    Set(Entry(0xa55, "sibling", 3, 0xffc5, 2, "Hid Interface", false), Entry(0xa55, "control", 3, 0xffc5, 1, "Hid Interface", false));
                    fixture.Add("control", "void").Silent = true; None(await Poll()); return snapshots;
                case "test_a_silent_receiver_shows_nothing": puck.Silent = true; break;
                case "test_an_empty_receiver_shows_nothing": puck.Replies = new([VoidReply(status: 0)]); break;
                case "test_a_foreign_frame_is_skipped": puck.Replies = new([[0x11, 0, 0x32, 0xb1, 1], VoidReply()]); break;
                case "test_only_the_vendor_page_is_asked": break;
                case "test_the_microphone_flag_is_masked_off": puck.Replies = new([VoidReply(0x80 | 50)]); break;
                case "test_the_reported_level_is_shown": puck.Replies = new([VoidReply(75)]); break;
                case "test_a_charging_status_sets_the_flag": puck.Replies = new([VoidReply(50, 4)]); break;
                default: throw new InvalidDataException("Unknown Void Elite source fixture: " + sourceTest);
            }
            await Poll(); return snapshots;
        }
        if (sourceTest == "test_corsair.SabreV3PollTest.test_failed_or_short_write_and_read_error_close_without_other_commands")
        {
            // Source loops receiver/cable and write/short-write/read failures.
            // index.rejected_calls records real-clock hazards after accepted writes;
            // only the two write exceptions have frozen poll oracles. Execute all
            // six calls, then project those fixed source failure ordinals.
            foreach (bool cable in new[] { false, true })
            foreach (string failure in new[] { "write", "short write", "read" })
            {
                Set(SabreEntry(cable)); var puck = fixture.Add(cable ? "cable" : "receiver", "sabre"); puck.Failure = failure;
                None(await Poll(oracle: failure == "write")); Assert.Equal(1, puck.Writes);
            }
            return snapshots;
        }
        if (sourceTest.StartsWith("test_corsair.BragiPollTest.", StringComparison.Ordinal))
        {
            switch (test)
            {
                case "test_a_spent_budget_skips_the_remaining_collections":
                    fixture.Clock.Now = 0; fixture.Clock.MonotonicStep = 10;
                    Set(Entry(0x1b7f, "c1", 1, 0xff42, 1), Entry(0x1b7f, "c2", 2, 0xff42, 1));
                    None(await Poll()); Assert.Empty(fixture.Steps); return snapshots;
                case "test_the_answer_window_is_a_time_window":
                    fixture.Clock.Now = 0; fixture.Clock.MonotonicStep = 2; Set(Entry(0x1b7f, "d", 1, 0xff42, 1));
                    var record = Pad([0, 0x12, 0], 64); var busy = fixture.Add("d", "bragi", record);
                    None(await Poll()); Assert.Equal(5, busy.Reads); Assert.Equal(1, busy.Writes); return snapshots;
                case "test_switched_off_hs80_on_usb_stays_visible_with_charging_animation":
                    Set(Entry(0xa6a, "hs80-off", 0, 0xff58, 1, "CORSAIR HS80 RGB Wireless Gaming Headset"));
                    Reading(await Poll(), "corsair:hs80", null, true); return snapshots;
                case "test_wireless_battery_uses_cable_charge_state_when_usb_is_connected":
                    Set(Entry(0xa6a, "hs80-off", 0, 0xff58, 1), Entry(0xa6b, "hs80-receiver", 3, 0xff42, 1));
                    fixture.Add("hs80-receiver", "hs80", Hs80Reply(640, 1)); Reading(await Poll(), "corsair:hs80", 64, true); return snapshots;
                case "test_wireless_hs80_receiver_queries_the_headset_endpoint":
                    Set(Entry(0xa6b, "hs80-receiver", 3, 0xff42, 1, "CORSAIR HS80 RGB Wireless Gaming Receiver"));
                    fixture.Add("hs80-receiver", "hs80", Hs80Reply(640, 1)); Reading(await Poll(), "corsair:hs80", 64); return snapshots;
                case "test_hs80_usb_takes_priority_over_receiver_without_duplicate_icon":
                    Set(Entry(0xa69, "hs80-usb", 3, 0xff42, 1), Entry(0xa6b, "hs80-receiver", 3, 0xff42, 1));
                    fixture.Add("hs80-usb", "hs80", Hs80Reply()); fixture.Add("hs80-receiver", "hs80", Hs80Reply(640, 1));
                    Reading(await Poll(), "corsair:hs80", 97, true); Assert.Equal(new[] { "hs80-usb" }, fixture.OpenedPaths); return snapshots;
                case "test_hs80_receiver_is_used_when_usb_does_not_answer":
                    Set(Entry(0xa69, "hs80-usb", 3, 0xff42, 1), Entry(0xa6b, "hs80-receiver", 3, 0xff42, 1));
                    fixture.Add("hs80-usb", "hs80").Silent = true; fixture.Add("hs80-receiver", "hs80", Hs80Reply(640, 1)); Reading(await Poll(), "corsair:hs80", 64, true); return snapshots;
                case "test_hs80_ignores_invalid_reply_before_valid_battery":
                    foreach (var invalid in new byte[][] { Hs80Reply(channel: 1), Hs80Reply(command: 0x13), Hs80Reply(status: 1), Hs80Reply(1001), [1, 0] })
                    {
                        Set(Entry(0xa69, "hs80-usb", 3, 0xff42, 1));
                        fixture.Add("hs80-usb", "hs80", Enumerable.Repeat(Hs80Reply(200), 4).Append(invalid).Append(Hs80Reply()).ToArray()); Reading(await Poll(), "corsair:hs80", 97, true);
                    }
                    return snapshots;
                case "test_unanswering_hs80_receiver_does_not_create_an_icon":
                    Set(Entry(0xa6b, "hs80-receiver", 3, 0xff42, 1)); fixture.Add("hs80-receiver", "hs80").Silent = true; None(await Poll()); return snapshots;
                case "test_unanswering_hs80_usb_keeps_unknown_charging_icon":
                    Set(Entry(0xa69, "hs80-usb", 3, 0xff42, 1)); fixture.Add("hs80-usb", "hs80").Silent = true; Reading(await Poll(), "corsair:hs80", null, true); return snapshots;
                case "test_directly_connected_hs80_usb_is_detected":
                    Set(Entry(0xa69, "hs80-usb", 3, 0xff42, 1, "Corsair HS80 RGB Wireless")); fixture.Add("hs80-usb", "hs80", Hs80Reply()); Reading(await Poll(), "corsair:hs80", 97, true); return snapshots;
            }
        }
        throw new InvalidDataException("Unreconstructed Corsair source fixture: " + sourceTest);
    }
    private static DeviceStatus Reading(IReadOnlyList<DeviceStatus> statuses, string key, int? level, bool charging = false)
    {
        var status = Assert.Single(statuses); Assert.Equal(key, status.Key); Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.True(status.Online); return status;
    }
    private static string PathOf(Dictionary<string, object?> entry) => System.Text.Encoding.ASCII.GetString(Bytes(JsonSerializer.SerializeToElement(entry["path"])));
}
