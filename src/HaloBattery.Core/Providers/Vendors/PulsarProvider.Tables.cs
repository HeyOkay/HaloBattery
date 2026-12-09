namespace HaloBattery.Core.Providers.Vendors;

// Sole authority: immutable providers/pulsar.py/compx.py/atk_bitmouse.py/pulsar_models.py
// and corresponding source tests. Named wire sources: andrewrabert/python-pulsar-mouse-tool;
// OpenMouse @openmouse/protocol drivers/atk and src/bitmouse/index.ts at5a4f643;
// mouse.xyz CompX checksum; sopparus/hitscan-battery USBPcap/Utility1.0.2;
// G-Wolves owner probe issues82/297; jonkristian/pulsar-x3-python Sonix PR213;
// krisgfx9/Wireless-Device-Battery-Monitor src/drivers/kysona.cpp PR4096 ReadCIDMID.
public enum PulsarQueryKind { Power, Model }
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
            [0xf508] = "Pulsar X2 V2 Mini (wireless)",
            [0xf50d] = "Lamzu Atlantis V2 (2.4 GHz)",
            [0xf507] = "Pulsar X2 V2 Mini (wired)",
            [0xf58f] = "ATK VXE R1 SE+ (wired)",
            [0xf58a] = "VXE R1 Pro / R1 Pro Max (2.4 GHz)",
            [0xf58c] = "VXE R1 Pro Max (wired)",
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
            [0xf526] = "Zaopin Z2 4K (wired)",
            [0xf527] = "Zaopin Z2 4K (2.4 GHz)",
        },
        [0x35bb] = new Dictionary<ushort, string>
        {
            [0xd3fa] = "HECATE mouse (wired)",
            [0xd3fc] = "HECATE mouse (wired)",
            [0xd3fd] = "HECATE mouse (wired)",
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
            [0x1273] = "VXE R1 Pro Max (wired)",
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
            [0x3414] = "Pulsar X2 CrazyLight Mini (wired)",
            [0x3510] = "Pulsar X2N CrazyLight (wired)",
        },
        [0x33e4] = new Dictionary<ushort, string>
        {
            [0x3854] = "G-Wolves mouse (8K receiver)",
        },
    };
    public static IReadOnlyDictionary<ushort, string> ModelPids { get; } = new Dictionary<ushort, string>
    {
        [0x5406] = "2.4 GHz",
        [0x3510] = "wired",
    };
    public static IReadOnlyDictionary<ushort, (string Name, bool Wired)> SonixPids { get; } = new Dictionary<ushort, (string, bool)>
    {
        [0x5403] = ("Pulsar X2 V3 Mini (8K wireless)", false),
        [0x3402] = ("Pulsar X2 V3 Mini (wired)", true),
    };
    public static IReadOnlyDictionary<string, string> ReceiverOf { get; } = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["pulsar:3554f58c"] = "pulsar:3554f58a",
        ["pulsar:373b1273"] = "pulsar:3554f58a",
    };
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Kinds { get; } = new Dictionary<(ushort, ushort), string>
    {
        [(0x3554, 0xfa09)] = "keyboard",
        [(0x3554, 0xf520)] = "mouse",
        [(0x3554, 0xf523)] = "mouse",
        [(0x1b1c, 0x2b2a)] = "mouse",
    };
}
