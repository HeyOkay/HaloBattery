using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;

namespace HaloBattery.Tests.Golden;

public static partial class PulsarAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = new Dictionary<string, int>(StringComparer.Ordinal)
    { ["pulsar"] = 83, ["pulsar_models"] = 19, ["compx"] = 724, ["atk_bitmouse"] = 47 };
    private static bool Caps(GoldenObservation r) => r.Provider == "compx" && r.Callable is "output_length" or "_query_output_length";
    private static bool Grouped(GoldenObservation r) => Caps(r) || r.Provider == "pulsar" && r.Callable.StartsWith("PulsarProvider.", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray(); var failures = new List<string>();
        try { ReplayCaps(records.Where(Caps).ToArray()); } catch (Exception error) { failures.Add("CompX source metadata cache: " + error.Message[..Math.Min(900, error.Message.Length)]); }
        foreach (var group in records.Where(r => !Caps(r)).GroupBy(r => r.Test))
        {
            try
            {
                var actual = await RunSourceScenarioAsync(group.Key);
                var expected = group.Select(r => r.Callable == "PulsarProvider.poll" ? RecordedPollKey(r) : StateKey(r.Callable, r.Inputs, r.Expected.GetProperty("return"))).ToHashSet(StringComparer.Ordinal);
                var keys = actual.Polls.Where(s => s.HasGoldenOracle).Select(SnapshotKey).Concat(actual.Calls.Select(CallKey)).ToHashSet(StringComparer.Ordinal);
                Assert.Equal(group.Count(), expected.Count); Assert.True(expected.SetEquals(keys), Difference(group.Key, expected, keys));
            }
            catch (Exception error) { failures.Add(group.Key + ": " + error.GetType().Name + ": " + error.Message[..Math.Min(900, error.Message.Length)]); }
        }
        Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures)); return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "pulsar-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var input = r.Inputs;
            object? result = (r.Provider, r.Callable) switch
            {
                ("compx", "checksum") => CompXProtocol.Checksum(Bytes(input.GetProperty("payload"))),
                ("compx", "make_request") => EncodedBytes(CompXProtocol.MakeRequest(), "list"),
                ("compx", "parse_power") => Power(CompXProtocol.ParsePower(Bytes(input.GetProperty("r")))),
                ("compx", "voltage_mv") => CompXProtocol.VoltageMv(Bytes(input.GetProperty("r"))),
                ("pulsar_models", "model_name") => PulsarModelNames.ModelName(input.GetProperty("cid").GetInt32(), input.GetProperty("mid").GetInt32()),
                ("pulsar", "make_model_request") => EncodedBytes(PulsarProvider.MakeModelRequest(), "list"),
                ("pulsar", "make_sonix_request") => EncodedBytes(PulsarProvider.MakeSonixRequest(), "list"),
                ("pulsar", "parse_model") => Model(PulsarProvider.ParseModel(Bytes(input.GetProperty("r")))),
                ("pulsar", "parse_sonix_power") => PulsarProvider.ParseSonixPower(Bytes(input.GetProperty("response"))),
                ("atk_bitmouse", "make_request") => EncodedBytes(BitMouseProtocol.MakeRequest(input.GetProperty("command").GetInt32()), "list"),
                ("atk_bitmouse", "parse_reply") => BitMouseProtocol.ParseReply(Bytes(input.GetProperty("r")), input.GetProperty("command").GetInt32()),
                ("atk_bitmouse", "pick") => Pick(input.GetProperty("infos")),
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private static object? Pick(JsonElement infos)
    {
        var raw = infos.EnumerateArray().ToArray(); var native = raw.Select(VendorWaveOneAdapters.Info).ToArray(); var chosen = BitMouseProtocol.Pick(native);
        if (chosen is null) return null;
        int index = Array.FindIndex(native, item => ReferenceEquals(item, chosen)); Assert.InRange(index, 0, raw.Length - 1); return raw[index].Clone();
    }
    private sealed record CallSnapshot(string Callable, JsonElement Inputs, JsonElement Result);
    private static CallSnapshot Call(string callable, object inputs, object? result) => new(callable, JsonSerializer.SerializeToElement(inputs), JsonSerializer.SerializeToElement(result));
    private static string CallKey(CallSnapshot call) => StateKey(call.Callable, call.Inputs, call.Result);
    private static string StateKey(string callable, JsonElement input, JsonElement result) => callable + "|" + Canonical(input) + "|" + Canonical(result);
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? Power((int Level, bool Charging)? value) => value is { } r ? Tuple(r.Level, r.Charging) : null;
    private static object? Model((int Cid, int Mid)? value) => value is { } r ? Tuple(r.Cid, r.Mid) : null;
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string RecordedPollKey(GoldenObservation r)
    {
        var steps = r.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var args = step.GetProperty("arguments").GetProperty("values"); var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            return step.GetProperty("operation").GetString() switch
            {
                "open_path" => new WireStep("open", Bytes(args.GetProperty("path")), null, null, null, error?.PythonExceptionType),
                // Source FakeDevice.write returns None; actual Core ignores its
                // int return. Preserve that precise fixed typed-boundary projection.
                "write" => new WireStep("write", Bytes(args.GetProperty("frame")), null, null, step.GetProperty("result").Clone(), error?.PythonExceptionType),
                "read" => new WireStep("read", error is null ? Bytes(step.GetProperty("result")) : null, args.GetProperty("length").GetInt32(), args.GetProperty("timeout_ms").GetInt32(), null, error?.PythonExceptionType),
                "close" => new WireStep("close", null, null, null, null, error?.PythonExceptionType),
                _ => throw new InvalidDataException("Unsourced Pulsar event")
            };
        });
        return PollKey(steps, r.Expected.GetProperty("return"), r.Record.GetProperty("enumeration"));
    }
    private static string SnapshotKey(Snapshot s) => PollKey(s.Steps, JsonSerializer.SerializeToElement(s.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), s.Enumerations);
    private static string PollKey(IEnumerable<WireStep> steps, JsonElement statuses, JsonElement enumeration) => Canonical(enumeration) + "|" + Canonical(JsonSerializer.SerializeToElement(steps)) + "|" + Canonical(statuses);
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
