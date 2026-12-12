using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static class OsWaveOneAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    internal static object Status(DeviceStatus status) => new Dictionary<string, object?>
    {
        ["dataclass"] = "DeviceStatus", ["fields"] = new Dictionary<string, object?>
        {
            ["key"] = status.Key, ["name"] = status.Name, ["level"] = status.Level,
            ["charging"] = status.Charging, ["online"] = status.Online, ["source"] = status.Source,
            ["approx"] = status.Approx, ["kind"] = status.Kind, ["via"] = status.Via,
            ["wake_on_input"] = status.WakeOnInput, ["charging_known"] = status.ChargingKnown,
            ["polling_paused"] = status.PollingPaused, ["polling_stale"] = status.PollingStale,
            ["full"] = status.Full, ["asleep"] = status.Asleep,
            ["ui_message"] = status.UiMessage, ["ui_params"] = status.UiParams ?? new Dictionary<string, object?>()
        }
    };
    internal static object? Statuses(IReadOnlyList<DeviceStatus>? statuses) => statuses?.Select(Status).ToArray();
    internal sealed class Clock : IClock { public double UnixSeconds { get; set; } = 1_800_000_000; }
    private sealed class Presence(IReadOnlySet<string>? paths) : IHidPresenceSource
    {
        public IReadOnlySet<string>? InterfacePaths() => paths;
    }
    internal static JsonElement Json(string raw) { using var document = JsonDocument.Parse(raw); return document.RootElement.Clone(); }
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object Set(IEnumerable<object?> values) => new Dictionary<string, object?> { ["set"] = values.ToArray() };
    private static string[] Paths(JsonElement value) => value.GetProperty("set").EnumerateArray().Select(item => item.GetString()!).ToArray();
    private static Dictionary<string, int> Levels(JsonElement input) => input.TryGetProperty("last_levels", out var levels) && levels.ValueKind == JsonValueKind.Object
        ? levels.EnumerateObject().Where(pair => pair.Value.TryGetInt32(out _)).ToDictionary(pair => pair.Name, pair => pair.Value.GetInt32()) : new();

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "os-wave-one.inputs";
        public bool Supports(GoldenObservation observation) => observation.Provider switch
        {
            "bluetooth" => observation.Callable is "mac_of" or "_battery_level" or "kind_from_class" or "norm_addr" or "_is_root" or "_as_bool" or "_as_list" or "_last_known" or "group_devices" or "BluetoothProvider.parse" or "BluetoothProvider.handle",
            "bluetooth_native" => observation.Callable == "connection_key",
            "hidlist" => true,
            "phone_link" => observation.Callable is not ("PhoneLinkProvider.poll" or NegativeCallable),
            _ => false
        };
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (context.Observation.Record.GetProperty("transport").GetArrayLength() != 0) throw new InvalidOperationException("OS helper has unexpected HID I/O.");
            if (context.Observation.Provider == "hidlist" && context.Observation.Callable == "enumerate")
            {
                // The original hidlist fixture starts with ten interfaces; every exported
                // enumerate observation is the initial call (later real-clock calls rejected).
                var paths = Enumerable.Range(0, 10).Select(index => "\\?\\hid#vid_1532&pid_0000&col" + index + "#{abcd}").ToHashSet();
                var devices = context.Observation.Record.GetProperty("enumeration")[0].EnumerateArray().Select(item =>
                    new HidDeviceInfo(Encoding.UTF8.GetBytes(item.GetProperty("path").GetString()!), 0x1532, (ushort)item.GetProperty("product_id").GetInt32(), null, 0, null, null, 0, 0, 0)).ToArray();
                context.ConfigureTransport([new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = devices }]);
                context.State["cache"] = new HidEnumerationCache(context.Transport, new Presence(paths), new Clock());
            }
            context.State["provider"] = new BluetoothPnpProvider();
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var observation = context.Observation;
            var input = observation.Inputs;
            object? actual;
            try
            {
                actual = observation.Provider switch
                {
                    "bluetooth" => Bluetooth(observation.Callable, input, (BluetoothPnpProvider)context.State["provider"]!),
                    "bluetooth_native" => BluetoothNativeSource.ConnectionKey(input.GetProperty("aep").EnumerateArray().Select(item =>
                        new BluetoothConnection(item.GetProperty("addr").GetString()!, item.GetProperty("conn").ValueKind == JsonValueKind.Null ? null : item.GetProperty("conn").GetBoolean()))),
                    "hidlist" => Hid(observation.Callable, input, context),
                    "phone_link" => Phone(observation.Callable, input),
                    _ => throw new InvalidOperationException("Unsupported provider.")
                };
            }
            catch (Exception error) when (error is JsonException or InvalidDataException or FormatException or ArgumentException or InvalidOperationException or KeyNotFoundException or InvalidCastException)
            {
                string python = error switch
                {
                    InvalidDataException or JsonException or FormatException => "ValueError",
                    KeyNotFoundException => "KeyError",
                    ArgumentOutOfRangeException when observation.Provider == "phone_link" => "IndexError",
                    InvalidOperationException when observation.Callable == "group_devices" => "AttributeError",
                    _ => "TypeError"
                };
                return ValueTask.FromResult(GoldenResult.Raised(python));
            }
            return ValueTask.FromResult(GoldenResult.Returned(actual));
        }
        private static object? Bluetooth(string callable, JsonElement input, BluetoothPnpProvider provider)
        {
            object? Value(string key) => GoldenValues.Decode(input.GetProperty(key));
            return callable switch
            {
                "mac_of" => BluetoothPnpProvider.MacOf((string?)Value("instance_id")),
                "_battery_level" => BluetoothPnpProvider.BatteryLevel(Value("value")),
                "kind_from_class" => BluetoothPnpProvider.Kind(Value("raw") is int integer && integer >= 0 ? (uint)integer : null, input.GetProperty("le").GetBoolean()),
                "norm_addr" => BluetoothPnpProvider.NormalizeAddress(Value("addr") as string ?? (Value("addr") is null ? null : throw new ArgumentException("Address type"))),
                "_is_root" => BluetoothPnpProvider.IsRoot((string?)Value("instance_id")),
                "_as_bool" => BluetoothPnpProvider.AsBoolean(Value("v")),
                "_as_list" => BluetoothPnpProvider.AsList(input.GetProperty("v")),
                "_last_known" => Status(BluetoothPnpProvider.AsStale(GoldenValues.DeviceStatus(input.GetProperty("status")))),
                "group_devices" => Statuses(BluetoothPnpProvider.GroupDevices(input.GetProperty("data"), Levels(input))),
                "BluetoothProvider.parse" => Statuses(provider.Parse(input.GetProperty("raw").ValueKind == JsonValueKind.Null ? null : input.GetProperty("raw").GetString())),
                "BluetoothProvider.handle" => Statuses(provider.Handle(input.GetProperty("raw").GetString())),
                _ => throw new InvalidOperationException(callable)
            };
        }
        private static object? Hid(string callable, JsonElement input, GoldenScenarioContext context) => callable switch
        {
            "_path_vids" => Set(HidEnumerationCache.PathVendors(input.GetProperty("path").GetString()!).Order().Cast<object?>()),
            "paths_for" => HidEnumerationCache.PathsFor(Paths(input.GetProperty("paths")), (ushort)input.GetProperty("vid").GetInt32()),
            "vendor_present" => HidEnumerationCache.VendorPresent(Paths(input.GetProperty("paths")), (ushort)input.GetProperty("vid").GetInt32()),
            "enumerate" => ((HidEnumerationCache)context.State["cache"]!).Enumerate((ushort)input.GetProperty("vid").GetInt32()).Select(device =>
                new Dictionary<string, object?> { ["path"] = Encoding.UTF8.GetString(device.Path), ["product_id"] = device.ProductId }).ToArray(),
            _ => HidListGolden.TryInvoke(callable, context.Observation, out var result) ? result : throw new InvalidOperationException(callable)
        };
        private static object? Phone(string callable, JsonElement input)
        {
            switch (callable)
            {
                case "_text": return PhoneLinkProvider.ValidText(GoldenValues.Decode(input.GetProperty("value")), input.GetProperty("limit").GetInt32());
                case "selected_identity":
                    var identity = PhoneLinkProvider.SelectedIdentity(input.GetProperty("card"), input.GetProperty("metadata"));
                    return identity is null ? null : Tuple(identity.Value.Key, identity.Value.Name);
                case "battery_from_card":
                    var reading = PhoneLinkProvider.BatteryFromCard(input.GetProperty("card"), input.TryGetProperty("english", out var english) ? english.GetBoolean() : true);
                    return reading is null ? null : Tuple(reading.Value.Level, reading.Value.Charging);
                case "_unique_object":
                    return PhoneLinkProvider.UniqueObject(input.GetProperty("pairs").EnumerateArray().Select(pair =>
                        new KeyValuePair<string, JsonElement>(pair.GetProperty("tuple")[0].GetString()!, pair.GetProperty("tuple")[1])));
                case "_invalid_constant":
                    return PhoneLinkProvider.ParseDocument(Encoding.UTF8.GetBytes("{\"x\":" + input.GetProperty("_value").GetString() + "}"));
                case "_bounded_shape":
                    var value = input.GetProperty("value");
                    if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("hex", out _))
                        value = JsonSerializer.SerializeToElement(GoldenValues.DecodeBytes(value).Bytes.Select(number => (int)number).ToArray());
                    PhoneLinkProvider.ValidateShape(value);
                    return null;
                case "is_english": return PhoneLinkProvider.IsEnglish(input.GetProperty("card"));
                case "connected_icon": return PhoneLinkProvider.ConnectedIcon(input.GetProperty("card"));
                case "_linked_entries":
                    return PhoneLinkProvider.LinkedEntries(input.GetProperty("metadata"))?.Select(entry => Tuple(entry.Wrapper, entry.Inner)).ToArray();
                case "_level_any_language": return PhoneLinkProvider.LevelAnyLanguage(GoldenValues.Decode(input.GetProperty("text")) as string);
                case "_level_any_language.<locals>.sign": return PhoneLinkProvider.Sign(input.GetProperty("side").GetString()!);
                case "_battery_any_language":
                    var any = PhoneLinkProvider.BatteryAnyLanguage(input.GetProperty("columns"));
                    return any is null ? null : Tuple(any.Value.Level, any.Value.Charging);
                default: throw new InvalidOperationException(callable);
            }
        }
    }

    internal const string NegativeCallable = "_level_any_language.<locals>.negative";

    // Independent group replay is implemented below: expected values are only assertions.
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations, CancellationToken cancellationToken = default)
    {
        var covered = new List<GoldenObservation>();
        string Key(object? value) => Canonical(JsonSerializer.SerializeToElement(value));
        var phone = observations.Where(observation => observation.Provider == "phone_link" && observation.Callable == "PhoneLinkProvider.poll").ToArray();
        await GoldenGroups.ReplayAsync(phone, observation => observation.Test, async group =>
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (group.Any(observation => observation.Inputs.EnumerateObject().Any() || observation.Record.GetProperty("transport").GetArrayLength() != 0 || observation.Record.GetProperty("enumeration").GetArrayLength() != 0))
                    throw new InvalidOperationException("Phone Link source fixture needs a new explicit input/I/O reconstruction.");
                var outcomes = await PhoneLinkWaveOneFixtures.ReplayAsync(group.Key);
                return outcomes.Select(value => Key(new Dictionary<string, object?> { ["return"] = Statuses(value) }));
            },
            observation => Key(observation.Expected), distinctRecords: false);
        covered.AddRange(phone);
        // negative(index) reads the enclosing label, which the nested record does not carry: replay
        // every _level_any_language label the same Python test passed and compare its nested calls.
        var negatives = observations.Where(observation => observation.Provider == "phone_link" && observation.Callable == NegativeCallable).ToArray();
        await GoldenGroups.ReplayAsync(negatives, observation => observation.Test, group =>
            {
                var actual = new List<string>();
                foreach (var source in observations.Where(source => source.Provider == "phone_link" && source.Callable == "_level_any_language" && source.Test == group.Key))
                    PhoneLinkProvider.LevelAnyLanguage(GoldenValues.Decode(source.Inputs.GetProperty("text")) as string, (name, argument, result) =>
                    {
                        if (name == "negative")
                            actual.Add(Key(new Dictionary<string, object?> { ["input"] = new Dictionary<string, object?> { ["index"] = argument }, ["expected"] = new Dictionary<string, object?> { ["return"] = result } }));
                    });
                return actual;
            },
            observation => Key(new Dictionary<string, object?> { ["input"] = observation.Inputs, ["expected"] = observation.Expected }), key => key + ".negative", distinctRecords: false);
        covered.AddRange(negatives);
        var slots = observations.Where(observation => observation.Provider == "bluetooth" && observation.Callable == "group_devices.<locals>.slot").ToArray();
        await GoldenGroups.ReplayAsync(slots, observation => observation.Test, group =>
            {
                var actual = new List<string>();
                foreach (var source in observations.Where(source => source.Provider == "bluetooth" && source.Callable == "group_devices" && source.Test == group.Key))
                {
                    try
                    {
                        BluetoothPnpProvider.GroupDevices(source.Inputs.GetProperty("data"), Levels(source.Inputs), (mac, state) =>
                            actual.Add(Key(new Dictionary<string, object?> { ["input"] = new Dictionary<string, object?> { ["mac"] = mac }, ["expected"] = new Dictionary<string, object?> { ["return"] = state } })));
                    }
                    catch (Exception error) when (error is ArgumentException or InvalidOperationException or FormatException) { }
                }
                return actual;
            },
            observation => Key(new Dictionary<string, object?> { ["input"] = observation.Inputs, ["expected"] = observation.Expected }), key => key + ".slot", distinctRecords: false);
        covered.AddRange(slots);
        var merges = observations.Where(observation => observation.Provider == "bluetooth" && observation.Callable is "BluetoothProvider.merge" or "BluetoothProvider.expire_phone_graces" or "BluetoothProvider.next_phone_grace_deadline").ToArray();
        await GoldenGroups.ReplayAsync(merges, observation => observation.Test, group =>
                BluetoothStateWaveOneFixtures.Replay(group.Key).Where(pair => group.Any(observation => observation.Callable == pair.Key))
                    .SelectMany(pair => pair.Value.Select(value => pair.Key + "|" + Key(value))),
            observation => observation.Callable + "|" + Key(new Dictionary<string, object?> { ["input"] = observation.Inputs, ["expected"] = observation.Expected }), distinctRecords: false);
        covered.AddRange(merges);
        var watchers = observations.Where(observation => observation.Provider == "bluetooth" && observation.Callable is "NativeBluetoothWatcher._run" or "NativeBluetoothWatcher.failed").ToArray();
        await GoldenGroups.ReplayAsync(watchers, observation => observation.Test, async group =>
                (await BluetoothWatcherWaveOneFixtures.ReplayAsync(group.Key)).Where(pair => group.Any(observation => observation.Callable == pair.Key))
                    .SelectMany(pair => pair.Value.Select(value => pair.Key + "|" + Key(value))),
            observation => observation.Callable + "|" + Key(new { input = observation.Inputs, expected = observation.Expected, transport = observation.Record.GetProperty("transport") }), distinctRecords: false);
        covered.AddRange(watchers);
        covered.AddRange(await HidListGolden.ReplayGroupsAsync(observations));
        return covered;
    }
    internal static void CompareGroup(IEnumerable<GoldenObservation> observations, IEnumerable<object?> outcomes) => CompareSets(observations.First().Identity, observations.Select(observation => (object?)observation.Expected), outcomes);
    internal static void CompareSets(string name, IEnumerable<object?> expected, IEnumerable<object?> actual)
    {
        var wanted = expected.Select(value => Canonical(JsonSerializer.SerializeToElement(value))).ToHashSet(StringComparer.Ordinal);
        var observed = actual.Select(value => Canonical(JsonSerializer.SerializeToElement(value))).ToHashSet(StringComparer.Ordinal);
        if (!wanted.SetEquals(observed)) throw new InvalidOperationException("Group mismatch " + name + "; missing " + string.Join(";", wanted.Except(observed)) + "; unexpected " + string.Join(";", observed.Except(wanted)));
    }
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(property => property.Name, StringComparer.Ordinal).Select(property => JsonSerializer.Serialize(property.Name) + ":" + Canonical(property.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]",
        JsonValueKind.Number when value.TryGetDecimal(out decimal number) => number.ToString("G29", System.Globalization.CultureInfo.InvariantCulture),
        _ => value.GetRawText()
    };
}
