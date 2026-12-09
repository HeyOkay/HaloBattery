using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Rebuild the named tests from test_barracuda.py/test_barracuda_x.py.
// Inputs and independent source fixtures drive execution; Expected is read only
// after the entire scenario, its source assertions and complete I/O have run.
public static class RazerBarracudaAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Grouped(GoldenObservation record) => record.Provider switch
    {
        "barracuda" => record.Callable is "read_battery" or "BarracudaProvider.poll",
        "barracuda_x" => record.Callable is "next_sequence" or "BarracudaXProvider.poll" or "BarracudaXProvider._ask",
        _ => false
    };

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, record => (record.Provider, record.Test), async group =>
            {
                var actual = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
                void Add(string callable, IEnumerable<HidReplayStep> steps, object? result)
                {
                    if (!actual.TryGetValue(callable, out var set)) actual[callable] = set = new(StringComparer.Ordinal);
                    set.Add(Key(steps, JsonSerializer.SerializeToElement(result)));
                }
                var test = group.Key.Test.Split('.').Last();
                if (group.Key.Provider == "barracuda")
                {
                    var fixture = new Fixture(false);
                    (string State, int? Level, bool Charging) wanted;
                    bool poll = false;
                    switch (test)
                    {
                        case "test_headset_on": fixture.Answers = new() { [0x21] = 77, [0x2a] = 1 }; wanted = ("ok", 77, true); break;
                        case "test_failed_write_is_retried_for_remote_mode":
                            fixture.Answers = new() { [0x21] = 50, [0x2a] = 0 }; fixture.WriteResults = new([-1]); wanted = ("ok", 50, false); break;
                        case "test_failed_query_write_stops_that_query": fixture.WriteResults = new([64, -1]); wanted = ("offline", null, false); break;
                        case "test_receiver_that_rejects_every_write_sends_no_queries": fixture.WriteResults = new([-1, -1, -1]); wanted = ("offline", null, false); break;
                        case "test_headset_off_skips_the_charging_query":
                        case "test_headset_off_costs_one_query_of_reads": wanted = ("offline", null, false); break;
                        case "test_headset_off_shows_the_offline_icon": poll = true; wanted = ("offline", null, false); break;
                        default: throw new InvalidDataException("Unreconstructed Barracuda scenario: " + test);
                    }
                    var provider = new BarracudaProvider(fixture, fixture.Clock);
                    (string State, int? Level, bool Charging) reading;
                    if (poll)
                    {
                        var statuses = await provider.PollAsync();
                        var status = Assert.Single(statuses); Assert.Null(status.Level); Assert.False(status.Online); Assert.False(status.Charging);
                        Assert.Equal("barracuda:053a", status.Key); Assert.Equal("Razer Barracuda Pro (2.4 GHz)", status.Name); Assert.Equal("headset", status.Kind);
                        Add("BarracudaProvider.poll", fixture.Steps, statuses.Select(VendorWaveOneAdapters.Status).ToArray());
                        // The nested read_battery observation has its own return
                        // boundary. Execute that boundary too, rather than infer
                        // its state string from the poll's offline presentation.
                        var nested = new Fixture(false);
                        reading = await new BarracudaProvider(nested, nested.Clock).ReadBatteryAsync(ProInfo().Path);
                        Assert.Equal(1, nested.Opens); Assert.Equal(1, nested.Closes);
                        Assert.Equal(Key(fixture.Steps.Where(step => step.Operation != HidReplayOperation.Enumerate), JsonSerializer.SerializeToElement<object?>(null)), Key(nested.Steps, JsonSerializer.SerializeToElement<object?>(null)));
                    }
                    else reading = await provider.ReadBatteryAsync(ProInfo().Path);
                    Assert.Equal(wanted, reading);
                    Assert.Equal(1, fixture.Opens); Assert.Equal(1, fixture.Closes);
                    Add("read_battery", fixture.Steps.Where(step => step.Operation != HidReplayOperation.Enumerate), new Dictionary<string, object?> { ["tuple"] = new object?[] { reading.State, reading.Level, reading.Charging } });
                    var remotes = fixture.Sent.Where(frame => frame[7] == 2).Select(frame => (int)frame[9]).ToArray();
                    if (test == "test_receiver_that_rejects_every_write_sends_no_queries")
                    {
                        Assert.Equal([1, 1, 1], remotes); Assert.DoesNotContain(fixture.Sent, frame => frame[7] == 3);
                        Assert.Contains(provider.Diagnostics, line => line.Contains("receiver does not accept commands", StringComparison.Ordinal));
                    }
                    else
                    {
                        Assert.Equal(test == "test_failed_write_is_retried_for_remote_mode" ? [1, 1, 0] : new[] { 1, 0 }, remotes);
                        if (test == "test_failed_write_is_retried_for_remote_mode") { Assert.Equal(.15, fixture.Clock.Delays[0]); Assert.Contains(provider.Diagnostics, line => line.Contains("write", StringComparison.Ordinal)); }
                        if (reading.State == "offline") Assert.DoesNotContain(fixture.Sent, frame => frame[7] == 3 && frame[8] == 0x2a);
                    }
                    if (test is "test_headset_off_costs_one_query_of_reads" or "test_headset_off_skips_the_charging_query")
                    {
                        Assert.Equal(30, fixture.Reads); Assert.Equal(4, fixture.Sent.Count(frame => frame[7] == 3 && frame[8] == 0x21));
                        Assert.Contains(provider.Diagnostics, line => line.Contains("no battery reply", StringComparison.Ordinal));
                    }
                    if (test == "test_failed_query_write_stops_that_query") Assert.Single(fixture.Sent, frame => frame[7] == 3 && frame[8] == 0x21);
                }
                else
                {
                    var fixture = new Fixture(true);
                    var sequence = new BarracudaXSequence();
                    var provider = new BarracudaXProvider(fixture, fixture.Clock, sequence);
                    int sequenceCount;
                    switch (test)
                    {
                        case "test_the_headset_is_read_and_the_level_comes_from_the_voltage":
                        case "test_charging_is_reported_from_the_samples":
                            var charging = test == "test_charging_is_reported_from_the_samples";
                            fixture.Script(charging ? [4130, 4100, 4140, 4105, 4135, 4102, 4138] : Enumerable.Repeat(3975, 7).ToArray());
                            var statuses = await provider.PollAsync();
                            var status = Assert.Single(statuses); Assert.Equal(charging ? 92 : 72, status.Level); Assert.Equal(charging, status.Charging); Assert.True(status.Online);
                            Assert.Equal("barracuda-x:0552", status.Key); Assert.Equal("Razer Barracuda X (2022)", status.Name); Assert.Equal("headset", status.Kind);
                            Assert.Equal(new byte[] { 1, 0x40 }, fixture.Sent[0]); Assert.Equal(10, fixture.Sent.Count);
                            Assert.Equal(new byte[] { 1, 0x80, 7, 0x50, 0x41, 0x0e, 9, 2, 0xe1, 0 }, fixture.Sent[^1]);
                            Assert.Equal(6, fixture.Clock.Delays.Count); Assert.All(fixture.Clock.Delays, delay => Assert.Equal(.35, delay));
                            Add("BarracudaXProvider.poll", fixture.Steps, statuses.Select(VendorWaveOneAdapters.Status).ToArray());
                            sequenceCount = 9;
                            break;
                        case "test_no_answer_is_an_unknown_reading":
                            var absent = await provider.PollAsync(); Assert.Null(Assert.Single(absent).Level); Assert.False(absent[0].Online);
                            Assert.Single(fixture.Sent); Assert.Equal(7, fixture.Reads);
                            Add("BarracudaXProvider.poll", fixture.Steps, absent.Select(VendorWaveOneAdapters.Status).ToArray()); sequenceCount = 0;
                            break;
                        case "test_no_dongle_reports_nothing":
                            fixture.Entries = []; var empty = await provider.PollAsync(); Assert.Empty(empty); Assert.Equal(0, fixture.Opens);
                            Add("BarracudaXProvider.poll", fixture.Steps, empty.Select(VendorWaveOneAdapters.Status).ToArray()); sequenceCount = 0;
                            break;
                        case "test_lost_ack_uses_only_existing_exact_macronix_frames":
                            fixture.Clock.Now = 0; fixture.Replies.Enqueue([1, 0x40, 1, 1]); fixture.AcknowledgeLocal = true;
                            var result = await provider.AskAsync(XInfo()); Assert.Null(result);
                            Assert.Equal(3, fixture.Sent.Count);
                            Assert.Equal(new byte[] { 1, 0x40 }, fixture.Sent[0]);
                            Assert.Equal(new byte[] { 1, 0x80, 7, 0x50, 0x41, 0x0e, 1, 2, 0xe1, 1 }, fixture.Sent[1]);
                            Assert.Equal(new byte[] { 1, 0x80, 7, 0x50, 0x41, 0x0e, 2, 2, 0xe1, 0 }, fixture.Sent[2]);
                            Add("BarracudaXProvider._ask", fixture.Steps, null); sequenceCount = 2;
                            break;
                        default: throw new InvalidDataException("Unreconstructed Barracuda X scenario: " + test);
                    }
                    Assert.Equal(fixture.Opens, fixture.Closes);
                    // Reset to the source fixture's _sequence=0, execute the entire
                    // 1..N sequence independently, then compare deduplicated values.
                    var sourceSequence = new BarracudaXSequence();
                    for (var index = 0; index < sequenceCount; index++) Add("next_sequence", [], sourceSequence.Next());
                }
                // Compared per recorded callable; a callable no record of this test has is not an observation.
                return actual.Where(pair => group.Any(record => record.Callable == pair.Key)).SelectMany(pair => pair.Value.Select(value => pair.Key + "|" + value));
            },
            record => record.Callable + "|" + Key(RecordedSteps(record), record.Expected.GetProperty("return")), key => key.Provider + "." + key.Test, distinctRecords: false);
        return records;
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "razer-barracuda-pure";
        public bool Supports(GoldenObservation observation) => observation.Provider is "barracuda" or "barracuda_x" && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            context.State["initialized"] = true; return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); Assert.True(context.State.GetValueOrDefault("initialized") is true);
            var record = context.Observation; var input = record.Inputs;
            byte Byte(string name) => checked((byte)input.GetProperty(name).GetInt32());
            byte[] Data(string name) => Bytes(input.GetProperty(name));
            object? actual = record.Provider == "barracuda" ? record.Callable switch
            {
                "frame_query" => Encoded(BarracudaProvider.FrameQuery(Byte("cmd_id"), Byte("cmd_type")), "bytes"),
                "frame_remote" => Encoded(BarracudaProvider.FrameRemote(input.GetProperty("on").GetBoolean()), "bytes"),
                "is_candidate" => BarracudaProvider.IsCandidate(VendorWaveOneAdapters.Info(input.GetProperty("info"))),
                "is_reply" => BarracudaProvider.IsReply(Data("data")),
                "parse_level" => BarracudaProvider.ParseLevel(Data("payload")),
                "parse_reply" => Encoded(BarracudaProvider.ParseReply(Data("data"), Byte("cmd_id"))),
                _ => throw new InvalidDataException(record.Identity)
            } : record.Callable switch
            {
                "battery_mv" => BarracudaXProvider.BatteryMillivolts(Data("payload")),
                "find_frame" => Encoded(BarracudaXProvider.FindFrame(Data("report"), input.GetProperty("offset").GetInt32(), input.GetProperty("length").GetInt32(), Byte("group"), Byte("seq"))),
                "is_charging" => BarracudaXProvider.IsCharging(input.GetProperty("samples").EnumerateArray().Select(value => value.GetInt32()).ToArray()),
                "race_request" => Encoded(BarracudaXProvider.RaceRequest(Byte("group"), Byte("seq"), Bytes(input.GetProperty("body").GetProperty("tuple")))),
                "to_percent" => BarracudaXProvider.ToPercent(input.GetProperty("mv").GetInt32()),
                "wrap" => Encoded(BarracudaXProvider.Wrap(Byte("report_id"), Data("race"))),
                "pick" => Pick(input.GetProperty("infos")),
                _ => throw new InvalidDataException(record.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(actual));
        }
        private static object? Pick(JsonElement values)
        {
            var originals = values.EnumerateArray().ToArray();
            int? Length(JsonElement value, string name) => value.TryGetProperty(name, out var number) && number.ValueKind == JsonValueKind.Number ? number.GetInt32() : null;
            var candidates = originals.Select(value => new BarracudaXCandidate(VendorWaveOneAdapters.Info(value), Length(value, "input_report_byte_length"), Length(value, "output_report_byte_length"))).ToArray();
            var picked = BarracudaXProvider.Pick(candidates);
            return picked is null ? null : originals[Array.IndexOf(candidates, picked)];
        }
    }
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => [],
        JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(),
        _ => GoldenValues.DecodeBytes(value).Bytes
    };
    private static object? Encoded(byte[]? value, string type = "list") => value is null ? null : new { hex = string.Join(" ", value.Select(item => item.ToString("x2"))), length = value.Length, python_type = type };
    private static IReadOnlyList<HidReplayStep> RecordedSteps(GoldenObservation record)
    {
        var steps = GoldenHidTranscript.Normalize(record.Record.GetProperty("transport"), record.Provider == "barracuda"
            ? new("path", "frame", "n", "timeout", "report_id", "nonblocking")
            : new("path", "data", "size", "timeout_ms", "report_id", "nonblocking"));
        if (!record.Callable.EndsWith(".poll", StringComparison.Ordinal)) { Assert.Empty(record.Record.GetProperty("enumeration").EnumerateArray()); return steps; }
        var enumeration = record.Record.GetProperty("enumeration");
        // The exporter omits an empty enumeration; the named Python test
        // explicitly passes infos=[] and still invokes enumerate(1532).
        if (record.Test == "test_barracuda_x.PollTest.test_no_dongle_reports_nothing")
        {
            Assert.Empty(enumeration.EnumerateArray()); Assert.Empty(steps);
            return [new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = [] }];
        }
        Assert.Single(enumeration.EnumerateArray());
        return [new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = enumeration[0].EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray() }, ..steps];
    }
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement result)
    {
        var io = JsonSerializer.SerializeToElement(steps.Select(step => new
        {
            operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.VendorId, step.ProductId,
            devices = step.Devices.Select(info => new { info.Path, info.ProductId, info.Product, info.UsagePage, info.Usage, info.InterfaceNumber }),
            failure = step.Failure is null ? null : "OSError"
        }));
        return Canonical(io) + "|" + Canonical(result);
    }
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText()
    };

    internal static HidDeviceInfo ProInfo() => new(Encoding.ASCII.GetBytes(@"\\?\hid#vid_1532&pid_053a&mi_03&col01#x"), 0, 0x053a, null, 0, null, null, 0xff00, 1, -1);
    internal static HidDeviceInfo XInfo() => new(Encoding.ASCII.GetBytes("macronix"), 0, 0x0552, null, 0, null, "Razer Barracuda X 2.4", 0xff00, 0, 3);
    // Independent source fixtures: Synapse USBPcap issue #10 and Protocol.cs.
    internal static byte[] ProReply(byte command, byte value)
    {
        var reply = new byte[64]; reply[0] = 1; reply[1] = 0x80; reply[2] = 10; reply[3] = 0x50; reply[4] = 0x49; reply[5] = 8;
        reply[13] = command; reply[14] = 1; reply[15] = 1; reply[16] = value; return reply;
    }
    internal static byte[] XReply(byte group, byte sequence, byte status = 0, int? mv = null)
    {
        byte[] payload = mv is { } voltage ? [group, (byte)(0x80 | sequence), status, (byte)voltage, (byte)(voltage >> 8)] : [group, (byte)(0x80 | sequence), status];
        return [1, 0x80, (byte)(10 + payload.Length), 0x50, 0x49, 0, 0, 0, 0, 0, 0, (byte)payload.Length, 0, ..payload];
    }
    internal sealed class Clock : IClock
    {
        public double Now = 1000;
        public bool Tick;
        public Action<TimeSpan>? OnDelay;
        public List<double> Delays = [];
        public double UnixSeconds { get { if (Tick) Now += .1; return Now; } }
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            Delays.Add(delay.TotalSeconds); OnDelay?.Invoke(delay); cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.CompletedTask; // Source tests replace sleep with no-op.
        }
    }
    internal sealed class Fixture : IHidTransport
    {
        public readonly Clock Clock;
        public HidDeviceInfo[] Entries;
        public Dictionary<byte, byte>? Answers;
        public Queue<int> WriteResults = new();
        public Queue<byte[]> Replies = new();
        public List<byte[]> Sent = [];
        public List<HidReplayStep> Steps = [];
        public int Opens, Closes, Reads, Enumerations;
        public bool FailOpen, FailEnumeration, FailClose, AcknowledgeLocal;
        public Func<byte[], Exception?>? WriteFailure;
        public Func<int, Exception?>? ReadFailure;
        public Action<byte[]>? OnWrite;
        public Action<int>? OnRead { get; set; }
        private readonly bool isX;
        public Fixture(bool isX)
        {
            this.isX = isX; Clock = new() { Tick = isX }; Entries = [isX ? XInfo() : ProInfo()];
        }
        public void Script(int[] millivolts, int firstSequence = 1)
        {
            Replies = new(); Replies.Enqueue([1, 0x40, 1, 1]); Replies.Enqueue(XReply(0x0e, (byte)firstSequence));
            for (var index = 0; index < millivolts.Length; index++) Replies.Enqueue(XReply(6, (byte)(firstSequence + index + 1), mv: millivolts[index]));
            Replies.Enqueue(XReply(0x0e, (byte)(firstSequence + millivolts.Length + 1)));
        }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x1532, vendorId); Assert.Equal(0, productId); Enumerations++;
            Steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vendorId, Devices = Entries });
            if (FailEnumeration) throw new IOException("enumerate failed"); return Entries;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray(), Failure = FailOpen ? new IOException("open failed") : null });
            if (FailOpen) throw new IOException("open failed"); Opens++; return new Device(this);
        }
        private sealed class Device(Fixture owner) : IHidDevice
        {
            public int Write(ReadOnlySpan<byte> report)
            {
                var frame = report.ToArray(); owner.Sent.Add(frame);
                Assert.Equal(owner.isX ? frame.Length == 2 ? 2 : 10 : 64, frame.Length);
                var failure = owner.WriteFailure?.Invoke(frame);
                int? result = failure is null ? owner.WriteResults.Count > 0 ? owner.WriteResults.Dequeue() : frame.Length : null;
                owner.Steps.Add(new(HidReplayOperation.Write) { Request = frame, Result = result, Failure = failure });
                owner.OnWrite?.Invoke(frame);
                if (failure is not null) throw failure;
                if (!owner.isX && result >= 0 && frame[7] == 3 && owner.Answers is not null && owner.Answers.TryGetValue(frame[8], out var value)) owner.Replies.Enqueue(ProReply(frame[8], value));
                if (owner.isX && owner.AcknowledgeLocal && frame.Length == 10 && frame[^1] == 0 && frame[^2] == 0xe1) owner.Replies.Enqueue(XReply(0x0e, frame[6]));
                return result!.Value;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Assert.Equal(64, length); Assert.Contains(timeoutMilliseconds, owner.isX ? new[] { 200 } : [20, 150]);
                var index = owner.Reads++; owner.OnRead?.Invoke(index); var failure = owner.ReadFailure?.Invoke(index);
                var response = failure is null ? owner.Replies.Count > 0 ? owner.Replies.Dequeue() : [] : (byte[]?)null;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = response, Failure = failure });
                if (failure is not null) throw failure; return response!;
            }
            public void Dispose() { owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); if (owner.FailClose) throw new IOException("close failed"); }
            public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException("Barracuda uses output reports only");
            public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException("Not in the sourced protocol");
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Not in the sourced protocol");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Not in the sourced protocol");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Enumeration fallback must not add device queries");
        }
    }
}
