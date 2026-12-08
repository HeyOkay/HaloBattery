using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class VendorReceiverSelectorsAdapters
{
    private static async Task<IReadOnlyList<Snapshot>> RunInphicScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("inphic"); var provider = new InphicProvider(f, f.Clock); var snapshots = new List<Snapshot>();
        f.Entries = InphicEntries();
        void Columns(byte[][]? replies = null, string? answer = null)
        {
            f.Queues = f.Entries.ToDictionary(PathOf, _ => new Queue<byte[]>(), StringComparer.Ordinal);
            if (answer is not null) f.Queues[answer] = new(replies ?? []);
        }
        void Status(params byte[][] replies) => Columns(replies, UsagePath(f.Entries, 10, 0));
        async Task Poll()
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); f.CaptureCandidateReturns(); Assert.Equal(f.Opens, f.Closes); snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), true));
        }
        switch (test)
        {
            case "test_the_attack_shark_receiver_reads_its_own_frame": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x55, level: 31)); await Poll(); break;
            case "test_the_r1_receivers_frame_reads_its_own_level": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x10, level: 9)); await Poll(); break;
            case "test_the_x3_max_receiver_reads_its_own_frame": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x4e, level: 30, shortFrame: true)); await Poll(); break;
            case "test_both_receivers_present_read_side_by_side": f.Entries = InphicEntries().Concat(InphicEntries(0xfa60, "as")).ToArray(); Columns(); f.Queues["kp-2-000a-00"] = new(new[] { InphicFrame() }); f.Queues["as-2-000a-00"] = new(new[] { InphicFrame(0x55, level: 31) }); await Poll(); break;
            case "test_the_charging_frame_then_a_level_frame_reads_75_charging_false": Status(InphicFrame(0x93, 3, 0)); await Poll(); Status(InphicFrame()); await Poll(); break;
            case "test_the_x3_max_keeps_its_level_on_the_cable": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x4e, level: 30, shortFrame: true)); await Poll(); Status(InphicFrame(0x4e, 2, 67)); await Poll(); break;
            case "test_the_diagnostics_keep_the_recent_frames": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x4e, 2, 67)); await Poll(); break;
            case "test_a_charging_frame_does_not_hide_a_level_frame_behind_it": f.Entries = InphicEntries(0xfa60, "as"); Status(InphicFrame(0x4e, 3, 30, true), InphicFrame(0x4e, level: 30, shortFrame: true)); await Poll(); break;
            case "test_the_charging_frame_keeps_the_last_level": Status(InphicFrame()); await Poll(); Status(InphicFrame(0x93, 3, 0)); await Poll(); break;
            case "test_the_full_frame_shows_100_while_charging": Status(InphicFrame(0x99, 2, 0)); await Poll(); break;
            case "test_the_collection_that_delivers_is_remembered_and_alone_is_enough": Status(InphicFrame()); await Poll(); await Poll(); break;
            case "test_a_missed_poll_keeps_the_level_lit_for_a_while": case "test_a_longer_silence_greys_the_icon": case "test_silence_after_the_keep_window_drops_the_device":
                Status(InphicFrame()); await Poll(); f.Clock.Now += test == "test_a_missed_poll_keeps_the_level_lit_for_a_while" ? 60 : test == "test_a_longer_silence_greys_the_icon" ? 150 : 301; Columns(); await Poll(); break;
            case "test_a_gone_device_is_swept_for_again_on_all_collections": Status(InphicFrame()); await Poll(); f.Clock.Now += 601; Columns([InphicFrame(0x90, level: 80)], UsagePath(f.Entries, 0xff00, 1)); await Poll(); break;
            case "test_an_overnight_silence_does_not_sweep_every_poll": Status(InphicFrame()); await Poll(); Columns(); f.Clock.Now += 150; await Poll(); f.Clock.Now += 500; await Poll(); await Poll(); break;
            case "test_a_never_seen_mouse_listens_on_the_status_collection_every_poll": Columns(); await Poll(); f.Clock.Now += 59; await Poll(); f.Clock.Now += 2; await Poll(); await Poll(); break;
            case "test_a_heartbeat_without_a_level_refreshes_the_clock": Status(InphicFrame()); await Poll(); f.Clock.Now += 80; Status(InphicFrame(0x93, 3, 0)); await Poll(); f.Clock.Now += 40; Columns(); await Poll(); break;
            case "test_silence_on_the_first_poll_gives_nothing": Columns(); await Poll(); break;
            case "test_no_dongle_gives_nothing": f.Entries = []; Columns(); await Poll(); break;
            case "test_other_pids_are_ignored": f.Entries = InphicEntries(); foreach (var e in f.Entries) e["product_id"] = 0xfa66; Status(InphicFrame()); await Poll(); break;
            case "test_the_announced_level_is_read_without_writing_anything": case "test_the_mouse_and_keyboard_collections_are_never_opened": case "test_the_first_delivering_collection_wins_and_stops_the_sweep": Status(InphicFrame()); await Poll(); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return snapshots;
    }
}
