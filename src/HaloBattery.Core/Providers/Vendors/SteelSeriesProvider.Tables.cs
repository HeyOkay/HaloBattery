namespace HaloBattery.Core.Providers.Vendors;

// Identity/wire authority: immutable providers/steelseries.py and tests/test_steelseries.py,
// test_steelseries_aerox.py, test_steelseries_ranges.py and test_edge_parsers.py.
// Named sources: Sapd/HeadsetControl 62e361b085d7716805a3bf524bc9cca3761e0e15,
// lib/devices/steelseries_arctis_{nova_7,nova_5,7_plus,gamebuds,1,7,9,pro_wireless,nova_pro_wireless}.hpp;
// torvalds/linux fe2ec83746e501645709761605c2464a44fd2929,
// drivers/hid/hid-steelseries-arctis.c:144-150,183-198; yurtemre7/steel-mouse;
// flozz/rivalcfg devices/aerox{3,5,9}_wireless_{wired,wireless}.py;
// alloyctl and gort818/aerox3-wireless captures (receiver D2, never silent wired92).
// Pro Wireless zero-report-ID fallback is sourced from confirmed upstream PR389.
public enum SteelSeriesParser { Nova7, Nova7Discrete, Nova5, Arctis7Plus, GameBuds, Rival3, Aerox3, Aerox3Wired, AeroxGen2, AeroxGen2Wired }
public enum SteelSeriesClassicExchange { Arctis1, Arctis7_2018, Arctis7, Arctis9, ProWireless, NovaPro, NovaProOmni }
public sealed record SteelSeriesModel(string Name, SteelSeriesParser Parser);
public sealed record SteelSeriesClassicModel(string Name, int[] Interfaces, ushort? UsagePage, SteelSeriesClassicExchange Exchange);
public sealed record SteelSeriesMouseExchange(byte[] Request, byte Echo);
public delegate byte[]? SteelSeriesAsk(byte[] request, Func<byte[], bool> accept);

