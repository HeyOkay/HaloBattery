using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/rapoo.py + test_device_pr215_rapoo.py/test_rapoo_vt9pro.py.
// Rapoo HUB Gen2 report07 / AHUB RapooDevice.dll KBForV700DIY BD01;
// VT9Pro185A BB/B0: reporter109 USBPcap32778389 and casparas123 testbuildd5a5a5d.
// ALL passive; no writes/features/queries. OlderBB protocol isolated from Gen2.
public sealed record RapooSnapshot(IReadOnlyDictionary<string, (int Level, bool Charging, double When)> Last, IReadOnlyDictionary<ushort, byte[]> Chosen,
    IReadOnlyDictionary<ushort, int> Quiet, IReadOnlyDictionary<string, (string Name, string Kind)> Meta);
public sealed class RapooProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, (string Name, string Kind, ushort Logical)> Pids { get; } = new Dictionary<ushort, (string, string, ushort)>
    {
        [0x1413] = ("Rapoo VT7 (Gen-2)", "mouse", 0x1413), [0x4613] = ("Rapoo VT7 (Gen-2)", "mouse", 0x1413),
        [0x1924] = ("Rapoo V700DIY-98", "keyboard", 0x4824), [0x4824] = ("Rapoo V700DIY-98", "keyboard", 0x4824),
        [0x14a9] = ("Rapoo VT9 Pro V2", "mouse", 0x14a9), [0x185a] = ("Rapoo VT9 Pro", "mouse", 0x185a),
        // The VT9 Pro on its charging cable shares the receiver's icon (#109, Python 3cd834d8).
        [0x418a] = ("Rapoo VT9 Pro", "mouse", 0x185a),
        // BatteryHub src/drivers/rapoo.cpp @ 1f964ae1 (GPL-3.0, protocol reference only,
        // clean-room port; model names from Rapoo HUB's manifests): Nordic 54L VT mice that push
        // the same passive report 07 on FF00:0002 (state at byte 7, percent at byte 8). Receiver
        // and cable share one icon (the receiver id). BatteryHub tested the VT3 Max Gen 2
        // (1417 / 4617) and the VT9 Gen 2 (1414 / 4614); the rest are untested there. 1214
        // ("Rapoo Gaming Device") lists the same 13-byte FF00:0002 layout as the 1417 revision.
        // None is hardware-tested in Halo.
        [0x1410] = ("Rapoo VT0", "mouse", 0x1410), [0x4610] = ("Rapoo VT0", "mouse", 0x1410),
        [0x1420] = ("Rapoo VT0 Max", "mouse", 0x1420), [0x4620] = ("Rapoo VT0 Max", "mouse", 0x1420),
        [0x1415] = ("Rapoo VT1", "mouse", 0x1415), [0x4615] = ("Rapoo VT1", "mouse", 0x1415),
        [0x1444] = ("Rapoo VT1 Max", "mouse", 0x1444), [0x4644] = ("Rapoo VT1 Max", "mouse", 0x1444),
        [0x1422] = ("Rapoo VT2", "mouse", 0x1422), [0x4622] = ("Rapoo VT2", "mouse", 0x1422),
        [0x1423] = ("Rapoo VT2 Max", "mouse", 0x1423), [0x4623] = ("Rapoo VT2 Max", "mouse", 0x1423),
        [0x1412] = ("Rapoo VT3", "mouse", 0x1412), [0x4612] = ("Rapoo VT3", "mouse", 0x1412),
        [0x1417] = ("Rapoo VT3 Max (Gen-2)", "mouse", 0x1417), [0x4617] = ("Rapoo VT3 Max (Gen-2)", "mouse", 0x1417),
        [0x1b06] = ("Rapoo VT3 Max V2", "mouse", 0x1b06), [0x4b06] = ("Rapoo VT3 Max V2", "mouse", 0x1b06),
        [0x1411] = ("Rapoo VT3S", "mouse", 0x1411), [0x4611] = ("Rapoo VT3S", "mouse", 0x1411),
        [0x1421] = ("Rapoo VT3S Max", "mouse", 0x1421), [0x4621] = ("Rapoo VT3S Max", "mouse", 0x1421),
        [0x1416] = ("Rapoo VT7 Max", "mouse", 0x1416), [0x4616] = ("Rapoo VT7 Max", "mouse", 0x1416),
        [0x1414] = ("Rapoo VT9 (Gen-2)", "mouse", 0x1414), [0x4614] = ("Rapoo VT9 (Gen-2)", "mouse", 0x1414),
        [0x1418] = ("Rapoo VT9 Max", "mouse", 0x1418), [0x4618] = ("Rapoo VT9 Max", "mouse", 0x1418),
        [0x1214] = ("Rapoo wireless mouse", "mouse", 0x1214),
        // Older firmware with the 7-byte BB B0 status report (LegacyBbPids below), same source.
        [0x1215] = ("Rapoo VT3 Pro", "mouse", 0x1215), [0x4415] = ("Rapoo VT3 Pro", "mouse", 0x1215),
        // youmikk/X-Battery src/backends/rapoo_vt3pro.rs @ a6396a81 (GPL-3.0, facts only) names 1230
        // the VT1 PRO and replays a live passive BB B0 capture from it (91 %); BatteryHub rapoo.cpp
        // @ c46ba832 lists it in the same set from a device request (untested there). Receiver only:
        // no cable id has a capture. Untested in Halo (#970).
        [0x1230] = ("Rapoo VT1 Pro", "mouse", 0x1230),
        [0x1233] = ("Rapoo VT1 Pro Max", "mouse", 0x1233), [0x4433] = ("Rapoo VT1 Pro Max", "mouse", 0x1233),
        [0x1244] = ("Rapoo VT3 Pro Max", "mouse", 0x1244),
        [0x1200] = ("Rapoo VT9 Air", "mouse", 0x1200),
        // qu1ncky/BatteryTray src/providers/devices/passive_mice.rs @0d0cb99 (MIT; facts only, own
        // code): the VT9 Pro on another receiver / cable pair with the older BB B0 report (from
        // OpenMouse's VT9 Pro captures), the VT9 Pro V2's cable, and every other mouse Rapoo Hub drives
        // with its Nordic 54L decoder (names and ids from Rapoo Hub's hardware manifests). Same
        // report 07 on FF00:0002 as the rows above; receiver and cable share the receiver's icon, as
        // for the other VT rows (the cable id is the model's own, so both name the same model).
        // None is hardware-tested in BatteryTray or in Halo.
        [0x1205] = ("Rapoo VT9 Pro", "mouse", 0x1205), [0x4405] = ("Rapoo VT9 Pro", "mouse", 0x1205),
        [0x46a9] = ("Rapoo VT9 Pro V2", "mouse", 0x14a9),
        [0x14a1] = ("Rapoo VT0 Air Max", "mouse", 0x14a1), [0x46a1] = ("Rapoo VT0 Air Max", "mouse", 0x14a1),
        [0x144a] = ("Rapoo VT0 Max Master", "mouse", 0x144a), [0x464a] = ("Rapoo VT0 Max Master", "mouse", 0x144a),
        [0x1b0a] = ("Rapoo VT1S Max V2", "mouse", 0x1b0a), [0x4b0a] = ("Rapoo VT1S Max V2", "mouse", 0x1b0a),
        [0x146a] = ("Rapoo VT1S V2", "mouse", 0x146a), [0x466a] = ("Rapoo VT1S V2", "mouse", 0x146a),
        [0x1b12] = ("Rapoo VT2 Air Max V2", "mouse", 0x1b12), [0x4b12] = ("Rapoo VT2 Air Max V2", "mouse", 0x1b12),
        [0x1475] = ("Rapoo VT2 Max Master V2", "mouse", 0x1475), [0x4675] = ("Rapoo VT2 Max Master V2", "mouse", 0x1475),
        [0x1b09] = ("Rapoo VT2 Max V2", "mouse", 0x1b09), [0x4b09] = ("Rapoo VT2 Max V2", "mouse", 0x1b09),
        [0x1468] = ("Rapoo VT2 V2", "mouse", 0x1468), [0x4668] = ("Rapoo VT2 V2", "mouse", 0x1468),
        [0x14a4] = ("Rapoo VT2K Max", "mouse", 0x14a4), [0x46a4] = ("Rapoo VT2K Max", "mouse", 0x14a4),
        [0x1b13] = ("Rapoo VT2S Air Max V2", "mouse", 0x1b13), [0x4b13] = ("Rapoo VT2S Air Max V2", "mouse", 0x1b13),
        [0x1476] = ("Rapoo VT2S Max Master V2", "mouse", 0x1476), [0x4676] = ("Rapoo VT2S Max Master V2", "mouse", 0x1476),
        [0x1b04] = ("Rapoo VT2S Max V2", "mouse", 0x1b04), [0x4b04] = ("Rapoo VT2S Max V2", "mouse", 0x1b04),
        [0x145d] = ("Rapoo VT2S V2", "mouse", 0x145d), [0x465d] = ("Rapoo VT2S V2", "mouse", 0x145d),
        [0x1b0c] = ("Rapoo VT3 Air Max V2", "mouse", 0x1b0c), [0x4b0c] = ("Rapoo VT3 Air Max V2", "mouse", 0x1b0c),
        [0x146d] = ("Rapoo VT3 Max Master V2", "mouse", 0x146d), [0x466d] = ("Rapoo VT3 Max Master V2", "mouse", 0x146d),
        [0x14a5] = ("Rapoo VT3 Pro V2", "mouse", 0x14a5), [0x46a5] = ("Rapoo VT3 Pro V2", "mouse", 0x14a5),
        [0x1462] = ("Rapoo VT3 V2", "mouse", 0x1462), [0x4662] = ("Rapoo VT3 V2", "mouse", 0x1462),
        [0x14a2] = ("Rapoo VT3S Air Max", "mouse", 0x14a2), [0x46a2] = ("Rapoo VT3S Air Max", "mouse", 0x14a2),
        [0x1b0d] = ("Rapoo VT3S Air Max V2", "mouse", 0x1b0d), [0x4b0d] = ("Rapoo VT3S Air Max V2", "mouse", 0x1b0d),
        [0x144b] = ("Rapoo VT3S Max Master", "mouse", 0x144b), [0x464b] = ("Rapoo VT3S Max Master", "mouse", 0x144b),
        [0x146e] = ("Rapoo VT3S Max Master V2", "mouse", 0x146e), [0x466e] = ("Rapoo VT3S Max Master V2", "mouse", 0x146e),
        [0x1b07] = ("Rapoo VT3S Max V2", "mouse", 0x1b07), [0x4b07] = ("Rapoo VT3S Max V2", "mouse", 0x1b07),
        [0x14a6] = ("Rapoo VT3S Pro V2", "mouse", 0x14a6), [0x46a6] = ("Rapoo VT3S Pro V2", "mouse", 0x14a6),
        [0x1464] = ("Rapoo VT3S V2", "mouse", 0x1464), [0x4664] = ("Rapoo VT3S V2", "mouse", 0x1464),
        [0x1b14] = ("Rapoo VT4 Air Max V2", "mouse", 0x1b14), [0x4b14] = ("Rapoo VT4 Air Max V2", "mouse", 0x1b14),
        [0x1477] = ("Rapoo VT4 Max Master V2", "mouse", 0x1477), [0x4677] = ("Rapoo VT4 Max Master V2", "mouse", 0x1477),
        [0x1b03] = ("Rapoo VT4 Max V2", "mouse", 0x1b03), [0x4b03] = ("Rapoo VT4 Max V2", "mouse", 0x1b03),
        [0x145b] = ("Rapoo VT4 V2", "mouse", 0x145b), [0x465b] = ("Rapoo VT4 V2", "mouse", 0x145b),
        [0x1451] = ("Rapoo VT6", "mouse", 0x1451), [0x4651] = ("Rapoo VT6", "mouse", 0x1451),
        [0x1452] = ("Rapoo VT6 Max", "mouse", 0x1452), [0x4652] = ("Rapoo VT6 Max", "mouse", 0x1452),
        [0x1b0e] = ("Rapoo VT7 Air Max V2", "mouse", 0x1b0e), [0x4b0e] = ("Rapoo VT7 Air Max V2", "mouse", 0x1b0e),
        [0x1470] = ("Rapoo VT7 Max Master V2", "mouse", 0x1470), [0x4670] = ("Rapoo VT7 Max Master V2", "mouse", 0x1470),
        [0x1b05] = ("Rapoo VT7 Max V2", "mouse", 0x1b05), [0x4b05] = ("Rapoo VT7 Max V2", "mouse", 0x1b05),
        [0x14a7] = ("Rapoo VT7 Pro V2", "mouse", 0x14a7), [0x46a7] = ("Rapoo VT7 Pro V2", "mouse", 0x14a7),
        [0x1460] = ("Rapoo VT7 V2", "mouse", 0x1460), [0x4660] = ("Rapoo VT7 V2", "mouse", 0x1460),
        [0x1b0f] = ("Rapoo VT7S Air Max V2", "mouse", 0x1b0f), [0x4b0f] = ("Rapoo VT7S Air Max V2", "mouse", 0x1b0f),
        [0x1471] = ("Rapoo VT7S Max Master V2", "mouse", 0x1471), [0x4671] = ("Rapoo VT7S Max Master V2", "mouse", 0x1471),
        [0x1b02] = ("Rapoo VT7S Max V2", "mouse", 0x1b02), [0x4b02] = ("Rapoo VT7S Max V2", "mouse", 0x1b02),
        [0x14a8] = ("Rapoo VT7S Pro V2", "mouse", 0x14a8), [0x46a8] = ("Rapoo VT7S Pro V2", "mouse", 0x14a8),
        [0x1459] = ("Rapoo VT7S V2", "mouse", 0x1459), [0x4659] = ("Rapoo VT7S V2", "mouse", 0x1459),
        [0x1b15] = ("Rapoo VT8 Air Max V2", "mouse", 0x1b15), [0x4b15] = ("Rapoo VT8 Air Max V2", "mouse", 0x1b15),
        [0x1478] = ("Rapoo VT8 Max Master V2", "mouse", 0x1478), [0x4678] = ("Rapoo VT8 Max Master V2", "mouse", 0x1478),
        [0x1b0b] = ("Rapoo VT8 Max V2", "mouse", 0x1b0b), [0x4b0b] = ("Rapoo VT8 Max V2", "mouse", 0x1b0b),
        [0x146c] = ("Rapoo VT8 V2", "mouse", 0x146c), [0x466c] = ("Rapoo VT8 V2", "mouse", 0x146c),
        [0x1b10] = ("Rapoo VT9 Air Max V2", "mouse", 0x1b10), [0x4b10] = ("Rapoo VT9 Air Max V2", "mouse", 0x1b10),
        [0x1473] = ("Rapoo VT9 Max Master V2", "mouse", 0x1473), [0x4673] = ("Rapoo VT9 Max Master V2", "mouse", 0x1473),
        [0x1b08] = ("Rapoo VT9 Max V2", "mouse", 0x1b08), [0x4b08] = ("Rapoo VT9 Max V2", "mouse", 0x1b08),
        [0x1466] = ("Rapoo VT9 V2", "mouse", 0x1466), [0x4666] = ("Rapoo VT9 V2", "mouse", 0x1466),
        [0x1b11] = ("Rapoo VT9S Air Max V2", "mouse", 0x1b11), [0x4b11] = ("Rapoo VT9S Air Max V2", "mouse", 0x1b11),
        [0x1474] = ("Rapoo VT9S Max Master V2", "mouse", 0x1474), [0x4674] = ("Rapoo VT9S Max Master V2", "mouse", 0x1474),
        [0x1b01] = ("Rapoo VT9S Max V2", "mouse", 0x1b01), [0x4b01] = ("Rapoo VT9S Max V2", "mouse", 0x1b01),
        [0x14aa] = ("Rapoo VT9S Pro V2", "mouse", 0x14aa), [0x46aa] = ("Rapoo VT9S Pro V2", "mouse", 0x14aa),
        [0x1453] = ("Rapoo VT9S V2", "mouse", 0x1453), [0x4653] = ("Rapoo VT9S V2", "mouse", 0x1453)
    };
    /// <summary>Ids whose firmware pushes the 7-byte BB B0 status report instead of report 07
    /// (BatteryHub rapoo.cpp / rapoo_protocol.h @ 1f964ae1: VT3 Pro, the VT1 Pro Max from its
    /// owner's USB captures, the VT3 Pro Max from zbndev/rapoo_battery, the VT9 Air from
    /// wjyugutou/mouse_tool; the 1205 / 4405 VT9 Pro from BatteryTray passive_mice.rs @0d0cb99; the
    /// 1230 VT1 Pro from X-Battery rapoo_vt3pro.rs @ a6396a81). Only these ids get that parser, and
    /// only on <see cref="LegacyBbCandidates"/>.</summary>
    public static IReadOnlySet<ushort> LegacyBbPids { get; } = new HashSet<ushort> { 0x1215, 0x4415, 0x1230, 0x1233, 0x4433, 0x1244, 0x1200, 0x1205, 0x4405 };
    /// <summary>Input report length (report id included) of the BB B0 status collection.</summary>
    public const int LegacyBbLength = 7;
    /// <summary>
    /// The collections the BB B0 report is listened on for the <see cref="LegacyBbPids"/>: FF00:0002
    /// only, each path once, never the FF00:000E command or FF0B:0104 firmware collections. The VT1
    /// Pro receiver lists FF00:0002 twice (7-byte and 10-byte reports; X-Battery rapoo_vt3pro.rs
    /// @ a6396a81, BatteryHub rapoo.cpp @ c46ba832 both take the BB report from the 7-byte one), so
    /// when Windows says one has 7-byte input reports only those are kept. With no length known
    /// every FF00:0002 path stays, in enumeration order (the poll then listens on all of them).
    /// </summary>
    public static IReadOnlyList<HidDeviceInfo> LegacyBbCandidates(IReadOnlyList<HidDeviceInfo> infos, Func<HidDeviceInfo, int?>? inputLength = null)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var mine = new List<HidDeviceInfo>();
        foreach (var d in infos) if (d.UsagePage == 0xff00 && d.Usage == 2 && seen.Add(Convert.ToHexString(d.Path))) mine.Add(d);
        if (mine.Count < 2 || inputLength is null) return mine;
        var seven = mine.Where(d => inputLength(d) == LegacyBbLength).ToArray();
        return seven.Length != 0 ? seven : mine;
    }
    /// <summary>BB B0 mode dpi-lo dpi-hi state percent: state 1 = on battery, 2 = charging; any
    /// other state (0 = transition) or a level above 100 (older firmware sends 7F while charging)
    /// is not a reading.</summary>
    public static (int Level, bool Charging)? ParseLegacyBb(ReadOnlySpan<byte> r) =>
        r.Length < 7 || r[0] != 0xbb || r[1] != 0xb0 || r[5] is not (1 or 2) || r[6] > 100 ? null : (r[6], r[5] == 2);
    public const ushort Vt9ProReceiver = 0x185a, Vt9ProCable = 0x418a;
    /// <summary>VT9 Pro paths listened to per poll, shared by the receiver (185a) and the cable
    /// (418a). Each path is 16 reads of 250 ms (~4 s), so a budget per id let one poll block ~24 s
    /// with both enumerated; one shared budget keeps a poll to ~12 s. Python's comment sizes its
    /// budget for one id inside its 20 s deadline but gives each id its own; this is the deliberate
    /// fix. While the cable is enumerated the receiver leaves one path for it.</summary>
    public const int Vt9MaxPathsPerPoll = 3;
    private static bool IsVt9Pro(ushort pid) => pid is Vt9ProReceiver or Vt9ProCable;
    /// <summary>
    /// rapoo.py vt9pro_candidates (#109, Python 1122545d): the VT9 Pro's vendor collections on
    /// interface 1 by exact path, never folded by usage (Windows lists ff00:0002 twice), the
    /// two known usages in order 0002, 000e.
    /// </summary>
    public static IReadOnlyList<HidDeviceInfo> Vt9ProCandidates(IReadOnlyList<HidDeviceInfo> infos, ushort pid)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var mine = new List<HidDeviceInfo>();
        foreach (var d in infos)
        {
            if (d.ProductId != pid || d.VendorId != 0x24ae || d.InterfaceNumber != 1 || d.UsagePage != 0xff00 || d.Usage is not (2 or 14)) continue;
            if (!seen.Add(Convert.ToHexString(d.Path))) continue;
            mine.Add(d);
        }
        return mine.OrderBy(d => d.Usage == 2 ? 0 : 1).ToArray();
    }
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    private readonly Dictionary<ushort, byte[]> chosen = [];
    private readonly Dictionary<ushort, int> quiet = [];
    private readonly Dictionary<string, (string Name, string Kind)> meta = new(StringComparer.Ordinal);
    public string Name => "rapoo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <param name="caps">Read-only collection metadata (zero-access open and HidP_GetCaps, nothing
    /// sent to the device), used only to tell the BB report's two FF00:0002 collections apart.</param>
    public RapooProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? BatteryHubHid.DefaultCaps(transport); }
    private int? InputLength(HidDeviceInfo d) => caps is null ? null : HidReportLengthLookup.For(caps).ReportLength(d.Path, HidReportField.Input);
    public RapooSnapshot SnapshotState() => new(new Dictionary<string, (int, bool, double)>(last, StringComparer.Ordinal), chosen.ToDictionary(p => p.Key, p => p.Value.ToArray()), new Dictionary<ushort, int>(quiet), new Dictionary<string, (string, string)>(meta, StringComparer.Ordinal));
    private void Restore(RapooSnapshot before) { last.Clear(); foreach (var p in before.Last) last[p.Key] = p.Value; chosen.Clear(); foreach (var p in before.Chosen) chosen[p.Key] = p.Value.ToArray(); quiet.Clear(); foreach (var p in before.Quiet) quiet[p.Key] = p.Value; meta.Clear(); foreach (var p in before.Meta) meta[p.Key] = p.Value; }
    public static (int Level, bool Charging)? ParseVt9Pro(ReadOnlySpan<byte> r)
    {
        if (r.Length is < 7 or > 64 || r[0] != 0xbb || r[1] != 0xb0 || r[4] != 3 || r[5] is not (1 or 2) || r[6] > 100) return null;
        foreach (byte value in r[7..]) if (value != 0) return null; return (r[6], r[5] == 2);
    }
    public static (int Level, bool Charging)? ParseBd(ReadOnlySpan<byte> r) => r.Length <= 8 || r[0] != 0xbd || r[1] != 1 || r[7] is not (1 or 2) || r[8] > 100 ? null : (r[8], r[7] == 2);
    /// <summary>
    /// Report 07 (Nordic 54L VT mice; BatteryTray passive_mice.rs @0d0cb99, after Rapoo Hub's
    /// decoder): byte 1's low nibble is the link (0 receiver, 1 Bluetooth, 2 cable), byte 7 the
    /// state (1 on battery, 2 or 3 charging), byte 8 the percent, where 0 means the mouse has not
    /// measured yet (no level, not an empty battery). A receiver's 19-byte report whose byte 18 has
    /// bit 7 clear says the mouse is not linked, so its level byte is not current: no reading.
    /// The keyboard's BD 01 report keeps its own rules (<see cref="ParseBd"/>).
    /// </summary>
    public static (int? Level, bool Charging)? ParseReport(ReadOnlySpan<byte> r)
    {
        if (r.Length != 0 && r[0] == 0xbd) return ParseBd(r) is { } bd ? (bd.Level, bd.Charging) : null;
        if (r.Length <= 8 || r[0] != 7 || r[7] is not (1 or 2 or 3) || r[8] > 100 || ReceiverSaysUnlinked(r)) return null;
        return (r[8] == 0 ? null : r[8], r[7] != 1);
    }
    /// <summary>The receiver's 19-byte report 07 with bit 7 of byte 18 clear: no mouse linked.
    /// Only on the receiver link (low nibble of byte 1 is 0); on the cable byte 18 is 0 and means
    /// nothing.</summary>
    public static bool ReceiverSaysUnlinked(ReadOnlySpan<byte> r) => r.Length == 19 && r[0] == 7 && (r[1] & 0x0f) == 0 && (r[18] & 0x80) == 0;
    /// <summary>Bytes 13-14 of a report 07 of 15 bytes or more: the paired mouse's own (cable)
    /// product id, little-endian (BatteryTray passive_mice.rs @0d0cb99; a VT3 Max receiver sends
    /// 17 46 = 4617, its own cable id).</summary>
    public static ushort? PairedMouse(ReadOnlySpan<byte> r) => r.Length >= 15 && r[0] == 7 && (r[13] | r[14]) != 0 ? (ushort)(r[13] | r[14] << 8) : null;
    /// <summary>The model a paired-mouse id names, only when it is the cable id of a report-07
    /// mouse row (not a receiver id, the keyboard, an older BB-report mouse or the VT9 Pro).</summary>
    public static string? PairedMouseName(ushort? id) => id is ushort m && Pids.TryGetValue(m, out var e) && e.Logical != m && e.Kind == "mouse" && !LegacyBbPids.Contains(m) && !IsVt9Pro(m) ? e.Name : null;
    private static (int? Level, bool Charging)? Widen((int Level, bool Charging)? value) => value is { } v ? (v.Level, v.Charging) : null;
    public static (int Rank, int Order) CandidateRank(HidDeviceInfo d) => d.UsagePage == 0xff00 ? d.Usage == 2 ? (0, 0) : d.Usage == 14 ? (0, 1) : (1, 0) : (2, 0);
    public static IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos)
    {
        var seen = new HashSet<(ushort, ushort)>(); var output = new List<HidDeviceInfo>();
        foreach (var d in infos) { if (d.UsagePage == 1 && d.Usage is 2 or 6 || !seen.Add((d.UsagePage, d.Usage))) continue; output.Add(d); }
        return output.OrderBy(d => CandidateRank(d).Rank).ThenBy(d => CandidateRank(d).Order).ToArray();
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public Task<(int? Level, bool Charging)?> ListenAsync(byte[] path, int attempts = 12, bool vt9Pro = false, CancellationToken cancellationToken = default) => Guarded(async () => await Listen(path, attempts, vt9Pro, cancellationToken).ConfigureAwait(false) is { } got ? ((int?, bool)?)(got.Level, got.Charging) : null, cancellationToken);
    private async Task<(int? Level, bool Charging, ushort? Mouse)?> Listen(byte[] path, int attempts, bool vt9Pro, CancellationToken token, bool legacyBb = false)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested(); var r = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                var reading = vt9Pro ? Widen(ParseVt9Pro(r)) : legacyBb ? Widen(ParseLegacyBb(r)) : ParseReport(r);
                diagnostics.Add("    report: " + string.Join(" ", r.Take(12).Select(b => b.ToString("x2"))) + (reading is not null ? "" : !vt9Pro && !legacyBb && ReceiverSaysUnlinked(r) ? "  (the receiver says no mouse is linked)" : "  (not a battery shape)"));
                // PairedMouse needs a report 07, so the VT9 Pro's and the older mice's BB frames carry none
                if (reading is { } got) return (got.Level, got.Charging, PairedMouse(r));
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            }
            diagnostics.Add($"    nothing in ~{attempts * .25:F1} s (device off, or another collection)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x24ae); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var found = new Dictionary<string, List<(int? Level, bool Charging, string Name, string Kind, bool Paired)>>(StringComparer.Ordinal);
        bool cableSeen = false, receiverSeen = false; var vt9Heard = new Dictionary<ushort, (int? Level, bool Charging)>();
        int vt9PathsLeft = Vt9MaxPathsPerPoll; bool cableEnumerated = Vt9ProCandidates(infos, Vt9ProCable).Count != 0;
        foreach (var item in Pids)
        {
            ushort pid = item.Key; bool vt9 = IsVt9Pro(pid), legacy = LegacyBbPids.Contains(pid);
            var mine = vt9 ? Vt9ProCandidates(infos, pid).ToArray() : infos.Where(d => d.ProductId == pid).ToArray();
            if (pid == Vt9ProCable) cableSeen = mine.Length != 0;
            if (pid == Vt9ProReceiver) receiverSeen = mine.Length != 0;
            if (mine.Length == 0) { if (pid == Vt9ProReceiver) { last.Remove("rapoo:185a"); chosen.Remove(pid); quiet.Remove(pid); } continue; }
            // TryAdd: the name stored with the last level (below) stays for the greyed reading
            string key = $"rapoo:{item.Value.Logical:x4}"; meta.TryAdd(key, (item.Value.Name, item.Value.Kind)); diagnostics.Add($"[Rapoo] pid={pid:x4} '{item.Value.Name}' '{(mine[0].Product ?? "").Trim()}'");
            var order = vt9 ? mine : legacy ? LegacyBbCandidates(mine, InputLength).ToArray() : Candidates(mine).ToArray(); chosen.TryGetValue(pid, out var knownPath); if (knownPath is { Length: > 0 }) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(knownPath)).ToArray();
            if (legacy && order.Length == 0) { diagnostics.Add("  no FF00:0002 collection (where the BB status report comes)"); continue; }
            // VT9_PRO_MAX_PATHS = MAX_CANDIDATES = 3 (0002 twice + 000e, #109)
            int silence = quiet.GetValueOrDefault(pid); bool deep = knownPath is null && (silence == 0 || silence % 5 == 0); int paths = deep ? 3 : 1;
            // Two FF00:0002 paths with no 7-byte one identified: listen on each every poll, so the one
            // enumerated second is never left out of the quiet polls.
            if (legacy && knownPath is null && order.Length > 1 && InputLength(order[0]) != LegacyBbLength) paths = Math.Max(paths, Math.Min(order.Length, 3));
            if (vt9) paths = Math.Min(paths, vt9PathsLeft - (pid == Vt9ProReceiver && cableEnumerated ? 1 : 0));
            var budget = order.Take(Math.Max(paths, 0)).ToArray();
            if (budget.Length == 0) { diagnostics.Add("  VT9 Pro listening budget spent this poll"); continue; }
            if (vt9) vt9PathsLeft -= budget.Length;
            (int? Level, bool Charging, ushort? Mouse)? got = null;
            for (int n = 0; n < budget.Length; n++)
            {
                var d = budget[n]; diagnostics.Add($"  listening on iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}" + (legacy ? $" input={InputLength(d)?.ToString() ?? "unknown"}" : ""));
                got = await Listen(d.Path, vt9 ? 16 : n == 0 ? 12 : 4, vt9, token, legacy).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                if (got is null) continue; chosen[pid] = d.Path.ToArray(); break;
            }
            if (got is { } reading)
            {
                quiet[pid] = 0; if (vt9) vt9Heard[pid] = (reading.Level, reading.Charging);
                // The report names the paired mouse (bytes 13-14): its model names the icon; the
                // key stays the receiver's, so history and settings don't move.
                string? paired = PairedMouseName(reading.Mouse); string name = paired ?? item.Value.Name;
                if (paired is not null && paired != item.Value.Name) diagnostics.Add($"  the report names the paired mouse {reading.Mouse:x4}: '{paired}'");
                if (!found.TryGetValue(key, out var rows)) found[key] = rows = []; rows.Add((reading.Level, reading.Charging, name, item.Value.Kind, paired is not null));
            }
            else { quiet[pid] = silence + 1; diagnostics.Add(last.ContainsKey(key) ? "  nothing heard; keeping the last level, greyed out" : "  nothing heard yet and no earlier level"); }
        }
        // The charging cable (418a) may push nothing at all: its presence is the charging
        // signal. When the cable itself sends a valid frame, its own level and state win
        // (#109, review on #685; Python 4f3896f3, abb3ff73).
        const string Vt9Key = "rapoo:185a";
        if (cableSeen)
        {
            var label = meta.GetValueOrDefault(Vt9Key, (Name: "Rapoo VT9 Pro", Kind: "mouse"));
            if (vt9Heard.TryGetValue(Vt9ProCable, out var cable))
            {
                found[Vt9Key] = [(cable.Level, cable.Charging, label.Name, label.Kind, false)];
                diagnostics.Add($"[Rapoo] 418a on the cable answered: {cable.Level}%{(cable.Charging ? " charging" : ", not charging")}");
            }
            else if (vt9Heard.TryGetValue(Vt9ProReceiver, out var receiver))
            {
                found[Vt9Key] = [(receiver.Level, true, label.Name, label.Kind, false)];
                diagnostics.Add("[Rapoo] 418a on the cable, silent: charging");
            }
            else
            {
                bool known = last.TryGetValue(Vt9Key, out var previous);
                found[Vt9Key] = [(known ? previous.Level : null, true, label.Name, label.Kind, false)];
                diagnostics.Add("[Rapoo] 418a on the cable: charging" + (known ? " with the last level" : ", no level yet"));
            }
        }
        var output = new List<DeviceStatus>();
        foreach (var item in found)
        {
            // one device over two ids: a reading that reports charging wins
            var reading = item.Value.OrderBy(r => !r.Charging).First(); double when = clock.UnixSeconds; token.ThrowIfCancellationRequested();
            // The last level and the name it is shown under are one pair (meta holds the name of the
            // reading that left the level). A report that names another paired mouse means the
            // receiver was re-paired: the old mouse's level is dropped even when the new one has
            // no number yet, or a greyed row would show it under the new mouse's name (PR #829
            // review). A report without a known paired id can't tell, so it keeps the level.
            if (last.ContainsKey(item.Key) && meta.TryGetValue(item.Key, out var held) && item.Value.FirstOrDefault(r => r.Paired && r.Name != held.Name) is { Paired: true } other)
            {
                last.Remove(item.Key); diagnostics.Add($"[Rapoo] {item.Key}: the receiver now names '{other.Name}', not '{held.Name}': the last level was that mouse's, dropped");
            }
            if (reading.Level is int level) { last[item.Key] = (level, reading.Charging, when); meta[item.Key] = (reading.Name, reading.Kind); }
            output.Add(new(item.Key, reading.Name, reading.Level, reading.Charging, true, Name, Kind: reading.Kind));
        }
        double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        foreach (var item in last)
        {
            if (found.ContainsKey(item.Key)) continue;
            // The VT9 Pro's receiver only forwards a frame while the mouse is awake: its last
            // level is kept for as long as the receiver is plugged in (#109, Python 4f3896f3).
            if (item.Key == Vt9Key) { if (!receiverSeen) continue; }
            else if (now - item.Value.When >= 300) continue;
            var label = meta.GetValueOrDefault(item.Key, (Name: "Rapoo device", Kind: "mouse"));
            // A mouse that stopped answering is asleep or off, not on a charger: its last
            // reading keeps the level, never the charging flag (#109; providers/rapoo.py #569).
            output.Add(new(item.Key, label.Name, item.Value.Level, false, false, Name, Kind: label.Kind, WakeOnInput: true, Asleep: true));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
