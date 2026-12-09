using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// providers/hidlist.py at pre-release 761a1f2a: depends_on and the per-vendor cache (#660),
/// _store_locked's ticket (#718) and report_length / length_at_least / length_is (#687 and its
/// review fix 8155812b). The Python tests mock hidlist._query_caps; the caps each named test
/// installs are restated here from its source, never read from the recorded results.
/// </summary>
internal static class HidListGolden
{
    private const string RetryTest = "test_hidapi_report_lengths.ReportLengthTests.test_a_failed_lookup_is_retried_after_the_backoff";
    private const string PerVendorTests = "test_hidlist.PerVendorCacheTest.";

    public static bool Grouped(GoldenObservation observation) => observation.Provider == "hidlist" &&
        (observation.Callable == "enumerate" && observation.Test.StartsWith(PerVendorTests, StringComparison.Ordinal) ||
         observation.Callable == "report_length" && observation.Test == RetryTest);

    // tests/test_hidapi_report_lengths.py, tests/test_device_wdbm_fantech.py CommandCollectionTests:
    // the mock.patch.object(hidlist, "_query_caps", ...) each test installs, by path.
    // Every other test leaves _query_caps alone, and its fake paths do not open: None.
    private static HidReportLengths? MockedCaps(string test, string path) => (test, path) switch
    {
        ("test_hidapi_report_lengths.ReportLengthTests.test_missing_value_comes_from_windows_once_per_path", _) => new(65, 64, 0),
        ("test_hidapi_report_lengths.ReportLengthTests.test_zero_from_hidapi_is_treated_as_missing", _) => new(9, 0, 0),
        ("test_hidapi_report_lengths.ReportLengthTests.test_a_known_short_or_absent_report_is_refused", _) => new(8, 0, 0),
        ("test_hidapi_report_lengths.ReportLengthTests.test_length_is", "p") => new(65, 33, 0),
        ("test_hidapi_report_lengths.ReadersWithoutLengthsTests.test_moondrop_uses_the_windows_lengths_when_available", _) => new(8, 2, 0),
        ("test_hidapi_report_lengths.ReadersWithoutLengthsTests.test_msi_query_model_with_windows_lengths", _) => new(65, 65, 0),
        ("test_device_wdbm_fantech.CommandCollectionTests.test_a_known_feature_report_goes_before_an_unknown_first_entry", "b") => new(17, 17, 17),
        ("test_device_wdbm_fantech.CommandCollectionTests.test_an_unknown_length_is_tried_only_on_a_vendor_page", "c") => new(65, 65, 0),
        _ => null
    };

    private sealed class Caps(Func<byte[], HidReportLengths?> answer) : IGenericHidReportCaps
    {
        public int Calls { get; private set; }
        public HidReportLengths? Get(byte[] path) { Calls++; return answer(path); }
    }

    private static HidReportField Field(string name) => name switch
    {
        "input_report_byte_length" => HidReportField.Input,
        "output_report_byte_length" => HidReportField.Output,
        "feature_report_byte_length" => HidReportField.Feature,
        _ => throw new ArgumentException("Unknown report length field " + name)
    };

    private static (byte[]? Path, int? Given) Entry(JsonElement d, string field)
    {
        byte[]? path = d.TryGetProperty("path", out var raw) && raw.ValueKind != JsonValueKind.Null ? GoldenValues.DecodeBytes(raw).Bytes : null;
        int? given = d.TryGetProperty(field, out var length) && length.ValueKind == JsonValueKind.Number ? length.GetInt32() : null;
        return (path, given);
    }

    /// <summary>One nested-helper or test-boundary record; null when the callable is not hidlist's.</summary>
    public static bool TryInvoke(string callable, GoldenObservation observation, out object? result)
    {
        var input = observation.Inputs;
        result = null;
        switch (callable)
        {
            case "depends_on":
                result = Set(HidEnumerationCache.DependsOn(Paths(input.GetProperty("paths")), (ushort)input.GetProperty("vid").GetInt32()));
                return true;
            case "_store_locked":
            {
                // _store_locked returns None; replay it on a cache with no devices present.
                var cache = new HidEnumerationCache(new NoNative(), new Presence(() => new HashSet<string>()), new OsWaveOneAdapters.Clock());
                cache.Store((ushort)input.GetProperty("vid").GetInt32(), Paths(input.GetProperty("key")),
                    input.GetProperty("result").EnumerateArray().Select(Device).ToArray(), input.GetProperty("ticket").GetInt64());
                result = null;
                return true;
            }
            case "report_length" or "length_at_least" or "length_is":
            {
                string field = input.GetProperty("field").GetString()!;
                var (path, given) = Entry(input.GetProperty("d"), field);
                var lookup = new HidReportLengthLookup(new Caps(bytes => MockedCaps(observation.Test, Encoding.UTF8.GetString(bytes))), () => 100);
                result = callable switch
                {
                    "report_length" => lookup.ReportLength(path, Field(field), given),
                    "length_at_least" => lookup.LengthAtLeast(path, Field(field), input.GetProperty("minimum").GetInt32(), given),
                    _ => lookup.LengthIs(path, Field(field), input.GetProperty("expected").GetInt32(), given)
                };
                return true;
            }
            default:
                return false;
        }
    }

