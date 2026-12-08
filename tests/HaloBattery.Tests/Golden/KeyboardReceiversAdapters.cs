using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class KeyboardReceiversAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["aula_f108"] = 63, ["attackshark_x66"] = 45, ["atk_keyboard"] = 307 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || r.Callable.EndsWith("legacy_key_aliases", StringComparison.Ordinal) || r.Callable.EndsWith(".<locals>.found", StringComparison.Ordinal));
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        foreach (var group in records.GroupBy(r => (r.Provider, r.Test)))
        {
            try
            {
                var scenario = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                var expected = group.Select(r => r.Callable.EndsWith(".poll", StringComparison.Ordinal) ? "poll|" + RecordedPollKey(r) : RecordedHelperKey(r)).ToHashSet(StringComparer.Ordinal);
                var actual = scenario.Polls.Where(s => s.HasGoldenOracle).Select(s => "poll|" + SnapshotKey(s)).Concat(scenario.Helpers.Select(HelperKey)).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count); Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception error) { failures.Add(group.Key.Test + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(1100, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed record Helper(string Callable, JsonElement Inputs, JsonElement Result, JsonElement Enumeration);
    private static string HelperKey(Helper s) => s.Callable + "|" + Canonical(s.Inputs) + "|" + Canonical(s.Result) + "|" + Canonical(s.Enumeration);
    private static string RecordedHelperKey(GoldenObservation r)
    { Assert.Empty(r.Record.GetProperty("transport").EnumerateArray()); return HelperKey(new(r.Callable, r.Inputs, r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"))); }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "keyboard-receivers-source-helpers";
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
                ("aula_f108", "make_request") => EncodedBytes(AulaF108Provider.MakeRequest()),
                ("aula_f108", "parse_reply") => AulaF108Provider.ParseReply(Input("report")),
                ("aula_f108", "receiver_path") => EncodedPath(i.GetProperty("path")),
                ("attackshark_x66", "make_request") => EncodedBytes(AttackSharkX66Provider.MakeRequest(), "list"),
                ("attackshark_x66", "_strip_id") => EncodedList(AttackSharkX66Provider.StripId(Input("data"))),
                ("attackshark_x66", "parse_reply") => AttackSharkX66Provider.ParseReply(Input("r")),
                ("attackshark_x66", "pick") => Pick(i.GetProperty("infos")),
                ("atk_keyboard", "battery_reply") => Pair(AtkKeyboardProvider.BatteryReply(Input("report"), Number("sequence"))),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pair((int First, bool Second)? value) => value is { } r ? Tuple(r.First, r.Second) : null;
    private static object Pick(JsonElement source)
    {
        var raw = source.EnumerateArray().Select(e => e.Clone()).ToArray(); var infos = raw.Select(VendorWaveOneAdapters.Info).ToArray();
        return AttackSharkX66Provider.Pick(infos).Select(info => raw[Array.FindIndex(infos, candidate => ReferenceEquals(candidate, info))]).ToArray();
    }
    private static object? EncodedPath(JsonElement source)
    { var result = source.ValueKind == JsonValueKind.String ? AulaF108Provider.ReceiverPath(source.GetString()) : AulaF108Provider.ReceiverPath(Bytes(source)); return result is null ? null : EncodedBytes(result); }
    private static object EncodedList(byte[] bytes) => bytes.Length == 0 ? Array.Empty<object>() : EncodedBytes(bytes, "list");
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
                "write" => new WireStep("write", Data("data", "packet", "request"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "get_feature_report" => new WireStep("get-feature", error is null ? Bytes(step.GetProperty("result")) : null, Num("length"), Num("report_id"), null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet", "request"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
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
