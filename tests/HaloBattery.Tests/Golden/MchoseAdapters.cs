using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Source-authored frames and stateful call sequences execute Core; expected results only assert.</summary>
public static partial class MchoseAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    { ["mchose"] = 482, ["mchose_k99"] = 20, ["mchose_kb"] = 66, ["mchose_v9"] = 43, ["atk_activity"] = 61 };
    private static bool Grouped(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) &&
        (observation.Callable.EndsWith(".poll", StringComparison.Ordinal) || observation.Callable == "MchoseProvider._smooth_g7" ||
            observation.Provider == "atk_activity" && observation.Callable != "KeyboardActivity.normalize");
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        foreach (var group in records.GroupBy(record => (record.Provider, record.Test)))
        {
            HashSet<string> expected, actualKeys;
            if (group.First().Callable.EndsWith(".poll", StringComparison.Ordinal))
            {
                var actual = await RunPollSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                expected = group.Select(RecordedPollKey).ToHashSet(StringComparer.Ordinal);
                actualKeys = actual.Where(snapshot => snapshot.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
            }
            else
            {
                var actual = group.Key.Provider == "atk_activity" ? RunActivitySourceScenario(group.Key.Test) : RunSmoothSourceScenario(group.Key.Test);
                expected = group.Select(record => StateKey(record.Callable, record.Inputs, record.Expected.GetProperty("return"))).ToHashSet(StringComparer.Ordinal);
                actualKeys = actual.Where(snapshot => snapshot.HasGoldenOracle).Select(snapshot => StateKey(snapshot.Callable, snapshot.Inputs, snapshot.Result)).ToHashSet(StringComparer.Ordinal);
            }
            Assert.Equal(group.Count(), expected.Count);
            Assert.True(expected.SetEquals(actualKeys), DescribeDifference(group.Key.Provider + "." + group.Key.Test, expected, actualKeys));
        }
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "mchose-independent-source-helpers";
        public bool Supports(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); var observation = context.Observation; var input = observation.Inputs;
            byte[] Report(string parameter) => NativeBytes(input.GetProperty(parameter));
            int Number(string parameter) => input.GetProperty(parameter).GetInt32();
            object? result = (observation.Provider, observation.Callable) switch
            {
                ("mchose", "_invert") => EncodedBytes(MchoseProvider.Invert(Report("data"))),
                ("mchose", "make_request") => EncodedBytes(MchoseProvider.MakeRequest(Number("cmd"), Number("report"), Number("length"))),
                ("mchose", "make_mc_request") => EncodedBytes(MchoseProvider.MakeMcRequest()),
                ("mchose", "make_a5_request") => EncodedBytes(MchoseProvider.MakeA5Request(), "list"),
                ("mchose", "_mc_xor") => MchoseProvider.McXor(Report("data")),
                ("mchose", "mc_payload") => OptionalBytes(MchoseProvider.McPayload(Report("resp"))),
                ("mchose", "parse_mc_info") => Pair(MchoseProvider.ParseMcInfo(Report("resp"))),
                ("mchose", "parse_a5") => Pair(MchoseProvider.ParseA5(Report("resp"))),
                ("mchose", "parse_status") => Status(MchoseProvider.ParseStatus(Report("resp"))),
                ("mchose", "audio_checksum_ok") => MchoseProvider.AudioChecksumOk(Report("frame")),
                ("mchose", "parse_audio") => OptionalLevel(MchoseProvider.ParseAudio(Report("resp"))),
                ("mchose", "parse_status_55") => OptionalLevel(MchoseProvider.ParseStatus55(Report("resp"))),
                ("mchose", "device_key") => MchoseProvider.DeviceKey(Number("vid"), Number("pid")),
                ("mchose_k99", "_body") => EncodedBytes(MchoseK99Provider.Body()),
                ("mchose_k99", "make_request") => EncodedBytes(MchoseK99Provider.MakeRequest()),
                ("mchose_k99", "wire_request") => EncodedBytes(MchoseK99Provider.WireRequest()),
                ("mchose_k99", "parse_reply") => K99(MchoseK99Provider.ParseReply(Report("r"))),
                ("mchose_kb", "parse_reply") => Keyboard(MchoseKbProvider.ParseReply(Report("resp"))),
                ("mchose_kb", "parse_charging") => MchoseKbProvider.ParseCharging(Number("flags")),
                ("mchose_v9", "make_request") => EncodedBytes(MchoseV9Provider.MakeRequest()),
                ("mchose_v9", "parse_status") => Keyboard(MchoseV9Provider.ParseStatus(Report("resp"))),
                ("atk_activity", "KeyboardActivity.normalize") => Normalize(input.GetProperty("path")),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static string Normalize(JsonElement value) => value.ValueKind == JsonValueKind.String ? KeyboardActivityGate.Normalize(value.GetString()) : KeyboardActivityGate.Normalize(Bytes(value));
    private static object? Pair((int Level, bool Charging)? value) => value is { } reading ? Tuple(reading.Level, reading.Charging) : null;
    private static object? OptionalLevel((int? Level, bool Charging)? value) => value is { } reading ? Tuple(reading.Level, reading.Charging) : null;
    private static object? Keyboard((int Level, int Flags)? value) => value is { } reading ? Tuple(reading.Level, reading.Flags) : null;
    private static object? K99((int Level, bool Charging, int Raw)? value) => value is { } reading ? Tuple(reading.Level, reading.Charging, reading.Raw) : null;
    private static object? Status((int Level, int Charging, int Model, int Flags)? value) => value is { } reading ? Tuple(reading.Level, reading.Charging, reading.Model, reading.Flags) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? OptionalBytes(byte[]? value) => value is null ? null : EncodedBytes(value);
    private static object EncodedBytes(byte[] value, string pythonType = "bytes") => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static byte[] NativeBytes(JsonElement value)
    {
        // Python malformed objects/non-byte members cannot occur at a native
        // byte[] boundary: represent a failed read, then execute the real decoder.
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String or JsonValueKind.Number) return [];
        if (value.ValueKind == JsonValueKind.Object && !value.TryGetProperty("hex", out _)) return [];
        if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(item => !SourceInteger(item, out int number) || number is < 0 or > 255)) return [];
        return Bytes(value);
    }
    private static bool SourceInteger(JsonElement value, out int number)
    { number = 0; return value.ValueKind == JsonValueKind.Number && value.GetRawText().IndexOfAny(['.', 'e', 'E']) < 0 && value.TryGetInt32(out number); }
    private static string StateKey(string callable, JsonElement inputs, JsonElement result) => callable + "|" + Canonical(inputs) + "|" + Canonical(result);
    private static string RecordedPollKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values");
            var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Parameter(params string[] names)
            { foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value; throw new InvalidDataException("Missing explicit MCHOSE fake argument: " + string.Join("/", names)); }
            var normalized = step.GetProperty("operation").GetString() switch
            {
                "open_path" => new WireStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "send_feature_report" or "write" => new WireStep(step.GetProperty("operation").GetString() == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport) { Request = Bytes(Parameter("data", "buf")), Result = error is null ? step.GetProperty("result").Clone() : null },
                "get_feature_report" => new WireStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)Parameter("report_id", "report").GetInt32()), Length = Parameter("length").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                // Two source tests replace _read_collection with a named read(path)
                // callback. The exporter observes that callback as a read event;
                // it is not a native input report and receives no invented length.
                "read" when values.TryGetProperty("path", out _) => new WireStep(HidReplayOperation.Read) { Request = Bytes(Parameter("path")), Result = error is null ? step.GetProperty("result").Clone() : null },
                "read" => new WireStep(HidReplayOperation.Read) { Length = Parameter("size", "n").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms", "timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "set_nonblocking" => new WireStep(HidReplayOperation.SetNonBlocking) { NonBlocking = Parameter("value").GetBoolean() },
                "close" => new WireStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsupported MCHOSE source event.")
            };
            return normalized with { Failure = error };
        }).ToArray();
        return Key(steps, record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(PollSnapshot snapshot) => Key(snapshot.Steps, JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), snapshot.Enumerations);
    private static string Key(IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumerations) => Canonical(enumerations) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.NonBlocking, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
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
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        _ => value.GetRawText()
    };
}
