using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardTransactionsAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["keychron"] = 178, ["cherry"] = 14, ["lofree"] = 192, ["monsgeek"] = 48, ["royuan"] = 49 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || r.Callable == "KeychronProvider.legacy_key_aliases");
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        foreach (var group in records.GroupBy(r => (r.Provider, r.Test)))
        {
            try
            {
                foreach (var alias in group.Where(r => r.Callable == "KeychronProvider.legacy_key_aliases"))
                { Assert.Empty(alias.Inputs.EnumerateObject()); Assert.Empty(alias.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(alias.Record.GetProperty("enumeration").EnumerateArray()); }
                var scenario = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                var expected = group.Select(r => r.Callable.EndsWith(".poll", StringComparison.Ordinal) ? "poll|" + RecordedPollKey(r) : "aliases|" + Canonical(r.Expected.GetProperty("return"))).ToHashSet(StringComparer.Ordinal);
                var actual = scenario.Polls.Select(s => "poll|" + SnapshotKey(s)).Concat(scenario.Aliases.Select(a => "aliases|" + Canonical(a))).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count);
                Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception error) { failures.Add(group.Key.Test + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(900, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "keyboard-transactions-source-helpers";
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
                ("keychron", "make_request") => EncodedBytes(KeychronProvider.MakeRequest(), "list"),
                ("keychron", "parse_level") => Pair(KeychronProvider.ParseLevel(Input("r"))),
                ("keychron", "_identity") => KeychronProvider.Identity(Info(i.GetProperty("info"))),
                ("keychron", "is_battery_collection") => KeychronProvider.IsBatteryCollection(Info(i.GetProperty("d"))),
                ("keychron", "output_fallback_allowed") => KeychronProvider.OutputFallbackAllowed(Info(i.GetProperty("d"))),
                ("cherry", "build_query") => EncodedBytes(CherryProvider.BuildQuery()),
                ("cherry", "parse_reply") => Pair(CherryProvider.ParseReply(Input("r"))),
                ("lofree", "frame") => EncodedBytes(LofreeProvider.Frame(Number("b2")), "list"),
                ("lofree", "payload") => EncodedNullable(LofreeProvider.Payload(Input("r"))),
                ("lofree", "flow_checksum") => LofreeProvider.FlowChecksum(Input("frame")),
                ("lofree", "flow_request") => EncodedBytes(LofreeProvider.FlowRequest(Number("cmd")), "list"),
                ("lofree", "flow_parse") => EncodedNullable(LofreeProvider.FlowParse(Input("r"), Number("cmd"))),
                ("monsgeek", "make_request") => EncodedBytes(MonsgeekProvider.MakeRequest(i.GetProperty("pid").ValueKind == JsonValueKind.Null ? null : Number("pid")), "list"),
                ("monsgeek", "parse_status") => Monsgeek(MonsgeekProvider.ParseStatus(Input("resp"))),
                ("royuan", "status_request") => EncodedBytes(RoyuanProvider.StatusRequest(), "list"),
                ("royuan", "parse_status") => Pair(RoyuanProvider.ParseStatus(Input("reply"))),
                ("royuan", "RoyuanProvider._status") => VendorWaveOneAdapters.Status(RoyuanProvider.Status(i.GetProperty("level").ValueKind == JsonValueKind.Null ? null : Number("level"), i.GetProperty("online").GetBoolean(), i.GetProperty("charging").GetBoolean(), i.GetProperty("charging_known").GetBoolean())),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pair((int First, bool Second)? value) => value is { } r ? Tuple(r.First, r.Second) : null;
    private static object? Monsgeek((int Level, int Mouse, int Kind)? value) => value is { } r ? Tuple(r.Level, r.Mouse, r.Kind) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? EncodedNullable(byte[]? value) => value is null ? null : EncodedBytes(value, "list");
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value)
    {
        // Native byte boundary: Python scalar/string/non-byte containers are
        // unavailable reads, never fabricated battery states. Still run parser.
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("hex", out _)) return GoldenValues.DecodeBytes(value).Bytes;
            if (value.TryGetProperty("tuple", out var tuple)) return Bytes(tuple);
            return [];
        }
        if (value.ValueKind != JsonValueKind.Array) return [];
        var result = new List<byte>(); foreach (var v in value.EnumerateArray()) { if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n is < 0 or > 255) return []; result.Add((byte)n); } return result.ToArray();
    }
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
                "get_feature_report" => new WireStep("get-feature", error is null ? Bytes(step.GetProperty("result")) : null, Num("length"), Num("report_id"), null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, Num("n", "size"), Num("timeout_ms", "timeout"), null, error),
                "set_nonblocking" => new WireStep("nonblocking", null, null, null, args.GetProperty("on").GetBoolean() ? 1 : 0, error),
                "close" => new WireStep("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unsourced keyboard transaction event")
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
