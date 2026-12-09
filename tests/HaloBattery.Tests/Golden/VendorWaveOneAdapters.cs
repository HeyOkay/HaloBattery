using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Original named Python fixture setup, actual Core calls and strict recorded I/O.
/// No expected output supplies state or actual results. Only the runner and final
/// grouped assertion compare the independently computed results with Expected.</summary>
public static class VendorWaveOneAdapters
{
    private const string UnreadableWindowFixture = "test_device_pr312_playstation.ProviderTest.test_unreadable_controller_stops_pending_after_the_window_for_good";
    public static IGoldenScenarioAdapter[] Create() => [new Adapter("eightbitdo"), new Adapter("nintendo"), new Adapter("playstation")];

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(IsUnreadableWindowGroup).ToArray();
        if (records.Length == 0) return [];
        Assert.Equal(2, records.Length);
        await GoldenGroups.ReplayAsync(records, _ => "playstation unreadable window", async _ =>
            {
                var template = records[0];
                foreach (var record in records)
                {
                    // Same source inputs and I/O; only the unrecorded clock differs.
                    Assert.True(JsonElement.DeepEquals(template.Inputs, record.Inputs));
                    Assert.True(JsonElement.DeepEquals(template.Record.GetProperty("transport"), record.Record.GetProperty("transport")));
                    Assert.True(JsonElement.DeepEquals(template.Record.GetProperty("enumeration"), record.Record.GetProperty("enumeration")));
                }
                var clock = new ReplayClock();
                var bus = new SwitchingTransport(new MockHidTransport([]), clock, 0);
                var provider = new PlayStationProvider(bus, clock);
                var actuals = new HashSet<string>(StringComparer.Ordinal);
                async Task PollFixture()
                {
                    var replay = new MockHidTransport(Steps(template, true));
                    bus.Inner = replay;
                    var actual = JsonSerializer.SerializeToElement((await provider.PollAsync()).Select(Status).ToArray());
                    replay.AssertComplete();
                    actuals.Add(Canonical(actual));
                }
                // Original Python fixture: initial, +90, +60, five polls spaced 3s.
                // Compute and dedupe actual full results before looking at expectations.
                await PollFixture(); clock.Now += 90; await PollFixture(); clock.Now += 60;
                for (var index = 0; index < 5; index++) { await PollFixture(); clock.Now += 3; }
                return actuals;
            },
            record => Canonical(record.Expected.GetProperty("return")), distinctRecords: false);
        return records;
    }
    private static bool IsUnreadableWindowGroup(GoldenObservation observation) => observation.Provider == "playstation" && observation.Callable == "PlayStationProvider.poll" && observation.Test == UnreadableWindowFixture;

    internal sealed class ReplayClock : IClock
    {
        public double Now = 1000;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Now += delay.TotalSeconds;
            return ValueTask.CompletedTask;
        }
    }
    private sealed class Adapter(string provider) : IGoldenScenarioAdapter
    {
        public string Name => "wave1-vendor-" + provider;
        public bool Supports(GoldenObservation observation) => observation.Provider == provider && !IsUnreadableWindowGroup(observation);
        public async ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            var observation = context.Observation;
            var clock = new ReplayClock();
            var bus = new SwitchingTransport(context.Transport, clock, observation.Test.Contains("test_playstation_battery_validation.BatteryReportTests.", StringComparison.Ordinal) ? .001 : 0);
            IDeviceProvider deviceProvider = provider switch
            {
                "eightbitdo" => new EightBitDoProvider(bus, clock),
                "nintendo" => new NintendoProvider(bus, clock),
                _ => new PlayStationProvider(bus, clock, observation.Test.EndsWith("test_full_mode_setting_switches_and_reads", StringComparison.Ordinal))
            };
            context.State["provider"] = deviceProvider;
            context.State["clock"] = clock;
            context.State["bus"] = bus;
            var isPoll = observation.Callable.EndsWith(".poll", StringComparison.Ordinal);
            if (isPoll && provider == "nintendo")
            {
                // Counter fixture executes 17 polls; the deduped corpus holds the 16
                // distinct on-wire counters. Rebuild previous polls through the provider.
                var writes = observation.Record.GetProperty("transport").EnumerateArray().Where(step => step.GetProperty("operation").GetString() == "write").ToArray();
                var firstCounter = writes.Length > 0 ? Bytes(writes[0].GetProperty("arguments").GetProperty("values").GetProperty("data"))[1] : 0;
                var nintendo = (NintendoProvider)deviceProvider;
                if (observation.Test.EndsWith("test_packet_counter_counts_up_and_wraps", StringComparison.Ordinal))
                {
                    var info = Enumeration(observation)[0];
                    for (var index = 0; index < firstCounter; index++)
                    {
                        bus.Inner = new NintendoFixture(info, 0x70);
                        await nintendo.PollAsync(cancellationToken);
                    }
                }
                else if (observation.Test.EndsWith("test_silent_after_a_reading_keeps_the_last_value_greyed_for_a_while", StringComparison.Ordinal) && firstCounter == 3)
                {
                    // The expired observation follows: simple success, silent retained
                    // poll (two requests), clock += ASLEEP_KEEP; no cache is fabricated.
                    var info = Enumeration(observation)[0];
                    bus.Inner = new NintendoFixture(info, 0x70);
                    await nintendo.PollAsync(cancellationToken);
                    bus.Inner = new NintendoFixture(info, null);
                    await nintendo.PollAsync(cancellationToken);
                    clock.Now += 300;
                }
            }
            if (isPoll && provider == "playstation" && observation.Test.EndsWith("test_give_up_message_is_reported_once", StringComparison.Ordinal))
            {
                // First source poll arms the pending window; the recorded distinct
                // result belongs to the four polls after the explicit +121 seconds.
                var warmup = new MockHidTransport(Steps(observation, true));
                bus.Inner = warmup;
                await deviceProvider.PollAsync(cancellationToken);
                warmup.AssertComplete();
                clock.Now += 121;
            }
            if (observation.Callable == "PlayStationProvider.legacy_key_aliases")
            {
                // Alias access has no I/O itself. Rebuild its named source fixture
                // using recorded poll inputs/replies, including clones/conflicts.
                using var document = JsonDocument.Parse(File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "golden", "playstation.json")));
                var polls = document.RootElement.GetProperty("vectors").EnumerateArray().Where(record => record.GetProperty("test").GetString() == observation.Test && record.GetProperty("callable").GetString() == "PlayStationProvider.poll").ToArray();
                if (polls.Length == 0)
                {
                    var warmup = new MockHidTransport(MissingAliasFixture(observation.Test));
                    bus.Inner = warmup;
                    await deviceProvider.PollAsync(cancellationToken);
                    warmup.AssertComplete();
                }
                foreach (var poll in polls)
                {
                    var warmup = new MockHidTransport(Steps(new(poll), true));
                    bus.Inner = warmup;
                    await deviceProvider.PollAsync(cancellationToken);
                    warmup.AssertComplete();
                }
            }
            context.ConfigureTransport(Steps(observation, isPoll));
            bus.Inner = context.Transport;
        }

        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            var observation = context.Observation;
            var input = observation.Inputs;
            var deviceProvider = (IDeviceProvider)context.State["provider"]!;
            object? actual;
            if (observation.Callable.EndsWith(".poll", StringComparison.Ordinal)) actual = (await deviceProvider.PollAsync(cancellationToken)).Select(Status).ToArray();
            else actual = observation.Callable switch
            {
                "EightBitDoProvider._is_bluetooth" or "PlayStationProvider._is_bluetooth" or "is_bluetooth" => EightBitDoProvider.IsBluetooth(Bytes(input.GetProperty("path"))),
                "_gamepad_first" or "_battery_first" => EightBitDoProvider.GamepadFirst(Info(input.GetProperty("d"))),
                "enhanced_report" => (int)EightBitDoProvider.EnhancedReport(input.GetProperty("pid").GetInt32(), input.GetProperty("bluetooth").GetBoolean()),
                "parse_battery" when provider == "eightbitdo" => Tuple(EightBitDoProvider.ParseBattery(input.GetProperty("byte").GetInt32())),
                "parse_battery" => Tuple(NintendoProvider.ParseBattery(input.GetProperty("byte").GetInt32())),
                "subcommand_packet" => EncodedBytes(NintendoProvider.SubcommandPacket(input.GetProperty("counter").GetInt32(), input.GetProperty("subcommand").GetInt32())),
                "parse_ds4" => Tuple(PlayStationProvider.ParseDs4(GoldenValues.Decode(input.GetProperty("byte")))),
                "parse_dualsense" => Tuple(PlayStationProvider.ParseDualSense(GoldenValues.Decode(input.GetProperty("byte")))),
                "_mac" => PlayStationProvider.Mac(GoldenValues.Decode(input.GetProperty("serial"))),
                "_instance" => PlayStationProvider.Instance(Bytes(input.GetProperty("path"))),
                "_endpoint_identity" => PlayStationProvider.EndpointIdentity(Bytes(input.GetProperty("path")), input.GetProperty("prefix").GetString()!),
                "usb_identity_request" => Request(PlayStationProvider.UsbIdentityRequest(Info(input.GetProperty("info")))),
                "parse_usb_identity" => ParseIdentity(input),
                "PlayStationProvider._prefer" => Tuple(PlayStationProvider.Prefer(input.GetProperty("readings").EnumerateArray().Select(Reading))),
                "PlayStationProvider._merge" => Merge(input),
                "PlayStationProvider.legacy_key_aliases" => deviceProvider.LegacyKeyAliases,
                "PlayStationProvider._read" => Tuple((await ((PlayStationProvider)deviceProvider).ReadAsync(Bytes(input.GetProperty("path")), input.GetProperty("is_dualsense").GetBoolean(), input.GetProperty("window").GetDouble(), input.GetProperty("adapter").GetBoolean(), input.GetProperty("identity_info").ValueKind == JsonValueKind.Null ? null : Info(input.GetProperty("identity_info")), cancellationToken)).Reading),
                _ => throw new NotSupportedException("Missing vendor callable " + observation.Identity)
            };
            return GoldenResult.Returned(actual);
        }
    }

    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(pair => pair.Name, StringComparer.Ordinal).Select(pair => JsonSerializer.Serialize(pair.Name) + ":" + Canonical(pair.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText()
    };
    private static IReadOnlyList<HidReplayStep> MissingAliasFixture(string test)
    {
        const string usb = @"\\?\hid#vid_054c&pid_0ce6&mi_03#8&1234abcd&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        const string bt = @"\\?\hid#{00001124-0000-1000-8000-00805f9b34fb}_vid&0002054c_pid&0ce6#9&2b0f7c5a&0&0000#{4d1e55b2-f16f-11cf-88cb-001111000030}";
        HidDeviceInfo Descriptor(string path) => new(Encoding.ASCII.GetBytes(path), 0, 0x0ce6, "", 0, null, "Wireless Controller", 1, 5, -1);
        var wired = Descriptor(usb);
        var other = test.EndsWith("test_second_unreadable_usb_candidate_still_prevents_legacy_alias", StringComparison.Ordinal) ? Descriptor(usb.Replace("8&1234abcd", "8&5678ef01", StringComparison.Ordinal)) : test.EndsWith("test_unreadable_bluetooth_still_blocks_plain_usb_alias", StringComparison.Ordinal) ? Descriptor(bt) : throw new InvalidDataException("Missing explicit alias fixture " + test);
        var secondUsb = !PlayStationProvider.IsBluetooth(other.Path);
        var report = new byte[78]; report[0] = 1; report[53] = 8;
        var wiredSteps = new HidReplayStep[]
        {
            new(HidReplayOperation.OpenPath) { Request = wired.Path, DeviceId = "wired" },
            new(HidReplayOperation.SetNonBlocking) { NonBlocking = true, DeviceId = "wired" },
            new(HidReplayOperation.GetFeatureReport) { ReportId = 5, Length = 64, Response = [5, ..new byte[40]], DeviceId = "wired" },
            new(HidReplayOperation.Read) { Length = 78, TimeoutMilliseconds = 0, Response = report, DeviceId = "wired" },
            new(HidReplayOperation.Close) { DeviceId = "wired" }
        };
        var failedOpen = new HidReplayStep(HidReplayOperation.OpenPath) { Request = other.Path, DeviceId = "unreadable", Failure = new IOException("cannot open") };
        return [new(HidReplayOperation.Enumerate) { VendorId = 0x054c, Devices = secondUsb ? [wired, other] : [other, wired] }, ..(secondUsb ? wiredSteps.Append(failedOpen) : wiredSteps.Prepend(failedOpen))];
    }

    private static object? ParseIdentity(JsonElement input)
    {
        var tuple = input.GetProperty("request").GetProperty("tuple");
        var request = new PlayStationProvider.IdentityRequest((byte)tuple[0].GetInt32(), tuple[1].GetInt32(), tuple[2].GetInt32());
        var decoded = GoldenValues.Decode(input.GetProperty("report"));
        byte[]? bytes = decoded switch { GoldenBytes value => value.Bytes, object?[] values when values.All(v => v is int i && i is >= 0 and <= 255) => values.Cast<int>().Select(v => (byte)v).ToArray(), GoldenTuple values when values.Items.All(v => v is int i && i is >= 0 and <= 255) => values.Items.Cast<int>().Select(v => (byte)v).ToArray(), _ => null };
        return bytes is null ? "" : PlayStationProvider.ParseUsbIdentity(bytes, request);
    }
    private static object Merge(JsonElement input)
    {
        var originals = input.GetProperty("conns").EnumerateArray().ToArray();
        var connections = originals.Select(record => new PlayStationProvider.Connection(record.GetProperty("pid").GetInt32(), record.GetProperty("name").GetString()!, record.GetProperty("bluetooth").GetBoolean(), record.GetProperty("mac").GetString()!, Reading(record.GetProperty("reading")), record.GetProperty("basic").GetBoolean(), record.TryGetProperty("fault", out var fault) && fault.GetBoolean(), record.GetProperty("usb").GetString()!, record.GetProperty("identity").GetString()!, record.GetProperty("serial").GetString()!)).ToArray();
        return PlayStationProvider.Merge(connections).Select(connection =>
        {
            // Preserve the Python input dictionary's field presence; merge adds
            // fault only when a pair is actually combined.
            var original = originals.Single(record => record.GetProperty("identity").GetString() == connection.Identity);
            var fields = original.EnumerateObject().ToDictionary(p => p.Name, p => GoldenValues.Decode(p.Value));
            fields["mac"] = connection.Mac; fields["reading"] = Tuple(connection.Reading); fields["usb"] = connection.Usb;
            if (fields.ContainsKey("fault")) fields["fault"] = connection.Fault;
            return fields;
        }).ToArray();
    }
    internal static object Status(DeviceStatus status) => new Dictionary<string, object?>
    {
        ["dataclass"] = "DeviceStatus", ["fields"] = new Dictionary<string, object?>
        {
            ["key"] = status.Key, ["name"] = status.Name, ["level"] = status.Level, ["charging"] = status.Charging,
            ["online"] = status.Online, ["source"] = status.Source, ["approx"] = status.Approx, ["kind"] = status.Kind,
            ["via"] = status.Via, ["wake_on_input"] = status.WakeOnInput, ["charging_known"] = status.ChargingKnown,
            ["polling_paused"] = status.PollingPaused, ["polling_stale"] = status.PollingStale, ["full"] = status.Full, ["asleep"] = status.Asleep,
            ["ui_message"] = status.UiMessage, ["ui_params"] = status.UiParams ?? new Dictionary<string, object?>()
        }
    };
    private static object? Request(PlayStationProvider.IdentityRequest? request) => request is null ? null : new Dictionary<string, object?> { ["tuple"] = new object[] { request.ReportId, request.Maximum, request.Minimum } };
    private static object? Tuple((int Level, bool Charging)? reading) => reading is { } value ? new Dictionary<string, object?> { ["tuple"] = new object[] { value.Level, value.Charging } } : null;
    private static object? Tuple((int Level, bool Charging, string Text)? reading) => reading is { } value ? new Dictionary<string, object?> { ["tuple"] = new object[] { value.Level, value.Charging, value.Text } } : null;
    private static (int Level, bool Charging)? Reading(JsonElement reading) => reading.ValueKind == JsonValueKind.Null ? null : (reading.GetProperty("tuple")[0].GetInt32(), reading.GetProperty("tuple")[1].GetBoolean());
    private static object EncodedBytes(byte[] bytes) => new { hex = string.Join(" ", bytes.Select(value => value.ToString("x2"))), length = bytes.Length, python_type = "list" };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.String => Encoding.UTF8.GetBytes(value.GetString()!), JsonValueKind.Array => value.EnumerateArray().Select(v => (byte)v.GetInt32()).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    internal static HidDeviceInfo Info(JsonElement value)
    {
        int Number(string name) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.Number && item.TryGetInt32(out var number) ? number : 0;
        string? Text(string name) => value.TryGetProperty(name, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
        var busPresent = value.TryGetProperty("bus_type", out var bus);
        return new(value.TryGetProperty("path", out var path) ? Bytes(path) : [], (ushort)Number("vendor_id"), (ushort)Number("product_id"), Text("serial_number"), 0, Text("manufacturer_string"), Text("product_string"), (ushort)Number("usage_page"), (ushort)Number("usage"), value.TryGetProperty("interface_number", out _) ? Number("interface_number") : -1)
        { BusTypePresent = busPresent, BusType = busPresent && bus.ValueKind == JsonValueKind.Number && bus.TryGetInt32(out var busType) ? busType : null };
    }
    private static HidDeviceInfo[] Enumeration(GoldenObservation observation) => observation.Record.GetProperty("enumeration").GetArrayLength() == 0 ? [] : observation.Record.GetProperty("enumeration")[0].EnumerateArray().Select(Info).ToArray();
    private static IReadOnlyList<HidReplayStep> Steps(GoldenObservation observation, bool poll)
    {
        List<HidReplayStep> output = [];
        if (poll) output.Add(new(HidReplayOperation.Enumerate) { VendorId = observation.Provider switch { "eightbitdo" => 0x2dc8, "nintendo" => 0x057e, _ => 0x054c }, Devices = Enumeration(observation) });
        var deviceIndex = -1;
        foreach (var record in observation.Record.GetProperty("transport").EnumerateArray())
        {
            var arguments = record.GetProperty("arguments");
            if (arguments.GetProperty("unsupported").GetArrayLength() != 0) throw new InvalidDataException("Vendor transcript has unsupported arguments");
            var values = arguments.GetProperty("values");
            var operation = record.GetProperty("operation").GetString();
            var error = record.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            JsonElement Result() => record.GetProperty("result");
            JsonElement Parameter(params string[] names)
            {
                foreach (var name in names) if (values.TryGetProperty(name, out var found)) return found;
                throw new InvalidDataException("No named Python fake parameter: " + string.Join("/", names));
            }
            var step = operation switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "set_nonblocking" => new HidReplayStep(HidReplayOperation.SetNonBlocking) { NonBlocking = Parameter("on", "value", "enabled").GetBoolean() },
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("n", "_length", "size").GetInt32(), TimeoutMilliseconds = 0, Response = error is null ? Bytes(Result()) : null },
                "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport) { ReportId = (byte)Parameter("rid", "report_id").GetInt32(), Length = Parameter("n", "length", "size").GetInt32(), Response = error is null ? Bytes(Result()) : null },
                "write" => new HidReplayStep(HidReplayOperation.Write) { Request = Bytes(Parameter("data")), Result = error is null ? Result().GetInt32() : null },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsupported vendor I/O operation " + operation)
            };
            if (operation == "open_path") deviceIndex++;
            output.Add(step with { DeviceId = "device-" + deviceIndex, Failure = error });
        }
        return output;
    }
    private sealed class SwitchingTransport(IHidTransport inner, ReplayClock clock, double readAdvance) : IHidTransport
    {
        public IHidTransport Inner = inner;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new TimedDevice(Inner.OpenPath(path), clock, readAdvance);
    }
    private sealed class TimedDevice(IHidDevice device, ReplayClock clock, double readAdvance) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => device.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => device.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte reportId, int length) => device.GetFeatureReport(reportId, length);
        public byte[] Read(int length, int timeoutMilliseconds) { clock.Now += readAdvance; return device.Read(length, timeoutMilliseconds); }
        public void SetNonBlocking(bool nonBlocking) => device.SetNonBlocking(nonBlocking);
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => device.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => device.GetReportLengths();
        public void Dispose() => device.Dispose();
    }
    // Only named Nintendo initial-state reconstruction uses this original fake:
    // simple responds to request02, silent never responds. It records no expected results.
    private sealed class NintendoFixture(HidDeviceInfo info, byte? battery) : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => [info];
        public IHidDevice OpenPath(byte[] path) => new Device(battery);
        private sealed class Device(byte? battery) : IHidDevice
        {
            private bool sent;
            public int Write(ReadOnlySpan<byte> report)
            {
                Assert.Equal(49, report.Length); Assert.Equal(1, report[0]); Assert.Equal(2, report[10]);
                sent = true; return report.Length;
            }
            public byte[] Read(int length, int timeoutMilliseconds) => sent && battery is { } value ? [0x21, 0x5a, value] : [];
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Nintendo fixture cannot switch modes");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("Nintendo fixture cannot switch modes");
            public void SetNonBlocking(bool nonBlocking) { }
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public void Dispose() { }
        }
    }
}
