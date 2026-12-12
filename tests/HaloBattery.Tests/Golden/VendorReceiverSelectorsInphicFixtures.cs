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
            var before = provider.SnapshotState();
            f.Steps.Clear(); f.Enumerations.Clear(); var result = await provider.PollAsync(); f.CaptureCandidateReturns(before); Assert.Equal(f.Opens, f.Closes); snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), true));
        }
        // test_device_pr181_inphic (#691, PR #715 review): the IN6 on its fa60 receiver and on
        // its fa41 charging cable; frames are the test's five-byte captures.
        var rx = InphicEntries(0xfa60, "as"); const string RxStatus = "as-2-000a-00", CableStatus = "wd-2-000a-00";
        var cableEntries = InphicEntries(0xfa41, "wd"); foreach (var e in cableEntries) e["product_string"] = "USB Gaming Mouse";
        byte[] In6Level67 = InphicFrame(0x41, 1, 0x43, true), In6Cable = InphicFrame(0x41, 3, 0x3b, true), X11At95 = InphicFrame(0x55, 1, 0x5f, true);
        void Both(byte[][] rxReplies, byte[][] cableReplies)
        { f.Entries = rx.Concat(cableEntries).ToArray(); Columns(); f.Queues[RxStatus] = new(rxReplies); f.Queues[CableStatus] = new(cableReplies); }
        string Header() => string.Join("\n", provider.Diagnostics);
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
            case "test_the_x11_revision_with_model_0x07_reads": f.Entries = rx; Status(InphicFrame(0x07, 1, 0x5f, true)); await Poll(); Assert.Equal("Attack Shark X11", Assert.Single(snapshots[^1].Statuses).Name); break;
            case "test_the_inphic_in6_with_model_0x41_reads": f.Entries = rx; Status(InphicFrame(0x41, 1, 0x30, true)); await Poll(); Assert.Equal("Inphic IN6", Assert.Single(snapshots[^1].Statuses).Name); break;
            case "test_the_in6_on_its_cable_shows_charging_on_the_receivers_icon":
                f.Entries = cableEntries; Columns([In6Cable], CableStatus); await Poll();
                var wired = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", "Inphic IN6", (int?)null, true, true), (wired.Key, wired.Name, wired.Level, wired.Charging, wired.Online)); break;
            case "test_the_receivers_level_stays_while_the_in6_charges_then_clears":
                Both([In6Level67], []); f.Entries = rx; await Poll(); Assert.Equal(67, Assert.Single(snapshots[^1].Statuses).Level);
                f.Queues[CableStatus] = new(new[] { In6Cable }); f.Clock.Now += 30; f.Entries = cableEntries; await Poll();
                var charging = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", 67, true), (charging.Key, charging.Level, charging.Charging));
                f.Clock.Now += 30; f.Entries = rx; await Poll(); var back = Assert.Single(snapshots[^1].Statuses); Assert.Equal((67, false), (back.Level, back.Charging)); break;
            case "test_the_name_stays_while_the_cable_is_in_and_the_receiver_is_silent":
                Both([], []);
                for (int n = 0; n < 3; n++)
                {
                    f.Queues[CableStatus] = new(new[] { In6Cable }); f.Clock.Now += 5; await Poll();
                    var named = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", "Inphic IN6", true), (named.Key, named.Name, named.Charging));
                }
                Assert.Contains("[Inphic] pid=fa60 'Inphic IN6'", Header(), StringComparison.Ordinal); break;
            case "test_the_cable_id_only_takes_the_in6s_model_code": f.Entries = cableEntries; Columns([InphicFrame(0x55, level: 31)], CableStatus); await Poll(); Assert.Empty(snapshots[^1].Statuses); break;
            case "test_receiver_and_cable_together_make_one_icon_and_charging_wins":
                Both([In6Level67], [In6Cable]); await Poll(); var one = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", 67, true), (one.Key, one.Level, one.Charging)); break;
            case "test_a_different_fa60_mouse_and_a_wired_in6_stay_two_icons":
                Both([X11At95], [In6Cable]); await Poll();
                f.Queues[RxStatus] = new(new[] { X11At95 }); f.Queues[CableStatus] = new(new[] { In6Cable }); f.Clock.Now += 5; await Poll();
                foreach (var row in snapshots)
                    Assert.Equal(new[] { ("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", (int?)95, false), ("inphic:fa41", "Inphic IN6", null, true) }, row.Statuses.Select(s => (s.Key, s.Name, s.Level, s.Charging)));
                break;
            case "test_an_unplugged_x11_does_not_decide_the_in6s_icon":
                Both([X11At95], []); f.Entries = rx; await Poll(); Assert.Equal(95, Assert.Single(snapshots[^1].Statuses).Level);
                foreach (var replies in new[] { Array.Empty<byte[]>(), new[] { In6Cable } }) { f.Queues[CableStatus] = new(replies); f.Clock.Now += 5; f.Entries = cableEntries; await Poll(); }
                Assert.Empty(snapshots[1].Statuses); var cableIcon = Assert.Single(snapshots[2].Statuses); Assert.Equal(("inphic:fa60", "Inphic IN6", (int?)null, true), (cableIcon.Key, cableIcon.Name, cableIcon.Level, cableIcon.Charging));
                f.Queues[RxStatus] = new(new[] { In6Level67 }); f.Clock.Now += 5; f.Entries = rx; await Poll();
                var home = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", "Inphic IN6", (int?)67, false), (home.Key, home.Name, home.Level, home.Charging)); break;
            case "test_a_kept_level_is_not_reused_by_another_models_charging_frame":
                f.Entries = rx; Status(In6Level67); await Poll(); f.Queues[RxStatus] = new(new[] { InphicFrame(0x55, 3, 0x5f, true) }); f.Clock.Now += 5; await Poll();
                var other = Assert.Single(snapshots[^1].Statuses); Assert.Equal(("inphic:fa60", "Attack Shark X11 / R1 / X3 Max", (int?)null, true), (other.Key, other.Name, other.Level, other.Charging)); break;
            case "test_the_diagnostics_header_names_the_model_once_seen":
                f.Entries = rx; Status(In6Level67, In6Level67); await Poll(); await Poll(); Assert.Contains("[Inphic] pid=fa60 'Inphic IN6'", Header(), StringComparison.Ordinal); break;
            case "test_no_dongle_gives_nothing": f.Entries = []; Columns(); await Poll(); break;
            case "test_other_pids_are_ignored": f.Entries = InphicEntries(); foreach (var e in f.Entries) e["product_id"] = 0xfa66; Status(InphicFrame()); await Poll(); break;
            case "test_the_announced_level_is_read_without_writing_anything": case "test_the_mouse_and_keyboard_collections_are_never_opened": case "test_the_first_delivering_collection_wins_and_stops_the_sweep": Status(InphicFrame()); await Poll(); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return snapshots;
    }
}
