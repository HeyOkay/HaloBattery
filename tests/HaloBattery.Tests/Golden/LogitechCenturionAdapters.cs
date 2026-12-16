using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

public static class LogitechCenturionAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Group(GoldenObservation r) => r.Callable == "LogitechCenturionProvider.poll" &&
        (r.Test.EndsWith("test_the_pro_x_3_is_read_the_same_way", StringComparison.Ordinal) || r.Test.EndsWith("test_confirmed_pro_x_2_is_still_polled", StringComparison.Ordinal));
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var complete = observations.Where(r => r.Provider == "logitech_centurion" && Group(r)).ToArray();
        await GoldenGroups.ReplayAsync(complete, GoldenPending.Identity, async group =>
            {
                var record = group.Single();
                // These original fixtures monkey-patch the release gate or _read itself.
                // Recreate their full source protocol scenario rather than changing the
                // production release gate or injecting the expected return into a cache.
                var clock = new Clock(); DeviceStatus actual;
                if (record.Test.EndsWith("test_the_pro_x_3_is_read_the_same_way", StringComparison.Ordinal))
                {
                    // Hypothetical old Python test explicitly widens ENABLED_PIDS;
                    // only its protocol reading is valid, never its release policy.
                    // Execute all original enumeration and on-wire steps strictly;
                    // invoke the original _read boundary below the altered poll gate.
                    var replay = new MockHidTransport(Steps(record));
                    var entries = replay.Enumerate(0x046d);
                    var entry = Assert.Single(entries, d => d.UsagePage == 0xffa0 && d.Usage == 1);
                    Assert.Equal(0x0b45, entry.ProductId);
                    var reader = new LogitechCenturionProvider(new SwitchingTransport(replay, clock), clock);
                    var reading = await reader.ReadAsync(entry.Path);
                    Assert.NotNull(reading); Assert.Equal(64, reading.Value.Level); Assert.True(reading.Value.Charging);
                    replay.AssertComplete();
                    actual = new("logitech-centurion:0b45", "Logitech PRO X 3 LIGHTSPEED", reading.Value.Level, reading.Value.Charging, Source: "logitech", Kind: "headset");
                    // The v2 release hold on this PID was lifted for a verified reason, so no
                    // "poll stays empty" expectation is recorded here any more: normal polling
                    // reads the X3 through the 50/23 exchange, covered by
                    // LogitechCenturionTests.X3IsReadDuringNormalPollWithThe5023Exchange.
                    // This fixture's own 51-framed reading above stays a protocol observation of
                    // the old Python corpus, not a statement about the released policy.
                }
                else
                {
                    // Source stable-policy fixture patches _read to (64, True), so
                    // its empty recorded I/O is intentional. Strengthen that stub
                    // with an independent complete real-protocol receiver fixture.
                    Assert.Equal(0, record.Record.GetProperty("transport").GetArrayLength());
                    var entry = Assert.Single(Enumeration(record)); Assert.Equal(0x0af7, entry.ProductId);
                    var fake = new ReceiverTransport(clock) { Level = 64, State = 2, Path = entry.Path };
                    actual = (await new LogitechCenturionProvider(fake, clock).PollAsync()).Single();
                    Assert.Equal(64, actual.Level); Assert.True(actual.Charging); Assert.True(fake.Writes > 1);
                    Assert.Equal(1, fake.Opens); Assert.Equal(fake.Opens, fake.Closes);
                }
                return [GoldenGroups.Canonical(new[] { Status(actual) })];
            },
            record => GoldenGroups.Canonical(record.Expected.GetProperty("return")));
        return complete;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "logitech-centurion-full-source";
        public bool Supports(GoldenObservation r) => r.Provider == "logitech_centurion" && !Group(r);
        public async ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            var record = context.Observation; var clock = new Clock(); var bus = new SwitchingTransport(context.Transport, clock);
            var provider = new LogitechCenturionProvider(bus, clock);
            context.State["provider"] = provider;
            if (record.Callable == "LogitechCenturionProvider.poll")
            {
                var firstWrite = record.Record.GetProperty("transport").EnumerateArray().FirstOrDefault(s => s.GetProperty("operation").GetString() == "write");
                if (firstWrite.ValueKind != JsonValueKind.Undefined && Bytes(firstWrite.GetProperty("arguments").GetProperty("values").GetProperty("data"))[1] == 8)
                {
                    // The source's second poll follows its successful 80% poll.
                    // Rebuild discovery through actual requests; never set _features.
                    Assert.Contains(record.Test.Split('.').Last(), new[] { "test_discovery_runs_once", "test_only_reading_functions_are_sent", "test_features_are_discovered_again_after_an_error", "test_headset_switched_off_after_a_reading_leaves_the_tray" });
                    bus.Inner = new ReceiverTransport(clock);
                    Assert.Equal(80, (await provider.PollAsync(token)).Single().Level);
                }
            }
            // The corpus was recorded while 046D:0B45 was held. Exactly two poll records outside
            // Group enumerate it, both recording the release-policy expectation (empty poll, no
            // device I/O): only for those named records is the held PID dropped from what the
            // provider sees, so they still replay. Any other record with an X3 in its enumeration
            // fails here instead of being filtered silently. The released X3 read is covered by
            // the 50/23 exchange tests in LogitechCenturionTests.
            context.ConfigureTransport(Steps(record));
            if (Enumeration(record).Any(device => device.ProductId == 0x0b45))
            {
                Assert.Contains(record.Test.Split('.').Last(), HeldX3Records);
                bus.Inner = new WithoutHeldX3(context.Transport);
            }
            else bus.Inner = context.Transport;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            var record = context.Observation; var input = record.Inputs; var provider = (LogitechCenturionProvider)context.State["provider"]!;
            try
            {
                object? actual = record.Callable switch
                {
                    "LogitechCenturionProvider.poll" => (await provider.PollAsync(token)).Select(Status).ToArray(),
                    "LogitechCenturionProvider._read_x3" => Tuple(await provider.ReadX3Async(Bytes(input.GetProperty("path")), token)),
                    "LogitechCenturionProvider._x3_payload" => EncodedNullable(LogitechCenturionProvider.X3Payload(ValidBytes(input.GetProperty("reply")))),
                    "frame" => Encoded(LogitechCenturionProvider.Frame(Bytes(input.GetProperty("payload")), (byte)input.GetProperty("flags").GetInt32())),
                    "direct_frame" => Encoded(LogitechCenturionProvider.DirectFrame((byte)input.GetProperty("feature_index").GetInt32(), (byte)input.GetProperty("function").GetInt32(), Bytes(input.GetProperty("params")))),
                    "bridge_frame" => Encoded(LogitechCenturionProvider.BridgeFrame((byte)input.GetProperty("bridge_index").GetInt32(), (byte)input.GetProperty("sub_index").GetInt32(), (byte)input.GetProperty("function").GetInt32(), Bytes(input.GetProperty("params")))),
                    "payload_of" => EncodedNullable(LogitechCenturionProvider.PayloadOf(Bytes(input.GetProperty("r")))),
                    "parse_battery" => Tuple(LogitechCenturionProvider.ParseBattery(Bytes(input.GetProperty("data")))),
                    "parse_legacy" => Tuple(LogitechCenturionProvider.ParseLegacy(Bytes(input.GetProperty("r")))),
                    _ => throw new InvalidDataException("Unknown Centurion callable " + record.Identity)
                };
                return GoldenResult.Returned(actual);
            }
            catch (LogitechCenturionProvider.OfflineException) { return GoldenResult.Raised("Offline"); }
            catch (GoldenTransportException error) { return GoldenResult.Raised(error.PythonExceptionType); }
            catch (IOException) { return GoldenResult.Raised("OSError"); }
            catch (TimeoutException) { return GoldenResult.Raised("TimeoutError"); }
            catch (ArgumentException) { return GoldenResult.Raised("ValueError"); }
        }
    }
    private static byte[]? ValidBytes(JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("hex", out _)) return GoldenValues.DecodeBytes(value).Bytes;
        if (value.ValueKind == JsonValueKind.Object && value.TryGetProperty("tuple", out var tuple)) value = tuple;
        if (value.ValueKind != JsonValueKind.Array) return null;
        List<byte> result = [];
        foreach (var item in value.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Number || item.GetRawText().IndexOfAny(['.', 'e', 'E']) >= 0 || !item.TryGetInt32(out int number) || number is < 0 or > 255) return null;
            result.Add((byte)number);
        }
        return result.ToArray();
    }
    private static byte[] Bytes(JsonElement value) => ValidBytes(value) ?? throw new InvalidDataException("Fixture is not bytes");
    private static object Encoded(byte[] bytes) => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = "list" };
    private static object? EncodedNullable(byte[]? bytes) => bytes is null ? null : Encoded(bytes);
    private static object? Tuple((int Level, bool Charging)? value) => value is { } v ? new { tuple = new object[] { v.Level, v.Charging } } : null;
    private static object Tuple((int Level, bool Charging, bool ChargingKnown) value) => new { tuple = new object[] { value.Level, value.Charging, value.ChargingKnown } };
    private static HidDeviceInfo[] Enumeration(GoldenObservation r) => r.Record.GetProperty("enumeration").GetArrayLength() == 0 ? [] : r.Record.GetProperty("enumeration")[0].EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray();
    private static IReadOnlyList<HidReplayStep> Steps(GoldenObservation record)
    {
        List<HidReplayStep> result = [];
        if (record.Callable.EndsWith(".poll", StringComparison.Ordinal)) result.Add(new(HidReplayOperation.Enumerate) { VendorId = 0x046d, Devices = Enumeration(record) });
        bool x3 = record.Callable.EndsWith("._read_x3", StringComparison.Ordinal);
        foreach (var step in record.Record.GetProperty("transport").EnumerateArray())
        {
            var values = step.GetProperty("arguments").GetProperty("values");
            Assert.Equal(0, step.GetProperty("arguments").GetProperty("unsupported").GetArrayLength());
            JsonElement Parameter(params string[] names) { foreach (var name in names) if (values.TryGetProperty(name, out var value)) return value; throw new InvalidDataException("Missing I/O parameter"); }
            var error = step.TryGetProperty("raises", out var raised) ? new GoldenTransportException(raised.GetString()!) : null;
            var operation = step.GetProperty("operation").GetString(); var returned = step.TryGetProperty("result", out var r) ? r : default;
            var normalized = operation switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(Parameter("path")) },
                "write" => new HidReplayStep(HidReplayOperation.Write) { Request = Bytes(Parameter("data", "report")), Result = error is not null ? null : returned.ValueKind == JsonValueKind.Number && returned.GetRawText().IndexOfAny(['.', 'e', 'E']) < 0 && returned.TryGetInt32(out int count) ? count : -1 },
                // IHidDevice has a byte[] contract. Invalid Python element types
                // represent a rejected frame, not coerced integers/bools/strings.
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = Parameter("n", "size").GetInt32(), TimeoutMilliseconds = Parameter("timeout_ms", "timeout").GetInt32(), Response = error is null ? ValidBytes(returned) ?? [] : null },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unsupported Centurion operation " + operation)
            };
            result.Add(normalized with { Failure = error });
            if (x3 && operation == "open_path" && error is null)
            {
                // Original source fake has no caps method except the named caps
                // fixture. Null is IHidDevice's explicit unsupported-caps value.
                result.Add(new(HidReplayOperation.GetReportLengths) { ReportLengths = record.Test.EndsWith("test_caps_must_carry_canonical_input_and_output_before_any_request", StringComparison.Ordinal) ? new(0, 64, 0) : null });
            }
        }
        return result;
    }
    internal static object Status(DeviceStatus status) => new
    {
        dataclass = "DeviceStatus", fields = new Dictionary<string, object?>
        {
            ["key"] = status.Key, ["name"] = status.Name, ["level"] = status.Level, ["charging"] = status.Charging, ["online"] = status.Online,
            ["source"] = status.Source, ["approx"] = status.Approx, ["kind"] = status.Kind, ["via"] = status.Via, ["wake_on_input"] = status.WakeOnInput,
            ["charging_known"] = status.ChargingKnown, ["polling_paused"] = status.PollingPaused, ["polling_stale"] = status.PollingStale, ["full"] = status.Full, ["asleep"] = status.Asleep, ["ui_message"] = status.UiMessage, ["ui_params"] = status.UiParams
        }
    };
    internal sealed class Clock : IClock
    {
        public double Now = 1000; public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    private sealed class SwitchingTransport(IHidTransport inner, Clock clock) : IHidTransport
    {
        public IHidTransport Inner = inner;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) => Inner.Enumerate(vendorId, productId);
        public IHidDevice OpenPath(byte[] path) => new Device(Inner.OpenPath(path), clock);
        private sealed class Device(IHidDevice inner, Clock clock) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report) => inner.Write(report);
            public byte[] Read(int length, int timeoutMilliseconds) { var result = inner.Read(length, timeoutMilliseconds); if (result.Length == 0) clock.Now += timeoutMilliseconds / 1000d; return result; }
            public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
            public void Dispose() => inner.Dispose();
            public int SendFeatureReport(ReadOnlySpan<byte> report) => inner.SendFeatureReport(report);
            public byte[] GetFeatureReport(byte reportId, int length) => inner.GetFeatureReport(reportId, length);
            public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => inner.GetReportDescriptor(maximumLength);
        }
    }
    internal static readonly string[] HeldX3Records = ["test_pro_x_3_does_not_open_its_centurion_collection", "test_two_receivers_refuse_diagnostic_and_normal_x3_stays_held"];
    private sealed class WithoutHeldX3(IHidTransport inner) : IHidTransport
    {
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) =>
            inner.Enumerate(vendorId, productId).Where(device => device.ProductId != 0x0b45).ToArray();
        public IHidDevice OpenPath(byte[] path) => inner.OpenPath(path);
        public IHidOutputReportChannel? OpenOutputReportChannel(byte[] path) => inner.OpenOutputReportChannel(path);
    }
    // Port of test_logitech_centurion.Receiver, not a response table obtained
    // from Expected. This source fake also exercises discovery/cache/recovery.
    internal sealed class ReceiverTransport(Clock clock) : IHidTransport
    {
        public int Level = 80, State; public bool Off, LegacyMode, Reject, PowerOff;
        public int BridgeIndex = 3, BatteryIndex = 4, Writes, Opens, Closes;
        public int LegacyNoiseCount;
        public byte[] Path = Encoding.ASCII.GetBytes("ffa0");
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0) { Assert.Equal(0x046d, vendorId); Assert.Equal(0, productId); return [new(Path, 0x046d, 0x0af7, null, 0, null, null, 0xffa0, 1, 3)]; }
        public IHidDevice OpenPath(byte[] path) { Assert.Equal(Path, path); Opens++; return new Device(this, clock); }
        private static byte[] Frame(params byte[] payload) { var result = new byte[64]; result[0] = 0x51; result[1] = (byte)(payload.Length + 1); payload.CopyTo(result, 3); return result; }
        private sealed class Device(ReceiverTransport owner, Clock clock) : IHidDevice
        {
            private readonly Queue<byte[]> queue = [];
            public int Write(ReadOnlySpan<byte> report)
            {
                owner.Writes++; Assert.Equal(64, report.Length); Assert.Equal(0x51, report[0]);
                if (report[4] == 0x1a)
                {
                    Assert.Equal(new byte[] { 0x51, 8, 0, 3, 0x1a, 0, 3, 0, 4, 0x0a }, report[..10].ToArray());
                    if (owner.PowerOff) { queue.Enqueue([0x51, 5, 0, 0, 0, 0, 0]); return 64; }
                    for (int n = 0; n < owner.LegacyNoiseCount; n++) queue.Enqueue([0x51, 3, 0, 0]);
                    var data = new byte[64]; data[0] = 0x51; data[1] = 11; data[8] = 4; data[10] = (byte)owner.Level; data[12] = (byte)(owner.State == 0 ? 0 : 2); queue.Enqueue(data); return 64;
                }
                var payload = report[3..(2 + report[1])].ToArray();
                int[] receiver = [0, 1, 0x100, 3, 0x10a];
                if (owner.BridgeIndex != 3) { receiver = new int[owner.BridgeIndex + 1]; receiver[1] = 1; receiver[owner.BridgeIndex] = 3; }
                int[] headset = [0, 1, 0x101, 0x100, 0x104, 0x10a, 0x108, 0x604, 0x602, 0x636];
                if (owner.BatteryIndex != 4) { headset[4] = 0x105; Array.Resize(ref headset, Math.Max(headset.Length, owner.BatteryIndex + 1)); headset[owner.BatteryIndex] = 0x104; }
                if (owner.LegacyMode) headset[owner.BatteryIndex] = 0x105;
                if (payload[0] == owner.BridgeIndex && payload[1] == 0x11)
                {
                    queue.Enqueue(Frame((byte)owner.BridgeIndex, 0x11)); if (owner.Off) return 64;
                    byte index = payload[5], fn = payload[6]; byte[]? answer = owner.Reject && index == owner.BatteryIndex ? null : Answer(headset, index, fn, payload[7..]);
                    queue.Enqueue(answer is null ? Frame((byte)owner.BridgeIndex, 0x10, 0, 4, 0, 255, index) : Frame([(byte)owner.BridgeIndex, 0x10, 0, (byte)(3 + answer.Length), 0, index, fn, ..answer]));
                }
                else { var answer = Answer(receiver, payload[0], payload[1], payload[2..]); queue.Enqueue(Frame([payload[0], payload[1], ..answer ?? []])); }
                return 64;
            }
            private byte[]? Answer(int[] table, int index, int function, byte[] parameters)
            {
                int fn = function & 0xf0;
                if (index == 0 && fn == 0) { var found = Array.IndexOf(table, parameters[0] << 8 | parameters[1]); return [(byte)Math.Max(found, 0)]; }
                if (index == 1 && fn == 0) return [(byte)table.Length];
                if (index == 1 && fn == 0x10) { int feature = table[parameters[0]]; return [parameters[0], (byte)(feature >> 8), (byte)feature, 0]; }
                Assert.Equal(0, fn);
                if (index < table.Length && table[index] == 0x104) return [(byte)owner.Level, 0, (byte)owner.State];
                return null;
            }
            public byte[] Read(int length, int timeoutMilliseconds) { Assert.Equal(64, length); Assert.Equal(100, timeoutMilliseconds); if (queue.TryDequeue(out var result)) return result; clock.Now += .1; return []; }
            public void Dispose() => owner.Closes++;
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
            public void SetNonBlocking(bool value) => throw new InvalidOperationException();
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        }
    }
}
