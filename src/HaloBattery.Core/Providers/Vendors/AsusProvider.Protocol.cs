using System.Text;

namespace HaloBattery.Core.Providers.Vendors;

// Wire/identity authority: immutable providers/asus.py and test_asus.py,
// test_device_asus_tuf_h3.py, test_device_pr185_asus.py, test_device_pr205_asus.py,
// test_device_pr296_asus.py and test_edge_parsers.py.
// Named sources: seerge/g-helper app/Peripherals/Mouse/AsusMouse.cs,
// PeripheralsProvider.cs and Mouse/Models/*Omni model classes; HarpeIIAce.cs
// at f62d584. SpeedNova Azoth96HE: owner #238/6876578460 and
// casparas123/HaloBattery azoth96he-test2 providers/asus.py:470-499.
// StrixGo calibration: berkaykrc G-Helper #6067, owner #190 voltage captures.
// TUFH3: maintainer ArmouryCrate6.0.0 captures; only FF0700FD040CF10201
// read, never the ArmouryCrate FF0800FF040CF10302xx configuration write.
// Solaar Li-ion curve is reused through the existing frozen Logitech helper.
public sealed partial class AsusProvider
{
    public const ushort VendorId = 0x0b05;
    public static IReadOnlyDictionary<ushort, (string Name, int Scale)> Known { get; } = new Dictionary<ushort, (string, int)>
    {
        [0x1a72] = ("ROG Gladius III Aimpoint", 1),
        [0x1a70] = ("ROG Gladius III Aimpoint", 1),
        [0x1b0c] = ("ROG Gladius III Eva 2", 1),
        [0x1b0a] = ("ROG Gladius III Eva 2", 1),
        [0x197f] = ("ROG Gladius III Wireless", 1),
        [0x197d] = ("ROG Gladius III Wireless", 1),
        [0x1a1a] = ("ROG Chakram X", 1),
        [0x1a18] = ("ROG Chakram X", 1),
        [0x1a94] = ("ROG Harpe Ace Aim Lab Edition", 1),
        [0x1a92] = ("ROG Harpe Ace Aim Lab Edition", 1),
        [0x1a68] = ("ROG Keris Wireless Aimpoint", 1),
        [0x1a66] = ("ROG Keris Wireless Aimpoint", 1),
        [0x1979] = ("ROG Spatha X", 1),
        [0x1977] = ("ROG Spatha X", 1),
        [0x19f4] = ("TUF Gaming M4 Wireless", 1),
        [0x1a8d] = ("TX Gaming Mouse", 1),
        [0x1af5] = ("TX Gaming Mouse Mini", 1),
        [0x1af3] = ("TX Gaming Mouse Mini", 1),
        [0x1c5a] = ("TX Gaming Mouse Mini Miku", 1),
        [0x1c57] = ("TUF Gaming Mini Miku Edition", 1),
        [0x1c56] = ("TUF Gaming Mini Miku Edition", 1),
        [0x18e5] = ("ROG Chakram", 25),
        [0x18e3] = ("ROG Chakram", 25),
        [0x1960] = ("ROG Keris Wireless", 25),
        [0x195e] = ("ROG Keris Wireless", 25),
        [0x1a59] = ("ROG Keris EVA Edition", 25),
        [0x1a57] = ("ROG Keris EVA Edition", 25),
        [0x1908] = ("ROG Pugio II", 25),
        [0x1906] = ("ROG Pugio II", 25),
        [0x1949] = ("ROG Strix Impact II Wireless", 25),
        [0x1947] = ("ROG Strix Impact II Wireless", 25),
        // Receiver/cable ids read with the same unnumbered 00 12 07 query on interface 0, level in
        // percent: BatteryHub src/drivers/rog.cpp @ 1f964ae1 (GPL-3.0, protocol reference only,
        // clean-room port; its model table comes from peripheral-battery-tray / G-Helper). Untested
        // on hardware there and in Halo. The names match OmniMice, so a mouse read on its own
        // receiver and through the Omni Receiver keeps one key.
        [0x1b16] = ("ROG Keris II Ace", 1),
        [0x1b63] = ("ROG Harpe Ace Mini", 1),
        [0x1b67] = ("ROG Harpe Ace Extreme", 1),
        [0x1c0c] = ("ROG Keris II Origin", 1),
        [0x1d4c] = ("ROG Keris II Origin KJP", 1),
        // The same 00 12 07 query on the vendor collection of another interface (see MouseInterfaces):
        // qu1ncky/BatteryTray src/providers/devices/asus.rs @0d0cb99 (MIT; facts only, own C#), which takes
        // them from G-Helper and OpenRGB's detector tables. Untested on hardware there and in Halo.
        [0x1a24] = ("ASUS MD200", 1),
        [0x1cd3] = ("ASUS ProArt Mouse MD301", 1),
        [0x1cd5] = ("ASUS ProArt Mouse MD301", 1),
        [0x18a0] = ("ROG Gladius II Wireless", 25),
        [0x18b4] = ("ROG Strix Carry", 25)
    };
    /// <summary>The interface of a <see cref="Known"/> mouse's control collection when it is not 0
    /// (BatteryTray asus.rs @0d0cb99): every other mouse is asked on interface 0 only.</summary>
    public static IReadOnlyDictionary<ushort, int> MouseInterfaces { get; } = new Dictionary<ushort, int>
    {
        [0x1a24] = 2, [0x1cd3] = 3, [0x1cd5] = 3, [0x18a0] = 2, [0x18b4] = 1
    };
    public static int MouseInterface(ushort pid) => MouseInterfaces.TryGetValue(pid, out int number) ? number : 0;
    /// <summary>The ROG Strix Carry runs on AA cells: its quarter level is at byte 6 after the echo
    /// (not 4), and no byte of its reply is known to mean charging (BatteryTray asus.rs @0d0cb99).</summary>
    public const ushort StrixCarryPid = 0x18b4;
    public const int StrixCarryLevelAt = 6;
    public static IReadOnlyDictionary<ushort, string> OmniMice { get; } = new Dictionary<ushort, string>
    {
        [0x1b65] = "ROG Harpe Ace Mini",
        [0x1c0e] = "ROG Keris II Origin",
        [0x1d4e] = "ROG Keris II Origin KJP",
        [0x1a94] = "ROG Harpe Ace Aim Lab Edition",
        [0x1ad7] = "ROG Strix Impact III Wireless",
        [0x1a72] = "ROG Gladius III Aimpoint",
        [0x1a68] = "ROG Keris Wireless Aimpoint",
        [0x1a6a] = "ROG Keris Wireless Aimpoint",
        [0x1b1a] = "ROG Keris II Ace",
        [0x1b18] = "ROG Keris II Ace",
        [0x1b68] = "ROG Harpe Ace Extreme",
        [0x1b69] = "ROG Harpe Ace Extreme"
    };
    public static IReadOnlyDictionary<ushort, (string Name, int BatteryByte)> OmniKeyboards { get; } = new Dictionary<ushort, (string, int)>
    {
        [0x1a85] = ("ROG Azoth", 6),
        [0x1b42] = ("ROG Azoth Extreme", 6),
        [0x1cf1] = ("ROG Azoth Extreme SE", 6),
        [0x1c25] = ("ROG Azoth X", 6),
        [0x1ab0] = ("ROG Strix Scope II 96 Wireless", 6),
        [0x1b7a] = ("ROG Strix Scope II 96 RX Wireless", 6),
        [0x1b06] = ("ROG Falchion RX Low Profile", 11),
        [0x1cea] = ("ROG Strix Morph 96 Wireless", 6)
    };
    public static byte[] MouseRequest() => Pad([0, 0x12, 7], 65);
    public static byte[] OmniPairsRequest() => Pad([1, 0xa0, 0, 0], 64);
    public static byte[] OmniMouseRequest() => Pad([3, 0x12, 7], 64);
    public static byte[] OmniKeyboardRequest() => Pad([2, 0x12, 1], 64);
    public static byte[] HeadsetRequest(bool tufH3 = false) => Pad(tufH3
        ? [0xff, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1]
        : [0xff, 8, 0, 0xfd, 4, 0x12, 0xf1, 3, 0x52, 1], 64);
    private static byte[] Pad(byte[] source, int length)
    { var result = new byte[Math.Max(length, source.Length)]; source.CopyTo(result, 0); return result; }
    public static int? Offset(ReadOnlySpan<byte> r, (int First, int Second) pair)
    {
        if (r.Length > 1 && r[0] == pair.First && r[1] == pair.Second) return 0;
        if (r.Length > 2 && r[0] == 0 && r[1] == pair.First && r[2] == pair.Second) return 1;
        return null;
    }
    public static bool HasEcho(ReadOnlySpan<byte> r) => Offset(r, (0x12, 7)).HasValue;
    public static bool IsError(ReadOnlySpan<byte> r) => Offset(r, (0xff, 0xaa)).HasValue;
    public static int? HeadsetByte(ReadOnlySpan<byte> r, int n)
    {
        int skip = !r.IsEmpty && r[0] == 0xff ? 0 : 1, index = n - skip;
        return index >= 0 && index < r.Length ? r[index] : null;
    }
    private static int? ObservedHeadsetByte(ReadOnlySpan<byte> r, int n, Action<int, int?>? observer)
    { int? value = HeadsetByte(r, n); observer?.Invoke(n, value); return value; }
    public static (int Voltage, int? State)? HeadsetFrame(ReadOnlySpan<byte> r, int header, Action<int, int?>? observeByte = null)
    {
        if (r.Length < 4) return null;
        if (ObservedHeadsetByte(r, 1, observeByte) == 0xff && ObservedHeadsetByte(r, 2, observeByte) == 0xaa) return null;
        if (ObservedHeadsetByte(r, 1, observeByte) == 0 && ObservedHeadsetByte(r, 2, observeByte) == 0 && ObservedHeadsetByte(r, 3, observeByte) == 0) return null;
        if (ObservedHeadsetByte(r, 1, observeByte) != header) return null;
        int? lsb = ObservedHeadsetByte(r, 11, observeByte), msb = ObservedHeadsetByte(r, 12, observeByte);
        if (lsb is null || msb is null) return null;
        return ((msb.Value << 8) | lsb.Value, ObservedHeadsetByte(r, 9, observeByte));
    }
    public static (int Level, bool? Charging)? ParseTufH3Reply(ReadOnlySpan<byte> r)
    {
        var frame = HeadsetFrame(r, 0x12); if (frame is null || frame.Value.Voltage is < 3000 or > 4500) return null;
        int percent = LogitechProvider.VoltageToPercent(frame.Value.Voltage); int level = (percent + 24) / 25 * 25;
        bool? charging = frame.Value.State switch { 3 => false, 5 => true, _ => null }; return (level, charging);
    }
    public static (int Level, bool Charging)? ParseHeadsetReply(ReadOnlySpan<byte> r)
    {
        var frame = HeadsetFrame(r, 0x1b); if (frame is null) return null;
        int mv = frame.Value.Voltage; bool charging = frame.Value.State == 0x0a;
        if (charging && mv < 4100) mv = Math.Max(0, mv - 160);
        int msb = mv >> 8;
        foreach (var band in new (int? Nibble, int Voltage, int Level)[] { (0x10, 4100, 100), (0x0f, 3800, 75), (null, 3700, 50), (0x0e, 3500, 25) })
            if (band.Nibble is int nibble && msb >= nibble || mv >= band.Voltage) return (band.Level, charging);
        return (10, charging);
    }
    /// <param name="levelAt">Level byte counted from the echo (4; the Strix Carry's is 6).</param>
    /// <param name="cells">An AA-cell mouse: never charging.</param>
    public static (int Level, bool Charging, string Approx)? ParseReply(ReadOnlySpan<byte> r, int scale, int levelAt = 4, bool cells = false)
    {
        int? offset = Offset(r, (0x12, 7)); if (offset is null || r.Length < offset.Value + 10) return null;
        int raw = r[offset.Value + levelAt]; bool charging = !cells && r[offset.Value + 9] != 0;
        if (raw == 0 && !charging) return null;
        if (scale == 25)
        {
            if (raw > 4) return null; int level = raw * 25;
            return (level, charging, $"about {level}%" + (charging ? ", charging" : ""));
        }
        return raw <= 100 ? (raw, charging, "") : null;
    }
    public static int[] ParsePairs(ReadOnlySpan<byte> r)
    {
        if (r.Length < 2 || r[0] != 1 || r[1] != 0xa0) return [];
        var pids = new List<int>();
        for (int i = 5; i < r.Length - 1; i += 4) { int pid = r[i] | r[i + 1] << 8; if (pid == 0) break; pids.Add(pid); }
        return pids.ToArray();
    }
    public static bool IsOmniMouseReply(ReadOnlySpan<byte> r) => r.Length > 2 && r[0] == 3 && r[1] == 0x12 && r[2] == 7;
    public static bool IsOmniKeyboardReply(ReadOnlySpan<byte> r) => r.Length > 2 && r[0] == 2 && r[1] == 0x12 && r[2] == 1;
    public static (int Level, bool Charging, string Approx)? ParseOmniMouse(ReadOnlySpan<byte> r) => IsOmniMouseReply(r) ? ParseReply(r[1..], 1) : null;
    public static (int Level, bool Charging, string Approx)? ParseOmniKeyboard(ReadOnlySpan<byte> r, int batteryByte)
    {
        if (!IsOmniKeyboardReply(r) || r.Length <= Math.Max(batteryByte, 9)) return null;
        int index = batteryByte < 0 ? r.Length + batteryByte : batteryByte;
        int level = r[index]; bool charging = r[9] != 0;
        return level > 100 || level == 0 && !charging ? null : (level, charging, "");
    }
    // ROG keyboards on their own 2.4 GHz dongle (#693; providers/asus.py DIRECT_KEYBOARDS,
    // b3d4c0af/c92ae8ee/38317fc0). G-Helper app/Peripherals/Keyboard/AsusKeyboard.cs
    // ReadBattery/ParseBattery and Models/StrixScopeRX.cs (StrixScopeRXTKLWireless 0B05:1A07):
    // request 00 12 01 in a 65-byte packet on the FF00:0001 collection; level at byte 5 and
    // charging (== 1) at byte 8 after the 12 01 echo. The cable id 1A05 has no battery.
    // The other ROG keyboards' own dongles and cables take the same 00 12 01 query on their FF00
    // collection (interface 1): qu1ncky/BatteryTray src/providers/devices/asus.rs @0d0cb99 (MIT; facts
    // only, own C#; after G-Helper, OpenAzoth and rogctl's Falchion RX Low Profile captures). The
    // Falchion family has the percentage at byte 10 after the echo (byte 5 holds a 0..10 gauge on the
    // first Falchion), as the OMNI receiver's Falchion RX row already reads it. Names match
    // OmniKeyboards, so a keyboard keeps one icon on its own dongle or cable and on the OMNI receiver.
    // ROG Azoth cable (0B05:1A83) and standalone 2.4 GHz dongle (0B05:1A85, pre-OMNI firmware) are
    // confirmed on hardware; the remaining BatteryTray entries are untested on hardware.
    public static IReadOnlyDictionary<ushort, string> DirectKeyboards { get; } = new Dictionary<ushort, string>
    {
        [0x1a07] = "ROG Strix Scope RX TKL Wireless",
        [0x1a83] = "ROG Azoth",
        [0x1a85] = "ROG Azoth",
        [0x1b3f] = "ROG Azoth Extreme",
        [0x1cef] = "ROG Azoth Extreme SE",
        [0x1c24] = "ROG Azoth X",
        [0x193e] = "ROG Falchion",
        [0x193c] = "ROG Falchion",
        [0x1b04] = "ROG Falchion RX Low Profile",
        [0x1aae] = "ROG Strix Scope II 96 Wireless",
        [0x1b78] = "ROG Strix Scope II 96 RX Wireless"
    };
    public static IReadOnlySet<ushort> FalchionKeyboards { get; } = new HashSet<ushort> { 0x193e, 0x193c, 0x1b04 };
    /// <summary>Where a direct keyboard's level is, counted from the 12 01 echo.</summary>
    public static int DirectKeyboardLevelAt(ushort pid) => FalchionKeyboards.Contains(pid) ? 10 : 5;
    public const ushort DirectKeyboardPage = 0xff00;
    public static byte[] DirectKeyboardRequest() => Pad([0, 0x12, 1], 65);
    public static bool IsDirectKeyboardReply(ReadOnlySpan<byte> r) => Offset(r, (0x12, 1)) is int m && r.Length > m + 8;
    /// <summary>asus.py parse_direct_keyboard: any 0..100 level, 0 included (38317fc0); charging only when the byte is 1 (c92ae8ee).</summary>
    public static (int Level, bool Charging, string Approx)? ParseDirectKeyboard(ReadOnlySpan<byte> r, int levelAt = 5)
    {
        if (!IsDirectKeyboardReply(r)) return null;
        int m = Offset(r, (0x12, 1))!.Value; if (r.Length <= m + levelAt) return null;
        int level = r[m + levelAt]; bool charging = r[m + 8] == 1;
        return level > 100 ? null : (level, charging, "");
    }

