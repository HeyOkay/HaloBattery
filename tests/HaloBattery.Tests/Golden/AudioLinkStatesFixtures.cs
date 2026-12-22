using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AudioLinkStatesAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture(module); var snapshots = new List<Snapshot>();
        IDeviceProvider provider = module switch { "audeze" => new AudezeProvider(f, f.Clock, f), "fractal" => new FractalProvider(f, f.Clock, f), "jabra" => new JabraProvider(f, f.Clock), _ => throw new InvalidDataException(sourceTest) };
        async Task Poll(bool oracle = true, int audezeWrites = 0)
        {
            f.Steps.Clear(); f.Enumerations.Clear(); f.Clock.Sleeps.Clear(); int before = f.ControlReads;
            f.ExpectedAudezeWrites = new(audezeWrites switch { 0 => Array.Empty<byte[]>(), 1 => new[] { AudezeRequests[13] }, 20 => AudezeRequests, 21 => new[] { AudezeRequests[13] }.Concat(AudezeRequests).ToArray(), _ => throw new InvalidDataException("Unspecified original request sequence") });
            var result = await provider.PollAsync(); Assert.Equal(f.Opens, f.Closes); Assert.Empty(f.ExpectedAudezeWrites);
            if (module == "audeze")
            {
                int expectedControls = audezeWrites == 0 ? 0 : audezeWrites == 21 ? 25 : audezeWrites + 2;
                Assert.Equal(expectedControls, f.ControlReads - before); Assert.Equal(expectedControls, f.Clock.Sleeps.Count); Assert.All(f.Clock.Sleeps, seconds => Assert.Equal(.06, seconds));
            }
            snapshots.Add(new(f.Steps.ToArray(), result.ToArray(), JsonSerializer.SerializeToElement(f.Enumerations), oracle));
        }
        if (module == "audeze")
        {
            f.Entries = AudezeEntries(); f.Test = test;
            switch (test)
            {
                // The original non-fake-clock stuck tests lose their first outage
                // and successful real-time calls to exporter hazards. Execute ALL
                // source cycles anyway, accepting only literal source ordinals.
                case "test_second_stuck_poll_shows_the_hint": await Poll(false, 21); await Poll(true, 20); Assert.Equal("state.audeze_stuck", Assert.Single(snapshots[^1].Statuses).UiMessage); break;
                // Deliberate difference: C# keeps a linked headset's last level for 300 s after its last answer (live
                // for the first 90 s, then greyed), so the dongle sharing its one input slot with Audeze's own app
                // doesn't drop or flicker the icon; Python showed nothing. Only the last poll changes (stuck once more
                // right after the level 80): it now returns that 80, live as it is within the 90 s grace (test build 2:
                // greyed), instead of no row. It has no golden oracle (exporter-lost cycle), so the recorded traces and
                // statuses are unchanged.
                case "test_replug_brings_the_level_back_under_the_same_key":
                    await Poll(false, 21); await Poll(true, 20); f.Stuck = false; await Poll(false, 20); Assert.Equal(80, Assert.Single(snapshots[^1].Statuses).Level); f.Stuck = true; await Poll(false, 21);
                    var kept = Assert.Single(snapshots[^1].Statuses); Assert.Equal(80, kept.Level); Assert.True(kept.Online); Assert.False(kept.Asleep); break;
                case "test_switched_off_headset_is_not_called_stuck": f.Entries = AudezeEntries("Audeze Maxwell Dongle", 0x4b19); await Poll(false); await Poll(); break;
                case "test_the_xbox_dongle_string_counts_as_switched_off": f.Entries = AudezeEntries("Audeze Maxwell XBOX Dongle"); await Poll(false); await Poll(); break;
                case "test_zero_right_after_power_on_is_not_a_reading":
                    f.Stuck = false; f.Level = 0; await Poll(audezeWrites: 1); Assert.True(((AudezeProvider)provider).Pending); f.Clock.Now += 3; f.Level = 80; await Poll(audezeWrites: 1); Assert.False(((AudezeProvider)provider).Pending); break;
                case "test_zero_after_the_grace_period_is_believed":
                    f.Stuck = false; f.Level = 0; await Poll(audezeWrites: 1); f.Clock.Now += 91; await Poll(audezeWrites: 1); Assert.Equal(0, Assert.Single(snapshots[^1].Statuses).Level); break;
                case "test_switching_off_and_on_starts_a_new_grace_period":
                    f.Stuck = false; await Poll(audezeWrites: 1); f.Clock.Now += 600; f.Entries = []; await Poll(); f.Entries = AudezeEntries(); f.Level = 0; f.Clock.Now += 60; await Poll(audezeWrites: 1); Assert.True(((AudezeProvider)provider).Pending); break;
                case "test_a_real_level_is_shown_at_once": f.Stuck = false; f.Level = 55; await Poll(audezeWrites: 1); break;
                case "test_missing_exact_control_usage_never_sends_the_sequence":
                    foreach (var (page, usage) in new[] { (0xff00, 1), (0xff13, 2), (12, 1) })
                    {
                        provider = new AudezeProvider(f, f.Clock, f); f.Entries = [Entry(0x4b19, "dongle", page, usage, 0, "Audeze Maxwell HID", "0000000000000000")]; await Poll(); Assert.Null(Assert.Single(snapshots[^1].Statuses).Level);
                    }
                    break;
                case "test_inferred_xbox_cable_is_not_a_request_target": f.Entries = [Entry(0x4b1e, "dongle", 0xff13, 1, 0, "Audeze Maxwell HID", "0000000000000000")]; await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else if (module == "jabra")
        {
            f.Entries = JabraEntries();
            void Replies(params byte[][] data) => f.Replies = new(data);
            switch (test)
            {
                case "test_the_headset_is_read_through_the_vendor_collection": Replies(Battery(0x20, 4, 21), JabraName(0x21, "Jabra Evolve2 65")); await Poll(); break;
                case "test_the_name_is_asked_once": Replies(Battery(0x20, 4, 21), JabraName(0x21, "Jabra Evolve2 65"), Battery(0x22, 5, 22)); await Poll(); await Poll(); Assert.Equal(3, f.Written.Count); break;
                case "test_events_before_the_reply_are_skipped": Replies(Battery(0x20, 4, 55), JabraName(0x21, "Jabra Evolve2 85")); f.Noise = new(new[] { Frame("05 00 04 7f c8 12 10 01 00") }); await Poll(); break;
                case "test_a_switched_off_headset_shows_no_icon": Replies(Nak(0x20)); await Poll(); Replies(); await Poll(); break;
                case "test_no_name_falls_back_to_the_dongle": Replies(Battery(0x20, 0, 70), Nak(0x21)); await Poll(); break;
                case "test_other_jabra_devices_are_left_alone": f.Entries = JabraEntries(0x0e40); await Poll(); break;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        else if (test == "test_a_reported_short_collection_is_skipped_and_explained")
        {
            // Python 158408f1 (#656): a REPORTED short length still skips, and the poll says why
            f.Entries = FractalEntries(); f.Entries[0]["input_report_byte_length"] = 8; await Poll(); Assert.Empty(f.Written);
            Assert.Contains("no usable ff00:0001 collection", Assert.Single(((FractalProvider)provider).Diagnostics), StringComparison.Ordinal);
        }
        else
        {
            f.Entries = FractalEntries(); f.Entries[0]["usage"] = 2; Assert.Equal("test_wrong_collection_is_not_opened", test); await Poll(); Assert.Empty(f.Written);
        }
        return snapshots;
    }
    public static async Task ReplayUnexportedFractalSourcesAsync()
    {
        // Four named source tests call real time.time()/_wait, so the exporter
        // keeps nested parse_state but refuses outer polls. Reconstruct the
        // original replies independently as additional assertions, not goldens.
        foreach (string test in new[] { "test_dongle_and_headset_state", "test_cable_reports_charging", "test_dongle_unlinked_is_not_a_reading", "test_bad_level_is_refused" })
        {
            var f = new Fixture("fractal"); bool cable = test is "test_cable_reports_charging" or "test_bad_level_is_refused"; f.Entries = FractalEntries(cable ? 0x2001 : 1);
            byte[] State(int type, int level = 55, int charging = 0, int linked = 1) { var r = new byte[35]; r[0] = 2; r[1] = (byte)type; r[2] = 0x21; r[4] = (byte)linked; r[15] = (byte)level; r[23] = (byte)charging; return r; }
            f.Replies = new(test switch { "test_dongle_and_headset_state" => new[] { State(0x11), State(0xf1, 67) }, "test_cable_reports_charging" => new[] { State(0xf1, 90, 1) }, "test_dongle_unlinked_is_not_a_reading" => new[] { State(0x11, linked: 0) }, _ => new[] { State(0xf1, 101) } });
            var row = Assert.Single(await new FractalProvider(f, f.Clock, f).PollAsync());
            if (test == "test_dongle_and_headset_state") { Assert.Equal(67, row.Level); Assert.Equal("2.4 GHz dongle", row.Via); Assert.False(row.Charging); Assert.Equal(2, f.Written.Count); }
            else if (test == "test_cable_reports_charging") { Assert.Equal(90, row.Level); Assert.Equal("USB cable", row.Via); Assert.True(row.Charging); }
            else Assert.Null(row.Level);
            Assert.Equal(f.Opens, f.Closes); Assert.Empty(f.Replies);
        }
    }
}
