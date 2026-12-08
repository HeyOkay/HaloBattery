using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AuroraSinowealthAdapters
{
    private static Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string test) => module switch
    {
        "lamzu" => RunMayaSourceAsync(test), "lamzu_sw" => RunTachiSourceAsync(test),
        "io_aurora" => RunIoSourceAsync(test), "glorious" => RunGloriousSourceAsync(test), _ => throw new InvalidDataException(test)
    };
    private static JsonElement[] MayaEntries(int pid = 0x001e, string prefix = "dongle") =>
        new[] { (0, 1, 2), (1, 12, 1), (1, 1, 6), (1, 1, 128), (1, 0xffa0, 1), (1, 0xffff, 1), (2, 0xffff, 0) }
        .Select((s, n) => Entry(pid, $"{prefix}-{s.Item1}-{s.Item2:x4}-{n}", s.Item2, s.Item3, s.Item1, "LAMZU Maya X 8K Dongle")).ToArray();
    private static async Task<IReadOnlyList<Snapshot>> RunMayaSourceAsync(string sourceTest)
    {
        var f = new Fixture("lamzu");
        f.Entries = sourceTest.Split('.').Last() switch
        {
            "test_no_such_collection_sends_nothing" => MayaEntries()[..6],
            "test_other_pids_are_ignored" => [Change(MayaEntries()[6], "product_id", Json("16"))],
            _ => throw new InvalidDataException(sourceTest)
        };
        var row = await Poll(f, new LamzuProvider(f, f.Clock)); Assert.Empty(f.Steps); return [row];
    }
    private static JsonElement TachiEntry(string path = "tachi") => Entry(12, path, 0xffff, 0, 2, vid: 0x37b0);
    private static async Task<IReadOnlyList<Snapshot>> RunTachiSourceAsync(string sourceTest)
    {
        var f = new Fixture("lamzu_sw") { Entries = [TachiEntry()] }; var p = new LamzuSwProvider(f, f.Clock, f.Metadata); var rows = new List<Snapshot>();
        async Task Probe(JsonElement ack)
        {
            f.ResetTrace(); object? result = null; string? error = null;
            try { result = await p.ProbeExperimentalAsync(ack.ValueKind == JsonValueKind.True); }
            catch (ArgumentException) { error = "ValueError"; }
            Assert.Empty(f.Steps); Assert.Equal(0, f.Opens);
            rows.Add(new(f.Steps.ToArray(), JsonSerializer.SerializeToElement(error is null ? new Dictionary<string, object?> { ["return"] = result } : new Dictionary<string, object?> { ["raises"] = error }), EnumerationSnapshot(f), ack.ValueKind == JsonValueKind.True ? "" : "|ack=" + Canonical(ack)));
        }
        switch (sourceTest.Split('.').Last())
        {
            case "test_tachi_does_not_open_its_vendor_collection": rows.Add(await Poll(f, p)); Assert.Empty(f.Enumerations); break;
            case "test_normal_variants_and_unacknowledged_probe_do_no_enumeration_or_open":
                rows.Add(await Poll(f, p)); rows.Add(await Poll(f, p)); Assert.Empty(f.Enumerations);
                foreach (string ack in new[] { "false", "null", "1", "\"yes\"" }) { await Probe(Json(ack)); Assert.Empty(f.Enumerations); } break;
            case "test_exact_receiver_collection_only_without_glorious_or_wired_fallback":
                foreach (var (field, value) in new (string, string)[] { ("vendor_id", "14142"), ("product_id", "5"), ("product_id", "11"), ("interface_number", "1"), ("usage_page", "65440"), ("usage", "1"), ("interface_number", "true") })
                {
                    var e = Change(TachiEntry(), field, Json(value)); if (field == "usage_page") e = Change(e, "usage", Json("1"));
                    f.Entries = [e]; await Probe(Json("true"));
                }
                break;
            case "test_multiple_receivers_refuse_before_query_and_case_duplicates_deduplicate":
                f.Entries = [TachiEntry(), TachiEntry("other-receiver")]; await Probe(Json("true"));
                // The following successful Mock-backed outer call was omitted by
                // the exporter; its select/parse/make helper observations replay
                // individually and supplemental units exercise the real exchange.
                break;
            default: throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
    private static JsonElement IoEntry(bool cable = false, string? path = null) => Entry(cable ? 0xfb09 : 0xfb08, path ?? (cable ? "cable" : "receiver"), 0xff02, 2, 1, cable ? "IO Aurora" : "IO Aurora Receiver", 0x3554);
    private static async Task<IReadOnlyList<Snapshot>> RunIoSourceAsync(string sourceTest)
    {
        bool legacyTests = sourceTest.StartsWith("test_device_493_io_aurora.", StringComparison.Ordinal);
        string receiver = legacyTests ? "aurora" : "receiver"; var f = new Fixture("io_aurora") { Entries = [IoEntry(path: receiver)] };
        var rows = new List<Snapshot>(); IoAuroraProvider p = new(f, f.Clock);
        void NewProvider() => p = new(f, f.Clock, f.CapsEnabled ? f.Metadata : null);
        async Task One() => rows.Add(await Poll(f, p));
        void Fresh(int level = 42, int power = 0) => f.SetAfter(receiver, Packet(IoReply(level, power)));
        switch (sourceTest.Split('.').Last())
        {
            case "test_the_read_only_power_query_and_level": Fresh(76); await One(); Assert.Single(f.Steps, s => s.Operation == "write"); break;
            case "test_charging_is_the_power_byte": Fresh(76, 1); await One(); break;
            case "test_bad_checksum_is_not_a_reading": var bad = IoReply(76); bad[16] = 0; f.SetAfter(receiver, Packet(bad)); await One(); break;
            case "test_silence_keeps_the_last_reading_greyed": Fresh(76); await One(); await One(); break;
            case "test_the_cable_reading_keeps_the_same_icon_and_shows_charging":
                f.Entries = [IoEntry(path: "aurora"), IoEntry(true, "wired")]; f.SetAfter("wired", Packet(IoReply(64, 1))); await One(); Assert.Single(f.OpenedPaths); break;
            case "test_wrong_collection_or_identity_never_opens_or_writes":
                foreach (var (field, value) in new (string, JsonElement)[] {
                    ("vendor_id", Json("4660")), ("product_id", Json("62736")), ("product_string", Json("\"IO Aurora clone\"")), ("product_string", Json("\"IO Aurora\"")),
                    ("product_string", Json("null")), ("product_string", Json("42")), ("product_id", Json("[]")), ("path", Json("null")), ("path", Packet([],"bytes")), ("path", Json("42")),
                    ("interface_number", Json("0")), ("interface_number", Json("2")), ("interface_number", Json("true")), ("usage_page", Json("1")), ("usage_page", Json("65283")), ("usage", Json("1")), ("usage_page", Json("true")), ("usage", Json("true")) })
                { f.Entries = [Change(IoEntry(), field, value)]; await One(); Assert.Empty(f.OpenedPaths); Assert.Empty(f.Steps); }
                break;
            case "test_old_queued_battery_is_discarded_and_does_not_refresh_last_sample":
                Fresh(73); await One(); var before = p.SnapshotState(); f.Clock.Now += 10; f.SetBefore(receiver, Packet(IoReply(42, 1))); await One(); Assert.Equal(before, p.SnapshotState()); break;
            case "test_only_post_write_reply_is_used_after_old_frame_is_drained": f.SetBefore(receiver, Packet(IoReply(42, 1))); Fresh(73); await One(); break;
            case "test_queue_must_reach_empty_before_any_query_or_feature_read":
                f.SetBefore(receiver, Enumerable.Repeat(Packet(IoReply()), 6).ToArray()); await One(); Assert.Equal(4, f.Steps.Count(s => s.Operation == "read")); Assert.DoesNotContain(f.Steps, s => s.Operation is "write" or "get-feature"); break;
            case "test_current_cable_wins_without_opening_receiver":
                f.Entries = [IoEntry(), IoEntry(true)]; f.SetBefore(receiver, Packet(IoReply())); Fresh(); f.SetAfter("cable", Packet(IoReply(73, 1))); await One(); Assert.Equal("cable"u8.ToArray(), Assert.Single(f.OpenedPaths)); break;
            case "test_silent_cable_can_use_only_a_fresh_receiver_reply": f.Entries = [IoEntry(), IoEntry(true)]; Fresh(); await One(); Assert.Equal(2, f.OpenedPaths.Count); break;
            case "test_failed_or_incomplete_write_cannot_accept_input_or_feature":
                foreach (string sent in new[] { "-1", "0", "16", "18", "null", "true", "17.0" })
                { f.SentOverride = Json(sent); Fresh(); f.Feature = Packet(IoReply(99, 1)); await One(); Assert.DoesNotContain(f.Steps, s => s.Operation == "get-feature"); Assert.Single(f.Steps, s => s.Operation == "read"); } break;
            case "test_native_padded_write_uses_only_cached_opened_handle_caps":
                f.CapsEnabled = true; f.Caps = new(128, 128, 128); NewProvider();
                foreach (int sent in new[] { 128, 17, 127, 129 }) { f.SentOverride = Json(sent.ToString(System.Globalization.CultureInfo.InvariantCulture)); Fresh(); await One(); Assert.Equal(1, f.MetadataCalls); } break;
            case "test_invalid_cached_caps_prevent_any_request":
                f.CapsEnabled = true;
                // {}, bool/string lengths are unavailable typed metadata. Use
                // an invalid length sentinel, never invent a valid capability.
                foreach (var caps in new[] { new HidReportLengths(-1,-1,-1), new(17,0,17), new(16,17,17), new(17,16,17), new(17,17,-1), new(17,-1,17), new(17,17,-1), new(17,32769,17) })
                { f.Caps = caps; NewProvider(); await One(); Assert.All(f.Steps, s => Assert.Contains(s.Operation, new[] { "open", "close" })); } break;
            case "test_feature_fallback_after_successful_query_uses_cached_capacity":
                f.CapsEnabled = true; f.Caps = new(128,128,128); f.SentOverride = Json("128"); f.Feature = Packet(IoReply().Concat(new byte[111]).ToArray()); NewProvider(); await One();
                f.Caps = new(17,17,0); f.SentOverride = Json("17"); f.Feature = Packet(IoReply(99)); await One(); Assert.DoesNotContain(f.Steps, s => s.Operation == "get-feature"); break;
            case "test_short_optional_feature_capacity_does_not_disable_interrupt_query":
                f.CapsEnabled = true; NewProvider();
                foreach (int feature in new[] { 1, 8 })
                { f.Caps = new(17,17,feature); Fresh(); await One(); Assert.DoesNotContain(f.Steps, s => s.Operation == "get-feature"); f.Feature = Packet(IoReply(99)); await One(); Assert.DoesNotContain(f.Steps, s => s.Operation == "get-feature"); } break;
            case "test_literal_boundaries_and_known_charge_states":
                foreach (int level in new[] { 0,100 }) foreach (int power in new[] { 0,1,2 }) { Fresh(level,power); await One(); } break;
            case "test_unknown_power_is_not_an_invented_charging_state": Fresh(42,3); await One(); await One(); break;
            case "test_malformed_frames_never_become_readings":
                var good = IoReply();
                var malformed = new[] { Json("null"), Json("[]"), Packet(good[..1]), Packet(good[..^1]), Packet(IoReply(101)), Packet(IoReply(255)), Packet(IoReply(42,4)), Packet(IoReply(42,255)),
                    Packet(new byte[] {9}.Concat(good[1..]).ToArray()), Packet(new byte[] {8,3}.Concat(good[2..]).ToArray()), Packet(good[..^1].Concat(new byte[] {0}).ToArray()),
                    Json("[8,4,true," + string.Join(",", good[3..]) + "]"), Json("[8,4,-1," + string.Join(",", good[3..]) + "]"), Json("[8,4,1.0," + string.Join(",", good[3..]) + "]") };
                foreach (var reply in malformed) { f.SetAfter(receiver, reply); await One(); } break;
            case "test_disappearance_does_not_refresh_saved_reading_or_leak_open_handle":
                Fresh(73); await One(); var original = p.SnapshotState(); f.Clock.Now += 10;
                foreach (string failure in new[] { "read", "write", "open" }) { f.Fail = failure; await One(); Assert.Equal(original, p.SnapshotState()); }
                f.Fail = null; f.Clock.Now += 300; await One(); Assert.Equal(original, p.SnapshotState()); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return rows;
    }
}
