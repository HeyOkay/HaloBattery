using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Named Python fixtures supply state and I/O; recorded results are assertions only.</summary>
public static partial class FeatureStatusAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["am_infinity"] = 36, ["arbiter"] = 9, ["gwolves"] = 20, ["machenike"] = 9,
        ["ninjutso_sora_v3"] = 31, ["ninjutso_sprime"] = 12, ["redsquare"] = 30, ["royal_kludge"] = 11
    };

    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Grouped(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && observation.Callable.EndsWith(".poll", StringComparison.Ordinal);

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        foreach (var group in records.GroupBy(record => (record.Provider, record.Test)))
        {
            // Execute every source call, including calls deduplicated by the exporter,
            // before reading Expected or the recorded transport transcript.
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
            Assert.Equal(expected.Order(StringComparer.Ordinal), actual.Select(SnapshotKey).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        }
        return records;
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "feature-status-source-helpers";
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
            object? result = observation.Provider switch
            {
                "am_infinity" => observation.Callable switch
                {
                    "parse_charge" => provider.Parse("charge", Bytes(input.GetProperty("frame")))?.Level,
                    "control_collection" => Selected(provider, input.GetProperty("ifaces"), false),
                    _ => throw new InvalidDataException(observation.Identity)
                },
                "arbiter" => Arbiter(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                "gwolves" => observation.Callable switch
                {
                    "old_request" => EncodedBytes(provider.BuildRequest("old", cable: input.GetProperty("wired").GetBoolean())[1..]),
                    "parse_old" => OldReading(provider.Parse("old", Bytes(input.GetProperty("resp")))),
                    _ => throw new InvalidDataException(observation.Identity)
                },
                "machenike" => Connected(provider.Parse("status", Bytes(input.GetProperty("r")), cable: input.GetProperty("cable").GetBoolean())),
                "ninjutso_sora_v3" => observation.Callable switch
                {
                    "make_request" => EncodedBytes(provider.BuildRequest(input.GetProperty("command").GetInt32() == 0x12 ? "battery" : "charging", command: checked((byte)input.GetProperty("command").GetInt32()))[1..]),
                    "parse_value" => provider.Parse(input.GetProperty("command").GetInt32() == 0x12 ? "battery" : "charging", Bytes(input.GetProperty("reply")), command: checked((byte)input.GetProperty("command").GetInt32()))?.Level,
                    "_candidate_paths" => Selected(provider, input.GetProperty("infos"), true),
                    _ => throw new InvalidDataException(observation.Identity)
                },
                "ninjutso_sprime" => observation.Callable switch
                {
                    "model" => Model(provider.Model(checked((ushort)input.GetProperty("pid").GetInt32()))),
                    "parse_reply" => Sprime(provider.Parse("status", Bytes(input.GetProperty("r")), cable: input.GetProperty("cable").GetBoolean(), allowFull: input.GetProperty("allow_full").GetBoolean())),
                    _ => throw new InvalidDataException(observation.Identity)
                },
                "redsquare" => observation.Callable switch
                {
                    "make_request" => EncodedBytes(provider.BuildRequest("settings")),
                    "_without_report_id" => EncodedBytes(provider.Normalize("reply", Bytes(input.GetProperty("report")))),
                    "parse_reply" => provider.Parse("reply", Bytes(input.GetProperty("report")))?.Level,
                    "pick" => Selected(provider, input.GetProperty("infos"), false),
                    _ => throw new InvalidDataException(observation.Identity)
                },
                "royal_kludge" => RoyalKludge(provider.Parse("reply", Bytes(input.GetProperty("r")))),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }

    private static object? Arbiter(ParsedHidStatus? value) => value is { } reading ? Tuple(reading.Level, reading.Charging, reading.State) : null;
    private static object OldReading(ParsedHidStatus? value) => value is { } reading ? Tuple(reading.Level, reading.Charging) : Tuple(null, null);
    private static object? Connected(ParsedHidStatus? value) => value is { } reading ? Tuple(reading.Online, reading.Level, reading.Charging) : null;
    private static object? Sprime(ParsedHidStatus? value) => value is { } reading ? Tuple(reading.Level, reading.Charging, reading.Online) : null;
    private static object? RoyalKludge(ParsedHidStatus? value) => value is { } reading ? Tuple(reading.Level, reading.Charging, reading.Voltage) : null;
    private static object? Model(GenericHidModel? value) => value is { } model ? Tuple(model.Key, model.Name, model.Cable) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] value, string pythonType = "list") => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => [], // The Sora Python fake's None maps explicitly to a native empty read.
        JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(),
        _ => GoldenValues.DecodeBytes(value).Bytes
    };
    private static object? Selected(GenericHidProtocolProvider provider, JsonElement originals, bool all)
    {
        var original = originals.EnumerateArray().ToArray();
        var candidates = original.Select(VendorWaveOneAdapters.Info).ToArray();
        var selected = provider.SelectCandidates(candidates, requireIdentity: provider.Name != "am_infinity");
        var values = selected.Select(candidate => original[Array.FindIndex(candidates, item => item.Path.SequenceEqual(candidate.Path))]).ToArray();
        if (all) return values;
        return values.Length == 0 ? null : (object)values[0];
    }

    private static string RecordedKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            Assert.False(step.TryGetProperty("raises", out _));
            var values = step.GetProperty("arguments").GetProperty("values");
            var operation = step.GetProperty("operation").GetString();
            JsonElement Parameter(params string[] names)
            {
                foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value;
                throw new InvalidDataException("Missing explicit Python fake argument: " + string.Join("/", names));
            }
            return operation switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "send_feature_report" or "write" => new HidReplayStep(operation == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport) { Request = Bytes(Parameter("data", "packet")), Result = step.GetProperty("result").GetInt32() },
                "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)Parameter("report_id").GetInt32()), Length = Parameter("n", "length", "size").GetInt32(), Response = Bytes(step.GetProperty("result")) },
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("size").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms").GetInt32(), Response = Bytes(step.GetProperty("result")) },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unimplemented explicit feature-status transcript operation: " + operation)
            };
        }).ToArray();
        return Key(steps, record.Expected.GetProperty("return"));
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps, JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()));
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement statuses) => Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId }))) + "|" + Canonical(statuses);
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        _ => value.GetRawText()
    };
}