    // The ROG Pelta headset (0B05:1B84, #199/#678; providers/asus.py PELTA_*, bff6dda4,
    // 4024c789, 8ddcdb19). G-Helper app/Peripherals/Headset/AsusHeadset.cs and Pelta.cs:
    // output report CC 12 07 (level) / CC 12 08 (charging), 64 bytes, replies from the input
    // queue; FF AA in bytes 1-2 or 5-6 is a firmware NAK.
    public const ushort PeltaProductId = 0x1b84;
    public const string PeltaName = "ROG Pelta";
    public const int PeltaCommandBattery = 0x07, PeltaCommandCharging = 0x08, PeltaPacketLength = 64;
    public static byte[] PeltaRequest(int command) => Pad([0xcc, 0x12, checked((byte)command)], PeltaPacketLength);
    // Headsets read with the Pelta exchange (#800). The ROG Delta II receivers 0B05:1AFA and
    // 0B05:1E6B ("ROG DELTA II-PBZ (2.4GHz)", Phantom Blade Zero edition) take the same
    // CC 12 07 / CC 12 08 packets on their FF00 collection in BatteryHub
    // (krisgfx9/Wireless-Device-Battery-Monitor src/drivers/rog.cpp, GPL-3.0, protocol reference
    // only; an owner reports it working in krisgfx9 issue 231). erictsai168168/delta2-battery
    // (MIT, docs/PROTOCOL.md, one 1AFA unit) instead reads the level from field 09, byte 5, with
    // the same CC 12 08 charging. A Delta II therefore asks 07 first and, only when that gives no
    // level, field 09 (DeltaLevelFallback). Unverified in Halo.
    // One entry, key and icon per receiver id (PR #818 review): the two Delta II receivers share
    // the protocol, not a device, so each keeps its own reading when both are plugged in. The
    // standard receiver keeps the key the #800 reporter confirmed; the Phantom Blade Zero
    // receiver's key carries its product id.
    public const int DeltaCommandLevel = 0x09;
    public static IReadOnlyDictionary<ushort, (string Name, string Key, bool DeltaLevelFallback)> PeltaHeadsets { get; } =
        new Dictionary<ushort, (string, string, bool)>
        {
            [PeltaProductId] = (PeltaName, "asus:rog-pelta", false),
            [0x1afa] = ("ROG Delta II", "asus:rog-delta-ii", true),
            [0x1e6b] = ("ROG Delta II Phantom Blade Zero", "asus:rog-delta-ii-1e6b", true)
        };
    /// <summary>asus.py parse_pelta_reply: the level (command 07) or 1/0 charging (command 08); null when not a reply, a NAK or no state.
    /// Command 09 (ROG Delta II level field, #800) reads the level from byte 5.</summary>
    public static int? ParsePeltaReply(ReadOnlySpan<byte> r, int command, Action<int, int?>? observeAt = null)
    {
        if (r.IsEmpty) return null;
        int skip;
        if (r.Length >= 3 && r[1] == 0x12 && r[2] == command) skip = 0;
        else if (r.Length >= 2 && r[0] == 0x12 && r[1] == command) skip = 1;
        else return null;
        var data = r.ToArray();
        int? At(int n) { int i = n - skip; int? value = i >= 0 && i < data.Length ? data[i] : null; observeAt?.Invoke(n, value); return value; }
        // Python builds each tuple before comparing it: both bytes of a pair are read.
        int? b1 = At(1), b2 = At(2);
        if (b1 == 0xff && b2 == 0xaa) return null;
        int? b5 = At(5), b6 = At(6);
        if (b5 == 0xff && b6 == 0xaa) return null;
        if (command == PeltaCommandBattery)
        {
            int? level = At(6);
            return level is null or < 0 or > 100 ? null : level;
        }
        if (command == DeltaCommandLevel)
        {
            int? level = At(5);
            return level is null or < 0 or > 100 ? null : level;
        }
        int? state = At(5);
        return state is null ? null : state == 1 ? 1 : 0;
    }
    public static string Instance(byte[] path) => Instance(Encoding.UTF8.GetString(path));
    public static string Instance(string path)
    {
        string p = path.ToLowerInvariant(); var parts = p.Split('#'); if (parts.Length < 3) return p;
        int cut = parts[2].LastIndexOf('&'); return cut > 0 ? parts[2][..cut] : parts[2];
    }
    public static byte[] RequestBody(ReadOnlySpan<byte> r, int rid) => rid != 0 && !r.IsEmpty && r[0] == rid ? r[1..].ToArray() : r.ToArray();
}
