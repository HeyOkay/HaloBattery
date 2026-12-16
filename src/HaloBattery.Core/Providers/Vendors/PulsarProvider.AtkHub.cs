using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// OpenMouse-Project/mouse-protocol @fbb6b751 (AGPL-3.0, facts only; own code):
// src/drivers/atk/device-catalog.generated.ts (ATK HUB's mouse list from hub.atk.pro 3.2.27 and
// v3-hub.atk.store) names these 373B ids; their ATK driver (src/drivers/atk/hid.ts AtkHidClient
// .isSupported) asks every 373B device with an FF02:0002 collection for battery with the same
// 17-byte report-8 command 04 frame we already send (CompXProtocol). docs/atk-testing.md records it
// on hardware for the X1 Pro Max cable (373B:1017) and the A9 Plus NK cable (373B:1115): both are
// listed by HUB on FF04:0002, and both answered on a separate FF02:0002 collection with 16-byte
// report 08 (17 bytes with the id); the A9 Plus NK cable also has a 19-byte report-13 FF02:0002
// collection that is not this channel. Every id below is listed by HUB on FF04:0002 like those two;
// none of them is tested, so each is read only on a collection that has exactly that shape.
public sealed partial class PulsarProvider
{
    /// <summary>ATK HUB catalog mice (vendor 0x373b) on the CompX 08 04 power frame, names as the
    /// catalog gives them. Each id keeps its own icon: the catalog does not say which id is a cable
    /// and which a receiver, and no handoff between any two of them was ever observed.</summary>
    public static IReadOnlyDictionary<ushort, string> AtkHubPids { get; } = new Dictionary<ushort, string>
    {
        [0x1014] = "ATK F1 PRO",
        [0x1015] = "ATK F1 PRO MAX",
        [0x1016] = "ATK X1 PRO",
        [0x1018] = "ATK Z1 PRO",
        [0x1019] = "ATK Z1 PRO MAX",
        [0x102e] = "ATK F1 Ultimate",
        [0x102f] = "ATK X1 Ultra",
        [0x1030] = "ATK FIERCE X",
        [0x103c] = "ATK F1 Ultra",
        [0x103d] = "ATK X1 Ultimate",
        [0x103e] = "ATK MAD R MAJOR",
        [0x1045] = "ATK F1 EXTREME",
        [0x104a] = "ATK Z1 Ultra",
        [0x104c] = "ATK MAD R MAJOR+",
        [0x105b] = "ATK F1 LEVIATAN",
        [0x1065] = "VXE R1 NK",
        [0x1066] = "VXE R1 NK",
        [0x1084] = "VXE R1S+",
        [0x1086] = "ATK U2 MINI",
        [0x1087] = "ATK U2 Ultimate",
        [0x10ac] = "ATK U2 Ultra",
        [0x10c7] = "VXE R1 NK",
        [0x10c8] = "VXE R1 NK",
        [0x10e9] = "ATK X1 EXTREME",
        [0x10fd] = "ATK Y9 PRO MAX",
        [0x1106] = "ATK X1 S NK",
        [0x1107] = "ATK X1 SE NK",
        [0x110d] = "ATK U2 Plus NK",
        [0x110e] = "ATK U2 NK",
        [0x1116] = "ATK A9 NK",
        [0x1117] = "ATK A9 Pro Max",
        [0x1119] = "ATK A9 Ultra",
        [0x1135] = "ATK A9 SE NK",
        [0x113e] = "ATK X1 Lite",
        [0x113f] = "ATK X1E",
        [0x1149] = "ATK U2 SE NK",
        [0x114a] = "ATK DRAGONFLY F1 V2 Plus NK",
        [0x114b] = "ATK DRAGONFLY F1 V2 NK",
        [0x114c] = "ATK DRAGONFLY F1 V2 SE NK",
        [0x1157] = "ATK A9",
        [0x1158] = "ATK U2 Pro Max",
        [0x115b] = "ATK Y9 Plus NK",
        [0x115c] = "ATK Y9 NK",
        [0x115d] = "ATK Y9 SE NK",
        [0x11a0] = "ATK A9 X",
        [0x11a6] = "ATK Duckbill Ultra",
        [0x11aa] = "ATK U2",
        [0x11ab] = "ATK DRAGONFLY F1 V2 PRO MAX",
        [0x11cc] = "ATK ZERO EX",
        [0x11cf] = "ATK Y9 Ultimate",
        [0x11d2] = "VXE R1 Ultra",
        [0x11dd] = "ATK A9 Ultra Max 2.0",
        [0x11e3] = "ATK F1 EXTREME 2.0",
        [0x11e5] = "ATK X1 EXTREME 2.0",
        [0x11e7] = "ATK X1 Ultimate 2.0",
        [0x11ec] = "ATK X1 Ultra Max 2.0",
        [0x11ed] = "ATK F1 Ultra Max 2.0",
        [0x11f0] = "ATK F1 LEVIATAN 2.0",
        [0x11f2] = "ATK A9 Ultra Max 2.0 Tri-Mode",
        [0x11f3] = "ATK A9 NB ULTRA",
        [0x11f5] = "ATK U2 Ultimate 2.0",
        [0x11f6] = "ATK U2 Mini 2.0",
        [0x11f7] = "ATK U2 Ultra Max 2.0",
        [0x11f9] = "VXE R1 Ultra",
        [0x1201] = "ATK Z1 Ultimate 2.0",
        [0x120a] = "ATK A9 Air",
        [0x120b] = "ATK X1 EXTREME GT",
        [0x120d] = "ATK Ghost EXTREME",
        [0x120e] = "ATK Ghost Ultimate",
        [0x121f] = "VXE R1 S NK",
        [0x1230] = "ATK Duckbill EXTREME",
        [0x1245] = "ATK A9 NB",
        [0x1248] = "VXE X3",
        [0x1249] = "VXE X3 Pro",
        [0x124a] = "VXE X3 Turbo",
        [0x124e] = "ATK ZERO",
        [0x1256] = "ATK A9 Mini",
        [0x125a] = "ATK A9 Mini",
        [0x1266] = "ATK X EXTREME",
        [0x1269] = "ATK A9 Mini +",
        [0x126c] = "ATK U2 Plus NK",
        [0x126d] = "ATK U2 Pro Max",
        [0x126e] = "ATK F1 Ultra Max 2.0",
        [0x126f] = "ATK A9 Ultra Max 2.0",
        [0x1270] = "ATK A9 Ultra Max 2.0 Tri-Mode",
        [0x1271] = "VXE R1",
        [0x1274] = "ATK X1 Ultra Max 2.0",
        [0x127c] = "ATK X1 Air +",
        [0x127e] = "ATK A9 Ultimate +",
        [0x127f] = "ATK A9 Air +",
        [0x1285] = "ATK X1 EXTREME 2.0 +",
        [0x1286] = "ATK X1 Ultimate 2.0 +",
        [0x1289] = "ATK ZERO EX +",
        [0x128a] = "ATK Ghost EXTREME +",
        [0x128b] = "ATK Ghost Ultimate +",
        [0x128c] = "ATK U2 Ultimate 2.0 +",
        [0x128d] = "ATK U2 Mini 2.0 +",
        [0x1292] = "ATK A9 Ultimate +",
        [0x1293] = "ATK A9 Air +",
        [0x1296] = "ATK PHANTOM ULTIMATE",
        [0x129c] = "ATK F1 Ultimate 2.0 +",
        [0x12a2] = "ATK X1 Air +",
        [0x12a8] = "ATK F1 V3 ULTIMATE +",
        [0x12a9] = "ATK F1 V3 ULTIMATE +",
        [0x12ab] = "ATK A9 NB ULTRA +",
        [0x12b0] = "ATK Z1 Ultimate 2.0 +",
        [0x12b3] = "ATK A9 Ultimate Silent",
        [0x12b4] = "ATK X1 Ultimate 2.0 Silent",
        [0x12bf] = "VXE R1SE+ Silent",
        [0x12c6] = "ATK A9 Wireless Charging",
        [0x12d7] = "ATK Flow 7",
        [0x12f7] = "ATK mouse",
        [0x12f9] = "ATK mouse",
        [0x12fa] = "ATK F1 V3 ULTIMATE",
        [0x12fb] = "ATK mouse",
        [0x12ff] = "ATK X1 Ultra Max 2.0",
        [0x1316] = "ATK mouse",
        [0x131a] = "ATK X1 S NK",
        [0x132a] = "ATK F1 V3 PIKACHU Edition",
        [0x132b] = "ATK MAD R",
        [0x133b] = "ATK A9 Mini SPRIGATITO Edition",
        [0x1340] = "ATK A9 MAG",
        [0x1341] = "ATK X1 MAG",
        [0x1358] = "VXE R1SE+",
        [0x1359] = "VXE R1SE+ Silent",
        [0x1363] = "ATK mouse",
    };

    /// <summary>The only collection an <see cref="AtkHubPids"/> id is asked on: an FF02:0002
    /// collection whose output report is exactly 17 bytes (report id 8 + 16). No fallback to
    /// another collection, and nothing when two such collections exist or the length is unknown.</summary>
    private HidDeviceInfo? PickAtkHubControl(HidDeviceInfo[] mine, CancellationToken token)
    {
        HidDeviceInfo? control = null;
        foreach (var d in mine)
        {
            if (d.UsagePage != 0xff02 || d.Usage != 2 || compx.OutputLength(d.Path, token) != CompXProtocol.PayloadLength) continue;
            if (control is not null) return null;
            control = d;
        }
        return control;
    }
}
