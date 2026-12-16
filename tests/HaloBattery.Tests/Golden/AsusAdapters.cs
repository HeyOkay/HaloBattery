using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;

namespace HaloBattery.Tests.Golden;

/// <summary>Pure inputs execute Core; named source fixtures supply missing closures and all mutable device state.</summary>
public static partial class AsusAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("asus");
    private static bool FrameGroup(GoldenObservation observation) => observation.Callable is "_headset_frame" or "_headset_frame.<locals>.at" or "parse_pelta_reply" or "parse_pelta_reply.<locals>.at";
    private static bool PollGroup(GoldenObservation observation) => observation.Callable is "AsusProvider.poll" or "AsusProvider._ask.<locals>.body" or "AsusProvider.poll.<locals>.keep";
    private static bool Grouped(GoldenObservation observation) => observation.Provider == "asus" && (FrameGroup(observation) || PollGroup(observation));
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, record => (Frame: FrameGroup(record), record.Test), async group =>
            {
                if (group.Key.Frame)
                {
                    // The enclosing pure helper's full input is present in the corpus.
                    // Execute that input, observing the real local At evaluations; never
                    // infer its missing frame closure from the nested expected bytes.
                    var calls = new List<CallSnapshot>();
                    foreach (var frame in group.Where(record => record.Callable == "_headset_frame"))
                    {
                        var input = frame.Inputs;
                        var result = AsusProvider.HeadsetFrame(Bytes(input.GetProperty("r")), input.GetProperty("header").GetInt32(), (n, value) =>
                            calls.Add(Call("_headset_frame.<locals>.at", new { n }, value)));
                        calls.Add(new("_headset_frame", input.Clone(), JsonSerializer.SerializeToElement(Frame(result))));
                    }
                    foreach (var reply in group.Where(record => record.Callable == "parse_pelta_reply"))
                    {
                        var input = reply.Inputs;
                        var result = AsusProvider.ParsePeltaReply(Bytes(input.GetProperty("r")), input.GetProperty("command").GetInt32(), (n, value) =>
                            calls.Add(Call("parse_pelta_reply.<locals>.at", new { n }, value)));
                        calls.Add(new("parse_pelta_reply", input.Clone(), JsonSerializer.SerializeToElement(result)));
                    }
                    return calls.Select(CallKey);
                }
                var snapshots = await RunSourceScenarioAsync(group.Key.Test);
                return snapshots.Where(snapshot => snapshot.HasGoldenOracle).Select(SnapshotKey).Concat(snapshots.SelectMany(snapshot => snapshot.Calls).Select(CallKey));
            },
            record => FrameGroup(record) || record.Callable != "AsusProvider.poll" ? RecordedCallKey(record) : RecordedPollKey(record), key => key.Test);
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "asus-independent-source-helpers";
        public bool Supports(GoldenObservation observation) => observation.Provider == "asus" && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        { cancellationToken.ThrowIfCancellationRequested(); Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); return ValueTask.CompletedTask; }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); var observation = context.Observation; var input = observation.Inputs;
            byte[] Report() => Bytes(input.GetProperty("r"));
            object? result = observation.Callable switch
            {
                "_offset" => AsusProvider.Offset(Report(), Pair(input.GetProperty("pair"))),
                "has_echo" => AsusProvider.HasEcho(Report()),
                "is_error" => AsusProvider.IsError(Report()),
                "_instance" => input.GetProperty("path").ValueKind == JsonValueKind.String ? AsusProvider.Instance(input.GetProperty("path").GetString()!) : AsusProvider.Instance(Bytes(input.GetProperty("path"))),
                "parse_reply" => Reading(AsusProvider.ParseReply(Report(), input.GetProperty("scale").GetInt32())),
                "parse_pairs" => AsusProvider.ParsePairs(Report()),
                "is_omni_mouse_reply" => AsusProvider.IsOmniMouseReply(Report()),
                "is_omni_keyboard_reply" => AsusProvider.IsOmniKeyboardReply(Report()),
                "parse_omni_mouse" => Reading(AsusProvider.ParseOmniMouse(Report())),
                "parse_omni_keyboard" => Reading(AsusProvider.ParseOmniKeyboard(Report(), input.GetProperty("battery_byte").GetInt32())),
                "parse_headset_reply" => Headset(AsusProvider.ParseHeadsetReply(Report())),
                "parse_tuf_h3_reply" => Tuf(AsusProvider.ParseTufH3Reply(Report())),
                "is_direct_keyboard_reply" => AsusProvider.IsDirectKeyboardReply(Report()),
                "parse_direct_keyboard" => Reading(AsusProvider.ParseDirectKeyboard(Report())),
                _ => throw new InvalidDataException(observation.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }
    private sealed record CallSnapshot(string Callable, JsonElement Inputs, JsonElement Result);
    private static CallSnapshot Call(string callable, object inputs, object? result) => new(callable, JsonSerializer.SerializeToElement(inputs), JsonSerializer.SerializeToElement(result));
    private static (int, int) Pair(JsonElement value) { var items = value.GetProperty("tuple"); return (items[0].GetInt32(), items[1].GetInt32()); }
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object? Frame((int Voltage, int? State)? result) => result is { } value ? Tuple(value.Voltage, value.State) : null;
    private static object? Headset((int Level, bool Charging)? result) => result is { } value ? Tuple(value.Level, value.Charging) : null;
    private static object? Tuf((int Level, bool? Charging)? result) => result is { } value ? Tuple(value.Level, value.Charging) : null;
    private static object? Reading((int Level, bool Charging, string Approx)? result) => result is { } value ? Tuple(value.Level, value.Charging, value.Approx) : null;
    private static object EncodedBytes(byte[] value, string pythonType = "list") => new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static string RecordedCallKey(GoldenObservation record) => StateKey(record.Callable, record.Inputs, record.Expected.GetProperty("return"));
    private static string CallKey(CallSnapshot snapshot) => StateKey(snapshot.Callable, snapshot.Inputs, snapshot.Result);
    private static string StateKey(string callable, JsonElement inputs, JsonElement result) => callable + "|" + Canonical(inputs) + "|" + Canonical(result);
    private static string RecordedPollKey(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(step =>
        {
            var values = step.GetProperty("arguments").GetProperty("values");
            var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Parameter(params string[] names)
            { foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value; throw new InvalidDataException("Missing explicit ASUS fake argument: " + string.Join("/", names)); }
            var normalized = step.GetProperty("operation").GetString() switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "write" or "send_feature_report" => new HidReplayStep(step.GetProperty("operation").GetString() == "write" ? HidReplayOperation.Write : HidReplayOperation.SendFeatureReport) { Request = Bytes(Parameter("data")), Result = error is null ? step.GetProperty("result").GetInt32() : null },
                "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)Parameter("rid").GetInt32()), Length = Parameter("n").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                // Python read(n) / timeout=None is the native timeout=0 boundary.
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("n").GetInt32(), TimeoutMilliseconds = Parameter("timeout").ValueKind == JsonValueKind.Null ? 0 : Parameter("timeout").GetInt32(), Response = error is null ? Bytes(step.GetProperty("result")) : null },
                "set_nonblocking" => new HidReplayStep(HidReplayOperation.SetNonBlocking) { NonBlocking = Parameter("on").GetBoolean() },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsupported ASUS source event.")
            };
            return normalized with { Failure = error };
        }).ToArray();
        return PollKey(WakeResend(record.Test, steps), record.Expected.GetProperty("return"), record.Record.GetProperty("enumeration"));
    }
    /// <summary>
    /// Deliberate difference from the Python reader: a mouse's first FF AA is now resent once, 40 ms later
    /// (OpenMouse-Project/mouse-protocol src/drivers/asus/hid.ts @fbb6b751, facts only). In these two recorded
    /// polls the mouse answers every write FF AA, so the C# trace has the same write and FF AA read once more
    /// right after the recorded one; the result (no icon) is unchanged. Only these tests, and only a trace with
    /// exactly one mouse write answered FF AA, get the extra pair.
    /// </summary>
    private static readonly HashSet<string> WakeResendTests = new(StringComparer.Ordinal)
    {
        "test_asus.PollTest.test_error_and_zeros_are_final_answers",
        "test_asus.PollTest.test_error_zeros_and_silence_give_no_icon"
    };
    private static HidReplayStep[] WakeResend(string test, HidReplayStep[] steps)
    {
        if (!WakeResendTests.Contains(test)) return steps;
        int[] naks = Enumerable.Range(1, Math.Max(0, steps.Length - 1)).Where(i => steps[i].Operation == HidReplayOperation.Read && steps[i].Response is [0xff, 0xaa, ..] &&
            steps[i - 1].Operation == HidReplayOperation.Write && steps[i - 1].Request is [0, 0x12, 7, ..]).ToArray();
        if (naks.Length == 0) return steps;
        int at = Assert.Single(naks);
        return [.. steps[..(at + 1)], steps[at - 1], steps[at], .. steps[(at + 1)..]];
    }
    private static string SnapshotKey(Snapshot snapshot) => PollKey(snapshot.Steps, JsonSerializer.SerializeToElement(snapshot.Statuses.Select(VendorWaveOneAdapters.Status).ToArray()), snapshot.Enumerations);
    /// <summary>
    /// What export_golden_vectors.py (lines 262-269) records as "enumeration": every nonempty
    /// descriptor-list RETURN, once by structural equality. The corpus was exported on Python
    /// 3.11, where poll's list comprehensions are frames of their own, so asus.py poll's
    /// HEADSETS hinfos lists and the Pelta pelta/cands lists are recorded after enumerate's.
    /// </summary>
    private static JsonElement EnumerationsOf(Dictionary<string, object?>[] entries)
    {
        static int Number(Dictionary<string, object?> entry, string key) => entry.TryGetValue(key, out var value) && value is int n ? n : 0;
        var pelta = entries.Where(entry => Number(entry, "product_id") == AsusProvider.PeltaProductId).ToArray();
        var lists = new[]
        {
            entries,
            entries.Where(entry => Number(entry, "product_id") is 0x18d6 or 0x18d7).ToArray(),
            entries.Where(entry => Number(entry, "product_id") == 0x1963).ToArray(),
            pelta,
            pelta.Where(entry => Number(entry, "usage_page") == 0xff00).ToArray()
        };
        var recorded = new List<JsonElement>();
        foreach (var list in lists.Where(list => list.Length != 0))
        {
            var element = JsonSerializer.SerializeToElement(list);
            if (!recorded.Any(previous => JsonElement.DeepEquals(previous, element))) recorded.Add(element);
        }
        return JsonSerializer.SerializeToElement(recorded);
    }
    private static string PollKey(IEnumerable<HidReplayStep> steps, JsonElement statuses, JsonElement enumerations) => "AsusProvider.poll|" + Canonical(enumerations) + "|" + Canonical(JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.NonBlocking, failure = (step.Failure as GoldenTransportException)?.PythonExceptionType }))) + "|" + Canonical(statuses);
    private static string DescribeDifference(string scenario, IReadOnlySet<string> expected, IReadOnlySet<string> actual)
    {
        string missing = expected.Except(actual, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        string unexpected = actual.Except(expected, StringComparer.Ordinal).Order(StringComparer.Ordinal).FirstOrDefault() ?? "";
        int offset = 0; while (offset < Math.Min(missing.Length, unexpected.Length) && missing[offset] == unexpected[offset]) offset++;
        string Context(string value) => value.Substring(Math.Max(0, offset - 80), Math.Min(220, value.Length - Math.Max(0, offset - 80)));
        return $"{scenario}: expected {expected.Count} unique keys, actual {actual.Count}; first difference at {offset}. Expected context: {Context(missing)}; actual context: {Context(unexpected)}";
    }
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.String => JsonSerializer.Serialize(value.GetString()),
        _ => value.GetRawText()
    };
}
