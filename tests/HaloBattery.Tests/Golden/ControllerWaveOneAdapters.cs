using System.Text;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>Actual Core calls. Inputs/transcripts are oracle inputs; expected is read only by the runner.</summary>
public static class ControllerWaveOneAdapters
{
    public static IGoldenScenarioAdapter[] Create() => new[] {"xinput","wgi","beitong","eightbitdo_ultimate2","flydigi","gamesir","raikiri"}.Select(p => (IGoldenScenarioAdapter)new Adapter(p)).ToArray();
    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var covered = new List<GoldenObservation>();
        // #614 FlydigiProvider: independently authored test_flydigi_standalone phases; the poll,
        // legacy-alias and mocked-I/O read_battery records of one Python test are one group.
        var flydigi = observations.Where(FlydigiStandaloneFixtures.Grouped).ToArray();
        await GoldenGroups.ReplayAsync(flydigi, o => o.Test, async group =>
            {
                return (await FlydigiStandaloneFixtures.ReplayAsync(group.Key)).Where(key => group.Any(o => key.StartsWith(o.Callable + "|", StringComparison.Ordinal)));
            },
            o => o.Callable + "|" + (o.Callable == "read_battery"
                ? GoldenGroups.Canonical(new Dictionary<string, object?> { ["input"] = o.Inputs, ["expected"] = o.Expected })
                : GoldenGroups.Canonical(o.Expected)), distinctRecords: false);
        covered.AddRange(flydigi);
        var records = observations.Where(o => o.Provider == "xinput" && o.Callable == "XInputProvider.connected_slots").ToArray();
        if (records.Length == 0) return covered;
        // Full named fixture comparison is independent of the corpus's lost call order.
        // Expected results participate only in assertions after both real phases ran.
        await GoldenGroups.ReplayAsync(records, o => o.Test, async group =>
            {
                Assert.All(group,o => { Assert.Equal("test_xinput_identity.ControllerIdentityTests.test_signature_disconnect_invalidates_old_wgi_before_slot_reuse",o.Test); Assert.Empty(o.Inputs.EnumerateObject()); Assert.Empty(o.Record.GetProperty("transport").EnumerateArray()); Assert.Empty(o.Record.GetProperty("enumeration").EnumerateArray()); });
                var actual = (await ConnectionFixtureAsync()).Select(values => GoldenGroups.Canonical(Set(values.Cast<object>()))).ToArray();
                Assert.Equal(actual.Length, group.Count());
                return actual;
            },
            o => GoldenGroups.Canonical(o.Expected.GetProperty("return")));
        covered.AddRange(records);
        return covered;
    }
    private sealed class Adapter(string provider) : IGoldenScenarioAdapter
    {
        public string Name => "controller-wave1." + provider;
        public bool Supports(GoldenObservation observation) => observation.Provider == provider && observation.Callable != "XInputProvider.connected_slots" && !FlydigiStandaloneFixtures.Grouped(observation);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var o = context.Observation;
            var steps = new List<HidReplayStep>();
            ushort vid = provider switch {"beitong" => BeitongBatteryReader.Vid,"eightbitdo_ultimate2" => EightbitdoUltimate2BatteryReader.Vid,"flydigi" => FlydigiBatteryReader.Vid,"gamesir" => GamesirBatteryReader.Vid,"raikiri" => RaikiriBatteryReader.Vid,_ => 0};
            bool enumerate = o.Callable is "read_connected" or "collections" or "supported_collections";
            JsonElement[] rows = [];
            if (enumerate)
            {
                // Recorder also observes the function's filtered return as a second enumeration.
                // The first list is the actual fake hidlist.enumerate input from the named fixture.
                var enumerations = o.Record.GetProperty("enumeration");
                if (enumerations.GetArrayLength() > 0) rows = enumerations[0].EnumerateArray().ToArray();
                steps.Add(new(HidReplayOperation.Enumerate) { VendorId = vid, Devices = rows.Select(Device).ToArray() });
            }
            context.State["rows"] = rows;
            bool open = false;
            foreach (var t in o.Record.GetProperty("transport").EnumerateArray())
            {
                string op = t.GetProperty("operation").GetString()!;
                var a = t.GetProperty("arguments").GetProperty("values");
                Exception? failure = t.TryGetProperty("raises", out var raises) ? new GoldenTransportException(raises.GetString()!) : null;
                switch (op)
                {
                    case "open_path":
                        steps.Add(new(HidReplayOperation.OpenPath) { Request = Bytes(a.GetProperty("path")), Failure = failure }); open = failure is null; break;
                    case "write":
                        steps.Add(new(HidReplayOperation.Write) { Request = Bytes(a.GetProperty("data")), Result = failure is null ? t.GetProperty("result").GetInt32() : null, Failure = failure }); break;
                    case "read":
                        steps.Add(new(HidReplayOperation.Read) { Length = a.TryGetProperty("size", out var size) ? size.GetInt32() : a.GetProperty("length").GetInt32(), TimeoutMilliseconds = a.TryGetProperty("timeout_ms",out var timeout) ? timeout.GetInt32() : a.GetProperty("timeout").GetInt32(), Response = failure is null ? Bytes(t.GetProperty("result")) : null, Failure = failure }); break;
                    case "close":
                        // Python closes a hid.device wrapper after open failed. IHidTransport
                        // only returns a disposable after successful open, so there is no native
                        // handle to close in that branch. Do not invent a successful open.
                        if (open) steps.Add(new(HidReplayOperation.Close) { Failure = failure }); open = false; break;
                    default: throw new InvalidDataException("Unmapped controller transport operation " + op);
                }
            }
            context.ConfigureTransport(steps);
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken cancellationToken)
        {
            var o = context.Observation; var x = o.Inputs; var h = context.Transport; var diag = new List<string>();
            object? actual;
            switch (provider + "." + o.Callable)
            {
                case "xinput.interpret":
                    var interpreted = ControllerProvider.Interpret(x.GetProperty("btype").GetInt32(),x.GetProperty("blevel").GetInt32(),x.GetProperty("last").ValueKind == JsonValueKind.Null ? null : x.GetProperty("last").GetInt32());
                    actual = interpreted is null ? null : Tuple(interpreted.Value.Level,interpreted.Value.Charging,interpreted.Value.Approx); break;
                case "xinput.is_xbox_bluetooth": actual = ControllerProvider.IsXboxBluetooth(x.GetProperty("vid").GetInt32(),x.GetProperty("pid").GetInt32()); break;
                case "xinput.bluetooth_ids": actual = Set(ControllerProvider.BluetoothIds(Paths(x.GetProperty("paths"))).OrderBy(p => p.Vid).ThenBy(p => p.Pid).Select(p => Tuple(p.Vid,p.Pid))); break;
                case "xinput.bluetooth_only_vids": actual = Set(ControllerProvider.BluetoothOnlyVids(Paths(x.GetProperty("paths"))).Order().Cast<object>()); break;
                case "xinput.controller_name": var named = ControllerProvider.ControllerName(x.GetProperty("hid_devices").EnumerateArray().Select(Device)); actual = Tuple(named.Name,named.Vid); break;
                case "xinput.flydigi_hid_present": actual = ControllerProvider.FlydigiHidPresent(x.GetProperty("hid_devices").EnumerateArray().Select(Device)); break;
                case "wgi.capacity_level": actual = ControllerProvider.CapacityLevel(GoldenValues.Decode(x.GetProperty("remaining")),GoldenValues.Decode(x.GetProperty("full"))); break;
                case "wgi.parse": actual = WindowsGamingInputBattery.Parse(x.GetProperty("raw").GetString()!,diag); break;
                case "wgi.WgiController.describe":
                    if (o.Test != "test_wgi_nova2_placeholder.Nova2ReportTests.test_exact_captured_object_is_unknown_without_losing_raw_fields") throw new InvalidDataException("Unknown WGI describe fixture");
                    using (var raw = JsonDocument.Parse("{\"name\":\"Xbox 360 Controller for Windows\",\"vid\":13623,\"pid\":4248,\"status\":\"Discharging\",\"remain\":1000,\"full\":1000,\"rate\":null}")) actual = WindowsGamingInputBattery.Describe(raw.RootElement); break;
                case "beitong.parse_reply": actual = Reading(BeitongBatteryReader.ParseReply(Bytes(x.GetProperty("frame")))); break;
                case "beitong.read_connected": actual = Reading(new BeitongBatteryReader(h).ReadConnected(diag)); break;
                case "eightbitdo_ultimate2.frame": actual = EncodeBytes(EightbitdoUltimate2BatteryReader.Frame(Bytes(x.GetProperty("raw")))); break;
                case "eightbitdo_ultimate2.parse_info_pid": actual = EightbitdoUltimate2BatteryReader.ParseInfoPid(Bytes(x.GetProperty("data"))); break;
                case "eightbitdo_ultimate2.parse_pad_answer": actual = DataclassReading(EightbitdoUltimate2BatteryReader.ParsePadAnswer(Bytes(x.GetProperty("data")))); break;
                case "eightbitdo_ultimate2._query": actual = DataclassReading(new EightbitdoUltimate2BatteryReader(h).Query(Bytes(x.GetProperty("path")),diag)); break;
                case "eightbitdo_ultimate2.read_connected": actual = DataclassReading(new EightbitdoUltimate2BatteryReader(h).ReadConnected(diag)); break;
                case "flydigi._battery": var battery = FlydigiBatteryReader.Battery(x.GetProperty("state").GetInt32(),x.GetProperty("step").GetInt32()); actual = battery is null ? null : Tuple(battery.Value.Level,battery.Value.Charging,battery.Value.Approx); break;
                case "flydigi._parse_reply": var info = FlydigiBatteryReader.ParseReply(Bytes(x.GetProperty("frame"))); actual = info is null ? null : Tuple(EncodeBytes(info.Body),info.Device,info.Connection,Tuple(info.Major,info.Minor),info.Battery); break;
                case "flydigi.collections": actual = Identities(new FlydigiBatteryReader(h).Collections(),(JsonElement[])context.State["rows"]!); break;
                case "flydigi.read_battery": actual = Reading(new FlydigiBatteryReader(h).ReadBattery(Bytes(x.GetProperty("path")),diag,x.GetProperty("name").GetString()!)); break;
                case "flydigi.read_connected": actual = Reading(new FlydigiBatteryReader(h).ReadConnected(diag)); break;
                case "gamesir.is_supported": actual = GamesirBatteryReader.IsSupported(x.GetProperty("pid").GetInt32()); break;
                case "gamesir.parse_state": actual = Reading(GamesirBatteryReader.ParseState(Bytes(x.GetProperty("frame")),x.GetProperty("pid").GetInt32())); break;
                case "gamesir.supported_collections": actual = Identities(new GamesirBatteryReader(h).SupportedCollections(),(JsonElement[])context.State["rows"]!); break;
                case "gamesir.read_connected": actual = Reading(new GamesirBatteryReader(h).ReadConnected(diag)); break;
                case "raikiri.collection": var rows = x.GetProperty("infos").EnumerateArray().ToArray(); var collection = RaikiriBatteryReader.Collection(rows.Select(Device)); actual = collection is null ? null : Identity(collection,rows); break;
                case "raikiri.parse_reply": actual = RaikiriReading(RaikiriBatteryReader.ParseReply(Bytes(x.GetProperty("frame")))); break;
                case "raikiri.read_connected": actual = RaikiriReading(new RaikiriBatteryReader(h).ReadConnected(diag)); break;
                default: throw new InvalidDataException("Unmapped controller callable " + o.Identity);
            }
            cancellationToken.ThrowIfCancellationRequested();
            return ValueTask.FromResult(GoldenResult.Returned(actual));
        }
    }
    private static object Tuple(params object?[] items) => new Dictionary<string,object?> { ["tuple"] = items };
    private static object Set(IEnumerable<object> items) => new Dictionary<string,object?> { ["set"] = items.ToArray() };
    private static object EncodeBytes(byte[] bytes) => new { hex = string.Join(" ",bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = "bytes" };
    private static object? Reading(ControllerBatteryReading? r) => r is null ? null : Tuple(r.Level,r.Charging,r.Approx,r.Name);
    private static object? RaikiriReading(ControllerBatteryReading? r) => r is null ? null : Tuple(r.Level,r.Charging,r.Name,r.Approx);
    private static object? DataclassReading(ControllerBatteryReading? r) => r is null ? null : new { dataclass = "Reading", fields = new { approx = r.Approx, charging = r.Charging, charging_known = r.ChargingKnown, level = r.Level, name = r.Name } };
    private static byte[] Bytes(JsonElement value) => value.ValueKind == JsonValueKind.Null ? [] : value.ValueKind == JsonValueKind.Array ? value.EnumerateArray().Select(v => v.GetByte()).ToArray() : GoldenValues.DecodeBytes(value).Bytes;
    private static IEnumerable<string> Paths(JsonElement encoded)
    {
        var values = encoded.ValueKind == JsonValueKind.Object && encoded.TryGetProperty("set",out var set) ? set : encoded;
        return values.EnumerateArray().Select(v => v.ValueKind == JsonValueKind.String ? v.GetString()! : Encoding.ASCII.GetString(Bytes(v)));
    }
    private static HidDeviceInfo Device(JsonElement value)
    {
        int Integer(string key, int fallback = 0) => value.TryGetProperty(key,out var v) && v.TryGetInt32(out int n) ? n : fallback;
        string? Text(string key) => value.TryGetProperty(key,out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        return new(value.TryGetProperty("path",out var p) ? PathBytes(p) : [],(ushort)Integer("vendor_id"),(ushort)Integer("product_id"),Text("serial_number"),0,Text("manufacturer_string"),Text("product_string"),(ushort)Integer("usage_page"),(ushort)Integer("usage"),Integer("interface_number",-1));
    }
    // A Python test can hand hidlist a str path (UTF-8 encoded by flydigi.py) or a malformed one
    // (None, 123): IHidTransport paths are bytes, so anything that is not bytes or text is empty.
    private static byte[] PathBytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.String => Encoding.UTF8.GetBytes(value.GetString()!),
        JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => [],
        _ => Bytes(value)
    };
    private static JsonElement Identity(HidDeviceInfo actual, JsonElement[] rows) => rows.First(row => { var d = Device(row); return d.ProductId == actual.ProductId && d.VendorId == actual.VendorId && d.UsagePage == actual.UsagePage && d.Usage == actual.Usage && d.InterfaceNumber == actual.InterfaceNumber && d.Path.SequenceEqual(actual.Path) && d.Product == actual.Product; });
    private static JsonElement[] Identities(IEnumerable<HidDeviceInfo> actual, JsonElement[] rows) => actual.Select(d => Identity(d,rows)).ToArray();
    private static async Task<IReadOnlyList<int>[]> ConnectionFixtureAsync()
    {
        // Literal test_xinput_identity.ControllerIdentityTests fixture: old report10%,
        // then disappearance, then wired replacement. Native source and provider caches
        // are exercised together, with the original query-count assertions.
        var slots = new Dictionary<int,XInputReading> { [0] = new(0,true,3,1) };
        WgiReading[] reports = [new(0x045E,0x02FF,"Old controller",false,"Discharging",100,1000)];
        int queries = 0;
        var native = new ControllerNativeSource(new FixtureClock(),s => slots.GetValueOrDefault(s) ?? new(s,false,0,0), _ => { queries++; return Task.FromResult(new WgiSnapshot(reports,[])); });
        var provider = new ControllerProvider(native);
        Assert.Equal(10,Assert.Single(await provider.PollAsync()).Level);
        Assert.Equal(1,queries);
        slots.Clear();
        var absent = await provider.ConnectedSlotsAsync();
        slots[0] = new(0,true,1,0); reports = [];
        var present = await provider.ConnectedSlotsAsync();
        var replacement = Assert.Single(await provider.PollAsync());
        Assert.Equal(100,replacement.Level); Assert.True(replacement.Charging); Assert.NotEqual("Old controller",replacement.Name); Assert.Equal(2,queries);
        // JSON lexicographic order used by exporter: [0] precedes [].
        return [present.Order().ToArray(),absent.Order().ToArray()];
    }
    private sealed class FixtureClock : IClock { public double UnixSeconds => 1000; }
}
