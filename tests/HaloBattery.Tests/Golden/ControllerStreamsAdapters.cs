using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class ControllerStreamsAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["dji"] = 84, ["shield"] = 68, ["steam"] = 205 };
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || r.Callable == "receiver_present" || r.Callable == "SteamProvider.legacy_key_aliases");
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
                var actual = snapshots.Where(s => s.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count); Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception error) { failures.Add(group.Key.Test + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(1100, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "controller-streams-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var i = r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            int Number(string key) => i.GetProperty(key).GetInt32();
            object? result = (r.Provider, r.Callable) switch
            {
                ("dji", "crc16") => DjiProtocol.Crc16(Input("data"), Number("init")),
                ("dji", "crc_ok") => DjiProtocol.CrcOk(Input("frame")),
                ("dji", "dialect") => DjiProtocol.Dialect(Input("frame")),
                ("dji", "identity_records") => DjiProtocol.IdentityRecords(Input("frame")),
                ("dji", "record_tags") => new Dictionary<string, object?> { ["set"] = DjiProtocol.RecordTags(Input("frame")).OrderBy(n => JsonSerializer.Serialize(n), StringComparer.Ordinal).ToArray() },
                ("dji", "decode_status") => DjiStatus(Input("frame")),
                ("dji", "split_frames") => Split(Input("buf")),
                ("shield", "parse_battery") => ShieldProvider.ParseBattery(Input("report")),
                ("shield", "parse_charger") => ShieldProvider.ParseCharger(Input("report")),
                ("shield", "parse_serial") => ShieldProvider.ParseSerial(Input("report")),
                ("shield", "is_bluetooth") => i.GetProperty("path").ValueKind == JsonValueKind.String ? ShieldProvider.IsBluetooth(i.GetProperty("path").GetString()!) : ShieldProvider.IsBluetooth(Input("path")),
                ("steam", "SteamProvider._endpoint") => SteamProvider.Endpoint(Input("path")),
                ("steam", "parse_charge") => SteamProvider.ParseCharge(i.GetProperty("byte").ValueKind == JsonValueKind.Number && i.GetProperty("byte").TryGetInt32(out int state) ? state : null),
                ("steam", "parse_battery") => Pair(SteamProvider.ParseBatteryValues(StrictValues(i.GetProperty("data")) ?? [])),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pair((int First, bool Second)? value) => value is { } r ? Tuple(r.First, r.Second) : null;
    private static object? DjiStatus(byte[] frame)
    {
        var decoded = DjiProtocol.DecodeStatus(frame);
        return decoded?.ToDictionary(p => p.Key, p => new Dictionary<string, object?> { ["unit"] = p.Value.Unit, ["gauge"] = p.Value.Gauge, ["charging"] = p.Value.Charging, ["raw"] = p.Value.Raw });
    }
    private static object Split(byte[] frame) { var result = DjiProtocol.SplitFrames(frame); return Tuple(result.Frames.Select(f => EncodedBytes(f)).ToArray(), EncodedBytes(result.Rest)); }
    private static int?[]? StrictValues(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("hex", out _)) return Bytes(value).Select(b => (int?)b).ToArray();
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("tuple", out var tuple)) value = tuple;
        if (value.ValueKind != JsonValueKind.Array) return null;
        return value.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out int n) ? (int?)n : null).ToArray();
    }
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? EncodedNullable(byte[]? value, string pythonType = "list") => value is null ? null : EncodedBytes(value, pythonType);
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value)
    {
        // Native byte boundary: Python scalar/string/non-byte containers are
        // unavailable reads, never fabricated battery states. Still run parser.
        if (value.ValueKind == JsonValueKind.String) { try { return new System.Text.UTF8Encoding(false, true).GetBytes(value.GetString()!); } catch (Exception e) when (e is ArgumentException or InvalidOperationException) { return []; } }
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (value.TryGetProperty("hex", out _)) return GoldenValues.DecodeBytes(value).Bytes;
            if (value.TryGetProperty("tuple", out var tuple)) return Bytes(tuple);
            return [];
        }
        if (value.ValueKind != JsonValueKind.Array) return [];
        var result = new List<byte>(); foreach (var v in value.EnumerateArray()) { if (v.ValueKind != JsonValueKind.Number || !v.TryGetInt32(out int n) || n is < 0 or > 255) return []; result.Add((byte)n); } return result.ToArray();
    }
    private static string RecordedKey(GoldenObservation r)
    {
        var steps = r.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var args = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? raised.GetString() : null;
            byte[] Data(params string[] names) { foreach (string name in names) if (args.TryGetProperty(name, out var v)) return Bytes(v); throw new InvalidDataException("Missing source packet"); }
            int? Num(params string[] names) { foreach (string name in names) if (args.TryGetProperty(name, out var v)) return v.GetInt32(); return null; }
            return step.GetProperty("operation").GetString() switch
            {
                "open_path" => new WireStep("open", Data("path"), null, null, null, error),
                "write" => new WireStep("write", Data("data", "packet", "frame", "buf", "command"), null, null, error is null ? step.GetProperty("result").Clone() : null, error),
                "get_feature_report" => new WireStep("get-feature", error is null ? Bytes(step.GetProperty("result")) : null, Num("length"), Num("report_id"), null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet", "frame"), null, null, error is null ? step.GetProperty("result").Clone() : null, error),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, Num("n", "size", "length"), Num("timeout_ms", "timeout"), null, error),
                "set_nonblocking" => new WireStep("nonblocking", null, null, null, args.GetProperty("on").GetBoolean() ? 1 : 0, error),
                "close" => new WireStep("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unsourced controller-stream event")
            };
        });
        return Key(r.Callable, ProjectSourceObjectCloses(r, steps), r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"));
    }
    // Exact source Python _listen appends a constructed hid.device before
    // open_path. Its final close on a FAILED unacquired object has no owned
    // IHidDevice/native handle counterpart. ROOT approved this assertion-only
    // projection; raw corpus remains unchanged, no native close is fabricated.
    private static IReadOnlyList<WireStep> ProjectSourceObjectCloses(GoldenObservation r, IEnumerable<WireStep> source)
    {
        var tape = source.ToArray(); if (r.Provider != "steam" || !tape.Any(s => s.Operation == "open" && s.Error is not null)) return tape;
        Assert.Equal("test_steam.PollTest.test_unopenable_slot_is_tolerated", r.Test);
        var objects = new Queue<bool>(); var result = new List<WireStep>(); int failed = 0, removed = 0;
        foreach (var step in tape)
        {
            if (step.Operation == "open") { bool acquired = step.Error is null; objects.Enqueue(acquired); if (!acquired) failed++; }
            if (step.Operation == "close") { Assert.NotEmpty(objects); if (!objects.Dequeue()) { removed++; continue; } }
            result.Add(step);
        }
        Assert.Empty(objects); Assert.Equal(1, failed); Assert.Equal(failed, removed); Assert.Equal(tape.Length - removed, result.Count); return result;
    }
    private static string SnapshotKey(Snapshot s) => Key(s.Callable, s.Steps, s.Result, s.Enumerations);
    private static string Key(string callable, IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumeration) => callable + "|" + Canonical(enumeration) + "|" + Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + Canonical(statuses);
    private static string Difference(string name, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        string missing = expected.Except(actual).Order(StringComparer.Ordinal).FirstOrDefault() ?? "", unexpected = actual.Except(expected).Order(StringComparer.Ordinal).FirstOrDefault() ?? ""; int n = 0;
        while (n < Math.Min(missing.Length, unexpected.Length) && missing[n] == unexpected[n]) n++;
        string Slice(string value) => value.Substring(Math.Max(0, n - 70), Math.Min(220, value.Length - Math.Max(0, n - 70)));
        return $"{name}: expected{expected.Count}/actual{actual.Count}, difference{n}; expected {Slice(missing)}; actual {Slice(unexpected)}";
    }
    private static string CanonicalString(JsonElement v)
    {
        try { return JsonSerializer.Serialize(v.GetString()); }
        catch (InvalidOperationException) { return "invalid-python-utf16:" + System.Text.RegularExpressions.Regex.Replace(v.GetRawText(), @"\\u[0-9A-Fa-f]{4}", match => match.Value.ToLowerInvariant()); }
    }
    private static string Canonical(JsonElement v) => v.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", v.EnumerateObject().OrderBy(x => x.Name, StringComparer.Ordinal).Select(x => JsonSerializer.Serialize(x.Name) + ":" + Canonical(x.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", v.EnumerateArray().Select(Canonical)) + "]", JsonValueKind.String => CanonicalString(v), _ => v.GetRawText()
    };
}