public sealed partial class SteelSeriesProvider
{
    public const ushort VendorId = 0x1038;
    public const ushort VendorUsagePage = 0xffc0;
    public const int Interface = 3;
    public static byte[] Request() => [0, 0xb0];
    public static byte[] MouseRequest() => [0, 0xaa, 1];
    public static byte[] AeroxRequest() => [0, 0xd2];
    /// <summary>The same battery command without the 0x40 wireless flag, which a mouse on its USB cable
    /// answers (rivalcfg aerox*_wireless_wired, via qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99).</summary>
    public static byte[] AeroxWiredRequest() => [0, 0x92];
    public static byte[] NovaProRequest() => [6, 0xb0];
    public static byte[] NovaProOmniRequest() { var r = new byte[64]; r[0] = 1; r[1] = 0xb0; return r; }
    public static IReadOnlyDictionary<ushort, SteelSeriesModel> Models { get; } = new Dictionary<ushort, SteelSeriesModel>
    {
        [0x22a1] = new("Arctis Nova 7", SteelSeriesParser.Nova7),
        [0x2202] = new("Arctis Nova 7", SteelSeriesParser.Nova7Discrete),
        [0x227e] = new("Arctis Nova 7 Gen 2", SteelSeriesParser.Nova7),
        [0x2206] = new("Arctis Nova 7x", SteelSeriesParser.Nova7Discrete),
        [0x2258] = new("Arctis Nova 7x", SteelSeriesParser.Nova7),
        [0x229e] = new("Arctis Nova 7x", SteelSeriesParser.Nova7),
        [0x22ad] = new("Arctis Nova 7x", SteelSeriesParser.Nova7),
        [0x22a4] = new("Arctis Nova 7X", SteelSeriesParser.Nova7Discrete),
        [0x22a5] = new("Arctis Nova 7X", SteelSeriesParser.Nova7),
        [0x223a] = new("Arctis Nova 7 Diablo IV", SteelSeriesParser.Nova7Discrete),
        [0x22a9] = new("Arctis Nova 7 Diablo IV", SteelSeriesParser.Nova7),
        [0x227a] = new("Arctis Nova 7 WoW Edition", SteelSeriesParser.Nova7Discrete),
        [0x2232] = new("Arctis Nova 5", SteelSeriesParser.Nova5),
        [0x2253] = new("Arctis Nova 5X", SteelSeriesParser.Nova5),
        [0x220a] = new("Arctis Nova 7P", SteelSeriesParser.Nova7Discrete),
        [0x22a7] = new("Arctis Nova 7P", SteelSeriesParser.Nova7),
        [0x2298] = new("Arctis Nova 7P", SteelSeriesParser.Nova7),
        [0x2269] = new("Arctis Nova 3P Wireless", SteelSeriesParser.Nova5),
        [0x226d] = new("Arctis Nova 3X Wireless", SteelSeriesParser.Nova5),
        [0x220e] = new("Arctis 7+", SteelSeriesParser.Arctis7Plus),
        [0x2212] = new("Arctis 7+ PS5", SteelSeriesParser.Arctis7Plus),
        [0x2216] = new("Arctis 7+ Xbox", SteelSeriesParser.Arctis7Plus),
        [0x2236] = new("Arctis 7+ Destiny", SteelSeriesParser.Arctis7Plus),
        [0x230a] = new("Arctis GameBuds", SteelSeriesParser.GameBuds),
        [0x2317] = new("Arctis GameBuds X", SteelSeriesParser.GameBuds),
    };
    public static IReadOnlyDictionary<ushort, SteelSeriesModel> MouseModels { get; } = new Dictionary<ushort, SteelSeriesModel>
    {
        [0x1830] = new("SteelSeries Rival 3 Wireless", SteelSeriesParser.Rival3),
        [0x1872] = new("SteelSeries Rival 3 Wireless Gen 2", SteelSeriesParser.Rival3),
        [0x1838] = new("SteelSeries Aerox 3 Wireless", SteelSeriesParser.Aerox3),
        [0x1878] = new("SteelSeries Aerox 3 Wireless CS2 Dragon Lore", SteelSeriesParser.Aerox3),
        [0x1852] = new("SteelSeries Aerox 5 Wireless", SteelSeriesParser.Aerox3),
        [0x185c] = new("SteelSeries Aerox 5 Wireless Destiny 2 Edition", SteelSeriesParser.Aerox3),
        [0x1860] = new("SteelSeries Aerox 5 Wireless Diablo IV Edition", SteelSeriesParser.Aerox3),
        [0x1858] = new("SteelSeries Aerox 9 Wireless", SteelSeriesParser.Aerox3),
        [0x1874] = new("SteelSeries Aerox 9 Wireless WOW Edition", SteelSeriesParser.Aerox3),
        // qu1ncky/BatteryTray src/providers/steelseries.rs @0d0cb99 (MIT; facts only, own C#; after flozz/rivalcfg):
        // the Prime receivers take the Aerox D2 exchange, every cable id the same command without the wireless
        // flag (92, echo 92), the Rival 650 the Rival 3's AA 01 on its FFC0 collection (interface 0). Each cable id
        // keeps its own key and icon. The Aerox 3 Wireless Gen 2 answers [echo, status, level %] (an owner's log in
        // rivalcfg issue 276). Untested on hardware there and in Halo; the cables' FFC0:0001 collection is assumed.
        [0x183a] = new("SteelSeries Aerox 3 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x187a] = new("SteelSeries Aerox 3 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1854] = new("SteelSeries Aerox 5 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x185e] = new("SteelSeries Aerox 5 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1862] = new("SteelSeries Aerox 5 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x185a] = new("SteelSeries Aerox 9 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1876] = new("SteelSeries Aerox 9 Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1840] = new("SteelSeries Prime Wireless", SteelSeriesParser.Aerox3),
        [0x1842] = new("SteelSeries Prime Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1848] = new("SteelSeries Prime Mini Wireless", SteelSeriesParser.Aerox3),
        [0x184a] = new("SteelSeries Prime Mini Wireless (wired)", SteelSeriesParser.Aerox3Wired),
        [0x1890] = new("SteelSeries Aerox 3 Wireless Gen 2", SteelSeriesParser.AeroxGen2),
        [0x1892] = new("SteelSeries Aerox 3 Wireless Gen 2 (wired)", SteelSeriesParser.AeroxGen2Wired),
        [0x1726] = new("SteelSeries Rival 650 Wireless", SteelSeriesParser.Rival3),
        [0x172b] = new("SteelSeries Rival 650 Wireless (wired)", SteelSeriesParser.Rival3),
    };
    public static IReadOnlyDictionary<ushort, SteelSeriesMouseExchange> MouseExchanges { get; } = new Dictionary<ushort, SteelSeriesMouseExchange>
    {
        [0x1838] = new(AeroxRequest(), 0xd2),
        [0x1878] = new(AeroxRequest(), 0xd2),
        [0x1852] = new(AeroxRequest(), 0xd2),
        [0x185c] = new(AeroxRequest(), 0xd2),
        [0x1860] = new(AeroxRequest(), 0xd2),
        [0x1858] = new(AeroxRequest(), 0xd2),
        [0x1874] = new(AeroxRequest(), 0xd2),
        [0x1840] = new(AeroxRequest(), 0xd2),
        [0x1848] = new(AeroxRequest(), 0xd2),
        [0x1890] = new(AeroxRequest(), 0xd2),
        [0x183a] = new(AeroxWiredRequest(), 0x92),
        [0x187a] = new(AeroxWiredRequest(), 0x92),
        [0x1854] = new(AeroxWiredRequest(), 0x92),
        [0x185e] = new(AeroxWiredRequest(), 0x92),
        [0x1862] = new(AeroxWiredRequest(), 0x92),
        [0x185a] = new(AeroxWiredRequest(), 0x92),
        [0x1876] = new(AeroxWiredRequest(), 0x92),
        [0x1842] = new(AeroxWiredRequest(), 0x92),
        [0x184a] = new(AeroxWiredRequest(), 0x92),
        [0x1892] = new(AeroxWiredRequest(), 0x92),
    };
    public static IReadOnlyDictionary<ushort, SteelSeriesClassicModel> ClassicModels { get; } = new Dictionary<ushort, SteelSeriesClassicModel>
    {
        [0x12b3] = new("Arctis 1 Wireless", [3], 0xff43, SteelSeriesClassicExchange.Arctis1),
        [0x12b6] = new("Arctis 1 Wireless Xbox", [3], 0xff43, SteelSeriesClassicExchange.Arctis1),
        [0x12d7] = new("Arctis 7X", [3], 0xff43, SteelSeriesClassicExchange.Arctis1),
        [0x12d5] = new("Arctis 7P", [3], 0xff43, SteelSeriesClassicExchange.Arctis1),
        [0x12ad] = new("Arctis 7", [5], null, SteelSeriesClassicExchange.Arctis7_2018),
        [0x1260] = new("Arctis 7", [5], null, SteelSeriesClassicExchange.Arctis7),
        [0x1252] = new("Arctis Pro Wireless 2019", [5], null, SteelSeriesClassicExchange.Arctis7),
        [0x12c2] = new("Arctis 9", [0], null, SteelSeriesClassicExchange.Arctis9),
        // 12C4: a later Arctis 9 hardware revision, read with the same 00 20 exchange on interface 0 (HeadsetControl
        // lib/devices/steelseries_arctis_9.hpp at 34831c9a, "reported, not verified on hardware"; also qu1ncky/
        // BatteryTray src/providers/headset.rs @0d0cb99, MIT). Untested there and here.
        [0x12c4] = new("Arctis 9", [0], null, SteelSeriesClassicExchange.Arctis9),
        [0x1290] = new("Arctis Pro Wireless", [0], null, SteelSeriesClassicExchange.ProWireless),
        [0x12e0] = new("Arctis Nova Pro Wireless", [3, 4], null, SteelSeriesClassicExchange.NovaPro),
        [0x12e5] = new("Arctis Nova Pro Wireless X", [3, 4], null, SteelSeriesClassicExchange.NovaPro),
        // 225D: another Arctis Nova Pro Wireless base station, read with the same 06 B0 status request by
        // BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) src/drivers/steelseries.cpp at 1f964ae1,
        // whose README marks the battery reading hardware-tested. Protocol reference only; Halo has not tested it.
        [0x225d] = new("Arctis Nova Pro Wireless", [3, 4], null, SteelSeriesClassicExchange.NovaPro),
        // 2290: Arctis Nova Pro Omni GameHub. 01 B0 status block on the interface-3 FFC0 collection, read as BatteryHub
        // src/drivers/steelseries_elite.cpp at 1f964ae1 does (PollSteelSeriesOmni, after elegos/Linux-Arctis-Manager;
        // also HeadsetControl lib/devices/steelseries_arctis_nova_pro_omni.hpp). Untested there and here. BatteryHub
        // also lists 2270 with it from a single source; 2270 is not read here.
        [0x2290] = new("Arctis Nova Pro Omni", [3], 0xffc0, SteelSeriesClassicExchange.NovaProOmni),
    };
    public static IReadOnlySet<ushort> CoarseModels { get; } = new HashSet<ushort> { 0x12e0, 0x12e5, 0x225d, 0x1290 };
    // OpenMouse-Project/mouse-protocol src/steelseries/aerox5-wireless.ts and aerox9-wireless.ts @fbb6b751
    // (AGPL-3.0, facts only, own C#): a fully charged Aerox 5 / Aerox 9 Wireless puts 0x7F in the level bits
    // of its D2 answer (bit 7 stays the charging flag), which the step formula would turn into 630 %. For
    // these models exactly that value reads as 100 %; every other value above 100 is still refused, and the
    // Aerox 3 Wireless (full = 0x15, observed on hardware there) is left as it was.
    public static IReadOnlySet<ushort> FullChargeMarkerModels { get; } = new HashSet<ushort> { 0x1852, 0x185c, 0x1860, 0x1858, 0x1874 };
    // OpenMouse-Project/mouse-protocol src/steelseries/rival-3-wireless-v2.ts @fbb6b751 (AGPL-3.0, facts only):
    // the Rival 3 Wireless Gen 2 answers AA 01 with a two-byte little-endian level and no charging flag, so
    // the byte the Gen 1 parser takes as charging means nothing here: charging is reported as unknown.
    public static IReadOnlySet<ushort> NoChargingFlagModels { get; } = new HashSet<ushort> { 0x1872 };
}
