using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class TurtleBeachAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("turtlebeach");
    private static bool Grouped(GoldenObservation observation) => observation.Provider == "turtlebeach" && observation.Callable.StartsWith("TurtleBeachProvider.", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, record => record.Test, async group =>
            {
                var actual = await RunSourceScenarioAsync(group.Key);
                return actual.Polls.Where(snapshot => snapshot.HasGoldenOracle).Select(SnapshotKey).Concat(actual.Calls.Select(CallKey));
            },
            record => record.Callable == "TurtleBeachProvider.poll" ? RecordedPollKey(record) : StateKey(record.Callable, record.Inputs, record.Expected.GetProperty("return")));
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "turtlebeach-independent-source-helpers";
        public bool Supports(GoldenObservation observation) => observation.Provider == "turtlebeach" && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); var observation = context.Observation; var input = observation.Inputs;
            byte[][] Frames() => input.GetProperty("frames").EnumerateArray().Select(Bytes).ToArray();
            JsonElement[] Documents() => input.GetProperty("docs").EnumerateArray().Select(doc => doc.Clone()).ToArray();
            object? result = observation.Callable switch
            {
                "race_frame" => EncodedBytes(TurtleBeachProvider.RaceFrame(input.GetProperty("cmd_id").GetInt32(), Bytes(input.GetProperty("payload")))),
                "coap_get" => EncodedBytes(TurtleBeachProvider.CoapGet(input.GetProperty("path").GetString()!)),
                "strip_frames" => EncodedBytes(TurtleBeachProvider.StripFrames(Frames())),
                "json_documents" => TurtleBeachProvider.JsonDocuments(Bytes(input.GetProperty("blob"))).Select(document => document.Value).ToArray(),
                "status_from_documents" => Status(TurtleBeachProvider.StatusFromDocuments(Documents())),
                "charging_from_documents" => TurtleBeachProvider.ChargingFromDocuments(Documents()),
                "_status_record" => TurtleBeachProvider.StatusRecord(Frames())?.Value,
                "is_vendor_interface" => TurtleBeachProvider.IsVendorInterface(VendorWaveOneAdapters.Info(input.GetProperty("d"))),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private sealed record CallSnapshot(string Callable, JsonElement Inputs, JsonElement Result);
    private static CallSnapshot Call(string callable, object inputs, object? result) => new(callable, JsonSerializer.SerializeToElement(inputs), JsonSerializer.SerializeToElement(result));
    private static string CallKey(CallSnapshot snapshot) => StateKey(snapshot.Callable, snapshot.Inputs, snapshot.Result);
    private static string StateKey(string callable, JsonElement inputs, JsonElement result) => callable + "|" + Canonical(inputs) + "|" + Canonical(result);
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object Status((int? Level, string? Name) result) => Tuple(result.Level, result.Name);
    private static object Reading((int? Level, string? Name, bool? Charging) result) => Tuple(result.Level, result.Name, result.Charging);
    private static object EncodedBytes(byte[] value) => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = "bytes" };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string RecordedPollKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            var normalized = step.GetProperty("operation").GetString() switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(values.GetProperty("path")) },
                "write" => new HidReplayStep(HidReplayOperation.Write) { Request = Bytes(values.GetProperty("data")), Result = error is null ? step.GetProperty("result").GetInt32() : null },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unexpected exported TurtleBeach operation")
            };
            return normalized with { Failure = error };
        });
        return Key(steps, ExpiredHoldChargingUnknown(record, NormalizeUnknownCharging(record.Expected.GetProperty("return"))), record.Record.GetProperty("enumeration"));
    }
    private const string ExpiredHoldTest = "test_device_pr194_turtlebeach.TurtleBeachTests.test_the_kept_level_expires_with_the_sleep_window";
    // #957 review, a deliberate difference from Python for this one test: past the 300 s sleep window the held charging
    // flag expires with the held level, so the level-less online row reports charging unknown instead of the cached
    // false-and-known flag. Only that test's expired record (exactly the old shape, asserted) is projected.
    private static JsonElement ExpiredHoldChargingUnknown(GoldenObservation record, JsonElement statuses)
    {
        if (record.Test != ExpiredHoldTest) return statuses;
        var rows = statuses.EnumerateArray().ToArray(); var fields = Assert.Single(rows).GetProperty("fields");
        if (fields.GetProperty("level").ValueKind != JsonValueKind.Null) { Assert.Equal(86, fields.GetProperty("level").GetInt32()); return statuses; }
        Assert.Equal((true, false, true), (fields.GetProperty("online").GetBoolean(), fields.GetProperty("charging").GetBoolean(), fields.GetProperty("charging_known").GetBoolean()));
        var projected = fields.EnumerateObject().ToDictionary(field => field.Name, field => (object?)field.Value.Clone(), StringComparer.Ordinal); projected["charging_known"] = false;
        return JsonSerializer.SerializeToElement(new[] { new { dataclass = rows[0].GetProperty("dataclass").GetString(), fields = projected } });
    }
    private static string SnapshotKey(Snapshot snapshot) => Key(snapshot.Steps, JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), snapshot.Enumerations);
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement statuses, JsonElement enumeration) => Canonical(GoldenEnumerations.Normalize(enumeration)) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Result, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
    private static JsonElement NormalizeUnknownCharging(JsonElement statuses)
    {
        // Provider-local assertion projection only: Python bool-or-None status
        // becomes Core's bool plus ChargingKnown. No projected value drives IO.
        var records = statuses.EnumerateArray().Select(record =>
        {
            var fields = record.GetProperty("fields").EnumerateObject().ToDictionary(field => field.Name, field => (object?)field.Value.Clone(), StringComparer.Ordinal);
            if (record.GetProperty("fields").GetProperty("charging").ValueKind == JsonValueKind.Null) { Assert.True(record.GetProperty("fields").GetProperty("charging_known").GetBoolean()); fields["charging"] = false; fields["charging_known"] = false; }
            return new { dataclass = record.GetProperty("dataclass").GetString(), fields };
        }).ToArray();
        return JsonSerializer.SerializeToElement(records);
    }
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
