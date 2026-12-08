using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Source fixtures execute actual Core code; golden values only assert outcomes.</summary>
public static partial class CorsairAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["corsair"] = 678 };
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Grouped(GoldenObservation observation) => observation.Provider == "corsair" && observation.Callable == "CorsairProvider.poll";
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        foreach (var group in records.GroupBy(record => record.Test))
        {
            var actual = await RunSourceScenarioAsync(group.Key);
            var expected = group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(group.Count(), expected.Count);
            var actualKeys = actual.Where(snapshot => snapshot.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
            Assert.True(expected.SetEquals(actualKeys), DescribeDifference(group.Key, expected, actualKeys));
        }
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "corsair-independent-source-helpers";
        public bool Supports(GoldenObservation observation) => observation.Provider == "corsair" && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = context.Observation; var input = observation.Inputs;
            byte[] Report(string parameter) => Bytes(input.GetProperty(parameter));
            int Number(string parameter) => input.GetProperty(parameter).GetInt32();
            object? result = observation.Callable switch
            {
                "make_request" => EncodedBytes(CorsairProvider.MakeRequest(Number("endpoint"), Number("sub"), Number("command"))),
                "make_software_mode" => EncodedBytes(CorsairProvider.MakeSoftwareMode(Number("endpoint"))),
                "bragi_request" => EncodedBytes(CorsairProvider.BragiRequest(Number("prop"), Number("route")), "bytes"),
                "bragi_se_request" => EncodedBytes(CorsairProvider.BragiSeRequest(Number("prop"), Number("route")), "bytes"),
                "hs80_usb_request" => EncodedBytes(CorsairProvider.Hs80UsbRequest(Number("target")), "bytes"),
                "void_request" => EncodedBytes(CorsairProvider.VoidRequest()),
                "parse_hs80_usb_battery" => CorsairProvider.ParseHs80UsbBattery(Report("report"), Number("target")),
                "parse_bragi_raw" => CorsairProvider.ParseBragiRaw(Report("reply")),
                "parse_bragi" => CorsairProvider.ParseBragi(Report("reply")),
                "parse_bragi_xt_cable" => input.GetProperty("charging").GetBoolean()
                    ? CorsairProvider.ParseBragiXtCableCharge(NativeBytes(input.GetProperty("reply")))
                    : (object?)CorsairProvider.ParseBragiXtCable(NativeBytes(input.GetProperty("reply"))),
                "_parse_bragi_cable_raw" => CorsairProvider.ParseBragiCableRaw(Report("reply")),
                "parse_bragi_cable" => CorsairProvider.ParseBragiCable(Report("reply")),
                "parse_bragi_charge_cable_state" => CorsairProvider.ParseBragiChargeCableState(Report("reply")),
                "parse_bragi_charge_cable" => CorsairProvider.ParseBragiChargeCable(Report("reply")),
                "parse_void" => Pair(CorsairProvider.ParseVoid(Report("reply"))),
                "parse_bragi_charge" => CorsairProvider.ParseBragiCharge(Report("reply")),
                "parse_level" => CorsairProvider.ParseLevel(Report("r")),
                "sabre_v3_frame" => EncodedBytes(CorsairProvider.SabreV3Frame(Number("prop"), Number("endpoint"), Number("size")), "bytes"),
                "sabre_v3_reply" => Sabre(CorsairProvider.SabreV3Reply(Report("r"), Number("endpoint"), Number("cmd"))),
                "parse_sabre_v3_level" => CorsairProvider.ParseSabreV3Level(Report("data")),
                "parse_sabre_v3_charge" => CorsairProvider.ParseSabreV3Charge(Report("data")),
                "CorsairProvider._control_collections" => Selected(input.GetProperty("infos")),
                "CorsairProvider._routes" => Tuple(CorsairProvider.Routes(Number("pid")).Select(value => (object?)value).ToArray()),
                "in_probe" => CorsairProvider.InProbe(IsDiagnosticSourceFixture(observation.Test) ? "1" : null),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static bool IsDiagnosticSourceFixture(string test) => test.StartsWith("test_device_pr176_corsair.VoidPollTest.", StringComparison.Ordinal) && test.Split('.').Last() is
        "test_a_listen_frame_is_logged_with_its_clock" or "test_a_refused_heartbeat_write_is_said_to_be_refused" or
        "test_probe_never_writes_to_notice_channel_or_caps_sized_frame" or "test_the_probe_logs_caps_for_every_collection" or
        "test_the_probe_logs_the_writes_the_timings_and_the_junk_frame" or "test_the_probe_still_returns_a_level_when_the_device_answers";
    private static object? Pair((int Level, bool Charging)? value) => value is { } reading ? Tuple(reading.Level, reading.Charging) : null;
    private static object? Sabre((int Status, byte[] Data)? value) => value is { } reading ? Tuple(reading.Status, EncodedBytes(reading.Data, "bytes")) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] value, string pythonType = "list") => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => [],
        JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(),
        _ => GoldenValues.DecodeBytes(value).Bytes
    };
    private static byte[] NativeBytes(JsonElement value)
    {
        // Malformed Python scalar/list members cannot cross the native byte[]
        // boundary. Represent them as a failed empty read, then execute Core.
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String) return [];
        if (value.ValueKind == JsonValueKind.Object && !value.TryGetProperty("hex", out _)) return [];
        if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int number) || number is < 0 or > 255)) return [];
        return Bytes(value);
    }
    private static object Selected(JsonElement originals)
    {
        var original = originals.EnumerateArray().ToArray(); var candidates = original.Select(VendorWaveOneAdapters.Info).ToArray();
        return CorsairProvider.ControlCollections(candidates).Select(candidate => original[Array.FindIndex(candidates, item => ReferenceEquals(item, candidate))]).ToArray();
    }
    private static string RecordedKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values");
            var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Parameter(params string[] names)
            {
                foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value;
                throw new InvalidDataException("Missing explicit Corsair fake argument: " + string.Join("/", names));
            }
            var normalized = step.GetProperty("operation").GetString() switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "write" => new HidReplayStep(HidReplayOperation.Write) { Request = Bytes(Parameter("data", "packet", "buf")), Result = error is null ? step.GetProperty("result").GetInt32() : null },
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("size", "n", "length").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms", "timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsupported Corsair transcript operation.")
            };
            return normalized with { Failure = error };
        }).ToArray();
        return Key(steps, record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps,
        JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), snapshot.Enumerations);
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement statuses, JsonElement enumerations) => Canonical(enumerations) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
    private static string DescribeDifference(string scenario, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        if (expected.SetEquals(actual)) return scenario;
        string missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        string unexpected = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        int offset = 0;
        while (offset < Math.Min(missing.Length, unexpected.Length) && missing[offset] == unexpected[offset]) offset++;
        string Context(string value) => value.Substring(Math.Max(0, offset - 80), Math.Min(220, value.Length - Math.Max(0, offset - 80)));
        return $"{scenario}: expected {expected.Count} unique keys, actual {actual.Count}; first difference at {offset}. Expected context: {Context(missing)}; actual context: {Context(unexpected)}";
    }
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        _ => value.GetRawText()
    };
}
