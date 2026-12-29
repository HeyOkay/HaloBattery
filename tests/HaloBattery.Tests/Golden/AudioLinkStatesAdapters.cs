using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class AudioLinkStatesAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("audeze", "fractal", "jbl", "jabra");
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && r.Callable.EndsWith(".poll", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        // One named source scenario per test; golden-pending.json observations must still fail.
        await GoldenGroups.ReplayAsync(records, r => (r.Provider, r.Test),
            async group => (await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test)).Where(s => s.HasGoldenOracle).Select(SnapshotKey),
            RecordedPollKey, key => key.Test);
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "audio-link-states-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var i = r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            int Number(string key) => i.GetProperty(key).GetInt32();
            byte[][] Frames(string key) => i.GetProperty(key).EnumerateArray().Select(Bytes).ToArray();
            object? result = (r.Provider, r.Callable) switch
            {
                ("audeze", "packet") => EncodedBytes(AudezeProvider.Packet(Input("values"))),
                ("audeze", "find_level") => PythonLeftoverLevel(r, [Input("data")], AudezeProvider.FindLevel(Input("data"))),
                ("audeze", "newest_level") => PythonLeftoverLevel(r, Frames("frames"), AudezeProvider.NewestLevel(Frames("frames"))),
                ("audeze", "echo_only") => AudezeProvider.EchoOnly(Frames("frames")),
                ("audeze", "is_vendor_interface") => AudezeProvider.IsVendorInterface(VendorWaveOneAdapters.Info(i.GetProperty("d"))),
                ("audeze", "no_headset_linked") => AudezeProvider.NoHeadsetLinked(i.GetProperty("ifaces").EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray()),
                ("fractal", "parse_state") => EncodedNullable(FractalProvider.ParseState(Input("r"), Number("device_type"))),
                ("fractal", "_too_short") => FractalProvider.TooShort(i.GetProperty("d").TryGetProperty(i.GetProperty("field").GetString()!, out var length) && length.ValueKind == JsonValueKind.Number ? length.GetInt32() : null, Number("minimum")),
                ("jbl", "parse_level") => JblProvider.ParseLevel(Input("r")),
                ("jabra", "make_request") => EncodedBytes(JabraProvider.MakeRequest(Number("seq"), SourceJabraClass(r), Number("op")), "list"),
                ("jabra", "reply_payload") => EncodedNullable(JabraProvider.ReplyPayload(Input("r"), Number("seq"), SourceJabraClass(r), Number("op")), "bytes"),
                ("jabra", "parse_name") => JabraProvider.ParseName(Input("payload")),
                ("jabra", "parse_battery") => Pair(JabraProvider.ParseBattery(Input("payload"))),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    // Deliberate difference: C# honours the fragment length; Python read leftovers. Python's FakeDongle frame
    // `07 05 5d 07 00 d6 0c 00 00 <level>` (62 bytes) has len 5, so its battery marker lies beyond the valid
    // bytes and C# reads no level from it. For these named tests only, a record whose frames are all exactly
    // that frame asserts the new C# value (null) and returns the level Python read from the newest frame.
    private static readonly HashSet<string> AudezeLeftoverLevelTests = new(StringComparer.Ordinal)
    {
        "test_audeze_stuck.StuckDongleTests.test_a_headset_that_answers_is_not_stuck", "test_audeze_stuck.StuckDongleTests.test_replug_brings_the_level_back_under_the_same_key",
        "test_audeze_stuck.ZeroAtPowerOnTests.test_switching_off_and_on_starts_a_new_grace_period", "test_audeze_stuck.ZeroAtPowerOnTests.test_zero_after_the_grace_period_is_believed",
        "test_audeze_stuck.ZeroAtPowerOnTests.test_zero_right_after_power_on_is_not_a_reading", "test_audeze_stuck.ZeroAtPowerOnTests.test_a_real_level_is_shown_at_once"
    };
    private static bool IsPythonFakeFrame(byte[] f) => f.Length == 62 && f.AsSpan(0, 9).SequenceEqual(new byte[] { 7, 5, 0x5d, 7, 0, 0xd6, 0x0c, 0, 0 }) && f.Skip(10).All(b => b == 0);
    private static object? PythonLeftoverLevel(GoldenObservation r, byte[][] frames, int? csharp)
    {
        if (!AudezeLeftoverLevelTests.Contains(r.Test) || frames.Length == 0 || !frames.All(IsPythonFakeFrame)) return csharp;
        Assert.Null(csharp); return (int)frames[^1][9];
    }
    private static object? Pair((int First, bool Second)? value) => value is { } r ? Tuple(r.First, r.Second) : null;
    // Exporter arguments() drops every parameter named cls, even a protocol
    // class byte. Named original tests make only these explicit source calls:
    // (0,0,0), name class02/op00, battery class12/op02. Never inspect Expected.
    private static int SourceJabraClass(GoldenObservation r)
    {
        int seq = r.Inputs.GetProperty("seq").GetInt32(), op = r.Inputs.GetProperty("op").GetInt32();
        if (r.Callable == "make_request" && r.Test == "test_device_pr337_jabra.ParseTest.test_the_request_frames" && seq == 0 && op == 0) return 0;
        return op switch { 0 => 2, 2 => 0x12, _ => throw new InvalidDataException("Unmapped source Jabra class: " + r.Identity) };
    }
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? EncodedNullable(byte[]? value, string pythonType = "list") => value is null ? null : EncodedBytes(value, pythonType);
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
                "write" => new WireStep("write", Data("data", "packet", "frame", "buf"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "get_feature_report" => new WireStep("get-feature", error is null ? Bytes(step.GetProperty("result")) : null, Num("length"), Num("report_id"), null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet", "frame"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, Num("n", "size", "length"), Num("timeout_ms", "timeout"), null, error),
                "set_nonblocking" => new WireStep("nonblocking", null, null, null, args.GetProperty("on").GetBoolean() ? 1 : 0, error),
                "close" => new WireStep("close", null, null, null, null, error),
                _ => throw new InvalidDataException("Unsourced audio transaction event")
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
