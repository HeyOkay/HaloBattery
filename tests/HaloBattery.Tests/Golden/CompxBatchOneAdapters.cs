using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

public static partial class CompxBatchOneAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal) { ["areson"] = 8, ["fantech"] = 21, ["attackshark_r11"] = 28 };
    private static bool Closure(GoldenObservation r) => r.Provider == "fantech" && r.Callable.StartsWith("parse_reply", StringComparison.Ordinal);
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (r.Callable.EndsWith(".poll", StringComparison.Ordinal) || Closure(r));
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        foreach (var group in records.GroupBy(r => (r.Provider, r.Test)))
        {
            try
            {
                HashSet<string> expected, actual;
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
                    expected = group.Select(r => StateKey(r.Callable, r.Inputs, r.Expected.GetProperty("return"))).ToHashSet(StringComparer.Ordinal);
                    actual = calls.Select(c => StateKey(c.Callable, c.Inputs, c.Result)).ToHashSet(StringComparer.Ordinal);
                }
                else
                {
                    var snapshots = await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test);
                    expected = group.Select(RecordedPollKey).ToHashSet(StringComparer.Ordinal); actual = snapshots.Where(s => s.HasGoldenOracle).Select(SnapshotKey).ToHashSet(StringComparer.Ordinal);
                }
                Assert.Equal(group.Count(), expected.Count); Assert.True(expected.SetEquals(actual), Difference(group.Key.Test, expected, actual));
            }
            catch (Exception error) { failures.Add(group.Key.Test + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(900, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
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
                ("areson", "parse_reply") => Areson(AresonProvider.ParseReply(Bytes(r.Inputs.GetProperty("r")))),
                ("fantech", "build_request") => EncodedBytes(FantechProvider.BuildRequest()),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private sealed record CallSnapshot(string Callable, JsonElement Inputs, JsonElement Result);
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
