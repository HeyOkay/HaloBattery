using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Source fixtures supply state and I/O; golden outputs and transcripts are assertions only.</summary>
public static partial class LinksRetentionAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["hyperx_alpha_wireless"] = 147, ["hyperx_cloud_flight"] = 22, ["hyperx_ngenuity"] = 36, ["jbl_hidv3"] = 17,
        ["jbl_quantum350"] = 42, ["nzxt"] = 79, ["urx"] = 153, ["vaxee"] = 73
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
            foreach (var snapshot in actual.Where(snapshot => snapshot.HasGoldenOracle))
            {
                bool observed = snapshot.Entries.GetArrayLength() == 0
                    ? group.Any(record => record.Record.GetProperty("enumeration").GetArrayLength() == 0)
                    : group.SelectMany(record => record.Record.GetProperty("enumeration").EnumerateArray()).Any(recorded => JsonElement.DeepEquals(snapshot.Entries, recorded));
                Assert.True(observed, group.Key.Provider + "." + group.Key.Test + ": source final enumeration is absent from the recorded context.");
            }
            var expected = group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal);
            Assert.Equal(group.Count(), expected.Count);
            var actualKeys = actual.Where(snapshot => snapshot.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
            Assert.True(expected.SetEquals(actualKeys), DescribeDifference(group.Key.Provider + "." + group.Key.Test, expected, actualKeys));
        }
        return records;
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "links-retention-source-helpers";
        public bool Supports(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            context.State["provider"] = new GenericHidProtocolProvider(context.Observation.Provider, context.Transport);
            return ValueTask.CompletedTask;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = context.Observation;
            var provider = (GenericHidProtocolProvider)context.State["provider"]!;
            var input = observation.Inputs;
            object? result = (observation.Provider, observation.Callable) switch
            {
                ("hyperx_alpha_wireless", "make_request") => EncodedBytes(provider.BuildRequest(AlphaExchange(input.GetProperty("selector").GetInt32()))),
                ("hyperx_alpha_wireless", "is_reply") => provider.Parse("echo", Bytes(input.GetProperty("r")), command: checked((byte)input.GetProperty("selector").GetInt32())) is not null,
                ("hyperx_alpha_wireless", "parse_connected") => provider.Parse("link", Bytes(input.GetProperty("r")))?.Online,
                ("hyperx_alpha_wireless", "parse_charging") => provider.Parse("charging", Bytes(input.GetProperty("r")))?.Charging,
                ("hyperx_alpha_wireless", "parse_level") => provider.Parse("battery", Bytes(input.GetProperty("r")))?.Level,
                ("hyperx_cloud_flight", "estimate_level") => provider.EstimateLevel(input.GetProperty("voltage").GetInt32()),
                ("hyperx_cloud_flight", "parse_reply") => Pair(provider.Parse("reply", Bytes(input.GetProperty("reply")))),
                ("hyperx_ngenuity", "request") => NgenuityRequest(provider, input),
                ("hyperx_ngenuity", "parse_link") => provider.Parse("link", Bytes(input.GetProperty("r")))?.Online,
                ("hyperx_ngenuity", "parse_battery") => Ngenuity(provider.Parse("battery", Bytes(input.GetProperty("r")))),
                ("jbl_hidv3", "parse_reply") => Pair(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                ("jbl_quantum350", "feature_byte") => provider.Parse("value", Bytes(input.GetProperty("report")), command: checked((byte)input.GetProperty("report_id").GetInt32()))?.Level,
                ("nzxt", "parse_telemetry") => Telemetry(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                ("nzxt", "candidates") => Selected(provider, input.GetProperty("ifaces"), true, false),
                ("urx", "make_request") => EncodedBytes(provider.BuildRequest("status")),
                ("urx", "parse_reply") => Pair(provider.Parse("reply", NativeBytes(input.GetProperty("r")))),
                ("urx", "_core75_model") => provider.MatchesIdentity(Info(input.GetProperty("d"))),
                ("urx", "pick") => Selected(provider, input.GetProperty("infos"), false, true),
                ("urx", "UrxProvider._ask") => Pair(await provider.QueryAsync(Info(input.GetProperty("d")), cancellationToken)),
                ("vaxee", "parse_reply") => provider.Parse("value", Bytes(input.GetProperty("resp")), command: checked((byte)input.GetProperty("cmd").GetInt32()))?.Level,
                ("vaxee", "display_name") => provider.DisplayName(input.GetProperty("product").GetString()!, input.GetProperty("is_dongle").GetBoolean()),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return GoldenResult.Returned(result);
        }
    }
    private static string AlphaExchange(int selector) => selector switch { 3 => "link", 12 => "charging", 11 => "battery", _ => throw new InvalidDataException("Unknown source selector.") };
    private static object NgenuityRequest(GenericHidProtocolProvider provider, JsonElement input)
    {
        var pair = (input.GetProperty("cmd").GetInt32(), input.GetProperty("sub").GetInt32());
        Assert.Contains(pair, new[] { (0x52, 1), (0x50, 2) });
        return EncodedBytes(provider.BuildRequest(pair.Item1 == 0x52 ? "link" : "battery"));
    }
    private static object? Pair(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging) : null;
    private static object? Ngenuity(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Charging, status.ChargingKnown, status.Voltage, status.Temperature) : null;
    private static object? Telemetry(ParsedHidStatus? value) => value is { } status ? Tuple(status.Level, status.Voltage, status.Charging) : null;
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
        if (value.ValueKind == JsonValueKind.Array && value.EnumerateArray().Any(item => !TrySourceInteger(item, out int number) || number is < 0 or > 255)) return [];
        return Bytes(value);
    }
    private static bool TrySourceInteger(JsonElement value, out int number)
    {
        number = 0;
        return value.ValueKind == JsonValueKind.Number && value.GetRawText().IndexOfAny(['.', 'e', 'E']) < 0 && value.TryGetInt32(out number);
    }
    private static HidDeviceInfo Info(JsonElement value)
    {
        // Missing/null usage and interface stay unavailable, never invented as zero.
        var info = VendorWaveOneAdapters.Info(value);
        int Integer(string name, int unavailable = 0) => value.TryGetProperty(name, out var item) &&
            TrySourceInteger(item, out int number) ? number : unavailable;
        return info with { VendorId = checked((ushort)Integer("vendor_id")), ProductId = checked((ushort)Integer("product_id")),
            UsagePage = checked((ushort)Integer("usage_page")), Usage = checked((ushort)Integer("usage")), InterfaceNumber = Integer("interface_number", -1) };
    }
    private static object? Selected(GenericHidProtocolProvider provider, JsonElement originals, bool all, bool requireIdentity)
    {
        var original = originals.EnumerateArray().ToArray();
        var candidates = original.Select(Info).ToArray();
        var selected = provider.SelectCandidates(candidates, requireIdentity: requireIdentity);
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
                "open_path" => new WireStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "send_feature_report" or "write" => new WireStep(operation == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport) { Request = Bytes(Parameter("data", "packet", "buf")), Result = error is null ? step.GetProperty("result").Clone() : null },
                "get_feature_report" => new WireStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)Parameter("report_id").GetInt32()), Length = Parameter("n", "length", "size").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "read" => new WireStep(HidReplayOperation.Read) { Length = Parameter("size", "n", "length").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms", "timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "close" => new WireStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unimplemented links-retention transcript operation: " + operation)
            };
            return normalized with { Failure = error };
        }).ToArray();
        return Key(steps, record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps,
        JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()),
        snapshot.Enumerations);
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
        _ => value.GetRawText()
    };
}
