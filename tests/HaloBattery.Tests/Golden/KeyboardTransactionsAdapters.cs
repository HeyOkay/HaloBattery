using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardTransactionsAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("keychron", "cherry", "lofree", "monsgeek", "royuan");
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || r.Callable == "KeychronProvider.legacy_key_aliases");
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, r => (r.Provider, r.Test), async group =>
            {
                foreach (var alias in group.Where(r => r.Callable == "KeychronProvider.legacy_key_aliases"))
                { Assert.Empty(alias.Inputs.EnumerateObject()); Assert.Empty(alias.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(alias.Record.GetProperty("enumeration").EnumerateArray()); }
                var scenario = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                return scenario.Polls.Select(s => "poll|" + SnapshotKey(s)).Concat(scenario.Aliases.Select(a => "aliases|" + Canonical(a)));
            },
            r => r.Callable.EndsWith(".poll", StringComparison.Ordinal) ? "poll|" + RecordedPollKey(r) : "aliases|" + Canonical(r.Expected.GetProperty("return")), key => key.Test);
        return records;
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
                // keychron.py #575 parsers (test_keychron_ports.py)
                ("keychron", "_strip_id") => EncodedBytes(KeychronProvider.StripId(Input("report"))),
                ("keychron", "make_4k_request") => EncodedBytes(KeychronProvider.Make4kRequest(checked((byte)Number("cmd")), checked((byte)Number("sub"))), "list"),
                ("keychron", "parse_4k") => Pair(KeychronProvider.Parse4k(Input("reply"))),
                ("keychron", "parse_legacy") => KeychronProvider.ParseLegacy(Input("reply")) is { } legacy ? Tuple(legacy.MousePid, legacy.Level, legacy.Charging) : null,
                ("keychron", "parse_raw_keyboard") => Pair(KeychronProvider.ParseRawKeyboard(Input("reply"), Number("pid"))),
                ("keychron", "KeychronProvider._slot_pid") => KeychronProvider.SlotPid(Input("reply"), i.GetProperty("wanted").GetProperty("set").EnumerateArray().Select(v => v.GetInt32()).ToHashSet()),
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
                ("royuan", "RoyuanProvider._status") => VendorWaveOneAdapters.Status(RoyuanProvider.Status(checked((ushort)Number("pid")), i.GetProperty("level").ValueKind == JsonValueKind.Null ? null : Number("level"), i.GetProperty("online").GetBoolean(), i.GetProperty("charging").GetBoolean(), i.GetProperty("charging_known").GetBoolean(), i.GetProperty("note").GetBoolean())),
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