    private static HidDeviceInfo Device(JsonElement item) => new(Encoding.UTF8.GetBytes(item.GetProperty("path").GetString()!),
        item.TryGetProperty("vendor_id", out var vendor) ? (ushort)vendor.GetInt32() : (ushort)0,
        item.TryGetProperty("product_id", out var product) ? (ushort)product.GetInt32() : (ushort)0, null, 0, null, null, 0, 0, 0);
    private static string[] Paths(JsonElement value) => value.GetProperty("set").EnumerateArray().Select(item => item.GetString()!).ToArray();
    private static object Set(IEnumerable<string> values) => new Dictionary<string, object?> { ["set"] = values.Order(StringComparer.Ordinal).ToArray() };

    /// <summary>The grouped records: PerVendorCacheTest's enumerate scenarios and the backoff test.</summary>
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var grouped = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(grouped, observation => observation.Test, group => Scenario(group.Key),
            Key, distinctRecords: false);
        return grouped;
    }

    // Python returns frozenset-ordered lists (hash order differs per process); compare by path.
    private static string Key(GoldenObservation observation) => observation.Callable == "enumerate"
        ? EnumerateKey(observation.Inputs.GetProperty("vid").GetInt32(), observation.Expected.GetProperty("return").EnumerateArray()
            .Select(item => (item.GetProperty("path").GetString()!, item.GetProperty("vendor_id").GetInt32())))
        : ReportKey(observation.Inputs.GetProperty("field").GetString()!, observation.Expected.GetProperty("return"));
    private static string EnumerateKey(int vid, IEnumerable<(string Path, int Vendor)> devices) =>
        "enumerate|" + vid + "|" + GoldenGroups.Canonical(devices.OrderBy(device => device.Path, StringComparer.Ordinal)
            .Select(device => new Dictionary<string, object?> { ["path"] = device.Path, ["vendor_id"] = device.Vendor }).ToArray());
    private static string ReportKey(string field, object? value) => "report_length|" + field + "|" + GoldenGroups.Canonical(value);

    private static IEnumerable<string> Scenario(string test)
    {
        if (test == RetryTest) return BackoffScenario();
        if (test.StartsWith(PerVendorTests, StringComparison.Ordinal)) return PerVendorScenario(test[PerVendorTests.Length..]);
        throw new InvalidOperationException("No hidlist scenario for " + test);
    }

    // test_a_failed_lookup_is_retried_after_the_backoff: _now at 100, _query_caps answers None then (65, 64, 0).
    private static IEnumerable<string> BackoffScenario()
    {
        double clock = 100;
        var answers = new Queue<HidReportLengths?>([null, new HidReportLengths(65, 64, 0)]);
        var caps = new Caps(_ => answers.Dequeue());
        var lookup = new HidReportLengthLookup(caps, () => clock);
        byte[] path = "p"u8.ToArray();
        var keys = new List<string> { ReportKey("input_report_byte_length", lookup.ReportLength(path, HidReportField.Input)) };
        clock += HidReportLengthLookup.RetrySeconds - 1;           // still backing off: not asked
        keys.Add(ReportKey("input_report_byte_length", lookup.ReportLength(path, HidReportField.Input)));
        Require(caps.Calls == 1, "asked again inside the backoff");
        clock += 1;                                                 // backoff over: asked again
        keys.Add(ReportKey("input_report_byte_length", lookup.ReportLength(path, HidReportField.Input)));
        Require(caps.Calls == 2, "not asked again after the backoff");
        clock += 3600;                                              // a real answer is kept
        keys.Add(ReportKey("output_report_byte_length", lookup.ReportLength(path, HidReportField.Output)));
        Require(caps.Calls == 2, "a real answer was asked again");
        return keys;
    }

    // tests/test_hidlist.py PerVendorCacheTest: the fake hid.enumerate lists the devices present
    // when the call started, tagged with the asked vendor id.
    private static readonly string[] Steel = [@"\?\hid#vid_1038&pid_227e&mi_03&col01#{abcd}", @"\?\hid#vid_1038&pid_227e&mi_05#{abcd}"];
    private static readonly string[] Dongle = Enumerable.Range(1, 3).Select(index => @"\?\hid#vid_3710&pid_5502&mi_01&col0" + index + "#{abcd}").ToArray();
    private static readonly string[] Cable = Enumerable.Range(1, 3).Select(index => @"\?\hid#vid_3710&pid_3524&mi_01&col0" + index + "#{abcd}").ToArray();
    private static readonly string[] Ble = [@"\?\hid#{00001812-0000-1000-8000-00805f9b34fb}_dev_vid&02045e_pid&0b13#{abcd}", @"\?\bthledevice#dev_a1b2c3d4e5f6#{abcd}"];

    private static IEnumerable<string> PerVendorScenario(string name)
    {
        var paths = Steel.Concat(Dongle).Select(path => path.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        var native = new Native(() => paths);
        var cache = new HidEnumerationCache(native, new Presence(() => paths), new OsWaveOneAdapters.Clock());
        var keys = new List<string>();
        void Enumerate(ushort vid, int count)
        {
            var devices = cache.Enumerate(vid);
            Require(devices.Count == count, $"enumerate({vid:x4}) returned {devices.Count}, the test expects {count}");
            keys.Add(EnumerateKey(vid, devices.Select(device => (Encoding.UTF8.GetString(device.Path), (int)device.VendorId))));
        }
        void Plug(IEnumerable<string> added) => paths = paths.Concat(added.Select(path => path.ToLowerInvariant())).ToHashSet(StringComparer.Ordinal);
        switch (name)
        {
            case "test_another_vendors_device_arriving_keeps_this_vendors_list_cached":
                Enumerate(0x1038, 2); Enumerate(0x3710, 3); native.Calls.Clear();
                Plug(Cable);
                Enumerate(0x1038, 2); Require(native.Calls.Count == 0, "the headset's list was read again");
                Enumerate(0x3710, 6); Require(native.Calls.SequenceEqual(new ushort[] { 0x3710 }), "the mouse's list was not read again");
                break;
            case "test_this_vendors_own_interfaces_changing_reads_its_list_again":
                Enumerate(0x3710, 3);
                paths = Steel.Concat(Cable).Select(path => path.ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
                Enumerate(0x3710, 3); Require(native.Calls.SequenceEqual(new ushort[] { 0x3710, 0x3710 }), "the list was not read again");
                break;
            case "test_a_path_that_names_no_vendor_reads_every_vendors_list_again":
                Enumerate(0x1038, 2); Plug(Ble[1..]);
                Enumerate(0x1038, 2); Require(native.Calls.SequenceEqual(new ushort[] { 0x1038, 0x1038 }), "the list was not read again");
                break;
            case "test_the_list_of_everything_is_read_again_on_any_change":
                Enumerate(0, 5); Plug(Cable);
                Enumerate(0, 8); Require(native.Calls.SequenceEqual(new ushort[] { 0, 0 }), "the list of everything was not read again");
                break;
            default:
                throw new InvalidOperationException("No PerVendorCacheTest scenario " + name);
        }
        return keys;
    }

    private static void Require(bool condition, string message)
    {
        if (!condition) throw new InvalidOperationException(message);
    }

    private sealed class Presence(Func<IReadOnlySet<string>> paths) : IHidPresenceSource
    {
        public IReadOnlySet<string>? InterfacePaths() => paths();
    }

    private sealed class Native(Func<IReadOnlySet<string>> present) : IHidTransport
    {
        public List<ushort> Calls { get; } = [];
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Calls.Add(vendorId);
            return present().Where(path => vendorId == 0 || HidEnumerationCache.PathVendors(path).Contains(vendorId))
                .Select(path => new HidDeviceInfo(Encoding.UTF8.GetBytes(path), vendorId, 0, null, 0, null, null, 0, 0, 0)).ToArray();
        }
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
    }

    private sealed class NoNative : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => throw new InvalidOperationException("No native enumeration is allowed.");
        public IHidDevice OpenPath(byte[] path) => throw new InvalidOperationException("No device access is allowed.");
    }
}
