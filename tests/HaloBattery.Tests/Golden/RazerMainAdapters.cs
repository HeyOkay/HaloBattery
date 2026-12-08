using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Every stateful case below reconstructs its named Python fixture. The corpus
// is observed only at the final assertion, never to choose cached state/results.
public static class RazerMainAdapters
{
    private static readonly string[] Modules = ["razer", "blackshark", "blackshark2020", "blackshark_v3"];
    private static bool Grouped(GoldenObservation observation) => observation.Callable is "RazerProvider.poll" or "RazerProvider._poll_pa" || observation.Provider == "blackshark" && observation.Callable == "read_battery";
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(record => Modules.Contains(record.Provider) && Grouped(record)).ToArray();
        foreach (var group in records.GroupBy(record => (record.Provider, record.Callable, record.Test)))
        {
            var actual = group.Key.Callable switch
            {
                "RazerProvider.poll" => await PollScenario(group.Key.Test),
                "RazerProvider._poll_pa" => await PaScenario(group.Key.Test),
                "read_battery" => await PaReadScenario(group.Key.Test),
                _ => throw new InvalidDataException(group.Key.ToString())
            };
            var expected = group.Select(record => RecordedKey(record)).ToHashSet(StringComparer.Ordinal);
            Assert.True(expected.SetEquals(actual), group.Key + "\nMISSING\n" + string.Join("\n", expected.Except(actual)) + "\nEXTRA\n" + string.Join("\n", actual.Except(expected)));
        }
        return records;
    }
    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "razer-main-pure";
        public bool Supports(GoldenObservation observation) => Modules.Contains(observation.Provider) && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            Assert.Empty(context.Observation.Record.GetProperty("input").GetProperty("unsupported").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var record = context.Observation; var input = record.Inputs;
            object? value = (record.Provider, record.Callable) switch
            {
                ("razer", "maybe_wireless") => RazerProvider.MaybeWireless((ushort)input.GetProperty("pid").GetInt32(), input.GetProperty("name").GetString()!),
                ("razer", "build_request") => EncodeBytes(RazerProvider.BuildRequest(Byte(input, "transaction_id"), Byte(input, "cmd_class"), Byte(input, "cmd_id"), Byte(input, "size")), "bytes"),
                ("razer", "normalize_reply") => Normalize(Bytes(input.GetProperty("resp"))),
                ("razer", "parse_reply") => GenericParse(input),
                ("razer", "RazerProvider._poll_group.<locals>.rank") => Rank(input),
                ("blackshark", "frame_remote") => EncodeBytes(BlacksharkProtocol.FrameRemote(input.GetProperty("on").GetBoolean()), "bytes"),
                ("blackshark", "is_candidate") => BlacksharkProtocol.IsCandidate(Info(input.GetProperty("info"))),
                ("blackshark2020", "is_candidate") => Blackshark2020Protocol.IsCandidate(Info(input.GetProperty("info"))),
                ("blackshark2020", "parse_reply") => OldParse(input),
                ("blackshark_v3", "is_candidate") => BlacksharkV3Protocol.IsCandidate(Info(input.GetProperty("info"))),
                ("blackshark_v3", "checksum") => BlacksharkV3Protocol.Checksum(Bytes(input.GetProperty("frame"))),
                ("blackshark_v3", "make_frame") => EncodeBytes(BlacksharkV3Protocol.MakeFrame(Byte(input, "cmd_class"), Byte(input, "direction")), "bytes"),
                ("blackshark_v3", "parse_frame") => V3Parse(input),
                _ => throw new InvalidDataException(record.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(value));
        }
        private static object? Normalize(byte[] bytes) => RazerProvider.NormalizeReply(bytes) is { } result ? EncodeBytes(result, "list") : null;
        private static object GenericParse(JsonElement input) { var (status, value) = RazerProvider.ParseReply(Bytes(input.GetProperty("data")), Byte(input, "cmd_class"), Byte(input, "cmd_id")); return Tuple(status, value); }
        private static object Rank(JsonElement input) { var info = Info(input.GetProperty("d")); var (preferred, page, iface) = RazerProvider.Rank(info.ProductId, info); return Tuple(preferred, page, iface); }
        private static object? OldParse(JsonElement input) => Blackshark2020Protocol.ParseReply(Bytes(input.GetProperty("data"))) is { } parsed ? Tuple(parsed.State, parsed.Millivolts, parsed.RawLevel) : null;
        private static object? V3Parse(JsonElement input) => BlacksharkV3Protocol.ParseFrame(Bytes(input.GetProperty("data"))) is { } parsed ? Tuple(parsed.Class, parsed.Value) : null;
    }
    private static byte Byte(JsonElement value, string name) => (byte)value.GetProperty(name).GetInt32();
    internal static byte[] Bytes(JsonElement value) => value.ValueKind == JsonValueKind.Null ? [] : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(item => (byte)item.GetInt32()).ToArray() : GoldenValues.DecodeBytes(value).Bytes;
    private static object EncodeBytes(byte[] bytes, string type) => new { hex = string.Join(" ", bytes.Select(value => value.ToString("x2"))), length = bytes.Length, python_type = type };
    private static object Tuple(params object?[] values) => new { tuple = values };
    internal static HidDeviceInfo Info(JsonElement value)
    {
        int Integer(string key) => value.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.Number ? item.GetInt32() : 0;
        string? Text(string key) => value.TryGetProperty(key, out var item) && item.ValueKind == JsonValueKind.String ? item.GetString() : null;
        return new(value.TryGetProperty("path", out var path) ? Bytes(path) : [], (ushort)Integer("vendor_id"), (ushort)Integer("product_id"), Text("serial_number"), (ushort)Integer("release_number"), Text("manufacturer_string"), Text("product_string"), (ushort)Integer("usage_page"), (ushort)Integer("usage"), value.TryGetProperty("interface_number", out var iface) && iface.ValueKind == JsonValueKind.Null ? -1 : Integer("interface_number"));
    }
    private static string Canonical(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", element.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", element.EnumerateArray().Select(Canonical)) + "]",
        _ => element.GetRawText()
    };
    private static string Key(IEnumerable<HidReplayStep> steps, object? result)
    {
        var io = JsonSerializer.SerializeToElement(steps.Select(step => new
        {
            operation = step.Operation.ToString(), step.DeviceId, step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.VendorId, step.ProductId,
            devices = step.Devices.Select(info => new { info.Path, info.VendorId, info.ProductId, info.SerialNumber, info.Product, info.UsagePage, info.Usage, info.InterfaceNumber }),
            failure = step.Failure is null ? null : "OSError"
        }));
        return Canonical(io) + "|" + Canonical(JsonSerializer.SerializeToElement(result));
    }
    private static string RecordedKey(GoldenObservation record)
    {
        var steps = new List<HidReplayStep>();
        foreach (var enumeration in record.Record.GetProperty("enumeration").EnumerateArray())
            steps.Add(new(HidReplayOperation.Enumerate) { VendorId = 0x1532, Devices = enumeration.EnumerateArray().Select(Info).ToArray() });
        // All grouped transcripts use these exact fixture argument names. V3's
        // `n` and generic's `size` need separate explicit bindings.
        var bindings = record.Test.Contains("pr349", StringComparison.Ordinal) ? new GoldenHidBindings("path", "data", "n", "timeout", "report_id", "nonblocking")
            : new GoldenHidBindings("path", "data", "size", "timeout", "report_id", "nonblocking");
        foreach (var eventRecord in record.Record.GetProperty("transport").EnumerateArray())
        {
            if (eventRecord.GetProperty("operation").GetString() == "read" && eventRecord.GetProperty("arguments").GetProperty("values").TryGetProperty("path", out var path))
            {
                var args = eventRecord.GetProperty("arguments").GetProperty("values");
                steps.Add(HelperStep(Bytes(path), args.GetProperty("diag"), eventRecord.GetProperty("result")));
            }
            else steps.AddRange(GoldenHidTranscript.Normalize(JsonSerializer.SerializeToElement(new[] { eventRecord }), bindings));
        }
        return Key(steps, record.Expected.GetProperty("return"));
    }
    private static HidReplayStep HelperStep(byte[] path, object diagnostics, object result) => new(HidReplayOperation.Read)
    {
        DeviceId = "helper:" + Canonical(JsonSerializer.SerializeToElement(diagnostics)), Request = path,
        Response = Encoding.UTF8.GetBytes(Canonical(JsonSerializer.SerializeToElement(result)))
    };
    internal sealed class Clock : IClock
    {
        public double Now = 1000;
        public Action<TimeSpan>? OnDelay;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default)
        {
            OnDelay?.Invoke(delay); cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask;
        }
    }
    internal static HidDeviceInfo Entry(ushort pid, string path = "if0", string? product = null, int iface = 0, ushort page = 1, ushort usage = 2, string serial = "000000000000", ushort vendor = 0) =>
        new(Encoding.UTF8.GetBytes(path), vendor, pid, serial, 0, null, product ?? RazerProvider.Known.GetValueOrDefault(pid).Name, page, usage, iface);
    internal sealed class Mouse(byte tid = 0x1f, byte raw = 0xb5, byte charging = 0)
    {
        public byte Tid = tid, Raw = raw, Charging = charging;
        public bool Asleep, Foreign;
        public int AnswerOn = 1, Reads, Opens, Closes;
        public byte? TimeoutTid;
        public byte[]? Pending, Request;
        public List<byte[]> Requests = [];
        public void Send(byte[] request)
        {
            Request = request; Requests.Add(request);
            int count = Requests.Count(frame => frame[6] == request[6] && frame[7] == request[7]);
            Pending = !Foreign || AnswerOn != 0 && count >= AnswerOn ? request : null;
        }
        public byte[] Reply()
        {
            Reads++;
            if (Asleep || Request![1] == TimeoutTid) { var asleep = new byte[91]; asleep[1] = 4; return asleep; }
            var frame = new byte[91];
            if (Foreign && Pending is null) { frame[1] = 2; frame[2] = (byte)(Reads * 7 % 0x20); frame[6] = 8; frame[7] = 0x0f; frame[8] = 3; return frame; }
            var request = Pending!; Pending = null;
            Array.Copy(request, 1, frame, 2, 7);
            frame[1] = (byte)(request[1] == Tid ? 2 : 5);
            if (frame[1] == 2) frame[10] = request[7] == 0x80 ? Raw : Charging;
            return frame;
        }
    }
    internal sealed class Fixture : IHidTransport
    {
        public Clock Clock = new();
        public HidDeviceInfo[] Entries = [];
        public Dictionary<string, Mouse> Mice = [];
        public List<HidReplayStep> Steps = [];
        public List<byte[]> Writes = [];
        public Queue<byte[]> Inbox = new();
        public Queue<byte[]> Features = new();
        public byte[] LastFeature = [];
        public byte[]? V3Battery = Captured("02 02 60 00 00 00 05 00 00 80 21 01 01 61", 0xa5);
        public bool V3, Pa, FailRead, FailOpen, FailEnumeration;
        public byte? PaBattery = 77, PaCharge = 1;
        public int Opens, Closes, FeatureResult = 64;
        public Func<byte[], int>? WriteResult;
        public Func<byte[], Exception?>? WriteFailure;
        public Func<byte, Exception?>? FeatureFailure;
        public Action? OnRead;
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x1532, vendorId); Assert.Equal(0, productId);
            if (Entries.Length > 0) Steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vendorId, Devices = Entries });
            if (FailEnumeration) throw new IOException("enumeration failed"); return Entries;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            var key = Encoding.UTF8.GetString(path);
            bool failed = FailOpen || !V3 && !Pa && Features.Count == 0 && LastFeature.Length == 0 && !Mice.ContainsKey(key);
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path, Failure = failed ? new IOException("cannot open") : null });
            if (failed) throw new IOException("cannot open");
            Opens++; if (Mice.TryGetValue(key, out var mouse)) mouse.Opens++;
            return new Device(this, mouse);
        }
        private sealed class Device(Fixture owner, Mouse? mouse) : IHidDevice
        {
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                var bytes = report.ToArray();
                if (mouse is not null) { Assert.Equal(91, bytes.Length); Assert.Equal(0, bytes[0]); mouse.Send(bytes[1..]); }
                int result = mouse is null ? owner.FeatureResult : bytes.Length;
                owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = bytes, Result = result }); return result;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                if (owner.FeatureFailure?.Invoke(reportId) is { } failure)
                {
                    owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Failure = failure }); throw failure;
                }
                byte[] result;
                if (mouse is not null) { Assert.Equal(0, reportId); Assert.Equal(91, length); result = mouse.Reply(); }
                else { Assert.Equal(0xff, reportId); Assert.Equal(64, length); result = owner.Features.Count == 0 ? owner.LastFeature : owner.Features.Dequeue(); owner.LastFeature = result; }
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = result }); return result;
            }
            public int Write(ReadOnlySpan<byte> report)
            {
                var frame = report.ToArray(); Assert.Equal(64, frame.Length);
                if (owner.WriteFailure?.Invoke(frame) is { } failure)
                {
                    owner.Writes.Add(frame); owner.Steps.Add(new(HidReplayOperation.Write) { Request = frame, Failure = failure }); throw failure;
                }
                int result = owner.WriteResult?.Invoke(frame) ?? 64;
                owner.Writes.Add(frame); owner.Steps.Add(new(HidReplayOperation.Write) { Request = frame, Result = result });
                if (owner.V3)
                {
                    if (frame[9] == 0x80 && frame[10] == 0x21 && owner.V3Battery is { } battery) owner.Inbox.Enqueue(battery);
                    if (frame[9] == 0x80 && frame[10] == 0x2a) owner.Inbox.Enqueue(Captured("02 02 60 00 00 00 05 00 00 80 2a 01 01 00", 0xcf));
                }
                else if (owner.Pa && frame[7] == 8)
                {
                    if ((frame[10] == 0x21 ? owner.PaBattery : owner.PaCharge) is { } value)
                    {
                        var reply = new byte[64]; reply[0] = 2; reply[12] = frame[10]; reply[13] = 1; reply[14] = 1; reply[15] = value; owner.Inbox.Enqueue(reply);
                    }
                }
                return result;
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Assert.Equal(64, length); Assert.True(timeoutMilliseconds > 0); owner.Clock.Now += timeoutMilliseconds / 1000.0; owner.OnRead?.Invoke();
                byte[]? result = owner.FailRead ? null : owner.Inbox.Count > 0 ? owner.Inbox.Dequeue() : [];
                var error = owner.FailRead ? new IOException("device disconnected") : null;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = result, Failure = error });
                if (error is not null) throw error; return result!;
            }
            public void Dispose() { owner.Closes++; if (mouse is not null) mouse.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); }
            public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException("Not in the source protocol");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("Not in the source protocol");
            public HidReportLengths? GetReportLengths() => throw new InvalidOperationException("Not in the source protocol");
        }
    }
    internal static byte[] Captured(string hex, byte crc) { var frame = new byte[64]; Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)).CopyTo(frame, 0); frame[62] = crc; return frame; }
    internal static byte[] OldFrame(string hex) { var frame = new byte[64]; Convert.FromHexString(hex.Replace(" ", "", StringComparison.Ordinal)).CopyTo(frame, 0); return frame; }
    internal static byte[] V3Frame(byte command, byte kind, byte value)
    {
        var frame = new byte[64]; frame[0] = 2; frame[1] = 2; frame[2] = 0x60; frame[6] = 5; frame[9] = 0x80; frame[10] = command; frame[11] = kind; frame[12] = 1; frame[13] = value;
        byte checksum = 0; foreach (var item in frame.AsSpan(0, 62)) checksum ^= item; frame[62] = checksum; return frame;
    }
    internal static HidDeviceInfo[] V3Entries(ushort pid = 0x057a) => new[] { (12, 1), (0xff13, 1), (11, 5), (0xff14, 1) }.Select((shape, index) => Entry(pid, index == 3 ? @"\\?\hid#vid_1532&pid_057a&mi_05&col04#x" : "other" + index, "BlackShark V3 HID", 5, (ushort)shape.Item1, (ushort)shape.Item2, "", 0x1532)).ToArray();
    private static HidDeviceInfo[] ForeignEntries()
    {
        (int Iface, ushort Page, ushort Usage)[] shapes = [(-1, 12, 1), (-1, 1, 0x80), (0, 1, 2), (1, 1, 0), (1, 1, 0), (1, 1, 2), (1, 1, 0), (1, 12, 1), (1, 1, 0x80), (1, 1, 0), (1, 1, 6), (2, 1, 6)];
        return shapes.Select((shape, index) => Entry(0x00b9, "c" + index, "Razer Basilisk V3 X HyperSpeed", shape.Iface, shape.Page, shape.Usage)).ToArray();
    }
    private static async Task<HashSet<string>> PollScenario(string identity)
    {
        string test = identity.Split('.').Last();
        var actual = new HashSet<string>(StringComparer.Ordinal);
        var fixture = new Fixture();
        using var provider = new ScenarioProvider(fixture);
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            fixture.Steps.Clear(); var statuses = await provider.PollAsync();
            actual.Add(Key(fixture.Steps, statuses.Select(VendorWaveOneAdapters.Status).ToArray())); return statuses;
        }
        if (identity.StartsWith("test_razer_foreign.", StringComparison.Ordinal))
        {
            fixture.Entries = ForeignEntries();
            fixture.Mice = fixture.Entries.ToDictionary(info => Encoding.UTF8.GetString(info.Path), _ => new Mouse() { Foreign = true, AnswerOn = test == "test_an_answer_to_a_repeated_request_is_read" ? 2 : test == "test_a_normal_mouse_is_asked_once" || test == "test_last_level_stays_greyed_while_another_app_holds_the_mouse" ? 1 : 0 });
            if (test == "test_an_answer_to_a_repeated_request_is_read") foreach (var mouse in fixture.Mice.Values) { mouse.Raw = 0x80; mouse.Charging = 1; }
            switch (test)
            {
                case "test_a_second_busy_poll_costs_one_request_round_not_two":
                    // First failure logs through Python logging's real clock;
                    // export_golden_vectors.Recorder.profile invalidates that
                    // first context. The same failure on poll 2 does not log.
                    Assert.Empty(await provider.PollAsync()); double start = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.True(fixture.Clock.Now - start < 1.5);
                    Assert.Equal(6, fixture.Mice.Values.Sum(mouse => mouse.Requests.Count));
                    break;
                case "test_last_level_stays_greyed_while_another_app_holds_the_mouse":
                    Assert.Equal(71, (await Poll()).Single().Level);
                    foreach (var mouse in fixture.Mice.Values) mouse.AnswerOn = 0;
                    // First failure's log.info reaches a real clock and the
                    // exporter rejects poll 2. Polls 1/3 are the recorded ones.
                    var stale = (await provider.PollAsync()).Single(); Assert.Equal(71, stale.Level); Assert.False(stale.Online);
                    fixture.Clock.Now += 300; Assert.Empty(await Poll());
                    break;
                case "test_a_normal_mouse_is_asked_once":
                    Assert.Equal(71, (await Poll()).Single().Level); Assert.Equal(2, fixture.Mice.Values.Sum(mouse => mouse.Requests.Count)); break;
                case "test_an_answer_to_a_repeated_request_is_read":
                    var read = (await Poll()).Single(); Assert.Equal(50, read.Level); Assert.True(read.Charging); Assert.True(read.Online); break;
                default: throw new InvalidDataException(identity);
            }
        }
        else switch (test)
        {
            case "test_wired_viper_gets_no_request":
                fixture.Entries = [Entry(0x0078, product: "Razer Viper")]; Assert.Empty(await Poll()); Assert.Equal(0, fixture.Opens); break;
            case "test_nothing_is_sent_whatever_the_product_string_says":
                foreach (string product in new[] { "Hid Interface", "Razer Barracuda X", "" })
                { fixture.Entries = [Entry(0x0536, "p", product, 3, 0xff00, 1, "", 0x1532)]; Assert.Empty(await Poll()); }
                Assert.Equal(0, fixture.Opens); break;
            case "test_an_answer_shaped_generic_fake_cannot_authorize_unsourced_writes":
            case "test_unconfirmed_pa_is_held_when_the_mouse_request_fails":
                fixture.Entries = [Entry(0x0550, "p", "Razer Barracuda X 2.4", 3, 0xff00, 1, "", 0x1532)];
                provider.Generic = test.StartsWith("test_an_answer", StringComparison.Ordinal) ? new(2, 55, false) : null; provider.Pa = new(2, 80, true);
                Assert.Empty(await Poll()); Assert.Equal(0, provider.GenericCalls); Assert.Equal(0, provider.PaCalls); break;
            case "test_0550_never_opens_hid_or_replays_cache_even_on_reported_collection":
                fixture.Entries = [Entry(0x0550, "vendor", "Razer Barracuda X 2.4", 3, 0xff00, 1, "serial", 0x1532)];
                provider.SeedHeld(); Assert.Empty(await Poll()); Assert.False(provider.HasHeldCache); Assert.Equal(0, fixture.Opens); break;
            case "test_0552_stays_with_macronix_provider_without_generic_or_pa_queries":
                fixture.Entries = [Entry(0x0552, "vendor", "Razer Barracuda X 2.4", 3, 0xff00, 1, "serial", 0x1532)];
                Assert.Empty(await Poll()); Assert.Equal(0, provider.GenericCalls); Assert.Equal(0, provider.PaCalls); break;
            case "test_2020_routes_only_to_vendor_collection_and_skips_cable":
                fixture.Entries = [Entry(0x0528, "consumer", "", 3, 12, 1, "") with { Product = null }, Entry(0x0528, "receiver", "", 3, 0xff00, 1, "") with { Product = null }, Entry(0x052e, "cable", "", 0, 0xff00, 1, "") with { Product = null }];
                provider.OldResults.Enqueue(new(2, null, true)); var status = (await Poll()).Single();
                Assert.True(status.Charging); Assert.Equal("battery level unknown, charging", status.Approx); break;
            case "test_offline_headset_disappears_and_reconnects":
                fixture.Entries = [Entry(0x0528, "receiver", "", 3, 0xff00, 1, "") with { Product = null }];
                provider.OldResults.Enqueue(new(2, null, true)); provider.OldResults.Enqueue(new(4, null, null)); provider.OldResults.Enqueue(new(2, null, false));
                Assert.True((await Poll()).Single().Charging);
                // index.json rejected_calls explicitly lists this test's
                // RazerProvider.poll: "real clock or sleep dependency (not
                // replayable)". Poll 2's first-failure and poll 3's recovery
                // log.info call logging's real clock (Recorder.profile L156-162),
                // so only ordinal 1 was captured. Execute/assert all three source
                // calls, but compare the independently known recorded boundary.
                Assert.Empty(await provider.PollAsync()); Assert.False((await provider.PollAsync()).Single().Charging); break;
            case "test_a_switched_off_headset_costs_one_ask_per_refresh":
                fixture.V3 = true; fixture.V3Battery = null; fixture.Entries = V3Entries();
                await provider.PollAsync(); // Initial ask itself is outside recorded poll observations.
                for (int i = 1; i < 10; i++) { fixture.Clock.Now += 2; Assert.Empty(await Poll()); }
                Assert.Equal(3, fixture.Writes.Count(frame => frame[10] == 0x21)); break;
            case "test_an_unplugged_dongle_closes_the_collection":
                fixture.V3 = true; fixture.Entries = V3Entries(); Assert.Equal(97, (await provider.PollAsync()).Single().Level);
                fixture.Entries = []; Assert.Empty(await Poll()); Assert.Equal(1, fixture.Closes); break;
            case "test_the_057c_cable_and_057d_receiver_are_not_polled_by_the_razer_reader":
                fixture.Entries = [Entry(0x057c, "cable-ff90", "BlackShark V3 X USB", 0, 0xff90, 1, ""), Entry(0x057c, "cable-ff82", "BlackShark V3 X USB", 0, 0xff82, 1, ""), Entry(0x057d, "ff90", "BlackShark V3 X", 0, 0xff90, 1, ""), Entry(0x057d, "ff82", "BlackShark V3 X", 0, 0xff82, 1, ""), Entry(0x057d, "rx-000c", "BlackShark V3 X", 0, 12, 1, ""), Entry(0x057d, "rx-000b", "BlackShark V3 X", 0, 11, 1, ""), Entry(0x057c, "cable-000c", "BlackShark V3 X USB", 0, 12, 1, ""), Entry(0x057c, "cable-000b", "BlackShark V3 X USB", 0, 11, 1, "")];
                Assert.Empty(await Poll()); Assert.Equal(0, fixture.Opens); break;
            default: throw new InvalidDataException(identity);
        }
        return actual;
    }
    private sealed class ScenarioProvider(Fixture fixture) : RazerProvider(fixture, fixture.Clock)
    {
        public Reading? Generic, Pa;
        public int GenericCalls, PaCalls;
        public Queue<Reading?> OldResults = new();
        protected override Task<Reading?> PollGroupAsync(ushort pid, string serial, IReadOnlyList<HidDeviceInfo> ifaces, byte? preferred, CancellationToken token)
        { GenericCalls++; return pid == 0x0550 ? Task.FromResult(Generic) : base.PollGroupAsync(pid, serial, ifaces, preferred, token); }
        public override Task<Reading?> PollPaAsync(ushort? pid, string serial, IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token = default)
        { PaCalls++; return pid == 0x0550 ? Task.FromResult(Pa) : base.PollPaAsync(pid, serial, ifaces, token); }
        protected override Task<Reading?> Poll2020Async(IReadOnlyList<HidDeviceInfo> ifaces, CancellationToken token)
        {
            Assert.Single(ifaces, Blackshark2020Protocol.IsCandidate);
            Assert.Equal("receiver", Encoding.UTF8.GetString(ifaces.Single(Blackshark2020Protocol.IsCandidate).Path));
            return Task.FromResult(OldResults.Dequeue());
        }
        public void SeedHeld() { paCache[new(0x0550, "serial")] = new(Encoding.UTF8.GetBytes("old-pa"), 0); last["razer:0550:serial"] = (60, true, 1); }
        public bool HasHeldCache => paCache.ContainsKey(new(0x0550, "serial"));
    }
    private sealed class StubPa(Fixture fixture) : BlacksharkProtocol(fixture, fixture.Clock)
    {
        public Dictionary<string, (string State, int? Level, bool? Charging)> Answers = [];
        public List<string> Calls = [];
        public bool Record;
        public override Task<(string State, int? Level, bool? Charging)> ReadBatteryAsync(byte[] path, List<string> diagnostics, CancellationToken token = default)
        {
            string key = Encoding.UTF8.GetString(path); Calls.Add(key); var answer = Answers[key];
            if (Record) fixture.Steps.Add(HelperStep(path, diagnostics.ToArray(), Tuple(answer.State, answer.Level, answer.Charging)));
            return Task.FromResult(answer);
        }
    }
    private static async Task<HashSet<string>> PaScenario(string identity)
    {
        var fixture = new Fixture(); var pa = new StubPa(fixture) { Record = identity.StartsWith("test_blackshark_pa.", StringComparison.Ordinal) }; using var provider = new RazerProvider(fixture, fixture.Clock, pa);
        var actual = new HashSet<string>(StringComparer.Ordinal); string test = identity.Split('.').Last();
        HidDeviceInfo Collection(ushort pid, string path = "vendor", ushort page = 0xff00, ushort usage = 1, int iface = 3, ushort vendor = 0x1532) => Entry(pid, path, "Razer Barracuda X 2.4", iface, page, usage, "serial", vendor);
        async Task<RazerProvider.Reading?> Poll(ushort? pid, string serial, params HidDeviceInfo[] infos)
        {
            fixture.Steps.Clear(); var result = await provider.PollPaAsync(pid, serial, infos);
            actual.Add(Key(fixture.Steps, Reading(result))); return result;
        }
        switch (test)
        {
            case "test_direct_unknown_or_missing_pid_never_opens_pa":
                foreach (ushort? pid in new ushort?[] { null, 0x0fff, null }) Assert.Null(await Poll(pid, "serial", Collection(0x0555))); break;
            case "test_0550_rejects_collections_outside_reported_contract":
                foreach (var info in new[] { Collection(0x0550, page: 12), Collection(0x0550, page: 0xff14), Collection(0x0550, usage: 2), Collection(0x0550, iface: 2), Collection(0x0550, iface: -1), Collection(0x0550, vendor: 0x9999), Collection(0x0555) }) Assert.Null(await Poll(0x0550, "serial", info)); break;
            case "test_no_matching_vendor_collection_never_falls_back_to_standard_collections":
                foreach (ushort pid in new ushort[] { 0x0550, 0x0555, 0x0556, 0x0557, 0x0583 }) Assert.Null(await Poll(pid, "serial", Collection(pid, page: 12), Collection(pid, "keyboard", 1, 6))); break;
            case "test_existing_pa_models_keep_their_vendor_page_candidates":
                pa.Answers["vendor"] = ("ok", 60, false);
                foreach (ushort pid in new ushort[] { 0x0555, 0x0556, 0x0557, 0x0583 }) foreach (ushort page in new ushort[] { 0xff00, 0xff14 }) Assert.Equal(60, (await Poll(pid, "serial", Collection(pid, page: page)))!.Value.Level);
                Assert.Equal(8, pa.Calls.Count); break;
            case "test_a_nowake_collection_is_never_cached":
                pa.Answers["wrong"] = ("nowake", null, false); Assert.Equal(4, (await Poll(0x0555, "k", Entry(0x0555, "wrong", "", 3, 0xff00, 1, "", 0x1532)))!.Value.Status); break;
            case "test_a_working_collection_is_still_reached_after_a_nowake_first":
            case "test_the_collection_that_speaks_is_remembered_and_the_walk_stops":
                var infos = new[] { Entry(0x0555, "wrong", "", 3, 0xff00, 1, "", 0x1532), Entry(0x0555, "right", "", 3, 0xff14, 1, "", 0x1532) };
                pa.Answers["wrong"] = ("nowake", null, false); pa.Answers["right"] = ("offline", null, false);
                Assert.Equal(4, (await Poll(0x0555, "k", infos))!.Value.Status); Assert.Equal(new[] { "wrong", "right" }, pa.Calls); pa.Calls.Clear();
                if (test == "test_a_working_collection_is_still_reached_after_a_nowake_first") pa.Answers["right"] = ("ok", 78, false);
                var result = await Poll(0x0555, "k", infos);
                Assert.Equal(new[] { "right" }, pa.Calls); Assert.Equal(test == "test_a_working_collection_is_still_reached_after_a_nowake_first" ? 2 : 4, result!.Value.Status); break;
            default: throw new InvalidDataException(identity);
        }
        return actual;
    }
    private static object? Reading(RazerProvider.Reading? reading) => reading is { } value ? Tuple(value.Status, value.Level, value.Charging) : null;
    private sealed class StubSessionProtocol(Fixture fixture) : BlacksharkProtocol(fixture, fixture.Clock)
    {
        protected override int WakeAttempts => 1; // Original ReadBatteryTest.setUp.
        public bool Accepts = true;
        public byte[]? Answer;
        public byte[]? Charge;
        public bool SplitCharge;
        public List<byte> Queries = [];
        protected override Session Open(byte[] path, List<string> diagnostics)
        {
            if (Encoding.UTF8.GetString(path) == "unopenable") throw new IOException("cannot open");
            return new Stub(this, fixture);
        }
        private sealed class Stub(StubSessionProtocol owner, Fixture fixture) : Session(new NoDevice(), fixture.Clock, [])
        {
            public override bool Write(byte[] frame) => owner.Accepts;
            public override Task<byte[]?> QueryAsync(byte command, CancellationToken token = default)
            { owner.Queries.Add(command); return Task.FromResult(owner.SplitCharge && command != 0x21 ? owner.Charge : owner.Answer); }
            public override void Dispose() => fixture.Steps.Add(new(HidReplayOperation.Close));
        }
    }
    private sealed class NoDevice : IHidDevice
    {
        public void Dispose() => throw new InvalidOperationException("Stub native close must be explicitly recorded");
        public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public int SendFeatureReport(ReadOnlySpan<byte> report) => throw new InvalidOperationException();
        public byte[] GetFeatureReport(byte reportId, int length) => throw new InvalidOperationException();
        public byte[] Read(int length, int timeoutMilliseconds) => throw new InvalidOperationException();
        public void SetNonBlocking(bool nonBlocking) => throw new InvalidOperationException();
        public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException();
        public HidReportLengths? GetReportLengths() => throw new InvalidOperationException();
    }
    private static async Task<HashSet<string>> PaReadScenario(string identity)
    {
        var fixture = new Fixture(); var protocol = new StubSessionProtocol(fixture); var actual = new HashSet<string>(StringComparer.Ordinal);
        async Task<(string State, int? Level, bool? Charging)> Read(string path)
        {
            fixture.Steps.Clear(); var result = await protocol.ReadBatteryAsync(Encoding.UTF8.GetBytes(path), []);
            actual.Add(Key(fixture.Steps, Tuple(result.State, result.Level, result.Charging))); return result;
        }
        switch (identity.Split('.').Last())
        {
            case "test_a_path_that_cannot_be_opened_is_fail": Assert.Equal("fail", (await Read("unopenable")).State); break;
            case "test_a_collection_that_never_accepts_a_command_is_nowake": protocol.Accepts = false; Assert.Equal("nowake", (await Read("wrong")).State); break;
            case "test_a_collection_that_accepts_and_stays_silent_is_offline": Assert.Equal("offline", (await Read("right")).State); break;
            case "test_a_reading_is_ok": protocol.Answer = [77]; var read = await Read("right"); Assert.Equal(77, read.Level); Assert.True(read.Charging); break;
            case "test_invalid_percentage_does_not_poison_razer_level_cache":
                foreach (byte value in new byte[] { 77, 255, 78 }) { protocol.Answer = [value]; var state = await Read("right"); Assert.Equal(value == 255 ? "offline" : "ok", state.State); }
                break;
            case "test_literal_percentage_boundaries_with_both_charging_states":
                protocol.SplitCharge = true;
                foreach (byte value in new byte[] { 0, 100, 101, 255 }) foreach (byte charge in new byte[] { 0, 1 })
                {
                    protocol.Answer = [value]; protocol.Charge = [charge]; protocol.Queries.Clear();
                    var status = await Read("right"); Assert.Equal(value <= 100 ? "ok" : "offline", status.State);
                    Assert.Equal(value <= 100 ? 2 : 1, protocol.Queries.Count);
                    if (value <= 100) { Assert.Equal(value, status.Level); Assert.Equal(charge != 0, status.Charging); }
                }
                break;
            default: throw new InvalidDataException(identity);
        }
        return actual;
    }
}
