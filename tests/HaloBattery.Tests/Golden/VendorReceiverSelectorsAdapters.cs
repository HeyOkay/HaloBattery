using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class VendorReceiverSelectorsAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("dareu", "inphic", "irocks", "rapoo");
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
        public string Name => "vendor-receiver-selectors-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); if (context.Observation.Callable is not ("candidates" or "vt9pro_candidates")) Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var i = r.Inputs;
            byte[] Input(string key) => Bytes(i.GetProperty(key));
            int Number(string key) => i.GetProperty(key).GetInt32();
            object? result = (r.Provider, r.Callable) switch
            {
                ("dareu", "parse_power") => Pair(DareuProvider.ParsePower(Input("r"))),
                ("irocks", "checksum") => IRocksProvider.Checksum(Input("frame")),
                ("irocks", "make_request") => EncodedBytes(IRocksProvider.MakeRequest(Number("command")), "list"),
                ("irocks", "_checksum_ok") => IRocksProvider.ChecksumOk(Input("frame")),
                ("irocks", "parse_power") => Pair(IRocksProvider.ParsePower(Input("reply"))),
                ("irocks", "parse_online") => IRocksProvider.ParseOnline(Input("reply")),
                ("inphic", "parse_frame") => Inphic(InphicProvider.ParseFrame(Input("frame"), Integers(i.GetProperty("models")))),
                ("inphic", "candidates.<locals>.rank") => Tuple(InphicProvider.CandidateRank(Info(i.GetProperty("d"))).Rank),
                ("rapoo", "candidates.<locals>.rank") => Rank(RapooProvider.CandidateRank(Info(i.GetProperty("d")))),
                ("inphic" or "rapoo", "candidates") => Selected(r),
                ("rapoo", "vt9pro_candidates") => Selected(r),
                ("rapoo", "parse_report") => RapooReport(r, Input("r")),
                ("rapoo", "parse_bd") => Pair(RapooProvider.ParseBd(Input("r"))),
                ("rapoo", "parse_vt9pro") => Pair(RapooProvider.ParseVt9Pro(Input("r"))),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pair((int First, bool Second)? value) => value is { } r ? Tuple(r.First, r.Second) : null;
    // Deliberate difference (changelog.d/bt-rapoo-xenta.md): report 07 state 3 is charging, as
    // Rapoo Hub's decoder reads it (qu1ncky/BatteryTray passive_mice.rs @0d0cb99); Python refused
    // it. This named record is the only one that sends state 3: the C# value is pinned on its exact
    // frame and Python's recorded refusal is returned for it.
    private static object? RapooReport(GoldenObservation r, byte[] input)
    {
        var got = RapooProvider.ParseReport(input);
        if (r.Test == "test_device_pr215_rapoo.PollTest.test_an_unknown_state_is_refused")
        {
            Assert.Equal("070201D007D007036400010101", Convert.ToHexString(input));
            Assert.Equal(((int?)100, true), got);
            return null;
        }
        return got is { } v ? Tuple(v.Level, v.Charging) : null;
    }
    private static object? Inphic((int? Level, bool Charging)? value) => value is { } r ? Tuple(r.Level, r.Charging) : null;
    private static object Rank((int Rank, int Order) value) => Tuple(value.Rank, value.Order);
    private static int[] Integers(JsonElement v) => v.ValueKind == JsonValueKind.Array ? v.EnumerateArray().Select(e => e.GetInt32()).ToArray() : Integers(v.GetProperty("tuple"));
    private static object Selected(GoldenObservation r)
    {
        var raw = r.Inputs.GetProperty("ifaces").EnumerateArray().Select(e => e.Clone()).ToArray(); var infos = raw.Select(Info).ToArray();
        IReadOnlyList<HaloBattery.Core.Transport.HidDeviceInfo> selected;
        if (r.Callable == "vt9pro_candidates")
        {
            // rapoo.py vt9pro_candidates reads d.get("vendor_id", RAPOO_VID): a row without one is Rapoo's.
            infos = infos.Select((info, n) => raw[n].TryGetProperty("vendor_id", out _) ? info : info with { VendorId = 0x24ae }).ToArray();
            selected = RapooProvider.Vt9ProCandidates(infos, checked((ushort)r.Inputs.GetProperty("pid").GetInt32()));
        }
        else selected = r.Provider == "inphic" ? InphicProvider.Candidates(infos) : RapooProvider.Candidates(infos);
        var result = selected.Select(info => raw[Array.FindIndex(infos, candidate => ReferenceEquals(candidate, info))]).ToArray();
        var identity = result.Select(e => e.EnumerateObject().Where(p => IdentityFields.Contains(p.Name)).ToDictionary(p => p.Name, p => p.Value)).ToArray();
        var enumeration = JsonSerializer.SerializeToElement(result.Length == 0 ? Array.Empty<object>() : new object[] { identity });
        Assert.Equal(Canonical(r.Record.GetProperty("enumeration")), Canonical(enumeration)); return result;
    }
    private static readonly HashSet<string> IdentityFields = new(StringComparer.Ordinal) { "vendor_id", "product_id", "usage_page", "usage", "interface_number", "path", "serial_number", "manufacturer_string", "product_string" };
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
                "write" => new WireStep("write", Data("data", "packet", "frame"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "get_feature_report" => new WireStep("get-feature", error is null ? Bytes(step.GetProperty("result")) : null, Num("length"), Num("report_id"), null, error),
                "send_feature_report" => new WireStep("feature", Data("data", "packet", "frame"), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, Num("n", "size", "length"), Num("timeout_ms", "timeout"), null, error),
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
