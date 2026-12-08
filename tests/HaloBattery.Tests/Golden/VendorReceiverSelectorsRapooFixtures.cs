using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class VendorReceiverSelectorsAdapters
{
    private static async Task<IReadOnlyList<Snapshot>> RunRapooScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("rapoo"); var provider = new RapooProvider(f, f.Clock); var snapshots = new List<Snapshot>();
        async Task Poll(bool oracle = true)
        {
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); f.CaptureCandidateReturns(); Assert.Equal(f.Opens, f.Closes); snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), oracle));
        }
        if (sourceTest.StartsWith("test_rapoo_vt9pro.", StringComparison.Ordinal))
        {
            Assert.Equal("test_silence_and_read_disappearance_keep_grey_cache_but_unplug_clears_it", test);
            var item = Entry(0x185a, "vt9pro", 0xff00, 2, 1, "Rapoo Gaming Device", 0x24ae); f.Entries = [item]; f.Queues["vt9pro"] = new(new[] { Convert.FromHexString("BBB04220030164") });
            // RoutedDevice __getattr__ transport delegation is not replayable by
            // frozen exporter; only the full-unplug fourth call has an oracle.
            await Poll(false); Assert.Equal(100, Assert.Single(snapshots[^1].Statuses).Level);
            f.Queues["vt9pro"].Clear(); await Poll(false); Assert.False(Assert.Single(snapshots[^1].Statuses).Online);
            f.ReadErrors.Add("vt9pro"); await Poll(false); Assert.Equal(100, Assert.Single(snapshots[^1].Statuses).Level);
            f.ReadErrors.Clear(); f.Entries = []; await Poll(); Assert.Empty(snapshots[^1].Statuses);
            f.Entries = [item]; f.Queues["vt9pro"] = new(); await Poll(false); Assert.Empty(snapshots[^1].Statuses); return snapshots;
        }
        f.Entries = RapooEntries();
        void Columns() => f.Queues = f.Entries.ToDictionary(PathOf, _ => new Queue<byte[]>(), StringComparer.Ordinal);
        void First(byte[]? frame = null)
        { Columns(); f.Queues[UsagePath(f.Entries, 0xff00, 2)] = new(new[] { frame ?? RapooFrame() }); }
        switch (test)
        {
            case "test_the_mouse_receiver_is_read_listen_only": First(); await Poll(); break;
            case "test_the_vt9_pro_v2_is_read_on_the_same_exchange": f.Entries = RapooEntries(0x14a9, "vt9"); First(); await Poll(); break;
            case "test_the_keyboard_is_read_listen_only": f.Entries = RapooEntries(0x4824, "kb", true); First(RapooFrame(true, level: 84)); await Poll(); break;
            case "test_the_keyboard_on_its_cable_reads_under_the_same_icon":
            case "test_the_keyboard_receiver_reads_under_the_same_icon": f.Entries = RapooEntries(0x1924, "kbrecv", true); First(RapooFrame(true, level: 84)); await Poll(); break;
            case "test_junk_before_the_keyboards_frame_is_skipped": f.Entries = RapooEntries(0x4824, "kb", true); First(); var variant = RapooFrame(true, level: 84); variant[1] = 0xa0; f.Queues[UsagePath(f.Entries, 0xff00, 2)] = new(new[] { variant, RapooFrame(true, level: 84) }); await Poll(); break;
            case "test_both_devices_get_their_own_icon": var receiver = RapooEntries(); var keyboard = RapooEntries(0x4824, "kb", true); f.Entries = receiver.Concat(keyboard).ToArray(); Columns(); f.Queues[UsagePath(receiver, 0xff00, 2)] = new(new[] { RapooFrame() }); f.Queues[UsagePath(keyboard, 0xff00, 2)] = new(new[] { RapooFrame() }); await Poll(); break;
            case "test_the_mouse_on_its_cable_reads_under_the_same_icon": f.Entries = RapooEntries(0x4613, "cable"); First(); await Poll(); break;
            case "test_a_cable_reading_carries_the_charging_state": f.Entries = RapooEntries(0x4613, "cable"); First(RapooFrame(state: 2, level: 80)); await Poll(); break;
            case "test_one_icon_when_both_ids_answer_and_charging_wins": var recv = RapooEntries(); var cable = RapooEntries(0x4613, "cable"); f.Entries = recv.Concat(cable).ToArray(); Columns(); f.Queues[UsagePath(recv, 0xff00, 2)] = new(new[] { RapooFrame() }); f.Queues[UsagePath(cable, 0xff00, 2)] = new(new[] { RapooFrame(state: 2, level: 80) }); await Poll(); break;
            case "test_junk_before_the_frame_is_skipped": First(); f.Queues[UsagePath(f.Entries, 0xff00, 2)] = new(new[] { Convert.FromHexString("060201D007D0070164"), RapooFrame(state: 0), RapooFrame() }); await Poll(); break;
            case "test_a_vendor_collection_beyond_the_first_two_answers": Columns(); f.Queues[UsagePath(f.Entries, 0xff00, 15)] = new(new[] { RapooFrame() }); await Poll(); break;
            case "test_the_answered_collection_is_tried_first_next_poll": Columns(); f.Queues[UsagePath(f.Entries, 0xff00, 14)] = new(new[] { RapooFrame() }); await Poll(); await Poll(); break;
            case "test_silence_keeps_the_last_level_greyed_out": case "test_silence_after_the_keep_window_drops_the_device": First(); await Poll(); f.Clock.Now += test == "test_silence_keeps_the_last_level_greyed_out" ? 60 : 301; Columns(); await Poll(); break;
            case "test_no_reading_yet_gives_nothing": case "test_a_full_scan_is_cheaper_after_its_first_collection": Columns(); await Poll(); break;
            case "test_no_device_gives_nothing": f.Entries = []; Columns(); await Poll(); break;
            case "test_a_quiet_device_is_not_fully_rescanned_every_poll": Columns(); await Poll(); await Poll(); break;
            case "test_a_quiet_device_is_fully_rescanned_occasionally": Columns(); for (int i = 0; i < 6; i++) await Poll(); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return snapshots;
    }
}
