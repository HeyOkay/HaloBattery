namespace HaloBattery.Core.Providers.Vendors;

// Sole authority: immutable providers/pulsar.py/compx.py/atk_bitmouse.py/pulsar_models.py
// and corresponding source tests. Named wire sources: andrewrabert/python-pulsar-mouse-tool;
// OpenMouse @openmouse/protocol drivers/atk and src/bitmouse/index.ts at5a4f643;
// mouse.xyz CompX checksum; sopparus/hitscan-battery USBPcap/Utility1.0.2;
// G-Wolves owner probe issues82/297; jonkristian/pulsar-x3-python Sonix PR213;
// krisgfx9/Wireless-Device-Battery-Monitor src/drivers/kysona.cpp PR4096 ReadCIDMID.
// Pre-release additions: BatteryHub device ports (#575: Sonix 08 83 01, B4 mailbox,
// ATK Zero); ME5 Pro per Nuitfanee/ClickSync#13, a-simeshin/compx-pair docs/protocol.md,
// ferloom PR #703 and Dark Project HIDUsb.dll 1.0.0.32 (#607); Pulsar web driver
// bbb.pulsar.gg/cMouse cfg.json v1.3.14 and app.js (#660/#694); ATK HUB 3.2.35 BITMOUSE
// filters (#671).
public enum PulsarQueryKind { Power, Model, Me5Power }
public sealed partial class PulsarProvider
{
    public static IReadOnlyDictionary<ushort, IReadOnlyDictionary<ushort, string>> Pids { get; } = new Dictionary<ushort, IReadOnlyDictionary<ushort, string>>
    {
        [0x3554] = new Dictionary<ushort, string>
        {
            [0xf5f7] = "Scyrox 8K Dongle",
            [0xf5f6] = "Scyrox (wired)",
            [0xf5df] = "Cougar Revenger Pro 4K",
            [0xf5de] = "Cougar Revenger Pro 4K (wired)",
            [0xf5dc] = "Cougar Revenger Pro (2.4 GHz)",
            // #743: the Compx 8K dongle shared by several brands (Cougar Revenger Pro 8K,
            // ATTACK SHARK V8 / RS3 Ultra); same 08 04 power poll on ff02:0002 per
            // alexandrewillame/shark-deck docs/protocol/README.md (GPL-3.0, cited only).
            [0xf517] = "Compx 8K receiver",
            // #743: the same mouse on its USB cable ("Compx" / "Revenger Pro 8K"), with the same
            // ff02:0002 collection on interface 1. It shares one icon with the F517 receiver.
            [0xf515] = "Compx 8K mouse (wired)",
            [0xf508] = "Pulsar X2 V2 Mini (wireless)",
            [0xf50d] = "Lamzu Atlantis V2 (2.4 GHz)",
            [0xf507] = "Pulsar X2 V2 Mini (wired)",
            [0xf58f] = "ATK VXE R1 SE+ (wired)",
            [0xf58a] = "VXE R1 Pro / R1 Pro Max (2.4 GHz)",
            [0xf58c] = "VXE R1 Pro Max (wired)",
            // #607: ME5 Pro 8K receiver and USB cable (ClickSync#13, a-simeshin/compx-pair
            // docs/protocol.md, ferloom PR #703 captures; providers/pulsar.py PIDS).
            [0xf5bc] = "Dark Project ME5 Pro (8K receiver)",
            [0xfb2d] = "Dark Project ME5 Pro (wired)",
            [0xf505] = "VGN Dragonfly 4K (receiver)",
            [0xf506] = "VGN Dragonfly 4K (wired)",
            [0xf5d5] = "Redragon M991 / K1NG Max (2.4 GHz)",
            [0xf55d] = "Redragon M916 Pro / M913 (2.4 GHz)",
            [0xf54c] = "Redragon M916 Pro 4K (1K receiver)",
            [0xf54f] = "Redragon M916 Pro 4K (4K receiver)",
            [0xf55f] = "Redragon M916 Pro 4K (alternate 4K receiver)",
            [0xf54e] = "Redragon M916 Pro 4K (wired)",
            [0xf55e] = "Redragon M991 (wired)",
            [0xfa09] = "Compx 2.4 GHz keyboard",
            [0xf520] = "Teevolution Terra Pro (1K receiver)",
            [0xf523] = "Teevolution Terra Pro (2.4 GHz)",
            // OpenMouse-Project/mouse-protocol src/teevolution/index.ts TEEVOLUTION_PRODUCT_IDS
            // @fbb6b751 (AGPL-3.0, facts only): two more Terra Pro family ids, read with the same
            // command 04 (level byte 5, charging byte 6 after the report id). Untested there and
            // unnamed, so the icons keep a neutral name.
            [0xf5bb] = "Teevolution mouse",
            [0xf522] = "Teevolution mouse",
            [0xf526] = "Zaopin Z2 4K (wired)",
            [0xf527] = "Zaopin Z2 4K (2.4 GHz)",
            // #526: ids from the owner's GravaStar firmware tool log; level and charging
            // confirmed by the owner against GravaStar's software on a 1.18 test build.
            [0xf54b] = "GravaStar Mercury X Pro (4K receiver)",
            [0xf549] = "GravaStar Mercury X Pro (wired)",
            // OpenMouse-Project/mouse-protocol src/drivers/gravastar/products.ts @fbb6b751 (AGPL-3.0,
            // facts only; ids from GravaStar's Control Hub cfg.json): another GravaStar cable on the
            // same 08 04 read. Untested there; the model is unknown, so it keeps its own icon.
            [0xf576] = "GravaStar mouse (wired)",
            // #744: "Compx" / "incott 2K receiver", with the CompX ff02:0002 collection on
            // interface 1 next to ff03-ff06, like the other 3554 receivers read here.
            [0xf53e] = "INCOTT mouse (2K receiver)",
            // BatteryHub 1.1.4 (krisgfx9/Wireless-Device-Battery-Monitor @ 1f964ae1, GPL-3.0;
            // clean-room port, protocol reference only). Same 08 04 power frame on FF02:0002.
            // src/drivers/chimera.cpp: Chimera V2 receiver (BatteryHub hardware-tested).
            [0xf512] = "Chimera V2 (2.4 GHz)",
            // src/drivers/kysona.cpp: VXE Dragonfly R1 receiver from BatteryHub issue #69 (untested there).
            [0xf58e] = "VXE Dragonfly R1 (2.4 GHz)",
            // src/drivers/kysona.cpp IsIoMouseFb40: IO (Red Square) Aurora Pro / Ergo Pro 8K receiver.
            // The id is shared with BY keyboard receivers, so only the exact mouse layout is read
            // (IoFb40Layout); renamed on the "Aurora Pro" product string.
            [0xfb40] = "IO mouse (8K receiver)",
            // src/drivers/vgn_table.inc + vgn_protocol.cpp (VGN VHUB 4.0.11 deviceList): "Da" family
            // 2.4 GHz receivers. Their battery request (report 8, command 04, 0x55 checksum) and reply
            // (level byte 6, charging byte 7, millivolts 8-9) are the CompX power frame. VGN's notes say
            // these mice report nothing over the cable, so only the receiver ids are listed.
            [0xf503] = "VGN mouse (2.4 GHz)",
            [0xf50b] = "VGN mouse (2.4 GHz)",
            [0xfb3e] = "VGN Y2 Ultra (2.4 GHz)",
            [0xfb49] = "VGN mouse (USB receiver)",
            [0xfb4a] = "VGN UFO Pro (2.4 GHz)",
            [0xfb4b] = "VGN UFO Ultra (2.4 GHz)",
            [0xfb50] = "VGN F1 SE (2.4 GHz)",
            [0xfb52] = "VGN Y2 Master (2.4 GHz)",
            [0xfb54] = "VGN Y2 Pro Max (2.4 GHz)",
            [0xfb56] = "VGN F2 Master (2.4 GHz)",
            [0xfb58] = "VGN mouse (USB receiver)",
        },
        [0x35bb] = new Dictionary<ushort, string>
        {
            [0xd3fa] = "HECATE mouse (wired)",
            [0xd3fc] = "HECATE mouse (wired)",
            [0xd3fd] = "HECATE mouse (wired)",
            // BatteryHub 1.1.4 src/drivers/kysona.cpp @ 1f964ae1: the HECATE G5M PRO dongle
            // (HECATE Connect Config.ini; BatteryHub hardware-tested).
            [0xd3fb] = "HECATE mouse (2.4 GHz)",
        },
        [0x1b1c] = new Dictionary<ushort, string>
        {
            [0x2b2a] = "Corsair Sabre v2 Pro Ultralight",
        },
        [0x373b] = new Dictionary<ushort, string>
        {
            [0x11b6] = "ATK A9 Ultimate (wired)",
            [0x11d9] = "ATK A9 Ultimate (2.4 GHz dongle)",
            [0x10c9] = "ATK A9 SE (2.4 GHz)",
            [0x1085] = "ATK VXE R1 SE+ (2.4 GHz)",
            [0x101a] = "ATK X1 Pro (2.4 GHz)",
            [0x101b] = "ATK Fire X 8K (2.4 GHz dongle)",
            // Shared ATK MAD 8K dongle (MAD R / MAD R MAJOR / MAD R MAJOR+ / MAD R+) and MAD R+
            // USB cable (NasirA1991/atk-control docs/PROTOCOL.md, atk_control/devices.py; confirmed).
            [0x1040] = "ATK MAD 8K Dongle",
            [0x104b] = "ATK MAD R+ (wired)",
            [0x1273] = "VXE R1 Pro Max (wired)",
            // #571: 8K Compx dongle, shared by the F1 V3 Ultimate+ and the A9 Air+. Its
            // firmware refuses the interrupt-OUT write, so it goes through SET_REPORT.
            [0x1278] = "ATK F1 V3 Ultimate+ (2.4 GHz)",
            [0x12a7] = "ATK F1 V3 Ultimate+ (wired)",
            // ATK HUB 3.2.36 and Windows hardware tests (docs/protocols.md).
            [0x129d] = "ATK F1 V3 LEVIATAN+ (wired)",
            [0x12cc] = "ATK 8K Receiver (dongle-H)",
            // BatteryHub 1.1.4 src/drivers/kysona.cpp @ 1f964ae1 kR1Links: the R1 Pro on its cable,
            // paired with the 3554:F58A receiver (a user's device dump, BatteryHub issue #364).
            [0x1272] = "VXE R1 Pro (wired)",
        },
        [0x3770] = new Dictionary<ushort, string>
        {
            [0x0300] = "Hitscan Hyperlight (8K receiver)",
            [0x0200] = "Hitscan Hyperlight (2.4 GHz)",
            [0x0100] = "Hitscan Hyperlight (wired)",
        },
        [0x3710] = new Dictionary<ushort, string>
        {
            [0x5406] = "Pulsar X2 CrazyLight Mini (2.4 GHz)",
            // #660: Pulsar LED 8K Dongle Gen.2, named by the model reply (cfg.json v1.3.14).
            [0x5502] = "Pulsar mouse (LED 8K Dongle)",
            [0x3414] = "Pulsar X2 CrazyLight Mini (wired)",
            [0x3510] = "Pulsar X2N CrazyLight (wired)",
            // #660: the LED 8K Dongle's mouse on its own cable.
            [0x3524] = "Pulsar X2 CrazyLight Medium (wired)",
        },
        [0x33e4] = new Dictionary<ushort, string>
        {
            [0x3854] = "G-Wolves mouse (8K receiver)",
            // OpenMouse-Project/mouse-protocol src/drivers/gwolves/products.ts + hid.ts @fbb6b751
            // (AGPL-3.0, facts only): the XVI 0 cables of the models behind the 3854 receiver take
            // the same report-8 command 04 on their ff02 collection (16-byte input and output), with
            // the same 0x55 checksum; HTX Ultra 5618 is hardware-verified there, the rest come from
            // mouse.xyz env-models.json. gwolves.json binds these ids to the 65-byte feature exchange,
            // which sends nothing to an ff02-only cable. Each cable keeps its own icon (the receiver
            // serves many models; no handoff was observed).
            [0x5618] = "G-Wolves HTX Ultra (wired)",
            [0x5619] = "G-Wolves HTX Ultra (wired)",
            [0x5219] = "G-Wolves HTS Plus Pro (wired)",
            [0x5418] = "G-Wolves HTS Plus (wired)",
            [0x5419] = "G-Wolves HTS Plus (wired)",
            [0x4718] = "G-Wolves Lycan (wired)",
            [0x4719] = "G-Wolves Lycan (wired)",
            [0x3619] = "G-Wolves Fenrir Pro (wired)",
            [0x3519] = "G-Wolves Fenrir Asym (wired)",
            [0x2719] = "G-Wolves HTX Mini (wired)",
            [0x4219] = "G-Wolves WARG (wired)",
            [0x2619] = "G-Wolves HTX Mini Asym (wired)",
        },
        // #748: iRocks M49R receiver ("Compx" / "Wireless mouse 2K"). Unlike the M31R (C009/C010,
        // IRocksProvider: feature write on ff02, reply on ff01) it has no ff01 collection, only the
        // standard CompX ff02:0002 next to ff03-ff06, so it is asked like the 3554 receivers.
        [0x14a5] = new Dictionary<ushort, string>
        {
            [0xc018] = "iRocks M49R (2.4 GHz)",
        },
        // Vendor ids below were added after the first eight; each appends one Enumerate
        // at the end of the poll (tests pin the order).
        // BatteryHub 1.1.4 src/drivers/vgn_table.inc @ 1f964ae1: VGN "Da" family 2.4 GHz
        // receivers on VGN's own vendor id (see the 3554 VGN block above).
        [0x391d] = new Dictionary<ushort, string>
        {
            [0x102d] = "VGN Dragonfly F2 MasterGT (2.4 GHz)",
            [0x1039] = "VGN Dragonfly 3 MINI SE+ (2.4 GHz)",
            [0x1a05] = "VGN mouse (USB receiver)",
            [0x1a1a] = "VGN Dragonfly 3 MasterGT (2.4 GHz)",
            [0x1a2f] = "VGN Dragonfly Y2 V2 MasterGT (2.4 GHz)",
            [0x1a30] = "VGN Dragonfly F2 Turbo (2.4 GHz)",
            [0x1a31] = "VGN Dragonfly F2 Turbo+ (2.4 GHz)",
            [0x1a32] = "VGN Dragonfly F1 V2 SE+ (2.4 GHz)",
        },
        // BatteryHub 1.1.4 src/drivers/kysona.cpp @ 1f964ae1: only these three HATOR ids get the
        // CompX frame (the other 379A ids are Rongyuan receivers and keyboards). Untested there.
        [0x379a] = new Dictionary<ushort, string>
        {
            [0x3328] = "HATOR Quasar 3 PRO",
            [0x0cec] = "HATOR Quasar 3 Ultra",
            [0x3319] = "HATOR Quasar 3 Ultima",
        },
    };
    /// <summary>Pulsar ids (vendor 0x3710) whose mouse is asked for its model, and how it is connected.</summary>
    public static IReadOnlyDictionary<ushort, string> ModelPids { get; } = new Dictionary<ushort, string>
    {
        [0x5406] = "2.4 GHz",
        [0x5502] = "2.4 GHz",
        [0x3510] = "wired",
        [0x3524] = "wired",
    };
    /// <summary>providers/pulsar.py PULSAR_SMOOTHED (#660): ids whose level is shown the way
    /// Pulsar's driver shows it (PulsarLevels, Me5Charge with a 60 s slow step, PulsarBattery).</summary>
    public static IReadOnlySet<(ushort Vid, ushort Pid)> PulsarSmoothed { get; } = new HashSet<(ushort, ushort)> { (0x3710, 0x5502), (0x3710, 0x3524) };
    /// <summary>providers/pulsar.py SET_REPORT_PIDS (#571): this 8K dongle rejects WriteFile on its
    /// vendor collection and only answers HID SET_REPORT (CompXProtocol.SetOutputQuery).</summary>
    public static IReadOnlySet<(ushort Vid, ushort Pid)> SetReportPids { get; } = new HashSet<(ushort, ushort)> { (0x373b, 0x1278) };
    /// <summary>providers/pulsar.py SET_REPORT_FALLBACK_PIDS (#571): try the normal write first, then SET_REPORT.</summary>
    public static IReadOnlySet<(ushort Vid, ushort Pid)> SetReportFallbackPids { get; } = new HashSet<(ushort, ushort)> { (0x373b, 0x12a7), (0x373b, 0x129d), (0x373b, 0x12cc) };
    public const string CableText = "on cable, charging";
    // #575 (BatteryHub ports), #668 (5402 confirmed with an Xlite V4; neutral name).
    public static IReadOnlyDictionary<ushort, (string Name, bool Wired)> SonixPids { get; } = new Dictionary<ushort, (string, bool)>
    {
        [0x5402] = ("Pulsar mouse (1K Dongle)", false),
        [0x5403] = ("Pulsar X2 V3 Mini (8K wireless)", false),
        [0x3402] = ("Pulsar X2 V3 Mini (wired)", true),
        [0x3406] = ("Pulsar X2 V3 eS (wired)", true),
        [0x5404] = ("Pulsar Feinmann FO1 (8K receiver)", false),
    };
    // #575: the PRO Dongle and the wired ZYWOO mouse use the B4 status mailbox on their
    // 65-byte Generic Desktop collection; Direct marks the wired mouse (0x86 allowed).
    public static IReadOnlyDictionary<ushort, (string Name, bool Direct)> B4Pids { get; } = new Dictionary<ushort, (string, bool)>
    {
        [0x5405] = ("Pulsar PRO Dongle (ZYWOO)", false),
        [0x7401] = ("Pulsar ZYWOO The Chosen X", true),
    };
    public static IReadOnlyDictionary<string, string> ReceiverOf { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pulsar:3554f58c"] = "pulsar:3554f58a",
        ["pulsar:373b1273"] = "pulsar:3554f58a",
        ["pulsar:373b1272"] = "pulsar:3554f58a",
        ["pulsar:373b124c"] = "pulsar:373b1216",
        ["pulsar:3554fb2d"] = "pulsar:3554f5bc",
        ["pulsar:37103524"] = "pulsar:37105502",
        // #526: the Mercury X Pro on its cable keeps the 4K receiver's icon.
        ["pulsar:3554f549"] = "pulsar:3554f54b",
        ["pulsar:373b104b"] = "pulsar:373b1040",
        // #743: the Revenger Pro 8K on its cable keeps the 8K receiver's icon, but F517 is shared
        // by other brands, so CableReceiver() applies this one only when no F517 receiver is
        // plugged in or the one plugged in is a Revenger too (review on #809).
        [RevengerCable] = RevengerReceiver,
    };
    private const string RevengerCable = "pulsar:3554f515";
    private const string RevengerReceiver = "pulsar:3554f517";
    private const string RevengerName = "Cougar Revenger Pro 8K";
    /// <summary>Ids read only on their ff02:0002 control collection, with no fallback to another
    /// collection: the G-Wolves XVI 0 cables, which gwolves.json also binds to its 65-byte
    /// feature collection (OpenMouse mouse-protocol drivers/gwolves @fbb6b751).</summary>
    public static IReadOnlySet<(ushort Vid, ushort Pid)> ControlOnlyPids { get; } = new HashSet<(ushort, ushort)>
    {
        (0x33e4, 0x5618), (0x33e4, 0x5619), (0x33e4, 0x5219), (0x33e4, 0x5418), (0x33e4, 0x5419), (0x33e4, 0x4718),
        (0x33e4, 0x4719), (0x33e4, 0x3619), (0x33e4, 0x3519), (0x33e4, 0x2719), (0x33e4, 0x4219), (0x33e4, 0x2619),
    };
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Kinds { get; } = new Dictionary<(ushort, ushort), string>
    {
        [(0x3554, 0xfa09)] = "keyboard",
        [(0x3554, 0xf520)] = "mouse",
        [(0x3554, 0xf523)] = "mouse",
        [(0x1b1c, 0x2b2a)] = "mouse",
    };
}
