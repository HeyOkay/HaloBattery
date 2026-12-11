using System.Text.Json;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Providers.Vendors.Controllers;
using HaloBattery.Core.Providers.Vendors.Razer;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// Golden replay for single-model readers ported in wave 1 without adapters: AKG, Alienware
/// AW920H, ATK extra and N9, AULA A7Pro, Compx mice, CROCIRIS, DARKRIM, Darmoshark Telink,
/// 8BitDo Ultimate 3C+, ENDORFY, EVGA, Evision and the Razer Hammerhead V3 X helper. Helpers
/// replay per record; every poll is replayed as its whole Python test (stateful hold windows),
/// reconstructed in SingleModelReadersFixtures.cs.
/// </summary>
public static partial class SingleModelReadersAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("akg", "alienware_aw920h", "atk_extra", "atk_n9",
        "aula_a7pro", "compx_mice", "crociris", "darkrim", "darmoshark_telink", "eightbitdo_3c", "endorfy", "evga", "evision", "hammerhead_v3x");
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && r.Callable.EndsWith(".poll", StringComparison.Ordinal);
    public static IGoldenScenarioAdapter[] Create() => [new Helpers(), new Transcripts()];

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records, r => (r.Provider, r.Test), async group =>
            (await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test)).Where(s => s.HasGoldenOracle).Select(SnapshotKey),
            RecordedPollKey, key => key.Provider + ":" + key.Test);
        return records;
    }

    /// <summary>Pure helpers: no recorded I/O (collections_of records its own returned list as an enumeration).</summary>
    private sealed class Helpers : IGoldenScenarioAdapter
    {
        public string Name => "single-model-readers-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r) && !Transcripts.Owns(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation;
            Assert.Empty(r.Record.GetProperty("transport").EnumerateArray());
            if (r.Callable != "collections_of") Assert.Empty(r.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation; var input = r.Inputs;
            byte[] In(string name) => Bytes(input.GetProperty(name));
            int Int(string name) => input.GetProperty(name).GetInt32();
            object? result;
            try
            {
                result = (r.Provider, r.Callable) switch
                {
                    ("akg", "find_level") => AkgProvider.FindLevel(In("report")),
                    ("akg", "make_request") => EncodedBytes(AkgProvider.MakeRequest(), "list"),
                    ("alienware_aw920h", "make_request") => EncodedBytes(AlienwareAw920hProvider.MakeRequest(), "list"),
                    ("alienware_aw920h", "parse_reply") => Pair(AlienwareAw920hProvider.ParseReply(In("report"))),
                    ("atk_extra", "_payload") => EncodedBytes(AtkExtraProvider.Payload(In("report")).ToArray()),
                    // Python returns (0, None) for a valid hello, a bool in the port.
                    ("atk_extra", "parse_mercury") => AtkExtraProvider.ParseMercury(In("reply")) ? Tuple(0, null) : null,
                    ("atk_extra", "parse_nano") => Pair(AtkExtraProvider.ParseNano(In("report"))),
                    ("atk_extra", "parse_z87") => Pair(AtkExtraProvider.ParseZ87(In("report"), Int("seq"))),
                    ("atk_n9", "make_request") => EncodedBytes(AtkN9Provider.MakeRequest(Int("command"))),
                    // parse_reply(frame, command): the link bool for 4, (level, charging) for 3.
                    ("atk_n9", "parse_reply") => Int("command") == 4 ? AtkN9Provider.ParseLink(In("frame")) : Pair(AtkN9Provider.ParsePower(In("frame"))),
                    ("aula_a7pro", "make_request") => EncodedBytes(AulaA7ProProvider.MakeRequest(), "list"),
                    ("aula_a7pro", "parse_reply") => AulaA7ProProvider.ParseReply(In("report")) is { } aula ? Tuple(aula.Level, aula.Power) : null,
                    ("compx_mice", "parse_reply_09") => Pair(CompxMiceProvider.ParseReply09(In("report"))),
                    ("crociris", "make_request") => EncodedBytes(CrocirisProvider.MakeRequest(), "list"),
                    ("crociris", "parse_reply") => Pair(CrocirisProvider.ParseReply(In("report"))),
                    ("darkrim", "crc16") => DarkrimProvider.Crc16(In("data")),
                    ("darkrim", "make_request") => EncodedBytes(DarkrimProvider.MakeRequest(Int("seq"), Int("info"))),
                    ("darkrim", "parse_reply") => Pair(DarkrimProvider.ParseReply(In("response"), Int("seq"))),
                    ("darkrim", "pick") => Chosen(input.GetProperty("infos"), (infos, _) => DarkrimProvider.Pick(infos) is { } d ? [d] : []).SingleOrDefault(),
                    ("darmoshark_telink", "collections_of") => Chosen(input.GetProperty("infos"), DarmosharkTelinkProvider.CollectionsOf),
                    ("darmoshark_telink", "is_receiver") => DarmosharkTelinkProvider.IsReceiver(VendorWaveOneAdapters.Info(input.GetProperty("d"))),
                    ("darmoshark_telink", "parse_slots") => DarmosharkTelinkProvider.ParseSlots(In("reply")).Select(s => Tuple(s.Vendor, s.Product, s.Connected)).ToArray(),
                    ("darmoshark_telink", "parse_status") => DarmosharkTelinkProvider.ParseStatus(In("reply")) is { } s
                        ? new Dictionary<string, object?> { ["vendor"] = s.Vendor, ["product"] = s.Product, ["mode"] = s.Mode, ["linked"] = s.Linked, ["level"] = s.Level, ["power"] = s.Power } : null,
                    ("eightbitdo_3c", "crc16_modbus") => Eightbitdo3cBatteryReader.Crc16Modbus(In("data")),
                    ("eightbitdo_3c", "frame") => EncodedBytes(Eightbitdo3cBatteryReader.Frame(In("raw"))),
                    ("eightbitdo_3c", "pad_pid") => Eightbitdo3cBatteryReader.PadPid(In("data")),
                    ("eightbitdo_3c", "parse_answer") => Reading(Eightbitdo3cBatteryReader.ParseAnswer(In("data"))),
                    ("eightbitdo_3c", "payload") => Eightbitdo3cBatteryReader.Payload(In("answer")) is { } body ? EncodedBytes(body) : null,
                    ("endorfy", "find_level") => EndorfyProvider.FindLevel(In("report")),
                    ("endorfy", "make_request") => EncodedBytes(EndorfyProvider.MakeRequest(), "list"),
                    ("evga", "_reply_payload") => EvgaProvider.ReplyPayload(In("report")) is { } payload ? EncodedBytes(payload) : null,
                    ("evga", "make_request") => EncodedBytes(EvgaProvider.MakeRequest(checked((byte)Int("link"))), "list"),
                    ("evga", "parse_reply") => EvgaProvider.ParseReply(In("report"), checked((byte)Int("link"))) is { } evga ? Tuple(evga.Status, evga.Level, evga.Charging) : null,
                    ("evision", "parse_seq") => Pair(EvisionProvider.ParseSeq(In("report"), Int("sequence"))),
                    ("evision", "parse_sum") => Pair(EvisionProvider.ParseSum(In("report"))),
                    ("evision", "seq_request") => EncodedBytes(EvisionProvider.SeqRequest(Int("sequence"), checked((byte)Int("flag")), Int("length")), "list"),
                    ("evision", "sum_request") => EncodedBytes(EvisionProvider.SumRequest(Int("length")), "list"),
                    ("hammerhead_v3x", "_checksum") => (int)HammerheadV3XProtocol.Checksum(In("frame")),
                    ("hammerhead_v3x", "_is_foreign_reply") => HammerheadV3XProtocol.IsForeignReply(In("reply"), checked((byte)Int("tid")),
                        input.GetProperty("command").GetProperty("tuple").EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray()),
                    _ => throw new InvalidDataException(r.Identity)
                };
            }
            catch (ArgumentOutOfRangeException) when (r.Provider == "atk_n9" && r.Callable == "make_request")
            {
                return ValueTask.FromResult(GoldenResult.Raised("ValueError")); // Python raises ValueError for a command other than 3 or 4
            }
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }

    /// <summary>Module functions with recorded I/O, replayed against their exact transcript.</summary>
    private sealed class Transcripts : IGoldenScenarioAdapter
    {
        public static bool Owns(GoldenObservation r) => (r.Provider, r.Callable) is ("atk_extra", "read_mercury") or ("eightbitdo_3c", "read_connected") or ("hammerhead_v3x", "poll_level");
        public string Name => "single-model-readers-transcripts";
        public bool Supports(GoldenObservation r) => Owns(r);
        private static readonly GoldenHidBindings Mercury = new("path", "data", "length", "timeout_ms", "report_id", "nonblocking");
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested(); var r = context.Observation;
            var transport = r.Record.GetProperty("transport"); var enumeration = r.Record.GetProperty("enumeration");
            switch (r.Callable)
            {
                case "read_mercury":
                    // FakeFeatureDevice (tests/test_atk_extra.py) with time.sleep patched out.
                    Assert.Empty(enumeration.EnumerateArray());
                    context.ConfigureTransport(GoldenHidTranscript.Normalize(transport, Mercury));
                    break;
                case "read_connected":
                    // hidlist.enumerate is patched to return the recorded rows for any VID.
                    Assert.Empty(transport.EnumerateArray());
                    context.ConfigureTransport([new HidReplayStep(HidReplayOperation.Enumerate)
                        { VendorId = Eightbitdo3cBatteryReader.Vid, Devices = Assert.Single(enumeration.EnumerateArray()).EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray() }]);
                    break;
                default:
                    Assert.Empty(transport.EnumerateArray()); Assert.Empty(enumeration.EnumerateArray());
                    break;
            }
            return ValueTask.CompletedTask;
        }
        public async ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            var r = context.Observation; var input = r.Inputs; var clock = new SourceClock();
            var diag = input.TryGetProperty("diag", out var lines) ? lines.EnumerateArray().Select(line => line.GetString()!).ToList() : [];
            object? result = r.Callable switch
            {
                "read_mercury" => await new AtkExtraProvider(context.Transport, clock).ReadMercuryAsync(Bytes(input.GetProperty("path")), token),
                "read_connected" => Reading(new Eightbitdo3cBatteryReader(context.Transport, clock).ReadConnected(diag)),
                "poll_level" => await HammerheadV3XProtocol.PollLevelAsync(context.Transport, clock, input.GetProperty("ifaces").EnumerateArray().Select(VendorWaveOneAdapters.Info).ToArray(), diag, token),
                _ => throw new InvalidDataException(r.Identity)
            };
            return GoldenResult.Returned(result);
        }
    }

    /// <summary>Runs a selector on the decoded rows and returns the original Python dicts it chose, in its order.
    /// The selector also gets each decoded row's feature_report_byte_length, as Python's d.get() reads it.</summary>
    private static object?[] Chosen(JsonElement infos, Func<IReadOnlyList<HidDeviceInfo>, Func<HidDeviceInfo, int?>, IEnumerable<HidDeviceInfo>> select)
    {
        var raw = infos.EnumerateArray().ToArray(); var native = raw.Select(VendorWaveOneAdapters.Info).ToArray();
        JsonElement Row(HidDeviceInfo chosen)
        {
            int index = Array.FindIndex(native, item => ReferenceEquals(item, chosen)); Assert.InRange(index, 0, raw.Length - 1);
            return raw[index];
        }
        int? Feature(HidDeviceInfo d) => Row(d).TryGetProperty("feature_report_byte_length", out var length) && length.ValueKind == JsonValueKind.Number ? length.GetInt32() : null;
        return select(native, Feature).Select(chosen => (object?)Row(chosen).Clone()).ToArray();
    }
    private static object? Reading(ControllerBatteryReading? r) => r is null ? null
        : new { dataclass = "Reading", fields = new { approx = r.Approx, charging = r.Charging, charging_known = r.ChargingKnown, level = r.Level, name = r.Name } };
    private static object? Pair((int Level, bool Charging)? value) => value is { } r ? Tuple(r.Level, r.Charging) : null;
    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] bytes, string pythonType = "bytes") => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch { JsonValueKind.Null => [], JsonValueKind.Array => value.EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray(), _ => GoldenValues.DecodeBytes(value).Bytes };
}
