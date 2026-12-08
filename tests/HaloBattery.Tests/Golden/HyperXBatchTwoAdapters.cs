using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class HyperXBatchTwoAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["hyperx"] = 76, ["hyperx_cloud3"] = 97, ["hyperx_cloud3s"] = 140, ["hyperx_cloud_core"] = 14 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && r.Callable.EndsWith(".poll", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        foreach (var group in records.GroupBy(r => (r.Provider, r.Test)))
        {
            try
            {
                var snapshots = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                var expected = group.Select(RecordedPollKey).ToHashSet(StringComparer.Ordinal);
                var actual = snapshots.Where(s => s.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count);
                Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception error) { failures.Add(group.Key.Test + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(900, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "hyperx-batch-two-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var i = r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            int Number(string key) => i.GetProperty(key).GetInt32();
            object? result = (r.Provider, r.Callable) switch
            {
                ("hyperx", "make_request") => EncodedBytes(HyperXProvider.MakeRequest(Number("cmd")), "list"),
                ("hyperx", "kingston_request") => EncodedBytes(HyperXProvider.KingstonRequest(Number("cmd"), Number("payload")), "list"),
                ("hyperx", "parse_level") => HyperXProvider.ParseLevel(Input("r")),
                ("hyperx", "parse_charging") => HyperXProvider.ParseCharging(Input("r")),
                ("hyperx", "parse_kingston_reply") => EncodedNullable(HyperXProvider.ParseKingstonReply(Input("r"), Number("cmd"))),
                ("hyperx", "parse_kingston_level") => HyperXProvider.ParseKingstonLevel(Input("reply")),
                ("hyperx", "parse_kingston_charging") => HyperXProvider.ParseKingstonCharging(Input("reply")),
                ("hyperx_cloud3", "make_request") => EncodedBytes(HyperXCloud3Provider.MakeRequest(Number("cmd")), "list"),
                ("hyperx_cloud3", "parse_battery") => HyperXCloud3Provider.ParseBattery(Input("r")),
                ("hyperx_cloud3", "parse_charging") => HyperXCloud3Provider.ParseCharging(Input("r")),
                ("hyperx_cloud3s", "make_request") => EncodedBytes(HyperXCloud3SProvider.MakeRequest(Number("cmd")), "list"),
                ("hyperx_cloud3s", "parse") => ParsedS(HyperXCloud3SProvider.Parse(Input("r"))),
                ("hyperx_cloud3s", "charging_flag") => HyperXCloud3SProvider.ChargingFlag(i.GetProperty("state").ValueKind == JsonValueKind.Null ? null : Number("state")),
                ("hyperx_cloud3s", "_order") => Ordered(HyperXCloud3SProvider.Order(VendorWaveOneAdapters.Info(i.GetProperty("d")))),
                ("hyperx_cloud_core", "parse_response") => ParsedCore(HyperXCloudCoreProvider.ParseResponse(Input("reply"))),
                ("hyperx_cloud_core", "voltage_to_percent") => HyperXCloudCoreProvider.VoltageToPercent(Number("voltage")),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? ParsedS((string Kind, int Value)? value) => value is { } r ? Tuple(r.Kind, r.Value) : null;
    private static object? ParsedCore((int Voltage, bool? Charging)? value) => value is { } r ? Tuple(r.Voltage, r.Charging) : null;
    private static object Ordered((int Rank, int Page) value) => Tuple(value.Rank, value.Page);
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? EncodedNullable(byte[]? value) => value is null ? null : EncodedBytes(value, "list");
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string RecordedPollKey(GoldenObservation r)
    {
        var steps = r.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var args = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? raised.GetString() : null;
            byte[] Data(params string[] names) { foreach (string name in names) if (args.TryGetProperty(name, out var v)) return Bytes(v); throw new InvalidDataException("Missing source packet"); }
            int? Num(params string[] names) { foreach (string name in names) if (args.TryGetProperty(name, out var v)) return v.GetInt32(); return null; }
            return step.GetProperty("operation").GetString() switch
            {
                "open_path" => new WireStep("open", Data("path"), null, null, null, error),
                "write" => new WireStep("write", Data("data", "packet"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, Num("n", "size"), Num("timeout_ms", "timeout"), null, error),
                "set_nonblocking" => new WireStep("nonblocking", null, null, null, args.GetProperty("on").GetBoolean() ? 1 : 0, error),
                "close" => new WireStep("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unsourced HyperX event")
            };
        });
        return Key(steps, r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s) => Key(s.Steps, JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), s.Enumerations);
    private static string Key(IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumeration) => Canonical(enumeration) + "|" + Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + Canonical(statuses);
    private static string Difference(string name, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        string missing = expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault() ?? "", unexpected = actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault() ?? ""; int n = 0;
        while (n < Math.Min(missing.Length, unexpected.Length) && missing[n] == unexpected[n]) n++;
        string Slice(string value) => value.Substring(Math.Max(0, n - 70), Math.Min(220, value.Length - Math.Max(0, n - 70)));
        return $"{name}: expected{expected.Count}/actual{actual.Count}, difference{n}; expected {Slice(missing)}; actual {Slice(unexpected)}";
    }
    private static string Canonical(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", v.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => JsonSerializer.Serialize(x.Name) + ":" + Canonical(x.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", v.EnumerateArray().Select(Canonical)) + "]", JsonValueKind.String => JsonSerializer.Serialize(v.GetString()), _ => v.GetRawText()
    };
}
