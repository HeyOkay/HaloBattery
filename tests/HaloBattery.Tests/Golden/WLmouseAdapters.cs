using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

// Reconstruct complete named test_wlmouse.py scenarios before comparing the
// exporter's deduplicated observations. Expected is never a fixture recipe.
public static class WLmouseAdapters
{
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];
    private static bool Grouped(GoldenObservation observation) => observation.Provider == "wlmouse" && observation.Callable == "WLmouseProvider.poll";

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, record => record.Test, async group =>
            {
                var actual = new HashSet<string>(StringComparer.Ordinal);
                await RunSourceScenarioAsync(group.Key.Split('.').Last(), (steps, statuses) => actual.Add(Key(steps, JsonSerializer.SerializeToElement(statuses.Select(VendorWaveOneAdapters.Status).ToArray()))));
                return actual;
            },
            record => Key(RecordedSteps(record), record.Expected.GetProperty("return")), distinctRecords: false);
        return records;
    }

    internal static async Task RunSourceScenarioAsync(string test, Action<IReadOnlyList<HidReplayStep>, IReadOnlyList<DeviceStatus>>? observe = null)
    {
        var fixture = new Fixture();
        var provider = new WLmouseProvider(fixture, fixture.Clock);
        async Task<IReadOnlyList<DeviceStatus>> Poll()
        {
            fixture.Steps.Clear();
            var result = await provider.PollAsync();
            Assert.Equal(fixture.Opens, fixture.Closes);
            observe?.Invoke(fixture.Steps.ToArray(), result);
            return result;
        }
        void Set(HidDeviceInfo info, Puck puck) { fixture.Entries = [info]; fixture.Pucks[Encoding.ASCII.GetString(info.Path)] = puck; }
        var receiver = Entry(0xa880, 0);
        var silent = new Puck();
        switch (test)
        {
            case "test_each_listed_pid_receives_only_the_documented_query":
                // #638 added the Beast X V2 receiver and the Beast G receiver and cable.
                foreach (ushort pid in new ushort[] { 0xa887, 0xa868, 0xa880, 0xa881, 0xa856, 0xa860, 0xa861 })
                {
                    var puck = new Puck { Feature = Feature(85) }; Set(Entry(pid, 2), puck);
                    Reading(await Poll(), 85, false, true);
                    Assert.Equal(Query(), Assert.Single(puck.Sent));
                }
                break;
            case "test_the_sword_x_receiver_is_a_sourced_target":
                // #603: literal 1.17 diagnostic bytes of the a878 receiver (iface 2, ffff:0000).
                var sword = new Puck { Feature = Convert.FromHexString("00a10002020083002b000000") };
                Set(Entry(0xa878, 2, product: "WLMOUSE SWORD X 8K RECEIVER"), sword);
                var swordReading = Assert.Single(await Poll()); Reading([swordReading], 43, false, true); Assert.Equal("WLmouse Sword X 8K", swordReading.Name); Assert.Single(sword.Sent); break;
            case "test_beast_g_receiver_and_cable_share_one_icon":
                // #638: a860 receiver and a861 cable (BatteryHub wlmouse.cpp); one icon, the cable wins.
                var beastReceiver = Entry(0xa860, 2, product: "WLMOUSE BEAST G 8K RECEIVER"); var beastCable = Entry(0xa861, 2, product: "WLMOUSE BEAST G");
                var beastRadio = new Puck { Feature = Feature(71) }; var beastUsb = new Puck { Feature = Feature(73, 1) };
                Set(beastReceiver, beastRadio); fixture.Pucks[Encoding.ASCII.GetString(beastCable.Path)] = beastUsb;
                var beastWireless = Assert.Single(await Poll()); Reading([beastWireless], 71, false, true); Assert.Equal("WLmouse Beast G", beastWireless.Name);
                fixture.Entries = [beastReceiver, beastCable]; var beastCharging = Assert.Single(await Poll()); Reading([beastCharging], 73, true, true); Assert.Equal("WLmouse Beast G", beastCharging.Name);
                Assert.Single(beastRadio.Sent); break;
            case "test_an_unknown_pid_with_a_convincing_name_receives_no_feature_request":
                var unknown = new Puck { Feature = Feature(85) }; Set(Entry(0xa882, 2, product: "WLMOUSE BEAST MAX 8K RECEIVER"), unknown);
                Assert.Empty(await Poll()); Assert.Empty(unknown.Sent); Assert.Equal(0, unknown.FeatureReads); break;
            case "test_a_known_pid_on_another_collection_receives_no_feature_request":
                foreach (ushort pid in new ushort[] { 0xa880, 0xa881 })
                foreach (var (page, usage) in new (ushort, ushort)[] { (0xffff, 1), (0xffa0, 1), (0xff00, 0), (0xffff, ushort.MaxValue), (1, 2), (1, 6) })
                {
                    var puck = new Puck { Feature = Feature(85) }; Set(Entry(pid, 1, page, usage), puck);
                    Assert.Empty(await Poll()); Assert.Empty(puck.Sent); Assert.Equal(0, puck.FeatureReads);
                }
                break;
            case "test_cable_feature_reply_shows_charging_without_a_heartbeat":
                var cable = new Puck { Feature = Feature(95, 1) }; Set(Entry(0xa881, 2, product: "WLMOUSE BEAST MAX"), cable);
                Reading(await Poll(), 95, true, true); Assert.Single(cable.Sent); break;
            case "test_charging_cable_wins_and_unplug_returns_to_the_receiver_with_one_icon":
                var rx = Entry(0xa880, 2, product: "WLMOUSE BEAST MAX 8K RECEIVER");
                var usb = Entry(0xa881, 2, product: "WLMOUSE BEAST MAX");
                var radio = new Puck { Feature = Feature(93) }; var charging = new Puck { Feature = Feature(95, 1) };
                Set(rx, radio); fixture.Pucks[Encoding.ASCII.GetString(usb.Path)] = charging;
                Reading(await Poll(), 93, false, true); fixture.Entries = [rx, usb]; Reading(await Poll(), 95, true, true);
                Assert.Single(radio.Sent); Assert.Single(charging.Sent);
                fixture.Entries = [rx]; Reading(await Poll(), 93, false, true); Assert.Equal(2, radio.Sent.Count); break;
            case "test_an_excluded_feature_collection_can_still_supply_a_passive_heartbeat":
            case "test_an_unknown_pid_can_still_supply_a_passive_heartbeat_without_queries":
                bool unknownPid = test == "test_an_unknown_pid_can_still_supply_a_passive_heartbeat_without_queries";
                var passive = new Puck(); passive.Beats.Enqueue(Heartbeat(47, unknownPid ? (byte)1 : (byte)0));
                Set(Entry(unknownPid ? (ushort)0xa882 : (ushort)0xa880, unknownPid ? 2 : 1, usage: unknownPid ? (ushort)0 : (ushort)1), passive);
                Reading(await Poll(), 47, unknownPid, true); Assert.Empty(passive.Sent); Assert.Equal(0, passive.FeatureReads); break;
            case "test_no_receiver_costs_nothing":
                var start = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.Equal(start, fixture.Clock.Now); Assert.Equal(0, fixture.Opens); break;
            case "test_a_silent_receiver_is_walked_every_fifth_poll":
                Set(receiver, silent);
                for (int index = 0; index < 8; index++)
                {
                    var before = fixture.Clock.Now; Assert.Empty(await Poll());
                    if (index < 3 || index == 7) Assert.True(fixture.Clock.Now - before >= 2);
                    else Assert.True(fixture.Clock.Now - before < .01);
                }
                Assert.Equal(4, silent.Sent.Count); break;
            case "test_a_reading_keeps_the_rate_and_a_stale_one_backs_off":
                var active = new Puck { Feature = Feature(85) }; Set(receiver, active);
                for (int index = 0; index < 2; index++) Reading(await Poll(), 85, false, true);
                Assert.Equal(2, active.Sent.Count); active.Feature = null;
                for (int index = 0; index < 4; index++) { fixture.Clock.Now += 60; Reading(await Poll(), 85, false, false); }
                Assert.Equal(6, active.Sent.Count); fixture.Clock.Now += 60;
                for (int index = 0; index < 2; index++) { var before = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.True(fixture.Clock.Now - before < .01); }
                break;
            case "test_the_backoff_ends_when_the_mouse_answers_again":
                Set(receiver, silent); for (int index = 0; index < 4; index++) Assert.Empty(await Poll());
                var skippedAt = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.True(fixture.Clock.Now - skippedAt < .01);
                silent.Feature = Feature(77, 1); IReadOnlyList<DeviceStatus> result = [];
                for (int index = 0; index < 5; index++) { result = await Poll(); if (result.Count > 0) break; }
                Reading(result, 77, true, true); Reading(await Poll(), 77, true, true); break;
            case "test_a_new_device_is_walked_at_once":
                Set(receiver, silent); for (int index = 0; index < 4; index++) Assert.Empty(await Poll());
                var beforeSkip = fixture.Clock.Now; Assert.Empty(await Poll()); Assert.True(fixture.Clock.Now - beforeSkip < .01);
                var added = Entry(0xa881, 0); var addedPuck = new Puck { Feature = Feature(91, 1) };
                fixture.Pucks[Encoding.ASCII.GetString(added.Path)] = addedPuck; fixture.Entries = [receiver, added]; int sends = silent.Sent.Count;
                Reading(await Poll(), 91, true, true); Assert.Single(addedPuck.Sent); Assert.Equal(1, addedPuck.FeatureReads); Assert.Equal(sends, silent.Sent.Count); break;
            default: throw new InvalidDataException("Unreconstructed WLmouse source scenario: " + test);
        }
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "wlmouse-independent";
        public bool Supports(GoldenObservation observation) => observation.Provider == "wlmouse" && !Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            context.State["initialized"] = true; return ValueTask.CompletedTask;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested(); Assert.True(context.State["initialized"] is true);
            var record = context.Observation; var input = record.Inputs;
            if (record.Callable == "WLmouseProvider._read_feature")
            {
                Assert.EndsWith("test_legacy_backend_keeps_both_known_feature_read_variants", record.Test);
                var fixture = new Fixture(); var puck = new Puck { Feature = NativeFeature(80), LegacyOnly64 = true };
                fixture.Pucks["fake"] = puck;
                var provider = new WLmouseProvider(fixture, fixture.Clock);
                var result = await provider.ReadFeatureAsync(Bytes(input.GetProperty("path")), cancellationToken);
                Assert.Equal((80, false), result); Assert.Equal(new[] { 65, 64 }, puck.FeatureLengths); Assert.Equal(1, fixture.Closes);
                Assert.Equal(Key(RecordedSteps(record), JsonSerializer.SerializeToElement<object?>(null)), Key(fixture.Steps, JsonSerializer.SerializeToElement<object?>(null)));
                return GoldenResult.Returned(Tuple(result));
            }
            Assert.Empty(record.Record.GetProperty("transport").EnumerateArray());
            return record.Callable switch
            {
                "parse_feature" => GoldenResult.Returned(Tuple(WLmouseProvider.ParseFeature(Bytes(input.GetProperty("resp"))))),
                "parse_heartbeat" => GoldenResult.Returned(Tuple(WLmouseProvider.ParseHeartbeat(Bytes(input.GetProperty("data"))))),
                "WLmouseProvider.poll.<locals>.is_receiver" => GoldenResult.Returned(IsReceiver(input.GetProperty("item").GetProperty("tuple"))),
                _ => throw new InvalidDataException(record.Identity)
            };
        }
        private static bool IsReceiver(JsonElement tuple) => WLmouseProvider.IsReceiver(checked((ushort)tuple[0].GetInt32()), tuple[1].EnumerateArray().Select(Info).ToArray());
    }

    private static object Tuple((int Level, bool Charging)? result) => new { tuple = result is { } value ? new object?[] { value.Level, value.Charging } : new object?[] { null, null } };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(item => checked((byte)item.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
    private static HidDeviceInfo Info(JsonElement value)
    {
        var info = VendorWaveOneAdapters.Info(value);
        // Python None is not usage 0. The native contract's nonnullable ushort
        // needs a nonmatching sentinel only in this historical fake fixture.
        if (value.TryGetProperty("usage", out var usage) && usage.ValueKind == JsonValueKind.Null) info = info with { Usage = ushort.MaxValue };
        return info;
    }
    private static IReadOnlyList<HidReplayStep> RecordedSteps(GoldenObservation record)
    {
        var steps = record.Record.GetProperty("transport").EnumerateArray().Select(item =>
        {
            var values = item.GetProperty("arguments").GetProperty("values");
            var operation = item.GetProperty("operation").GetString();
            byte[] Result() => Bytes(item.GetProperty("result"));
            return operation switch
            {
                "open_path" => new HidReplayStep(HidReplayOperation.OpenPath) { Request = Bytes(values.GetProperty("path")) },
                "send_feature_report" => new HidReplayStep(HidReplayOperation.SendFeatureReport) { Request = Bytes(values.GetProperty("data")), Result = item.GetProperty("result").GetInt32() },
                "get_feature_report" => new HidReplayStep(HidReplayOperation.GetFeatureReport) { ReportId = checked((byte)(values.TryGetProperty("rid", out var rid) ? rid : values.GetProperty("report")).GetInt32()), Length = values.GetProperty("length").GetInt32(), Response = Result() },
                "set_nonblocking" => new HidReplayStep(HidReplayOperation.SetNonBlocking) { NonBlocking = values.GetProperty("on").GetBoolean() },
                "read" => new HidReplayStep(HidReplayOperation.Read) { Length = values.GetProperty("n").GetInt32(), TimeoutMilliseconds = 0, Response = Result() },
                "close" => new HidReplayStep(HidReplayOperation.Close),
                _ => throw new InvalidDataException("Unknown WLmouse transcript operation: " + operation)
            };
        }).ToArray();
        if (record.Callable != "WLmouseProvider.poll") return steps;
        var enumeration = record.Record.GetProperty("enumeration");
        if (enumeration.GetArrayLength() == 0) { Assert.EndsWith("test_no_receiver_costs_nothing", record.Test); return [new(HidReplayOperation.Enumerate) { VendorId = 0x36a7 }]; }
        // The first list is the enumeration. The exporter (Python 3.11) also records every
        // list comprehension that returns HID dicts - _read_group's `vendor` and `listen`
        // lists - which are filtered views of one PID group of that enumeration, in order.
        var listed = enumeration[0].EnumerateArray().Select(item => item.GetRawText()).ToArray();
        foreach (var extra in enumeration.EnumerateArray().Skip(1))
        {
            var rows = extra.EnumerateArray().ToArray(); Assert.NotEmpty(rows);
            Assert.Single(rows.Select(row => row.GetProperty("product_id").GetInt32()).Distinct());
            int at = 0; foreach (var row in rows) { at = Array.IndexOf(listed, row.GetRawText(), at); Assert.True(at >= 0, "comprehension row not in the enumeration"); at++; }
        }
        return [new(HidReplayOperation.Enumerate) { VendorId = 0x36a7, Devices = enumeration[0].EnumerateArray().Select(Info).ToArray() }, ..steps];
    }
    private static string Key(IEnumerable<HidReplayStep> steps, JsonElement result)
    {
        var io = JsonSerializer.SerializeToElement(steps.Select(step => new { operation = step.Operation.ToString(), step.Request, step.Response, step.Result, step.Length, step.TimeoutMilliseconds, step.ReportId, step.NonBlocking, step.VendorId, step.ProductId, devices = step.Devices.Select(info => new { info.Path, info.ProductId, info.Product, info.UsagePage, info.Usage, info.InterfaceNumber }) }));
        return Canonical(io) + "|" + Canonical(result);
    }
    private static string Canonical(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Object => "{" + string.Join(",", value.EnumerateObject().OrderBy(item => item.Name, StringComparer.Ordinal).Select(item => JsonSerializer.Serialize(item.Name) + ":" + Canonical(item.Value))) + "}",
        JsonValueKind.Array => "[" + string.Join(",", value.EnumerateArray().Select(Canonical)) + "]", _ => value.GetRawText()
    };

    internal static void Reading(IReadOnlyList<DeviceStatus> statuses, int level, bool charging, bool online)
    {
        var status = Assert.Single(statuses); Assert.Equal(level, status.Level); Assert.Equal(charging, status.Charging); Assert.Equal(online, status.Online);
        Assert.Equal("wlmouse", status.Key); Assert.Equal("wlmouse", status.Source); Assert.False(status.PollingStale);
    }
    internal static HidDeviceInfo Entry(ushort pid = 0xa880, int iface = 2, ushort page = 0xffff, ushort usage = 0, string product = "WLmouse Beast X Max") =>
        new(Encoding.ASCII.GetBytes($@"\\?\hid#vid_36a7&pid_{pid:x4}&mi_{iface:x2}#7&8f0a1b2c&0&0000#{{4d1e55b2-f16f-11cf-88cb-001111000030}}"), 0x36a7, pid, null, 0, null, product, page, usage, iface);
    internal static byte[] Query() => [0, 0, 0, 2, 2, 0, 0x83, ..new byte[58]];
    internal static byte[] Feature(byte level = 90, byte charging = 0) => [0xa1, 0, 2, 2, 0, 0x83, charging, level, ..new byte[57]];
    internal static byte[] NativeFeature(byte level = 80) => [0, 0xa1, 0, 2, 2, 0, 0x83, 0, level, ..new byte[56]];
    internal static byte[] Heartbeat(byte level = 90, byte charging = 0) => [3, 0, level, charging, ..new byte[60]];
    internal sealed class Clock : IClock
    {
        public double Now = 1000;
        public Action<TimeSpan>? OnDelay;
        public double UnixSeconds => Now;
        public ValueTask DelayAsync(TimeSpan delay, CancellationToken cancellationToken = default) { OnDelay?.Invoke(delay); cancellationToken.ThrowIfCancellationRequested(); Now += delay.TotalSeconds; return ValueTask.CompletedTask; }
    }
    internal sealed class Puck
    {
        public byte[]? Feature;
        public HidReportLengths? Caps;
        public Queue<byte[]> Beats = new();
        public List<byte[]> Sent = [];
        public List<int> FeatureLengths = [];
        public int FeatureReads, InputReads;
        public bool LegacyOnly64, FailFeature, FailRead, FailSend, FailClose;
        public Action? OnFeature;
    }
    internal sealed class Fixture : IHidTransport
    {
        public Clock Clock = new();
        public HidDeviceInfo[] Entries = [];
        public Dictionary<string, Puck> Pucks = new(StringComparer.Ordinal);
        public List<HidReplayStep> Steps = [];
        public int Opens, Closes;
        public bool FailEnumeration;
        public Puck Add(HidDeviceInfo info, Puck? puck = null) { Entries = [..Entries, info]; var value = puck ?? new(); Pucks[Encoding.ASCII.GetString(info.Path)] = value; return value; }
        public IReadOnlyList<HidDeviceInfo> Enumerate(ushort vendorId = 0, ushort productId = 0)
        {
            Assert.Equal(0x36a7, vendorId); Assert.Equal(0, productId); Steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vendorId, Devices = Entries });
            if (FailEnumeration) throw new IOException("enumerate failed"); return Entries;
        }
        public IHidDevice OpenPath(byte[] path)
        {
            Steps.Add(new(HidReplayOperation.OpenPath) { Request = path.ToArray() });
            if (!Pucks.TryGetValue(Encoding.ASCII.GetString(path), out var puck)) throw new IOException("cannot open");
            Opens++; return new Device(this, puck);
        }
        private sealed class Device(Fixture owner, Puck puck) : IHidDevice
        {
            private bool disposed;
            public int SendFeatureReport(ReadOnlySpan<byte> report)
            {
                Assert.Equal(Query(), report.ToArray()); puck.Sent.Add(report.ToArray()); owner.Steps.Add(new(HidReplayOperation.SendFeatureReport) { Request = report.ToArray(), Result = report.Length });
                if (puck.FailSend) throw new IOException("send failed"); return report.Length;
            }
            public byte[] GetFeatureReport(byte reportId, int length)
            {
                Assert.Equal(0, reportId); Assert.Contains(length, new[] { 65, 64 }); puck.FeatureReads++; puck.FeatureLengths.Add(length); puck.OnFeature?.Invoke();
                if (puck.FailFeature) throw new IOException("feature failed");
                byte[] result = puck.LegacyOnly64 && length != 64 ? [] : puck.Feature ?? [];
                owner.Steps.Add(new(HidReplayOperation.GetFeatureReport) { ReportId = reportId, Length = length, Response = result.ToArray() }); return result.ToArray();
            }
            public byte[] Read(int length, int timeoutMilliseconds)
            {
                Assert.Equal(64, length); Assert.Equal(0, timeoutMilliseconds); Assert.True(puck.Caps?.Input != 0, "Feature-only collections must never be read"); puck.InputReads++;
                if (puck.FailRead) throw new IOException("read failed");
                var result = puck.Beats.Count > 0 ? puck.Beats.Dequeue() : []; if (result.Length > 0) owner.Clock.Now += .02;
                owner.Steps.Add(new(HidReplayOperation.Read) { Length = length, TimeoutMilliseconds = timeoutMilliseconds, Response = result.ToArray() }); return result;
            }
            public void SetNonBlocking(bool nonBlocking) { Assert.True(nonBlocking); owner.Steps.Add(new(HidReplayOperation.SetNonBlocking) { NonBlocking = nonBlocking }); }
            public HidReportLengths? GetReportLengths() => puck.Caps;
            public void Dispose() { Assert.False(disposed); disposed = true; owner.Closes++; owner.Steps.Add(new(HidReplayOperation.Close)); if (puck.FailClose) throw new IOException("close failed"); }
            public int Write(ReadOnlySpan<byte> report) => throw new InvalidOperationException("WLmouse uses sourced feature writes only");
            public byte[]? GetReportDescriptor(int maximumLength = 4096) => throw new InvalidOperationException("No descriptor query in this source fixture");
        }
    }
}
