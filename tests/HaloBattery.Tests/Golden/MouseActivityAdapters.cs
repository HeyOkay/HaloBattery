using System.Text;
using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Stage 3B source-only reconstruction. Expected and transcript fields are read
// only by the comparison code after production has executed.
public static partial class MouseActivityAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    { ["atk_nearlink"] = 81, ["akko_s9"] = 218, ["darmoshark"] = 42 };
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
                var expected = group.Select(RecordedKey).ToHashSet(StringComparer.Ordinal);
                var actual = snapshots.Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count);
                Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception e) { failures.Add(group.Key.Test + ": " + e.GetType().Name + ": " + e.Message[..Math.Min(1400, e.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "mouse-activity-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation;
            Assert.Empty(r.Record.GetProperty("transport").EnumerateArray());
            if (r.Callable != "candidates") Assert.Empty(r.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var i = r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            int Number(string key) => i.GetProperty(key).GetInt32();
            object? result;
            if (r.Provider == "darmoshark" && r.Callable == "candidates")
            {
                var raw = i.GetProperty("infos").EnumerateArray().Select(e => e.Clone()).ToArray(); var infos = raw.Select(RawInfo).ToArray();
                var selected = DarmosharkProvider.Candidates(infos).Select(item => raw[Array.FindIndex(infos, source => ReferenceEquals(source, item))]).ToArray();
                result = selected;
                // The exporter collects nonempty descriptor-list RETURNS and
                // structurally deduplicates them, not additional HID enumerations.
                var projection = JsonSerializer.SerializeToElement(selected.Length == 0 ? Array.Empty<JsonElement[]>() : new[] { selected });
                Assert.Equal(Canonical(r.Record.GetProperty("enumeration")), Canonical(projection));
            }
            else result = (r.Provider, r.Callable) switch
            {
                ("atk_nearlink", "make_request") => EncodedBytes(AtkNearlinkProvider.MakeRequest(Number("request_code"), Number("report_id")), "list"),
                ("atk_nearlink", "parse_power") => AtkNearlinkProvider.ParsePower(Input("r"), Number("report_id")) is { } power ? Tuple(power.Level, power.Charging) : null,
                ("akko_s9", "frame_checksum") => AkkoS9Provider.FrameChecksum(Input("payload")),
                ("akko_s9", "make_request") => EncodedBytes(AkkoS9Provider.MakeRequest(Number("command")), "list"),
                ("akko_s9", "parse_reply") => AkkoS9Provider.ParseReply(Input("reply"), Number("command")) is { } reply ? EncodedBytes(reply, "list") : null,
                ("akko_s9", "parse_link") => AkkoS9Provider.ParseLink(Input("reply")),
                ("akko_s9", "parse_battery") => AkkoS9Provider.ParseBattery(Input("reply")),
                ("akko_s9", "AkkoS9Provider._status") => VendorWaveOneAdapters.Status(AkkoS9Provider.Status(i.GetProperty("level").ValueKind == JsonValueKind.Null ? null : Number("level"), i.GetProperty("online").GetBoolean(), i.GetProperty("charging").GetBoolean())),
                ("darmoshark", "checksum") => DarmosharkProvider.Checksum(Input("frame")),
                ("darmoshark", "make_query") => EncodedBytes(DarmosharkProvider.MakeQuery(i.GetProperty("wireless").GetBoolean())),
                ("darmoshark", "parse_reply") => DarmosharkProvider.ParseReply(Input("data")),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static JsonElement Json(string source) { using var d = JsonDocument.Parse(source); return d.RootElement.Clone(); }
    private static byte[] Bytes(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("hex", out _)) return GoldenValues.DecodeBytes(value).Bytes;
            if (value.TryGetProperty("tuple", out var tuple)) return Bytes(tuple);
            return [];
        }
        if (value.ValueKind != JsonValueKind.Array) return [];
        var result = new List<byte>();
        foreach (var item in value.EnumerateArray())
        { if (item.ValueKind != JsonValueKind.Number || !item.TryGetInt32(out int n) || n is < 0 or > 255) return []; result.Add((byte)n); }
        return result.ToArray();
    }
    private static byte[] PathBytes(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("hex", out _) && value.GetProperty("python_type").GetString() == "bytes") return Bytes(value);
        if (value.ValueKind != JsonValueKind.String) return [];
        try { return new UTF8Encoding(false, true).GetBytes(value.GetString()!); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return []; }
    }
    private static HidDeviceInfo RawInfo(JsonElement e)
    {
        int Number(string key, int fallback = 0) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
        ushort Unsigned(string key, ushort fallback = 0) { int n = Number(key, -1); return n is >= 0 and <= 65535 ? (ushort)n : fallback; }
        string? Text(string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new(e.TryGetProperty("path", out var p) ? PathBytes(p) : [], Unsigned("vendor_id"), Unsigned("product_id"), Text("serial_number"), 0, null, Text("product_string"), Unsigned("usage_page"), Unsigned("usage", 65535), Number("interface_number", -1));
    }
    private static string RecordedKey(GoldenObservation r)
    {
        var wire = new List<WireStep>();
        foreach (var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            var args = s.GetProperty("arguments").GetProperty("values"); string op = s.GetProperty("operation").GetString()!;
            string? error = s.TryGetProperty("raises", out var raised) ? raised.GetString() : null;
            JsonElement Val(params string[] names) { foreach (string name in names) if (args.TryGetProperty(name, out var v)) return v; throw new InvalidDataException("Missing source argument for " + op); }
            int Num(params string[] names) => Val(names).GetInt32();
            var result = error is null ? s.GetProperty("result") : Json("null");
            wire.Add(op switch
            {
                "open_path" => new("open", Convert.ToHexString(PathBytes(Val("path"))), null, null, null, error),
                "write" => new("write", Convert.ToHexString(Bytes(Val("data", "frame"))), null, null, error is null ? result : null, error),
                "read" => new("read", error is null ? Convert.ToHexString(Bytes(result)) : null, Num("length"), Num("timeout_ms", "timeout"), null, error),
                "close" => new("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unexpected source event: " + op)
            });
        }
        return Key(wire, r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s) => Key(s.Steps, JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), s.Enumerations);
    private static string Key(IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumeration) => Canonical(enumeration) + "|" + Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + Canonical(statuses);
    private static string Canonical(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", v.EnumerateObject().OrderBy(p => p.Name, StringComparer.Ordinal).Select(p => JsonSerializer.Serialize(p.Name) + ":" + Canonical(p.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", v.EnumerateArray().Select(Canonical)) + "]", JsonValueKind.String => JsonSerializer.Serialize(v.GetString()), _ => v.GetRawText()
    };
    private static string Difference(string test, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        string missing = expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault() ?? "", extra = actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault() ?? ""; int n = 0;
        while (n < Math.Min(missing.Length, extra.Length) && missing[n] == extra[n]) n++;
        string Slice(string text) { int start = Math.Max(0, n - 70); return start >= text.Length ? "" : text.Substring(start, Math.Min(400, text.Length - start)); }
        return $"{test}: expected {expected.Count}/actual {actual.Count}; first difference {n}; expected {Slice(missing)}; actual {Slice(extra)}";
    }
}
