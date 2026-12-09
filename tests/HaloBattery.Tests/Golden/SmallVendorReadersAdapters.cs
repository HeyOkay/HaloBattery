using System.Globalization;
using System.Text.Json;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors;
using HaloBattery.Core.Transport;

namespace HaloBattery.Tests.Golden;

/// <summary>
/// Golden replay for the small single-device readers of wave 2: the pure helpers replay one
/// record at a time; polls and the stateful NuPhy Halo96 frame replay as the named Python
/// source test, rebuilt in SmallVendorReadersFixtures. Source inputs drive production; the
/// recorded transcript and expected values are compared only after it has run.
/// </summary>
public static partial class SmallVendorReadersAdapters
{
    public static readonly IReadOnlyDictionary<string, int> Counts = GoldenIndex.Family("hid_battery", "hyperx_haste", "logitech_g321", "maono",
        "mchose_v9pro2", "niceboy", "nuphy", "piao", "pressplay", "pslink", "roccat", "scyrox", "semico", "vgn", "waizowl", "zebronics");
    private static bool Poll(GoldenObservation r) => r.Callable.EndsWith(".poll", StringComparison.Ordinal);
    private static bool Halo96(GoldenObservation r) => r.Provider == "nuphy" && r.Callable == "Halo96Frame.consume";
    private static bool Grouped(GoldenObservation r) => Counts.ContainsKey(r.Provider) && (Poll(r) || Halo96(r));
    public static IGoldenScenarioAdapter[] Create() => [new Adapter()];

    public static async Task<IReadOnlyList<GoldenObservation>> ReplayGroupsAsync(IReadOnlyList<GoldenObservation> observations)
    {
        var records = observations.Where(Grouped).ToArray();
        await GoldenGroups.ReplayAsync(records.Where(Poll), r => (r.Provider, r.Test),
            async group => (await RunSourceScenarioAsync(group.Key.Provider, group.Key.Test)).Where(s => s.HasGoldenOracle).Select(SnapshotKey),
            RecordedKey, key => key.Provider + "." + key.Test);
        await GoldenGroups.ReplayAsync(records.Where(Halo96), r => r.Test, group => Halo96Scenario(group.Key),
            r => ConsumeKey(Bytes(r.Inputs.GetProperty("report")), r.Inputs.GetProperty("now").GetDouble(), r.Expected.GetProperty("return")));
        return records;
    }

