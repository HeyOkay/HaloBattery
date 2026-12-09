using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>HID++ corpus helpers, with original named fixtures for state absent from the capture.</summary>
public static class LogitechHidppAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Group(GoldenObservation observation) => observation.Provider == "logitech" && (observation.Callable == "_Channel.feature_index" || observation.Test.EndsWith("test_short_length_and_type_replies_are_not_used", StringComparison.Ordinal) && observation.Callable == "_Channel.identity");
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Group).ToArray();
        await GoldenGroups.ReplayAsync(records, record => record.Test, async group =>
            {
                foreach (var record in group)
                {
                    Assert.Empty(record.Record.GetProperty("enumeration").EnumerateArray());
                    Assert.Empty(record.Record.GetProperty("transport").EnumerateArray());
                }
                // Python ConsumerTests loops all short payloads; corpus deduplication collapses
                // them. Execute every source payload, then compare the computed distinct set.
                var actuals = new HashSet<string>(StringComparer.Ordinal);
                foreach (byte[]? payload in new byte[]?[] { null, [], [6], [6, 0], [6, 0, 0] })
                {
                    using var channel = new FixtureChannel(payload);
                    object actual;
                    if (group.First().Callable == "_Channel.feature_index") { channel.FeatureFixture = true; actual = await channel.FeatureIndexAsync(1, 0x1001); }
                    else
                    {
                        if (payload is { Length: >= 3 }) continue;
                        channel.Length = payload is null ? null : payload.Length == 0 ? [] : payload.Length == 1 ? [5] : [5, 0];
                        channel.Kind = [3]; channel.Info = null;
                        actual = Tuple(await channel.IdentityAsync(1));
                    }
                    actuals.Add(Canonical(JsonSerializer.SerializeToElement(actual)));
                }
                return actuals;
            },
            record => Canonical(record.Expected.GetProperty("return")));
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "logitech-hidpp";
        public bool Supports(GoldenObservation observation) => observation.Provider == "logitech" && !Group(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            context.State["initialized"] = true;
            return ValueTask.CompletedTask;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            Assert.True((bool)context.State["initialized"]!);
            var observation = context.Observation;
            var input = observation.Inputs;
            object? actual;
            if (observation.Callable.StartsWith("_Channel.", StringComparison.Ordinal)) actual = await Channel(observation, cancellationToken);
            else
            {
                Assert.Empty(observation.Record.GetProperty("transport").EnumerateArray());
                actual = observation.Callable switch
                {
                    "voltage_to_percent" => LogitechProvider.VoltageToPercent(input.GetProperty("mv").GetInt32()),
                    "headset_voltage_to_percent" => LogitechProvider.HeadsetVoltageToPercent(input.GetProperty("mv").GetInt32()),
                    "parse_battery" => Tuple(LogitechProvider.ParseBattery(input.GetProperty("feature").GetInt32(), NullableBytes(input.GetProperty("p")))),
                    "parse_register_battery" => Tuple(LogitechProvider.ParseRegisterBattery(input.GetProperty("reg").GetInt32(), NullableBytes(input.GetProperty("p")))),
                    "parse_headset_voltage" => Tuple(LogitechProvider.ParseHeadsetVoltage(NullableBytes(input.GetProperty("r")))),
                    "charge_complete" => LogitechProvider.ChargeComplete(input.GetProperty("feature").GetInt32(), NullableBytes(input.GetProperty("p"))),
                    "_instance" => LogitechProvider.Instance(VendorWaveOneAdapters.Info(input.GetProperty("d"))),
                    "LogitechProvider._collections" => Map(LogitechProvider.Collections(input.GetProperty("infos").EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray())),
                    _ => throw new InvalidDataException("Unimplemented Logitech helper " + observation.Identity)
                };
            }
            return GoldenResult.Returned(actual);
        }
    }
    private static async Task<object?> Channel(GoldenObservation observation, CancellationToken cancellationToken)
    {
        if (observation.Callable == "_Channel.identity")
        {
            using var channel = IdentityFixture(observation.Test);
            var result = await channel.IdentityAsync(observation.Inputs.GetProperty("idx").GetInt32(), cancellationToken);
            if (observation.Test.EndsWith("test_short_name_fragments_advance_by_received_length", StringComparison.Ordinal)) Assert.Equal(new[] { 0, 3, 6 }, channel.Offsets);
            else if (observation.Test.EndsWith("test_missing_next_name_fragment_discards_partial_name", StringComparison.Ordinal)) Assert.Equal(new[] { 0, 3 }, channel.Offsets);
            else Assert.Equal(new[] { 0, 16 }, channel.Offsets);
            return Tuple(result);
        }
        // The original WireTests manually constructs two WireDevices without opening
        // handles; each read/write is consumed strictly in its captured global order.
        var script = new WireScript(observation.Record.GetProperty("transport"));
        var clock = new WireClock(script.NonEmptyReads + 1);
        using var wire = new LogitechHidppChannel(new WireDevice(script, false), new WireDevice(script, true), clock);
        int index = observation.Inputs.GetProperty("idx").GetInt32();
        byte[]? reply = observation.Callable switch
        {
            "_Channel.request" => await wire.RequestAsync(index, observation.Inputs.GetProperty("feat").GetInt32(), observation.Inputs.GetProperty("func").GetInt32(), Bytes(observation.Inputs.GetProperty("params")), 1, cancellationToken),
            "_Channel.read_register" => await wire.ReadRegisterAsync(index, observation.Inputs.GetProperty("reg").GetInt32(), 1, cancellationToken),
            "_Channel.read_headset_register" => await wire.ReadHeadsetRegisterAsync(index, observation.Inputs.GetProperty("reg").GetInt32(), 1, cancellationToken),
            _ => throw new InvalidDataException("Unknown channel helper")
        };
        script.Complete();
        return reply is null ? null : Encoded(reply, "list");
    }
    internal sealed class FixtureChannel(byte[]? featureReply = null) : LogitechHidppChannel(new EmptyDevice())
    {
        public byte[]? Length = [18, 0, 0];
        public byte[]? Kind = [3, 0, 0];
        public byte[]? Info = [1, 0xc1, 0x5e, 9, 0xcd];
        public Dictionary<int, byte[]> Chunks = [];
        public List<int> Offsets = [];
        public bool FeatureFixture;
        public override Task<int> FeatureIndexAsync(int index, int featureId, CancellationToken cancellationToken = default) => FeatureFixture ? base.FeatureIndexAsync(index, featureId, cancellationToken) : Task.FromResult(featureId == 5 ? 3 : 2);
        public override Task<byte[]?> RequestAsync(int index, int feature, int function, byte[]? parameters = null, double timeout = LogitechProvider.Timeout, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (FeatureFixture) return Task.FromResult(featureReply);
            if (feature == 2) return Task.FromResult(Info);
            if (function == 0) return Task.FromResult(Length);
            if (function == 2) return Task.FromResult(Kind);
            Offsets.Add(parameters![0]);
            return Task.FromResult(Chunks.GetValueOrDefault(parameters[0]));
        }
    }
    private static FixtureChannel IdentityFixture(string test)
    {
        var channel = new FixtureChannel();
        if (test.EndsWith("test_missing_next_name_fragment_discards_partial_name", StringComparison.Ordinal)) { channel.Length = [15, 0, 0]; channel.Chunks[0] = Encoding.ASCII.GetBytes("G50"); channel.Info = null; }
        else if (test.EndsWith("test_short_name_fragments_advance_by_received_length", StringComparison.Ordinal)) { channel.Length = [8, 0, 0]; channel.Chunks[0] = "ABC"u8.ToArray(); channel.Chunks[3] = "DEF"u8.ToArray(); channel.Chunks[6] = [71, 72, 0]; }
        else if (test.EndsWith("test_partial_name_is_discarded_and_partial_unit_id_is_not_exposed", StringComparison.Ordinal)) { channel.Chunks[0] = "ABCDEFGHIJKLMNOP"u8.ToArray(); channel.Chunks[16] = "Q"u8.ToArray(); channel.Info = [1, 0xc1, 0x5e]; }
        else if (test.EndsWith("test_complete_name_and_unit_id_and_short_final_fragment_are_preserved", StringComparison.Ordinal)) { channel.Chunks[0] = "ABCDEFGHIJKLMNOP"u8.ToArray(); channel.Chunks[16] = [81, 82, 0]; }
        else throw new InvalidDataException("Unknown original Logitech identity fixture " + test);
        return channel;
    }
    private sealed class WireClock(int zeroReads) : IClock
    {
        private int reads;
        public double UnixSeconds => ++reads <= zeroReads ? 0 : 2;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { cancellationToken.ThrowIfCancellationRequested(); return ValueTask.CompletedTask; }
    }
    private sealed class WireScript(JsonElement events)
    {
        private readonly Queue<JsonElement> steps = new(events.EnumerateArray());
        public int NonEmptyReads => events.EnumerateArray().Count(step => step.GetProperty("operation").GetString() == "read" && Bytes(step.GetProperty("result")).Length > 0);
        private int readIndex;
        private bool headset;
        public int Write(ReadOnlySpan<byte> report, bool shortHandle)
        {
            var step = steps.Dequeue(); Assert.Equal("write", step.GetProperty("operation").GetString());
            Assert.Equal(Bytes(step.GetProperty("arguments").GetProperty("values").GetProperty("frame")), report.ToArray());
            Assert.Equal(report[2] == 0x81, shortHandle);
            headset = report[2] == 5; readIndex = 0;
            return report.Length; // Python WireDevice.write returns None; transport requires a count.
        }
        public byte[] Read(int length, int timeout, bool shortHandle)
        {
            Assert.Equal(headset ? false : readIndex++ % 2 == 1, shortHandle);
            var step = steps.Dequeue(); Assert.Equal("read", step.GetProperty("operation").GetString());
            Assert.Equal(step.GetProperty("arguments").GetProperty("values").GetProperty("size").GetInt32(), length); Assert.Equal(0, timeout);
            return Bytes(step.GetProperty("result"));
        }
        public void Complete() => Assert.Empty(steps);
    }
    private sealed class WireDevice(WireScript script, bool shortHandle) : EmptyDevice
    {
        public override int Write(ReadOnlySpan<byte> report) => script.Write(report, shortHandle);
        public override byte[] Read(int length, int timeoutMilliseconds) => script.Read(length, timeoutMilliseconds, shortHandle);
    }
    internal class EmptyDevice : IHidDevice
    {
        public virtual int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Unexpected wire write");
        public virtual byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException("Unexpected wire read");
        public void SetNonBlocking(bool nonBlocking) { }
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
        public virtual void Dispose() { }
    }
    private static byte[]? NullableBytes(JsonElement element) => element.ValueKind == JsonValueKind.Null ? null : Bytes(element);
    private static byte[] Bytes(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Array => element.EnumerateArray().Select(item => (byte)item.GetInt32()).ToArray(),
        JsonValueKind.String => Encoding.UTF8.GetBytes(element.GetString()!),
        _ when element.TryGetProperty("tuple", out var tuple) => tuple.EnumerateArray().Select(item => (byte)item.GetInt32()).ToArray(),
        _ => GoldenValues.DecodeBytes(element).Bytes
    };
    private static object Encoded(byte[] bytes, string type) => new { hex = string.Join(" ", bytes.Select(value => value.ToString("x2"))), length = bytes.Length, python_type = type };
    private static object Tuple((int? Level, bool Charging, string Approx) reading) => new { tuple = new object?[] { reading.Level, reading.Charging, reading.Approx } };
    private static object Tuple((int? Level, bool Charging) reading) => new { tuple = new object?[] { reading.Level, reading.Charging } };
    private static object Tuple((string Name, string Kind, string Unit) identity) => new { tuple = new object[] { identity.Name, identity.Kind, identity.Unit } };
    // export_golden_vectors.encode sorts nonstring map keys by their JSON spelling;
    // an empty Python dict encodes as {}, not a nonstring-keyed map marker.
    private static object Map(Dictionary<(int Pid, string Instance), Dictionary<int, byte[]>> groups) => groups.Count == 0 ? new Dictionary<string, object?>() : new { map = groups.OrderBy(group => group.Key.Pid.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal).ThenBy(group => group.Key.Instance, StringComparer.Ordinal).Select(group => new object[] { new { tuple = new object[] { group.Key.Pid, group.Key.Instance } }, new { map = group.Value.OrderBy(path => path.Key.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal).Select(path => new object[] { path.Key, Encoded(path.Value, "bytes") }).ToArray() } }).ToArray() };
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(pair => pair.Name, StringComparer.Ordinal).Select(pair => JsonSerializer.Serialize(pair.Name) + ":" + Canonical(pair.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]", _ => element.GetRawText()
    };
}
