using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class SteelSeriesAdapters
{
    private sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations);
    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); bool elite = module == "steelseries_elite";
        var fixture = new Fixture(elite); var snapshots = new List<Snapshot>();
        SteelSeriesProvider? main = null; SteelSeriesEliteProvider? stationProvider = null;
        Func<byte[], CancellationToken, Task<byte[]?>>? readOverride = null;
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            fixture.Steps.Clear(); fixture.Station.Tried.Clear(); fixture.Station.Taken.Clear(); int before = fixture.Enumerations;
            IReadOnlyList<DeviceStatus> statuses = elite
                ? await (stationProvider ??= new(fixture, fixture.Clock)).PollAsync()
                : await (main ??= new(fixture, fixture.Clock, timeout: TimeSpan.FromSeconds(.05), readOverride: readOverride)).PollAsync();
            Assert.Equal(before + 1, fixture.Enumerations); Assert.Equal(fixture.Opens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(new[] { fixture.Entries })));
            return statuses;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        Station NewStation(byte[][]? frames = null, string? takes = "ff00:0001", string answersOn = "ffc0:0001", byte[][]? pushed = null)
        {
            var station = new Station { Takes = takes, AnswersOn = answersOn, Frames = frames?.ToList() ?? [Power(), Battery()] };
            station.Inbox[answersOn] = new(pushed ?? []); fixture.Station = station; return station;
        }
        if (!elite)
        {
            if (sourceTest.StartsWith("test_steelseries_aerox.", StringComparison.Ordinal))
            {
                Set(AeroxEntries());
                switch (test)
                {
                    case "test_aerox_9_issue_79": fixture.LevelByte = 0x10; Assert.Equal(75, Assert.Single(await Poll()).Level); break;
                    case "test_charging_bit": fixture.LevelByte = 0x95; var charged = Assert.Single(await Poll()); Assert.Equal(100, charged.Level); Assert.True(charged.Charging); break;
                    case "test_level_zero_is_off_not_empty": fixture.LevelByte = 0; Assert.Empty(await Poll()); break;
                    case "test_invalid_level_is_not_emitted_and_next_good_reply_recovers":
                        foreach (int value in new[] { 0x65, 0xe5 }) { fixture.LevelByte = value; Assert.Empty(await Poll()); }
                        // Deliberate difference (OpenMouse-Project/mouse-protocol aerox9-wireless.ts @fbb6b751, facts only):
                        // d2 ff is the Aerox 9's full-charge answer (0x7F in the level bits, charging bit set), read as
                        // 100 % charging; Python refused it. RecordedPollKey swaps the recorded empty return for this one.
                        fixture.LevelByte = 0xff; var full = Assert.Single(await Poll()); Assert.Equal((100, true), (full.Level, full.Charging));
                        fixture.LevelByte = 0x8b; var recovered = Assert.Single(await Poll()); Assert.Equal(50, recovered.Level); Assert.True(recovered.Charging); break;
                    case "test_every_aerox_5_and_9_model_uses_the_d2_exchange":
                        foreach (int pid in new[] { 0x1852, 0x185c, 0x1860, 0x1858, 0x1874 }) { main = null; Set(AeroxEntries(pid)); fixture.LevelByte = 0xb; Assert.Equal(50, Assert.Single(await Poll()).Level); }
                        break;
                    default: throw new InvalidDataException(sourceTest);
                }
                return snapshots;
            }
            switch (test)
            {
                case "test_poll_does_not_publish_invalid_levels":
                    foreach (var (pid, frame) in new (int, byte[])[] { (0x22a1, [0xb0, 3, 255, 1]), (0x2202, [0xb0, 3, 5, 1]), (0x2232, [0xb0, 1, 0, 101, 1]), (0x220e, [0xb0, 3, 9, 1]), (0x230a, [0xb0, 0, 0, 3, 3, 60, 255]) })
                    {
                        main = null; var entry = Entry(pid, 3, 0xffc0, "fake-headset"); entry.Remove("product_string"); Set(entry);
                        readOverride = (path, token) => { token.ThrowIfCancellationRequested(); Assert.Equal("fake-headset", System.Text.Encoding.ASCII.GetString(path)); return Task.FromResult<byte[]?>(frame.ToArray()); };
                        Assert.Empty(await Poll()); Assert.Empty(fixture.Steps);
                    }
                    break;
                case "test_the_nova_provider_does_not_touch_the_elite": Set(EliteEntries()); Assert.Empty(await Poll()); break;
                case "test_only_vendor_collections_get_the_request": Set(Entry(0x12e0, 4, 1, "audio")); Assert.Empty(await Poll()); break;
                case "test_classic_never_writes_to_standard_collections": Set(Entry(0x12c2, 0, 12, "consumer"), Entry(0x12c2, 0, 1, "generic", 6), Entry(0x1260, 5, 12, "consumer5")); Assert.Empty(await Poll()); break;
                case "test_arctis1_needs_its_documented_collection": Set(Entry(0x12b3, 3, 0xff00, "other")); Assert.Empty(await Poll()); break;
                case "test_nova_needs_ffc0": Set(Entry(0x22a1, 3, 0xff00, "other")); Assert.Empty(await Poll()); break;
                case "test_unknown_product_gets_nothing": Set(Entry(0x1234, 3, 0xffc0, "x"), Entry(0x1234, 0, 0xff00, "y")); Assert.Empty(await Poll()); break;
                default: throw new InvalidDataException(sourceTest);
            }
            Assert.Empty(fixture.Steps); return snapshots;
        }
        Set(EliteEntries());
        switch (test)
        {
            case "test_issue_138":
            case "test_the_request_is_01_b0_as_a_64_byte_output_report":
            case "test_frames_are_logged_in_hex": NewStation(); await Poll(); break;
            case "test_charging": NewStation([Power(), Battery(40, charging: 2)]); Assert.True(Assert.Single(await Poll()).Charging); break;
            case "test_discharging": NewStation([Power(), Battery(40)]); Assert.False(Assert.Single(await Poll()).Charging); break;
            case "test_cable_charging_power_state": NewStation([Power(2), Battery(40)]); Assert.True(Assert.Single(await Poll()).Charging); break;
            case "test_standby_still_shows_the_level": NewStation([Power(4), Battery(33)]); Assert.Equal(33, Assert.Single(await Poll()).Level); break;
            case "test_the_spare_battery_is_ignored":
                foreach (int spare in new[] { 0, 5, 100, 255 }) { NewStation([Power(), Battery(61, spare)]); Assert.Equal(61, Assert.Single(await Poll()).Level); } break;
            case "test_level_0_and_100": foreach (int level in new[] { 0, 100 }) { NewStation([Power(), Battery(level)]); Assert.Equal(level, Assert.Single(await Poll()).Level); } break;
            case "test_a_level_above_100_is_refused": foreach (int level in new[] { 101, 255 }) { NewStation([Power(), Battery(level)]); Assert.Empty(await Poll()); } break;
            case "test_headset_offline_gives_no_reading": foreach (var frames in new[] { new[] { Power(1), Battery(50) }, new[] { Battery(50), Power(1) } }) { NewStation(frames); Assert.Empty(await Poll()); } break;
            case "test_battery_frame_without_power_frame": NewStation([Battery(72)]); Assert.Equal(72, Assert.Single(await Poll()).Level); break;
            case "test_other_reports_are_ignored":
                byte[][] other = [[1, 0xb0, 1, 0, 4, 1, 0x50], Pad([1, 0xb1], 64), Pad([7, 0xb8, 3], 64), Pad([7, 0x45, 0x64, 0x64], 64), Pad([6, 0xb7, 0x32, 0, 2], 64), [7, 0xb7]];
                NewStation(other.Concat([Power(), Battery(44)]).ToArray()); Assert.Equal(44, Assert.Single(await Poll()).Level); NewStation(other); Assert.Empty(await Poll()); break;
            case "test_no_reply_gives_no_level": NewStation([]); Assert.Empty(await Poll()); break;
            case "test_issue_138_direct_reply": NewStation([Direct()]); Assert.Equal(31, Assert.Single(await Poll()).Level); break;
            case "test_direct_reply_charging": foreach (int charging in new[] { 2, 8 }) { NewStation([Direct(55, charging: charging)]); Assert.Equal(charging == 2, Assert.Single(await Poll()).Charging); } break;
            case "test_direct_reply_on_the_cable": NewStation([Direct(55, radio: 2)]); Assert.True(Assert.Single(await Poll()).Charging); break;
            case "test_direct_reply_headset_off": NewStation([Direct(0, radio: 1)]); Assert.Empty(await Poll()); break;
            case "test_direct_reply_level_above_100_is_refused": NewStation([Direct(255, radio: 8)]); Assert.Empty(await Poll()); break;
            case "test_direct_reply_spare_battery_is_not_the_level": NewStation([Direct(12, radio: 8)]); Assert.Equal(12, Assert.Single(await Poll()).Level); break;
            case "test_direct_reply_logs_bytes_14_and_15": NewStation([Direct(radio: 8, charging: 8)]); await Poll(); break;
            case "test_the_answer_is_read_on_another_collection":
                foreach (var (takes, answersOn) in new[] { ("ff00:0001", "ffc0:0001"), ("ffc0:0001", "ff00:0001"), ("ffc0:0001", "ffc0:0001") })
                { stationProvider = null; var station = NewStation([Power(), Battery(58)], takes, answersOn); Assert.Equal(58, Assert.Single(await Poll()).Level); Assert.Equal(new[] { takes }, station.Taken); }
                break;
            case "test_a_refused_write_returns_minus_one_and_the_next_collection_is_tried":
                var refused = NewStation(); await Poll(); Assert.Equal(new[] { "ffc0:0001", "ff00:0001" }, refused.Tried); break;
            case "test_the_collection_that_took_it_is_remembered":
                var remembered = NewStation(); await Poll(); Assert.Equal(87, Assert.Single(await Poll()).Level); Assert.Equal(new[] { "ff00:0001" }, remembered.Tried); Assert.Single(stationProvider!.SnapshotPaths()); break;
            case "test_a_remembered_collection_that_refuses_is_forgotten":
                var changed = NewStation(takes: "ffc0:0001"); await Poll(); changed.Takes = "ff00:0001";
                Assert.Equal(87, Assert.Single(await Poll()).Level); Assert.Equal(new[] { "ffc0:0001", "ff00:0001" }, changed.Tried);
                await Poll(); Assert.Equal(new[] { "ff00:0001" }, changed.Tried); break;
            case "test_a_write_that_raises_counts_as_refused": NewStation().RefusedWriteThrows = true; Assert.Equal(87, Assert.Single(await Poll()).Level); break;
            case "test_only_vendor_collections_of_interface_3_get_the_request":
                Set(EliteEntries().Concat([Entry(0x2244, 4, 0xff00, "if4-ff00", 2), Entry(0x2244, 3, 12, "if3-000c")]).ToArray()); var none = NewStation([], takes: null);
                Assert.Empty(await Poll()); Assert.Equal(new[] { "ff00:0001", "ffc0:0001" }, none.Tried.Order().ToArray()); break;
            case "test_unsolicited_battery_frame": NewStation(takes: null, pushed: [Battery(66, charging: 2)]); var pushed = Assert.Single(await Poll()); Assert.Equal(66, pushed.Level); Assert.True(pushed.Charging); break;
            case "test_unsolicited_frame_before_the_answer": NewStation([Power(), Battery(67)], pushed: [Battery(66)]); Assert.Contains(Assert.Single(await Poll()).Level, new int?[] { 66, 67 }); break;
            case "test_nothing_for_other_product_ids":
                foreach (int pid in new[] { 0x2246, 0x2247, 0x2249, 0x2270, 0x22a1 }) { Set(EliteEntries(pid)); NewStation(); Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); } break;
            case "test_the_read_window_is_bounded": NewStation([]); double start = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.InRange(fixture.Clock.Now - start, 0, 1.1); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return snapshots;
    }
}
