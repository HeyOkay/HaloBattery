using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class AudioTransportDialectsAdapters
{
    private sealed record Snapshot(IReadOnlyList<WireStep> Steps, IReadOnlyList<DeviceStatus> Statuses, JsonElement Enumerations, bool HasGoldenOracle);
    private static Task<IReadOnlyList<Snapshot>> RunSourceScenarioAsync(string module, string sourceTest) => module switch
    {
        "sony_h9ii" => RunH9SourceAsync(sourceTest), "sony_inzone" => RunInzoneSourceAsync(sourceTest), "plantronics" => RunPlanSourceAsync(sourceTest), "skullcandy" => RunSkullSourceAsync(sourceTest), _ => throw new InvalidDataException(sourceTest)
    };
    private static async Task<Snapshot> Poll(Fixture f, IDeviceProvider provider, Func<Task<IReadOnlyList<DeviceStatus>>>? invoke = null)
    {
        f.Steps.Clear(); f.Enumerations.Clear(); f.OpenedPaths.Clear(); f.MetadataCalls = 0; f.Clock.Sleeps.Clear();
        var values = await (invoke is null ? provider.PollAsync() : invoke()); Assert.Equal(f.Opens, f.Closes);
        return new(f.Steps.ToArray(), values.ToArray(), EnumerationSnapshot(f), true);
    }
    private static async Task<IReadOnlyList<Snapshot>> RunH9SourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("sony_h9ii") { Entries = [H9Entry()] }; var results = new List<Snapshot>();
        f.Answers[Convert.ToHexString("receiver"u8.ToArray())] = [H9Status()];
        bool legacy = false;
        SonyH9IIProvider NewProvider() => new(f, f.Clock, f, monotonicSeconds: () => f.Clock.Now, legacyWithoutReportMetadata: legacy);
        IDeviceProvider provider = NewProvider();
        async Task PollOne() { var row = await Poll(f, provider); Assert.Equal(legacy ? 0 : f.OpenedPaths.Count, f.MetadataCalls); results.Add(row); }
        switch (test)
        {
            case "test_exact_collection_and_only_literal_status_query": f.Answers[Convert.ToHexString("receiver"u8.ToArray())] = [H9Status(42, 1)]; await PollOne(); break;
            case "test_unknown_ids_consumer_vendor_pages_interfaces_and_paths_never_open":
                foreach (var (field, value) in new (string, JsonElement)[] { ("vendor_id", Json("4660")), ("product_id", Json("3667")), ("interface_number", Json("4")), ("interface_number", Json("5.0")), ("usage_page", Json("65299")), ("usage_page", Json("12")), ("usage", Json("2")), ("path", Json("null")), ("path", JsonSerializer.SerializeToElement(EncodedBytes([255]))), ("path", Json("\"bad\\u0000path\"")), ("path", Json("\"\\ud800\"")) })
                { f.Entries = [Change(H9Entry(), field, value)]; f.Clock.Now = 0; provider = NewProvider(); await PollOne(); Assert.Empty(f.OpenedPaths); }
                break;
            case "test_invalid_cached_caps_are_rejected_before_read_or_write":
                // Raw Python {},invalid lengths,float/bool values and[] all
                // reject. Typed HID metadata cannot carry float/bool objects;
                // those unavailable metadata values are represented as null.
                foreach (var caps in new HidReportLengths?[] { null, new(0, 64, 0), new(64, 0, 0), new(63, 64, 0), new(64, 63, 0), null, null, null })
                { f.Caps = caps; f.Clock.Now = 0; provider = NewProvider(); await PollOne(); Assert.All(f.Steps, step => Assert.Contains(step.Operation, new[] { "open", "close" })); }
                break;
            case "test_larger_collection_caps_and_legacy_keep_canonical_report":
                f.Caps = new(128, 128, 65); await PollOne(); legacy = true; f.Caps = null; f.Clock.Now = 0; provider = NewProvider(); await PollOne(); break;
            case "test_short_or_refused_write_never_starts_reply_read":
                foreach (string sourceSent in new[] { "null", "0", "1", "63", "-1", "true", "\"64\"", "64.0" })
                { f.SentOverride = Json(sourceSent); f.Clock.Now = 0; provider = NewProvider(); await PollOne(); Assert.Single(f.Steps, step => step.Operation == "read"); }
                f.Caps = new(128, 128, 0); f.SentOverride = Json("64"); f.Clock.Now = 0; provider = NewProvider(); await PollOne(); break;
            case "test_drain_and_no_reply_are_bounded_and_close_handles":
                f.Drain = true; await PollOne(); Assert.Equal(32, f.Steps.Count(step => step.Operation == "read")); f.Drain = false; f.Answers.Clear(); f.Clock.Now = 0; provider = NewProvider(); await PollOne(); Assert.InRange(f.Steps.Count(step => step.Operation == "read"), 1, 41); break;
            case "test_bad_replies_are_skipped_and_disconnect_closes":
                var other = H9Status(); other[9] = 7; f.Answers[Convert.ToHexString("receiver"u8.ToArray())] = [H9Query, H9Status(101), other, H9Status(0, 255)]; await PollOne(); f.ReadError = true; f.Clock.Now = 0; provider = NewProvider(); await PollOne(); break;
            case "test_multiple_same_pid_receivers_have_independent_stable_path_keys":
                f.Entries = [H9Entry("one"), H9Entry("two")]; f.Answers = new() { [Convert.ToHexString("one"u8.ToArray())] = [H9Status(10)], [Convert.ToHexString("two"u8.ToArray())] = [H9Status(90)] }; await PollOne();
                f.Entries = f.Entries.Reverse().ToArray(); f.Clock.Now = 0; await PollOne(); f.Entries = [H9Entry("one"), Change(H9Entry(), "path", Json("\"ONE\""))]; f.Clock.Now = 0; provider = NewProvider(); await PollOne(); Assert.Single(f.OpenedPaths); break;
            case "test_silent_receivers_cannot_starve_later_receivers_across_polls":
                f.Entries = Enumerable.Range(0, 4).Select(n => H9Entry(n.ToString(System.Globalization.CultureInfo.InvariantCulture))).ToArray(); f.Answers.Clear(); await PollOne(); Assert.Equal(3, f.OpenedPaths.Count);
                // Exact original source dependency: choose the path not actually
                // attempted in the first round, never inspect oracle/status.
                var missing = Assert.Single(f.Entries.Select(e => Bytes(e.GetProperty("path"))), p => !f.OpenedPaths.Any(open => open.AsSpan().SequenceEqual(p)));
                f.Answers[Convert.ToHexString(missing)] = [H9Status(77)]; await PollOne(); Assert.Equal(missing, f.OpenedPaths[0]); Assert.Equal(77, Assert.Single(results[^1].Statuses).Level); break;
            default: throw new InvalidDataException(sourceTest);
        }
        return results;
    }
    private static async Task<IReadOnlyList<Snapshot>> RunPlanSourceAsync(string sourceTest)
    {
        string test = sourceTest.Split('.').Last(); var f = new Fixture("plantronics");
        f.Entries = new[] { ("consumer", 12, 1), ("basic", 11, 5), ("ffa2", 0xffa2, 3), ("ffa0", 0xffa0, 3), ("ff99", 0xff99, 1) }.Select(e => Entry(0x02f7, EncodedBytes(Encoding.ASCII.GetBytes(e.Item1)), e.Item2, e.Item3, 3, "Plantronics BT600")).ToArray();
        switch (test)
        {
            case "test_the_level_is_poly_s_own_scale": case "test_the_attach_sequence_and_the_battery_get": case "test_only_the_ffa2_collection_is_asked": break;
            case "test_a_charging_flag": f.PlanLevel = 6; f.PlanCharging = 1; break;
            case "test_the_catalogue_frames_are_skipped": f.PlanLevel = 4; break;
            case "test_a_headset_that_is_not_linked_shows_nothing": f.PlanAcks = false; f.Entries = [f.Entries[2], f.Entries[3]]; break;
            default: throw new InvalidDataException(sourceTest);
        }
        return new[] { await Poll(f, new PlantronicsProvider(f, f.Clock)) };
    }
    private static async Task<IReadOnlyList<Snapshot>> RunSkullSourceAsync(string sourceTest)
    {
        Assert.EndsWith("test_the_slyr_pro_is_not_claimed", sourceTest); var f = new Fixture("skullcandy") { Entries = [Entry(0x2220, EncodedBytes("dongle"u8.ToArray()), 0xff13, 1, 5, "PLYR Dongle Chat")] };
        return new[] { await Poll(f, new SkullcandyProvider(f, f.Clock)) };
    }
}
