using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static partial class CompxBatchOneAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("areson", "fantech", "attackshark_r11");
    private static bool Closure(GoldenObservation r) => (r.Provider == "fantech" && r.Callable.StartsWith("parse_reply", StringComparison.Ordinal)) ||
        (r.Provider == "areson" && r.Callable.StartsWith("_flexible", StringComparison.Ordinal));
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || Closure(r));
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, r => (r.Provider, r.Test), async group =>
            {
                if (group.Key.Provider == "fantech")
                {
                    var calls = new List<CallSnapshot>();
                    // Full enclosing parser INPUTS supply the actual closure frame
                    // and tenths flag. Never reconstruct those from local Expected.
                    foreach (var r in group.Where(r => r.Callable == "parse_reply"))
                    {
                        var result = FantechProvider.ParseReply(Bytes(r.Inputs.GetProperty("r")), r.Inputs.GetProperty("tenths").GetBoolean(), (power, charge, reading) =>
                            calls.Add(Call("parse_reply.<locals>.plausible", new { power, charge }, Fantech(reading))));
                        calls.Add(new("parse_reply", r.Inputs.Clone(), JsonSerializer.SerializeToElement(Fantech(result))));
                    }
                    return calls.Select(c => StateKey(c.Callable, c.Inputs, c.Result));
                }
                var keys = new List<string>();
                if (group.Any(Closure))
                {
                    // areson.py _flexible and its plausible closure (ceae4fa9): the frames come
                    // from the same test's recorded parse_reply(r, flexible=True) inputs.
                    foreach (var r in observations.Where(o => o.Provider == "areson" && o.Test == group.Key.Test && o.Callable == "parse_reply"
                        && o.Inputs.TryGetProperty("flexible", out var flag) && flag.ValueKind == JsonValueKind.True))
                        AresonProvider.ParseReply(Bytes(r.Inputs.GetProperty("r")), true,
                            (b, reading) => keys.Add(StateKey("_flexible", JsonSerializer.SerializeToElement(new { b = new { hex = string.Join(" ", b.Select(x => x.ToString("x2"))), length = b.Length, python_type = "list" } }), JsonSerializer.SerializeToElement(Areson(reading)))),
                            (levelAt, chargeAt, reading) => keys.Add(StateKey("_flexible.<locals>.plausible", JsonSerializer.SerializeToElement(new { charge_at = chargeAt, level_at = levelAt }), JsonSerializer.SerializeToElement(Areson(reading)))));
                }
                if (group.Any(r => !Closure(r)))
                {
                    var snapshots = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                    keys.AddRange(snapshots.Where(s => s.HasGoldenOracle).Select(SnapshotKey));
                }
                return keys;
            },
            r => Closure(r) ? StateKey(r.Callable, r.Inputs, r.Expected.GetProperty("return")) : RecordedPollKey(r), key => key.Test);
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "compx-batch-one-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation;
            object? result = (r.Provider, r.Callable) switch
            {
                ("areson", "build_request") => EncodedBytes(AresonProvider.BuildRequest()),
                ("areson", "parse_reply") => Areson(AresonProvider.ParseReply(Bytes(r.Inputs.GetProperty("r")), r.Inputs.TryGetProperty("flexible", out var flexible) && flexible.GetBoolean())),
                ("fantech", "build_request") => EncodedBytes(FantechProvider.BuildRequest()),
                ("fantech", "own_name") => FantechProvider.OwnName(r.Inputs.GetProperty("entries").EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray()),
                ("fantech", "command_candidates") => CommandCandidates(r.Inputs.GetProperty("entries")),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private sealed record CallSnapshot(string Callable, JsonElement Inputs, JsonElement Result);
    // fantech.py command_candidates: hidlist.report_length takes hidapi's value when it gave one.
    // The recorded entries all carry it or are empty; a missing one would need the Windows
    // lookup (hidlist, owned by the report-length port) and has no oracle here.
    private static JsonElement[] CommandCandidates(JsonElement entries)
    {
        var raw = entries.EnumerateArray().Select(e => e.Clone()).ToArray(); var infos = raw.Select(VendorWaveOneAdapters.Info).ToArray();
        int? Length(HidDeviceInfo d)
        {
            var e = raw[Array.FindIndex(infos, item => ReferenceEquals(item, d))];
            return e.TryGetProperty("feature_report_byte_length", out var value) && value.ValueKind == JsonValueKind.Number && value.GetInt32() != 0
                ? value.GetInt32() : throw new InvalidDataException("Unsourced report-length lookup");
        }
        return FantechProvider.CommandCandidates(infos, Length).Select(d => raw[Array.FindIndex(infos, item => ReferenceEquals(item, d))]).ToArray();
    }
    private static CallSnapshot Call(string callable, object inputs, object? result) => new(callable, JsonSerializer.SerializeToElement(inputs), JsonSerializer.SerializeToElement(result));
    private static object? Areson((int Level, bool Charging)? value) => value is { } r ? Tuple(r.Level, r.Charging) : null;
    private static object? Fantech((int Level, bool Charging, bool ChecksumOk)? value) => value is { } r ? Tuple(r.Level, r.Charging, r.ChecksumOk) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] bytes) => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = "bytes" };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string StateKey(string callable, JsonElement inputs, JsonElement result) => callable + "|" + Canonical(inputs) + "|" + Canonical(result);
    private static string RecordedPollKey(GoldenObservation r)
    {
        var steps = r.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var args = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            return step.GetProperty("operation").GetString() switch
            {
                "open_path" => new WireStep("open", Bytes(args.GetProperty("path")), null, null, null, error?.PythonExceptionType),
                "write" => new WireStep("write", Bytes(args.GetProperty("data")), null, null, error is null ? step.GetProperty("result").GetInt32() : null, error?.PythonExceptionType),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, args.GetProperty("n").GetInt32(), args.GetProperty("timeout_ms").GetInt32(), null, error?.PythonExceptionType),
                "close" => new WireStep("close", null, null, null, null, error?.PythonExceptionType),
                _ => throw new InvalidDataException("Unsourced batch1 event")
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