    private sealed class Adapter : IGoldenScenarioAdapter
    {
        public string Name => "small-vendor-readers-source-helpers";
        public bool Supports(GoldenObservation r) => Counts.ContainsKey(r.Provider) && !Grouped(r);
        public ValueTask InitializeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Assert.Empty(context.Observation.Record.GetProperty("transport").EnumerateArray());
            if (context.Observation.Callable != "candidates") Assert.Empty(context.Observation.Record.GetProperty("enumeration").EnumerateArray());
            return ValueTask.CompletedTask;
        }
        public ValueTask<GoldenResult> InvokeAsync(GoldenScenarioContext context, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            var r = context.Observation; var i = r.Inputs;
            byte[] B(string name) => Bytes(i.GetProperty(name));
            int I(string name) => i.GetProperty(name).GetInt32();
            object? result = (r.Provider, r.Callable) switch
            {
                ("hyperx_haste", "make_request") => EncodedBytes(HyperXHasteProvider.MakeRequest(), "list"),
                ("hyperx_haste", "parse_reply") => HyperXHasteProvider.ParseReply(B("report")) is { } haste ? Tuple(haste.Level, haste.Charging) : null,
                ("logitech_g321", "parse_reply") => LogitechG321Provider.ParseReply(B("r")),
                ("logitech_g321", "masked") => LogitechG321Provider.Masked(B("report")),
                ("logitech_g321", "_too_short") => TooShort(i.GetProperty("d")),
                ("logitech_g321", "candidates") => G321Candidates(r),
                ("maono", "checksum") => MaonoProvider.Checksum(B("data")),
                ("maono", "make_request") => EncodedBytes(MaonoProvider.MakeRequest(), "list"),
                ("maono", "parse_reply") => MaonoProvider.ParseReply(B("report")),
                ("maono", "read_le16") => MaonoProvider.ReadLe16(B("data"), I("offset")),
                ("mchose_v9pro2", "make_request") => EncodedBytes(MchoseV9Pro2Provider.MakeRequest(), "list"),
                // Python: ('off', 0, False) or ('level', percent, charging).
                ("mchose_v9pro2", "parse_reply") => MchoseV9Pro2Provider.ParseReply(B("report")) is { } v9 ? Tuple(v9.On ? "level" : "off", v9.Level, v9.Charging) : null,
                ("niceboy", "_payload") => EncodedBytes(NiceboyProvider.Payload(B("report")).ToArray(), "bytes"),
                ("niceboy", "is_asleep_reply") => NiceboyProvider.IsAsleepReply(B("report")),
                ("niceboy", "make_request") => EncodedBytes(NiceboyProvider.MakeRequest(), "list"),
                ("niceboy", "parse_reply") => NiceboyProvider.ParseReply(B("report")) is { } niceboy ? Tuple(niceboy.Level, niceboy.Charging) : null,
                ("niceboy", "percent_from_mv") => NiceboyProvider.PercentFromMillivolts(I("mv")),
                ("nuphy", "_strip_report_id") => NuphyProvider.StripReportId(B("response")) is { } stripped ? EncodedBytes(stripped, "bytes") : null,
                ("nuphy", "make_wh80_request") => EncodedBytes(NuphyProvider.MakeWh80Request(), "bytes"),
                ("nuphy", "parse_wh80") => NuphyProvider.ParseWh80(B("response")) is { } wh80 ? Tuple(wh80.Level, wh80.Charging) : null,
                ("piao", "_payload") => PiaoProvider.Payload(B("report")) is { } payload ? EncodedBytes(payload, "bytes") : null,
                ("piao", "make_request") => EncodedBytes(PiaoProvider.MakeRequest(checked((byte)I("cmd")), checked((byte)I("sub"))), "list"),
                ("piao", "parse_battery") => PiaoProvider.ParseBattery(B("data")) is { } piao ? Tuple(piao.Level, piao.Charging) : null,
                ("piao", "parse_data") => PiaoProvider.ParseData(B("report"), checked((byte)I("cmd")), checked((byte)I("sub"))) is { } data ? EncodedBytes(data, "bytes") : null,
                ("pressplay", "_payload") => EncodedBytes(Generic("pressplay").Normalize("reply", B("report")), "bytes"),
                ("pressplay", "make_request") => EncodedBytes(Generic("pressplay").BuildRequest("battery"), "list"),
                ("pressplay", "parse_reply") => Generic("pressplay").Parse("reply", B("report"))?.Level,
                ("pslink", "_feature") => EncodedBytes(PsLinkProvider.Feature(B("report"), checked((byte)I("report_id"))), "bytes"),
                ("pslink", "ascii_name") => PsLinkProvider.AsciiName(B("report")),
                ("pslink", "nibble_to_percent") => PsLinkProvider.NibbleToPercent(I("n")),
                ("pslink", "parse_elite_level") => PsLinkProvider.ParseEliteLevel(B("report")),
                ("pslink", "parse_levels") => PsLinkProvider.ParseLevels(B("report")) is { } levels ? Tuple(levels.Left, levels.Right) : null,
                ("roccat", "_payload") => EncodedBytes(RoccatProvider.Payload(B("report")).ToArray(), "bytes"),
                ("roccat", "make_request") => EncodedBytes(RoccatProvider.MakeRequest(), "list"),
                // Python returns a plain dict {"level", "mv", "charging"}.
                ("roccat", "parse_reply") => RoccatProvider.ParseReply(B("report")) is { } roccat
                    ? new Dictionary<string, object?> { ["level"] = roccat.Level, ["mv"] = roccat.Millivolts, ["charging"] = roccat.Charging } : null,
                ("roccat", "percent_from_mv") => RoccatProvider.PercentFromMillivolts(I("mv")),
                ("scyrox", "_frame") => EncodedBytes(ScyroxProvider.Frame(B("report")).ToArray(), "bytes"),
                ("scyrox", "is_stream_end") => ScyroxProvider.IsStreamEnd(B("report")),
                ("scyrox", "make_request") => EncodedBytes(ScyroxProvider.MakeRequest(), "list"),
                ("scyrox", "parse_profile") => ScyroxProvider.ParseProfile(B("report")),
                ("semico", "_strip_id") => EncodedBytes(SemicoProvider.StripId(B("report")), "bytes"),
                ("semico", "make_request") => EncodedBytes(SemicoProvider.MakeRequest(), "list"),
                ("semico", "parse_status") => SemicoProvider.ParseStatus(B("report")) is { } semico ? Tuple(semico.Online, semico.Level) : null,
                ("vgn", "make_request") => EncodedBytes(VgnProvider.MakeRequest(), "list"),
                ("vgn", "parse_reply") => VgnProvider.ParseReply(B("report")),
                // _valid: bytes(resp[:64]) when the reply is a full frame, else None.
                ("waizowl", "_valid") => WaizowlProvider.Valid(B("resp")) ? EncodedBytes(B("resp")[..WaizowlProvider.FrameLength], "bytes") : null,
                ("waizowl", "make_frame") => EncodedBytes(WaizowlProvider.MakeFrame(B("cmd")), "bytes"),
                ("waizowl", "parse_dongle") => WaizowlProvider.ParseDongle(B("resp")),
                ("waizowl", "parse_notify") => WaizowlProvider.ParseNotify(B("resp")),
                ("waizowl", "parse_wired_notify") => WaizowlProvider.ParseWiredNotify(B("resp")),
                ("zebronics", "_strip_id") => EncodedBytes(Generic("zebronics").Normalize("level", B("report")), "bytes"),
                ("zebronics", "parse_level") => Generic("zebronics").Parse("level", B("report"))?.Level,
                _ => throw new InvalidDataException(r.Identity)
            };
            return ValueTask.FromResult(GoldenResult.Returned(result));
        }
    }

    private static GenericHidProtocolProvider Generic(string name) => new(name, new PyFake());

    private static bool TooShort(JsonElement d)
    {
        // _too_short(d) reads the dict's own input length; the C# reader reads it through caps.
        var entry = Dict(d); var fake = new PyFake { Entries = [entry] };
        return new LogitechG321Provider(fake, fake.Clock, fake).TooShort(ToInfo(entry, LogitechG321Provider.VendorId));
    }

    private static object G321Candidates(GoldenObservation r)
    {
        var raw = r.Inputs.GetProperty("infos").EnumerateArray().Select(e => e.Clone()).ToArray();
        var entries = raw.Select(Dict).ToArray(); var fake = new PyFake { Entries = entries };
        var infos = entries.Select(e => ToInfo(e, LogitechG321Provider.VendorId)).ToArray();
        var chosen = new LogitechG321Provider(fake, fake.Clock, fake).Candidates(infos);
        var selected = chosen.Select(c => raw[Array.FindIndex(infos, info => ReferenceEquals(info, c))]).ToArray();
        Assert.Empty(fake.Steps);
        // The exporter records each returned non-empty list of info dicts: the selection only.
        var lists = selected.Length == 0 ? Array.Empty<JsonElement>() : [Identity(selected.Select(Dict))];
        Assert.Equal(GoldenGroups.Canonical(r.Record.GetProperty("enumeration")), GoldenGroups.Canonical(JsonSerializer.SerializeToElement(lists)));
        return selected;
    }

    private static Dictionary<string, object?> Dict(JsonElement e) => e.EnumerateObject().ToDictionary(p => p.Name, p => p.Value.ValueKind switch
    {
        JsonValueKind.Number => (object?)p.Value.GetInt32(),
        JsonValueKind.String => p.Value.GetString(),
        JsonValueKind.Null => null,
        JsonValueKind.Object => GoldenValues.DecodeBytes(p.Value).Bytes,
        _ => throw new InvalidDataException("Unsourced info field " + p.Name)
    }, StringComparer.Ordinal);

    private static object Tuple(params object?[] values) => new Dictionary<string, object?> { ["tuple"] = values };
    private static object EncodedBytes(byte[] bytes, string pythonType) => new { hex = string.Join(" ", bytes.Select(b => b.ToString("x2"))), length = bytes.Length, python_type = pythonType };
    private static byte[] Bytes(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Null => [],
        JsonValueKind.Array => value.EnumerateArray().Select(v => checked((byte)v.GetInt32())).ToArray(),
        JsonValueKind.Object when value.TryGetProperty("tuple", out var tuple) => Bytes(tuple),
        _ => GoldenValues.DecodeBytes(value).Bytes
    };

    // Python repr of a float, so 0.0 and 0.15000000000000002 key the same on both sides.
    private static string PyFloat(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.Contains('.') || text.Contains('E') ? text : text + ".0";
    }
    private static string ConsumeKey(byte[] report, double now, JsonElement result) =>
        "consume|" + Convert.ToHexString(report) + "|" + PyFloat(now) + "|" + GoldenGroups.Canonical(result);
}
