using System.Text;
using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Fixtures are transcribed from the frozen named Python tests. Expected and
// transport are consumed only by RecordedKey, after production has executed.
public static partial class AuroraSinowealthAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    { ["lamzu"] = 8, ["lamzu_sw"] = 160, ["io_aurora"] = 291, ["glorious"] = 226 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && r.Callable.Contains('.');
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
        public string Name => "aurora-sinowealth-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation;
            Assert.Empty(r.Record.GetProperty("transport").EnumerateArray());
            if (r.Callable != "pick") Assert.Empty(r.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); await ValueTask.CompletedTask; var r = context.Observation; var i = r.Inputs;
            object? result;
            if (r.Callable is "vendor_collection" or "select_endpoint" or "candidate" or "pick")
            {
                string key = r.Callable == "vendor_collection" ? "ifaces" : r.Callable == "select_endpoint" ? "inventory" : "infos";
                var raw = i.GetProperty(key).EnumerateArray().Select(e => e.Clone()).ToArray(); var infos = raw.Select(RawInfo).ToArray();
                object? Original(HidDeviceInfo? selected) => selected is null ? null : raw[Array.FindIndex(infos, item => ReferenceEquals(item, selected))];
                switch (r.Callable)
                {
                    case "vendor_collection": result = Original(LamzuProvider.VendorCollection(infos)); break;
                    case "select_endpoint":
                        try { result = Original(LamzuSwProvider.SelectEndpoint(infos)); }
                        catch (ArgumentException) { return GoldenResult.Raised("_DiagnosticError"); }
                        break;
                    case "candidate": result = Original(IoAuroraProvider.Candidate(infos, Pid(i))); break;
                    case "pick":
                        var f = new Fixture("glorious") { Entries = raw, CapturePick = false, Caps = new(0,0,65) }; f.Enumerations.Add(raw);
                        var selected = new GloriousProvider(f, f.Clock, f.Metadata).Pick(infos, token);
                        result = selected.Select(Original).ToArray();
                        Assert.Equal(Canonical(r.Record.GetProperty("enumeration")), Canonical(EnumerationSnapshot(f)));
                        Assert.Empty(f.Steps); Assert.Equal(0, f.Opens); break;
                    default: throw new InvalidDataException(r.Identity);
                }
            }
            else result = (r.Provider, r.Callable) switch
            {
                ("lamzu_sw", "make_request") => EncodedBytes(LamzuSwProvider.MakeRequest()),
                ("lamzu_sw", "parse_reply") => LamzuSwProvider.ParseReply(ReplyBytes(i.GetProperty("data"))) is { } sw ? Tuple(sw.Level, sw.Charging, sw.ChargingKnown) : null,
                ("io_aurora", "is_aurora") => IoAuroraProvider.IsAurora(RawInfo(i.GetProperty("info")), Pid(i)),
                ("io_aurora", "power_reply") => IoAuroraProvider.PowerReply(ReplyBytes(i.GetProperty("data"))) is { } io ? Tuple(io.Level, io.Charging, io.ChargingKnown) : null,
                ("glorious", "make_request") => EncodedBytes(GloriousProvider.MakeRequest(i.GetProperty("length").GetInt32()), "list"),
                ("glorious", "parse_reply") => GloriousProvider.ParseReply(ReplyBytes(i.GetProperty("r"))) is { } g ? Tuple(g.Level, g.Charging) : null,
                ("glorious", "is_battery_frame") => GloriousProvider.IsBatteryFrame(ReplyBytes(i.GetProperty("r"))),
                _ => throw new InvalidDataException(r.Identity)
            };
            return GoldenResult.Returned(result);
        }
    }
    private static ushort? Pid(JsonElement i) => i.TryGetProperty("pid", out var p) && p.ValueKind == JsonValueKind.Number ? p.GetUInt16() : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static JsonElement Json(string source) { using var d = JsonDocument.Parse(source); return d.RootElement.Clone(); }
    private static JsonElement Packet(byte[] bytes, string pythonType = "list") => JsonSerializer.SerializeToElement(EncodedBytes(bytes, pythonType));
    // Python strict parsers reject strings/scalars as containers even if their
    // UTF-8 bytes happen to resemble a valid reply. Paths use Bytes separately.
    private static byte[] ReplyBytes(JsonElement value) => value.ValueKind is JsonValueKind.Array or JsonValueKind.Object ? Bytes(value) : [];
    private static byte[] Bytes(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("hex", out _)) return GoldenValues.DecodeBytes(value).Bytes;
            if (value.TryGetProperty("tuple", out var tuple)) return Bytes(tuple);
            return [];
        }
        if (value.ValueKind == JsonValueKind.String)
        { try { return new UTF8Encoding(false, true).GetBytes(value.GetString()!); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return []; } }
        if (value.ValueKind != JsonValueKind.Array) return [];
        var bytes = new List<byte>();
        foreach (var v in value.EnumerateArray())
        { if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n is < 0 or > 255) return []; bytes.Add((byte)n); }
        return bytes.ToArray();
    }
    // Native descriptors cannot contain Python bool/float/list scalars. Each
    // unavailable numeric field maps to a nonmatching typed sentinel, preserving
    // the source rejection; results map back to the ORIGINAL source dictionary.
    private static HidDeviceInfo RawInfo(JsonElement e)
    {
        int Number(string key, int fallback = 0) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? n : fallback;
        ushort Unsigned(string key, ushort fallback = 0) { int n = Number(key, -1); return n is >= 0 and <= 65535 ? (ushort)n : fallback; }
        string? Text(string key) => e.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new(e.TryGetProperty("path", out var p) ? Bytes(p) : [], Unsigned("vendor_id"), Unsigned("product_id"), Text("serial_number"), 0, null, Text("product_string"), Unsigned("usage_page"), Unsigned("usage", 65535), Number("interface_number", -1));
    }
    private static JsonElement Entry(int pid, string path, int page, int usage, int iface, string? product = null, int? vid = null)
    {
        var e = new Dictionary<string, object?> { ["product_id"] = pid, ["path"] = EncodedBytes(Encoding.UTF8.GetBytes(path)), ["usage_page"] = page, ["usage"] = usage, ["interface_number"] = iface };
        if (product is not null) e["product_string"] = product; if (vid is int v) e["vendor_id"] = v; return JsonSerializer.SerializeToElement(e);
    }
    private static JsonElement Change(JsonElement e, string field, JsonElement value) => Json("{" + string.Join(",", e.EnumerateObject().Select(p => JsonSerializer.Serialize(p.Name) + ":" + (p.Name == field ? value : p.Value).GetRawText())) + "}");
    private static string DataKey(JsonElement v)
    {
        byte[] bytes = Bytes(v);
        bool invalidContainer = v.ValueKind == JsonValueKind.Null || (v.ValueKind == JsonValueKind.Array && v.GetArrayLength() > 0 && bytes.Length == 0);
        return invalidContainer ? "native-unavailable:" + Canonical(v) : Convert.ToHexString(bytes);
    }
    private static string? Error(JsonElement e) => e.TryGetProperty("raises", out var error) ? error.GetString() : null;
    private static string RecordedKey(GoldenObservation r)
    {
        var wire = new List<WireStep>();
        foreach (var s in r.Record.GetProperty("transport").EnumerateArray())
        {
            var a = s.GetProperty("arguments").GetProperty("values"); string op = s.GetProperty("operation").GetString()!; string? error = Error(s);
            JsonElement Val(params string[] names) { foreach (string n in names) if (a.TryGetProperty(n, out var v)) return v; throw new InvalidDataException("Missing source argument"); }
            int Num(params string[] names) => Val(names).GetInt32();
            var result = error is null ? s.GetProperty("result") : Json("null");
            wire.Add(op switch
            {
                "open_path" => new("open", DataKey(Val("path")), null, null, null, error),
                "write" => new("write", DataKey(Val("data", "payload", "frame")), null, null, error is null ? result : null, error),
                "send_feature_report" => new("feature", DataKey(Val("data", "payload", "frame")), null, null, error is null ? result : null, error),
                "read" => new("read", error is null ? DataKey(result) : null, Num("size", "length", "n"), Num("timeout", "timeout_ms"), null, error),
                "get_feature_report" => new("get-feature", error is null ? DataKey(result) : null, Num("size", "length", "n"), Num("rid", "report_id", "report"), null, error),
                "close" => new("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unexpected Aurora source event: " + op)
            });
        }
        return Key(wire, r.Expected, r.Record.GetProperty("enumeration")) + AcknowledgementTag(r.Provider, r.Callable, r.Inputs);
    }
    private static string SnapshotKey(Snapshot s) => Key(s.Steps, s.Outcome, s.Enumerations) + s.Tag;
    private static string AcknowledgementTag(string provider, string callable, JsonElement inputs) => provider == "lamzu_sw" && callable.EndsWith(".probe_experimental", StringComparison.Ordinal) && inputs.TryGetProperty("acknowledged", out var ack) && ack.ValueKind != JsonValueKind.True ? "|ack=" + Canonical(ack) : "";
    private static string Key(IEnumerable<WireStep> steps, JsonElement outcome, JsonElement enumeration) => Canonical(enumeration) + "|" + Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + Canonical(outcome);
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
