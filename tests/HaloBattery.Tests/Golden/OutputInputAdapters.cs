using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Source fixtures supply state and I/O; golden outputs and transcripts are assertions only.</summary>
public static partial class OutputInputAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["alienware"] = 65, ["astro"] = 35, ["attackshark_r5"] = 107, ["aula"] = 69,
        ["coolermaster"] = 18, ["gs3075t"] = 34, ["hyperx_alpha2"] = 20, ["logitech_g325"] = 37
    };
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Grouped(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && observation.Callable.EndsWith(".poll", StringComparison.Ordinal);

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        foreach (var group in records.GroupBy(record => (record.Provider, record.Test)))
        {
            // Reconstruct and execute every source poll before consulting either oracle.
            var actual = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test.Split('.').Last());
            foreach (var snapshot in actual)
            {
                if (snapshot.Entries.GetArrayLength() == 0)
                    Assert.All(group, record => Assert.Empty(record.Record.GetProperty("enumeration").EnumerateArray()));
                else
                    Assert.Contains(group.SelectMany(record => record.Record.GetProperty("enumeration").EnumerateArray()), recorded => JsonElement.DeepEquals(snapshot.Entries, recorded));
            }
            var expected = group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(group.Count(), expected.Count);
            var actualKeys = actual.Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
            Assert.True(expected.SetEquals(actualKeys), DescribeDifference(group.Key.Provider + "." + group.Key.Test, expected, actualKeys));
        }
        return records;
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "output-input-source-helpers";
        public bool Supports(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            context.State["provider"] = new GenericHidProtocolProvider(context.Observation.Provider, context.Transport);
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = context.Observation;
            var provider = (GenericHidProtocolProvider)context.State["provider"]!;
            var input = observation.Inputs;
            object? result = (observation.Provider, observation.Callable) switch
            {
                ("alienware", "make_request") or ("attackshark_r5", "make_request") or
                ("aula", "request") or ("hyperx_alpha2", "make_request") or ("logitech_g325", "make_request") => EncodedBytes(provider.BuildRequest("status")),
                ("astro", "make_request") => AstroRequest(provider, input),
                ("gs3075t", "request") => EncodedBytes(provider.BuildRequest("status")[1..]),
                ("gs3075t", "write_frame") => EncodedBytes(provider.BuildRequest("status")),
                ("alienware", "parse_reply") => Pair(provider.Parse("reply", Bytes(input.GetProperty("frame")))),
                ("astro", "parse_battery") => provider.Parse("battery", Bytes(input.GetProperty("r")))?.Level,
                ("astro", "parse_dock") => provider.Parse("dock", Bytes(input.GetProperty("r")))?.Charging,
                ("attackshark_r5", "parse_reply") => Pair(provider.Parse("reply", NativeBytes(input.GetProperty("r")))),
                ("attackshark_r5", "_normalize") => NormalizedPair(provider.Parse("normalize", [checked((byte)input.GetProperty("a").GetInt32()), checked((byte)input.GetProperty("b").GetInt32())])),
                ("attackshark_r5", "_score") => Score(provider, input.GetProperty("d")),
                ("aula", "parse_level") => provider.Parse("reply", Bytes(input.GetProperty("r")))?.Level,
                ("coolermaster", "parse_reply") => CoolerMaster(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                ("coolermaster", "model_name") => Model(provider.Model(checked((ushort)input.GetProperty("pid").GetInt32()), input.GetProperty("model").GetInt32())),
                ("gs3075t", "parse_reply") or ("hyperx_alpha2", "parse_reply") => Pair(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                ("logitech_g325", "parse_reply") => G325(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                ("alienware", "pick") => Selected(provider, input.GetProperty("infos"), false),
                ("logitech_g325", "pick") => Selected(provider, input.GetProperty("infos"), true),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static int Score(GenericHidProtocolProvider provider, JsonElement input) => provider.CandidateScore(Info(input),
        input.TryGetProperty("interface_number", out var number) && number.ValueKind == JsonValueKind.Number);
    private static object AstroRequest(GenericHidProtocolProvider provider, JsonElement input)
    {
        // All frozen helper calls use this one source command, handle and empty payload.
        Assert.Equal(6, input.GetProperty("cmd").GetInt32());
        Assert.Equal(12, input.GetProperty("handle").GetInt32());
        Assert.Empty(Bytes(input.GetProperty("payload")));
        return EncodedBytes(provider.BuildRequest("status"));
    }
    private static object? Pair(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging) : null;
    private static object NormalizedPair(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging) : Tuple(null, false);
    private static object? G325(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging, status.ChargingKnown) : null;
    private static object? CoolerMaster(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging, status.Transport, status.Model) : null;
    private static object? Model(GenericHidModel? value) => value is { } model ? Tuple(model.Key, model.Name) : null;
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
        // Python can receive objects impossible at the native byte[] boundary.
        // Explicitly normalize malformed Python objects to a failed/empty native read,
        // then execute the real decoder. Valid byte sequences are never rewritten.
        if (value.ValueKind is JsonValueKind.Null or JsonValueKind.True or JsonValueKind.False or JsonValueKind.String) return [];
        if (value.ValueKind == JsonValueKind.Object && !value.TryGetProperty("hex", out _)) return [];
        if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(item => item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int number) || number is < 0 or > 255)) return [];
        return Bytes(value);
    }
    private static HidDeviceInfo Info(JsonElement value)
    {
        // Missing/null usage and interface stay unavailable, never invented as zero.
        var info = VendorWaveOneAdapters.Info(value);
        return info with { InterfaceNumber = value.TryGetProperty("interface_number", out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt32() : -1 };
    }
    private static object? Selected(GenericHidProtocolProvider provider, JsonElement originals, bool all)
    {
        var original = originals.EnumerateArray().ToArray();
        var candidates = original.Select(Info).ToArray();
        var selected = provider.SelectCandidates(candidates, requireIdentity: false);
        var values = selected.Select(candidate => original[Array.FindIndex(candidates, item => item.Path.SequenceEqual(candidate.Path))]).ToArray();
        return all ? values : values.Length == 0 ? null : (object)values[0];
    }
    private static string RecordedKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values");
            var operation = step.GetProperty("operation").GetString();
            var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Parameter(params string[] names)
            {
                foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value;
                throw new InvalidDataException("Missing explicit Python fake argument: " + string.Join("/", names));
            }
            var normalized = operation switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "send_feature_report" or "write" => new HidReplayStep(operation == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport) { Request = Bytes(Parameter("data", "packet")), Result = error is null ? step.GetProperty("result").GetInt32() : null },
                "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)Parameter("report_id").GetInt32()), Length = Parameter("n", "length", "size").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("size", "n", "length").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms", "timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unimplemented output-input transcript operation: " + operation)
            };
            return normalized with { Failure = error };
        }).ToArray();
        return Key(steps, record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps,
        JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()),
        snapshot.Enumerations);
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement statuses, JsonElement enumerations) => Canonical(enumerations) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.NonBlocking, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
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
