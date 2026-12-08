using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AsusAdapters
{
    private sealed record Snapshot(IReadOnlyList<HidReplayStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, IReadOnlyList<CallSnapshot> Calls, bool HasGoldenOracle = true);

    private static async Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var fixture = new Fixture(); var snapshots = new List<Snapshot>();
        AsusProvider? provider = null;
        AsusProvider Provider() => provider ??= new(fixture, fixture.Clock, fixture, observationHooks: new AsusObservationHooks
        {
            Body = (input, body) => fixture.Calls.Add(Call("AsusProvider._ask.<locals>.body", new { r = WireList(input) }, WireList(body))),
            Keep = (name, kind, reading) => fixture.Calls.Add(Call("AsusProvider.poll.<locals>.keep", new { name, kind, res = Reading(reading) }, null))
        });
        async Task<IReadOnlyList<DeviceStatus>> Poll(bool oracle = true, bool reset = true)
        {
            if (reset) provider = null;
            fixture.Steps.Clear(); fixture.Calls.Clear(); fixture.CapsQueries.Clear(); fixture.Clock.Delays.Clear(); int before = fixture.Enumerations;
            var statuses = await Provider().PollAsync(); Assert.Equal(before + 1, fixture.Enumerations); Assert.Equal(fixture.Opens - fixture.FailedOpens, fixture.Closes);
            snapshots.Add(new(fixture.Steps.ToArray(), statuses.ToArray(), JsonSerializer.SerializeToElement(new[] { fixture.Entries }), fixture.Calls.ToArray(), oracle));
            return statuses;
        }
        void Set(params Dictionary<string, object?>[] entries) => fixture.Entries = entries;
        Puck Mouse(string path = "if0-ff01", int level = 87, int charging = 0, string mode = "answer", int length = 65)
        { var puck = fixture.Add(path, "mouse", [0, 0x12, 7], length); puck.Level = level; puck.Charging = charging; puck.Mode = mode; puck.Queue.Enqueue([0x12, 1, 0, 4]); return puck; }
        void Omni(Dictionary<string, object?>[] entries, byte[]? pairs = null, byte[]? mouse = null, byte[]? keyboard = null)
        {
            foreach (var entry in entries)
            {
                int page = (int)entry["usage_page"]!, iface = (int)entry["interface_number"]!; byte[] request = iface != 2 ? [0, 0, 0] : page switch { 0xff02 => [1, 0xa0, 0, 0], 0xff01 => [3, 0x12, 7], 0xff00 => [2, 0x12, 1], _ => throw new InvalidDataException() };
                var puck = fixture.Add(PathOf(entry), "collection", request, 64);
                if (iface == 2) puck.Replies.Add(page switch { 0xff02 => pairs ?? OmniPairs(), 0xff01 => mouse ?? OmniMouse(), _ => keyboard ?? OmniKeyboard() });
            }
        }
        Puck Tuf(params byte[][] replies)
        {
            Set(TufEntries()); fixture.FeatureLengths.Clear(); fixture.FeatureLengths["mi03-000c"] = 4; fixture.FeatureLengths["mi03-ffc0"] = fixture.FeatureLengths["mi03-ff00"] = 64;
            var puck = fixture.Add("mi03-ffc0", "headset", [255, 7, 0, 0xfd, 4, 12, 0xf1, 2, 1], 64); puck.Replies = replies.ToList(); puck.RepeatLast = true; return puck;
        }
        if (sourceTest.StartsWith("test_device_asus_tuf_h3.", StringComparison.Ordinal))
        {
            switch (test)
            {
                case "test_device_gone_during_poll":
                    // The open failure returns before the real time.sleep(0) call.
                    // The exporter rejects both later source calls when that native
                    // sleep is profiled, including zero delay (index.json records it).
                    Tuf().OpenError = true; Assert.Empty(await Poll()); Tuf().ReadError = true; Assert.Empty(await Poll(false)); Tuf(); Assert.Empty(await Poll(false)); break;
                case "test_no_64_byte_collection":
                    Tuf(TufFrame()); fixture.FeatureLengths["mi03-ffc0"] = fixture.FeatureLengths["mi03-ff00"] = 8; Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); break;
                case "test_recheck_waits_between_frames":
                    Tuf(TufFrame()); var battery = Assert.Single(await Poll()); Assert.False(battery.Charging); Assert.True(battery.ChargingKnown); Assert.Single(fixture.Clock.Delays, seconds => seconds == 3);
                    Tuf(TufFrame(state: 5)); Assert.True(Assert.Single(await Poll()).Charging); Assert.DoesNotContain(3, fixture.Clock.Delays);
                    Tuf(); Assert.Empty(await Poll()); Assert.DoesNotContain(3, fixture.Clock.Delays); break;
                default: throw new InvalidDataException(sourceTest);
            }
            return snapshots;
        }
        if (sourceTest.StartsWith("test_device_pr296_asus.", StringComparison.Ordinal))
        {
            Assert.Equal("test_no_64_byte_collection_sends_nothing", test); Set(HeadsetEntries()); fixture.FeatureLengths["mi03-ff00"] = 32; fixture.FeatureLengths["mi03-000c"] = 4; fixture.FeatureLengths["mi03-ffc0"] = 8;
            Assert.Empty(await Poll()); Assert.Empty(fixture.Steps); return snapshots;
        }
        if (sourceTest.StartsWith("test_device_pr205_asus.", StringComparison.Ordinal))
        {
            Set(Entry(0x1c5a, 0, 0xff01, 1, "tx-mini-miku")); var puck = Mouse("tx-mini-miku"); puck.Captured = [0x12, 7, 0, 0, 0x2e, 2, 0x14, 0xd7, 0xe, 0, 0, 1];
            Assert.Equal(46, Assert.Single(await Poll()).Level); return snapshots;
        }
        if (sourceTest.Contains(".SpeedNovaPollTest.", StringComparison.Ordinal))
        {
            Set(OmniEntries(speednova: true));
            switch (test)
            {
                case "test_the_confirmed_keyboard_gets_only_its_documented_queries":
                    foreach (int charging in new[] { 0, 1 }) { Set(OmniEntries(speednova: true)); Omni(fixture.Entries, PairReply(0x1c12), keyboard: SpeedKeyboard(charging)); var status = Assert.Single(await Poll()); Assert.Equal(charging != 0, status.Charging); Assert.Equal(0, fixture.At(PathOf(fixture.Entries[3])).Opens); }
                    return snapshots;
                case "test_unknown_pairings_do_not_authorize_the_keyboard_query":
                    foreach (var (pid, product) in new[] { (0x1234, "ROG SPEEDNOVA 8K RECEIVER"), (0x1c69, "ROG HARPE II ACE"), (0x1234, "ROG HARPE II EXTREME") })
                    {
                        Set(OmniEntries(speednova: true)); foreach (var entry in fixture.Entries) entry["product_string"] = product;
                        var pair = Pad([1, 0xa0, 0, 1, 0, (byte)(pid & 255), (byte)(pid >> 8), 3, 5], 64); Omni(fixture.Entries, pair, []); Assert.Empty(await Poll());
                        Assert.Equal(0, fixture.At(PathOf(fixture.Entries[2])).Opens); Assert.Equal(3, fixture.At(PathOf(fixture.Entries[3])).Writes);
                    }
                    return snapshots;
                case "test_the_pair_list_requires_the_recorded_identity_and_collection":
                case "test_the_keyboard_requires_the_recorded_collection":
                    foreach (var (property, value) in new (string, object?)[] { ("interface_number", 3), ("usage_page", 0xff03), ("usage", 2), ("usage", null), ("product_id", 0x1acf) })
                    {
                        Set(OmniEntries(speednova: true)); Omni(fixture.Entries, PairReply(0x1c12), []); int index = test == "test_the_keyboard_requires_the_recorded_collection" ? 2 : 1;
                        fixture.Entries[index] = new(fixture.Entries[index]) { [property] = value }; Assert.Empty(await Poll()); Assert.Equal(0, fixture.At(PathOf(fixture.Entries[2])).Opens);
                    }
                    return snapshots;
                case "test_a_missing_or_truncated_pair_list_cannot_authorize_another_query":
                    foreach (var pair in new[] { Array.Empty<byte>(), PairReply(0x1c12)[..7], PairReply(0x1c12)[..9], Pad([1, 255, 0xaa], 64) })
                    { Set(OmniEntries(speednova: true)); Omni(fixture.Entries, pair, []); Assert.Empty(await Poll()); Assert.Equal(0, fixture.At(PathOf(fixture.Entries[2])).Opens); }
                    return snapshots;
                case "test_each_speednova_receiver_uses_its_own_keyboard_channel":
                    var first = OmniEntries(speednova: true); var second = OmniEntries("7&2222222&0", true); Set(first.Concat(second).ToArray());
                    Omni(first, PairReply(0x1c12), keyboard: SpeedKeyboard()); Omni(second, PairReply(0x1234), []); Assert.Single(await Poll()); Assert.Equal(0, fixture.At(PathOf(second[2])).Opens); return snapshots;
                case "test_the_harpe_cable_keeps_its_existing_query": Set(MouseEntries()[..1]); fixture.Entries[0]["product_id"] = 0x1c69; Mouse(level: 90, charging: 1, length: 64); Assert.Equal(90, Assert.Single(await Poll()).Level); return snapshots;
                default: throw new InvalidDataException(sourceTest);
            }
        }
        if (sourceTest.Contains(".OmniPollTest.", StringComparison.Ordinal))
        {
            Set(OmniEntries());
            switch (test)
            {
                case "test_mouse_and_keyboard":
                case "test_interface_0_is_not_opened": Omni(fixture.Entries); break;
                case "test_only_paired_devices_are_asked": Omni(fixture.Entries, Pad(OmniPairs()[..9], 64)); break;
                case "test_the_morph_96_is_read_from_its_pair_list_entry": Omni(fixture.Entries, PairReply(0x1cea), keyboard: OmniKeyboard(91)); break;
                case "test_unknown_paired_pids_are_skipped": Omni(fixture.Entries, Pad([1, 0xa0, 0, 2, 0, 0x34, 0x12, 2, 4], 64)); break;
                case "test_no_pair_list_reply_asks_nothing_else": Omni(fixture.Entries, Pad([1, 255, 0xaa], 64)); break;
                case "test_sleeping_devices_give_no_icon": Omni(fixture.Entries, mouse: Pad([3], 64), keyboard: OmniKeyboard(0)); break;
                case "test_events_before_the_reply_are_skipped": Omni(fixture.Entries); fixture.At(PathOf(fixture.Entries[3])).Events.Add(Pad([3, 0x12, 1, 0, 0, 2], 64)); break;
                case "test_two_receivers_do_not_mix":
                    var first = OmniEntries(); var second = OmniEntries("7&2222222&0"); Set(first.Concat(second).ToArray());
                    Omni(first, Pad(OmniPairs()[..9], 64)); Omni(second, Pad([1, 0xa0, 0, 2, 0, 0x65, 0x1b, 3, 5], 64), OmniMouse(40)); break;
                case "test_omni_and_cable_share_one_icon":
                    Omni(fixture.Entries, Pad([1, 0xa0, 0, 2, 0, 0x72, 0x1a, 3, 5], 64), OmniMouse(70));
                    var cable = new Dictionary<string, object?>(MouseEntries(0x1a70)[0]) { ["path"] = EncodedBytes(Encoding.UTF8.GetBytes("cable"), "bytes") }; Set(fixture.Entries.Concat([cable]).ToArray()); Mouse("cable", 71, 1); break;
                default: throw new InvalidDataException(sourceTest);
            }
            await Poll(); return snapshots;
        }
        Set(MouseEntries());
        switch (test)
        {
            case "test_gladius_iii_aimpoint_issue_81": Mouse(); break;
            case "test_only_the_vendor_collection_of_interface_0_is_opened":
                var other = new Dictionary<string, object?>(MouseEntries()[0]) { ["usage_page"] = 1, ["usage"] = 2, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes("if0-mouse"), "bytes") };
                Set(new[] { other }.Concat(MouseEntries()).ToArray()); foreach (string path in new[] { "if0-mouse", "if0-ff01", "if2-ffc1", "if2-kbd" }) Mouse(path); break;
            case "test_button_and_profile_reports_are_skipped": Mouse(level: 64, mode: "events"); break;
            case "test_error_zeros_and_silence_give_no_icon":
            case "test_error_and_zeros_are_final_answers":
                foreach (string mode in test == "test_error_and_zeros_are_final_answers" ? new[] { "error", "zeros" } : new[] { "error", "zeros", "silent" })
                { var puck = Mouse(mode: mode); Assert.Empty(await Poll()); if (mode != "silent") Assert.Equal(1, puck.Writes); }
                return snapshots;
            case "test_second_request_is_answered": Mouse(level: 50).AnswerOn = 2; break;
            case "test_cable_and_receiver_share_one_icon":
                var receiver = MouseEntries()[0]; var cable = new Dictionary<string, object?>(MouseEntries(0x1a70)[0]) { ["path"] = EncodedBytes(Encoding.UTF8.GetBytes("cable"), "bytes") };
                foreach (var order in new[] { new[] { receiver, cable }, new[] { cable, receiver } })
                { Set(order); Mouse(level: 80); Mouse("cable", 81, 1); var status = Assert.Single(await Poll()); Assert.Equal(81, status.Level); Assert.True(status.Charging); }
                return snapshots;
            case "test_older_model_shows_an_approximate_level": Set(MouseEntries(0x1960)[..1]); Mouse(level: 2); break;
            case "test_unknown_asus_devices_are_not_opened":
                Set(MouseEntries(sourceTest.StartsWith("test_asus.", StringComparison.Ordinal) ? 0x1ace : 0x1acf)[..1]); Mouse(); break;
            case "test_omni_receiver_interface_0_is_not_opened": Set(MouseEntries(0x1ace)[..1]); Mouse(); break;
            default: throw new InvalidDataException(sourceTest);
        }
        await Poll(); return snapshots;
    }
    private static object WireList(byte[] value) => value.Length == 0 ? Array.Empty<int>() : EncodedBytes(value);
}
