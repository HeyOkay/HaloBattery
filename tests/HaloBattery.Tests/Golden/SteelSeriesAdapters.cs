using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

/// <summary>Actual Core parsers and named source fixtures, with Expected/transport used only for assertions.</summary>
public static partial class SteelSeriesAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("steelseries", "steelseries_elite");
    private static bool Grouped(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && observation.Callable.EndsWith(".poll", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        // One named source scenario per test; golden-pending.json observations must still fail.
        await GoldenGroups.ReplayAsync(records, r => (r.Provider, r.Test),
            async group => (await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test)).Select(SnapshotKey),
            RecordedPollKey, key => key.Test);
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "steelseries-independent-source-helpers";
        public bool Supports(GoldenObservation observation) => Counts.ContainsKey(observation.Provider) && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); var observation = context.Observation; var input = observation.Inputs;
            if (observation.Provider == "steelseries_elite")
            {
                object? result = observation.Callable switch
                {
                    "parse" => EliteFrame(SteelSeriesEliteProvider.Parse(Bytes(input.GetProperty("r")))),
                    "parse_reply" => EliteReply(SteelSeriesEliteProvider.ParseReply(Bytes(input.GetProperty("r")))),
                    "_order" => Order(SteelSeriesEliteProvider.Order(VendorWaveOneAdapters.Info(input.GetProperty("d")))),
                    _ => throw new InvalidDataException(observation.Identity)
                };
                return ValueTask.FromResult(GoldenResult.Returned(result));
            }
            if (observation.Callable == "_valid_level") return ValueTask.FromResult(GoldenResult.Returned(SteelSeriesProvider.ValidLevel(Integer(input.GetProperty("level")), input.GetProperty("maximum").GetInt32())));
            var frame = input.GetProperty("r");
            // Python-only invalid numeric objects are represented by nullable typed
            // fields. Real byte frames use the real byte parser; no invalid field is
            // cast/clamped into a byte, and no expected output chooses a branch.
            (int? Level, bool Charging, bool Online) parsed = frame.ValueKind == JsonValueKind.Array
                ? ParseValues(observation.Callable, frame.EnumerateArray().Select(Integer).ToArray())
                : ParseBytes(observation.Callable, Bytes(frame));
            return ValueTask.FromResult(GoldenResult.Returned(Tuple(parsed.Level, parsed.Charging, parsed.Online)));
        }
    }
    private static (int?, bool, bool) ParseBytes(string callable, byte[] r) => callable switch
    {
        "parse_nova7" => SteelSeriesProvider.ParseNova7(r), "parse_nova7_discrete" => SteelSeriesProvider.ParseNova7Discrete(r),
        "parse_nova5" => SteelSeriesProvider.ParseNova5(r), "parse_arctis7_plus" => SteelSeriesProvider.ParseArctis7Plus(r),
        "parse_gamebuds" => SteelSeriesProvider.ParseGameBuds(r), "parse_rival3" => SteelSeriesProvider.ParseRival3(r), "parse_aerox3" => SteelSeriesProvider.ParseAerox3(r),
        _ => throw new InvalidDataException(callable)
    };
    private static (int?, bool, bool) ParseValues(string callable, int?[] r) => callable switch
    {
        "parse_nova7" => SteelSeriesProvider.ParseNova7Values(r), "parse_nova7_discrete" => SteelSeriesProvider.ParseNova7DiscreteValues(r),
        "parse_nova5" => SteelSeriesProvider.ParseNova5Values(r), "parse_arctis7_plus" => SteelSeriesProvider.ParseArctis7PlusValues(r),
        "parse_gamebuds" => SteelSeriesProvider.ParseGameBudsValues(r), "parse_rival3" => SteelSeriesProvider.ParseRival3Values(r), "parse_aerox3" => SteelSeriesProvider.ParseAerox3Values(r),
        _ => throw new InvalidDataException(callable)
    };
    private static int? Integer(JsonElement value) => value.ValueKind == JsonValueKind.Number && value.GetRawText().IndexOfAny(['.', 'e', 'E']) < 0 && value.TryGetInt32(out int number) ? number : null;
    private static object? EliteFrame((string Kind, int Value, bool Charging)? result) => result is { } r ? Tuple(r.Kind, r.Value, r.Charging) : null;
    private static object? EliteReply((int? Level, bool Charging, int Power)? result) => result is { } r ? Tuple(r.Level, r.Charging, r.Power) : null;
    private static object Order((int Rank, int Page) result) => Tuple(result.Rank, result.Page);
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] value, string pythonType = "bytes") => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string RecordedPollKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Parameter(string name) => values.GetProperty(name);
            var normalized = step.GetProperty("operation").GetString() switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "write" => new HidReplayStep(HidReplayOperation.Write) { Request = Bytes(Parameter("data")), Result = error is null ? step.GetProperty("result").GetInt32() : null },
                // Optional Python timeout=None is the native nonblocking timeout0.
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("n").GetInt32(), TimeoutMilliseconds = Parameter("timeout").ValueKind == JsonValueKind.Null ? 0 : Parameter("timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "set_nonblocking" => new HidReplayStep(HidReplayOperation.SetNonBlocking) { NonBlocking = Parameter("on").GetBoolean() },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsourced SteelSeries operation")
            };
            return normalized with { Failure = error };
        });
        return Key(steps, FullChargeAnswer(record) ?? record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    // Deliberate difference (OpenMouse-Project/mouse-protocol src/steelseries/aerox9-wireless.ts @fbb6b751, AGPL-3.0,
    // facts only): an Aerox 5 / 9 Wireless answering d2 ff is fully charged on the cable (0x7F in the level bits), so
    // Halo reports 100 % charging where Python returned nothing. Only this one record of the named test changes, and
    // only after checking it still has exactly the old shape (one d2 ff read on the Aerox 9, empty return).
    private static JsonElement? FullChargeAnswer(GoldenObservation record)
    {
        if (record.Test != "test_steelseries_aerox.AeroxTest.test_invalid_level_is_not_emitted_and_next_good_reply_recovers") return null;
        var reads = record.Record.GetProperty("transport").EnumerateArray().Where(step => step.GetProperty("operation").GetString() == "read").ToArray();
        var reply = Bytes(Assert.Single(reads).GetProperty("result"));
        if (reply.Length < 2 || reply[0] != 0xd2 || reply[1] != 0xff) return null;
        Assert.Equal(JsonValueKind.Array, record.Expected.GetProperty("return").ValueKind);
        Assert.Empty(record.Expected.GetProperty("return").EnumerateArray());
        Assert.Contains("\"product_id\":6232", record.Record.GetProperty("enumeration").GetRawText().Replace(" ", ""), StringComparison.Ordinal);
        var status = new HaloBattery.Core.Abstractions.DeviceStatus("steelseries:1858", "SteelSeries Aerox 9 Wireless", 100, true, true, "steelseries", Kind: "mouse");
        return JsonSerializer.SerializeToElement(new[] { VendorWaveOneAdapters.Status(status) });
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps, JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), snapshot.Enumerations);
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement statuses, JsonElement enumeration) => Canonical(GoldenEnumerations.Normalize(enumeration)) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.NonBlocking, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
    private static string DescribeDifference(string scenario, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        string missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "", unexpected = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        int offset = 0; while (offset < Math.Min(missing.Length, unexpected.Length) && missing[offset] == unexpected[offset]) offset++;
        string Context(string value) => value.Substring(Math.Max(0, offset - 80), Math.Min(220, value.Length - Math.Max(0, offset - 80)));
        return $"{scenario}: expected {expected.Count} unique keys, actual {actual.Count}; first difference at {offset}. Expected context: {Context(missing)}; actual context: {Context(unexpected)}";
    }
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]", JsonValueKind.String => JsonSerializer.Serialize(value.GetString()), _ => value.GetRawText()
    };
}
