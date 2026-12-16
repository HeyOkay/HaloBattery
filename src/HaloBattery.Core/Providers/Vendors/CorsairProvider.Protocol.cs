using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Protocol sources: immutable providers/corsair.py and its tests/test_corsair.py,
// test_device_pr176_corsair.py, test_device_pr293_corsair.py, test_device_void_elite.py.
// Legacy/Void/Virtuoso: Sapd/HeadsetControl corsair_void_v2w.hpp,
// corsair_void_rich.hpp and corsair_virtuoso_xt.hpp at
// 163c6edf744c28804d95e3653e5ea7bc9486b46c (target/source lines 370-405,
// properties/reply validation lines 440-554); owner captures #28/#176/#204.
// Bragi: ckb-next/ckb-next bragi_proto.h/device_bragi.c and OpenLinkHub
// slipstream, k65plusWdongle, m65rgbultraW/m65rgbultraWU (#56/#154/#411).
// HS80 USB: ST1CKEL/HS80_Control docs/PROTOCOL.md and pull/2.
// Sabre: OpenLinkHub sabrev3proW/sabrev3proWU, owner capture #543.
// Only these sourced read-only requests run in ordinary polling. The source's
// software-mode diagnostic path requires a separate explicit opt-in entry point.
public sealed partial class CorsairProvider
{
    public const ushort VendorId = 0x1b1c;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string>
    {
        [0x2a08] = "Corsair Void v2 Wireless", [0x2a02] = "Corsair Virtuoso Max Wireless", [0x0a97] = "Corsair HS80 Max Wireless",
        [0x2a1a] = "Corsair HS80 Max v2 Wireless",
        // More receivers on the same 02 09 02 0F exchange, from qu1ncky/BatteryTray src/providers/headset.rs @0d0cb99
        // (MIT; spec "corsair-wireless-v2"), with names and interfaces as OpenLinkHub src/devices/devices.go at cad8201d
        // lists them: 2A0F (HS80 MAX) and 2A03 (Virtuoso MAX, Xbox) on interface 4; 2A0C (HS80 MAX, Xbox) and the
        // Void MAX v2 receivers 2A12 / 2A05 (Xbox) on interface 3. Untested there and here.
        [0x2a0f] = "Corsair HS80 Max Wireless", [0x2a03] = "Corsair Virtuoso Max Wireless",
        [0x2a0c] = "Corsair HS80 Max Wireless", [0x2a12] = "Corsair Void Max Wireless v2", [0x2a05] = "Corsair Void Max Wireless v2"
    };
    // #783: the HS80 MAX v2 receiver (1B1C:2A1A) carries the same control collection on
    // interface 3 instead of 4 (OpenLinkHub devices.go / hs80maxV2dongle at cad8201d; same
    // 02 09 02 0F battery exchange as the HS80 MAX). 2A0C, 2A12 and 2A05 sit there too (same
    // devices.go; BatteryTray headset.rs). The other receivers stay on interface 4.
    public static int ControlInterface(int pid) => pid is 0x2a1a or 0x2a0c or 0x2a12 or 0x2a05 ? 3 : 4;
    // #783: OpenLinkHub asks these headsets' charge state with the same "get" on property 0x10
    // (hs80maxV2W / hs80maxW / voidV2W / virtuosomaxW updateStats: 02 10 to endpoint 09, state
    // in reply byte 4; stats.go: 0 and 2 not charging, 1 charging, 3 full). Only the HS80 MAX v2
    // asks it for now, because its reporter can test it; the others keep the level-only poll.
    public static bool HasLegacyCharge(int pid) => pid == 0x2a1a;
    /// <summary>The 0x10 reply: the same <c>01 01 02 00 &lt;value:2 LE&gt;</c> frame as the level,
    /// accepted only for the four known states (0-3).</summary>
    /// <remarks>Limit: the reply doesn't echo the property (OpenLinkHub's transfer just reads byte 4
    /// of whatever comes back), so nothing in it tells a charge state from a late level reply. A late
    /// level reply of raw 4-1000 is refused here, but one of raw 0-3 (a level of 0 %) reads as a state.
    /// After a retried level ask, <see cref="RepeatsLevelReply"/> skips the common case, a second answer
    /// to a level ask carrying the value just read; a late reply whose value differs still passes, and a
    /// real state equal to that level is skipped too (docs/protocols.md).</remarks>
    public static int? ParseLegacyChargeState(ReadOnlySpan<byte> r)
    { if (r.Length < 6 || r[2] != 2 || r[3] != 0) return null; int v = r[4] | r[5] << 8; return v <= 3 ? v : null; }
    /// <summary>True when a charge candidate repeats the level reply's frame (header and value,
    /// bytes 0-5): a late second answer to a level ask, not a charge state.</summary>
    public static bool RepeatsLevelReply(ReadOnlySpan<byte> candidate, ReadOnlySpan<byte> level)
        => candidate.Length >= 6 && level.Length >= 6 && candidate[..6].SequenceEqual(level[..6]);
    public static IReadOnlyDictionary<ushort, string> BragiPids { get; } = new Dictionary<ushort, string>
    {
        [0x1b7f] = "Corsair Dark Core RGB Pro SE", [0x1bb5] = "Corsair M65 RGB Ultra Wireless",
        [0x1ba6] = "Corsair M65 RGB Ultra Wireless", [0x2b07] = "Corsair K65 PLUS Wireless",
        [0x1bdc] = "Corsair M75 Wireless", [0x0a40] = "Corsair Virtuoso RGB Wireless SE",
        [0x0a3e] = "Corsair Virtuoso RGB Wireless SE", [0x0a3d] = "Corsair Virtuoso RGB Wireless SE",
        [0x0a64] = "Corsair Virtuoso RGB Wireless XT", [0x0a62] = "Corsair Virtuoso RGB Wireless XT",
        // #764: the Scimitar Elite Wireless SE's "SLIPSTREAM WIRELESS USB Receiver" publishes the same
        // FF42:0001/FF42:0002 pair as the M75 receiver. BatteryHub (1f964ae1) reads it with the same
        // unnumbered route-09 GET and the charge property 10.
        [0x2b00] = "Corsair Scimitar Elite Wireless SE",
        // More Virtuoso ids from BatteryTray headset.rs @0d0cb99 (MIT; spec "corsair-virtuoso-xt"), named as
        // OpenLinkHub's device list (devices.go at cad8201d and openlinkhub.dev/devices.html) names them: 0A3F is a
        // Virtuoso SE on its cable; 0A41 / 0A43 are the Virtuoso RGB Wireless on its cable and 0A42 / 0A44 its
        // receivers. Same 64-byte report-2 property reads as the SE / XT. Each id keeps its own icon (no
        // receiver/cable fold without an observed handoff). Untested there and here.
        [0x0a3f] = "Corsair Virtuoso RGB Wireless SE", [0x0a41] = "Corsair Virtuoso RGB Wireless",
        [0x0a43] = "Corsair Virtuoso RGB Wireless", [0x0a42] = "Corsair Virtuoso RGB Wireless",
        [0x0a44] = "Corsair Virtuoso RGB Wireless",
        // Receivers sold with one device, read like the Dark Core RGB Pro SE's (route 09, 0F/10). The
        // ids and models are from qu1ncky/BatteryTray src/providers/devices/corsair.rs @0d0cb99 (MIT),
        // RECEIVERS; untested there and here.
        [0x1b81] = "Corsair Dark Core RGB Pro", [0x1b65] = "Corsair Harpoon RGB Wireless",
        [0x1b66] = "Corsair Ironclaw RGB Wireless", [0x1b62] = "Corsair K57 RGB Wireless",
        [0x1b94] = "Corsair Katar Pro Wireless"
    };
    /// <summary>Bragi devices on their own USB cable, asked on target 08 as slot 0 (<see cref="TryParseBragiSlot"/>).</summary>
    /// <remarks>qu1ncky/BatteryTray src/providers/devices/corsair.rs @0d0cb99 (MIT), MODELS with a cable. 1BB5 (the
    /// confirmed M65 cable) keeps its own route in <see cref="BragiPids"/>; 1B7E stays left out (docs/protocols.md).</remarks>
    public static IReadOnlyDictionary<ushort, (string Name, string Kind)> BragiCables { get; } = new Dictionary<ushort, (string Name, string Kind)>
    {
        [0x1b80] = ("Corsair Dark Core RGB Pro", "mouse"), [0x1b4c] = ("Corsair Ironclaw RGB Wireless", "mouse"),
        [0x2b32] = ("Corsair Ironclaw Wireless SE", "mouse"), [0x1b5e] = ("Corsair Harpoon RGB Wireless", "mouse"),
        [0x2b2e] = ("Corsair Harpoon V2 Wireless", "mouse"), [0x1b98] = ("Corsair Sabre RGB Pro Wireless", "mouse"),
        [0x1bd6] = ("Corsair M65 RGB Ultra Wireless", "mouse"), [0x1bf1] = ("Corsair M75 Wireless", "mouse"),
        [0x2b08] = ("Corsair M75 Wireless", "mouse"), [0x1bf2] = ("Corsair M75 Air", "mouse"),
        [0x1bdb] = ("Corsair Scimitar RGB Elite Wireless", "mouse"), [0x2b22] = ("Corsair Scimitar Elite Wireless SE", "mouse"),
        [0x1bb8] = ("Corsair Nightsabre Wireless", "mouse"), [0x1bb2] = ("Corsair Darkstar Wireless", "mouse"),
        [0x1b6e] = ("Corsair K57 RGB Wireless", "keyboard"), [0x1bab] = ("Corsair K100 Air Wireless", "keyboard"),
        [0x1bb6] = ("Corsair K70 Pro Mini Wireless", "keyboard"), [0x1bd3] = ("Corsair K70 Pro Mini Wireless", "keyboard"),
        [0x2b02] = ("Corsair K70 Core TKL Wireless", "keyboard"), [0x2b10] = ("Corsair K65 PLUS Wireless", "keyboard"),
        [0x2b11] = ("Corsair K65 PLUS Wireless", "keyboard"), [0x2b23] = ("Corsair K65 PLUS Wireless", "keyboard"),
        [0x2b04] = ("Corsair MAKR 75", "keyboard")
    };
    /// <summary>The model behind a product id a paired device answers to property 0x12 (its cable id), or null.</summary>
    /// <remarks>The cable table plus the ids only used for naming: the M65 cable 1BB5, the Dark Core RGB Pro SE's
    /// 1B7E and the M55 Wireless 1BFB (AA cells, no cable), from the same MODELS table.</remarks>
    public static (string Name, string Kind)? BragiModel(int pid) => BragiCables.TryGetValue((ushort)pid, out var model) ? model : pid switch
    {
        0x1bb5 => ("Corsair M65 RGB Ultra Wireless", "mouse"), 0x1b7e => ("Corsair Dark Core RGB Pro SE", "mouse"),
        0x1bfb => ("Corsair M55 Wireless", "mouse"), _ => null
    };
    public const string BragiUnknownDevice = "Corsair wireless device";
    /// <summary>The SLIPSTREAM receivers that take any device, in slots 1-7 (BatteryTray RECEIVERS with no own model).</summary>
    public static bool IsSlipstreamHub(int pid) => pid is 0x1ba6 or 0x1bdc or 0x2b00;
    public static IReadOnlyDictionary<ushort, string> SabreV3Pids { get; } = new Dictionary<ushort, string>
    { [0x2b43] = "Corsair SABRE v3 PRO Ultralight", [0x2b42] = "Corsair SABRE v3 PRO Ultralight" };
    // #729: the CORSAIR SLIPSTREAM v2 WIRELESS USB Receiver 1B1C:2B1B speaks the SABRE v3 receiver's
    // routed frames (OpenLinkHub slipstreamV2: 2B1B is the generic v2 receiver, 2B42 the SABRE's), so
    // the device paired on endpoint 1 is read with the same battery (0F) and charge (10) gets, plus
    // a get of its product id (12, ckb-next bragi_proto.h BRAGI_PID) to name it. Ids from
    // OpenLinkHub slipstreamV2.addDevices: 11023 VANGUARD 96, 11041 VANGUARD 99 AIR, 11036 NIGHTSWORD V2.
    public const ushort SlipstreamV2Receiver = 0x2b1b;
    public static IReadOnlyDictionary<ushort, (string Name, string Kind)> SlipstreamV2Devices { get; } = new Dictionary<ushort, (string, string)>
    {
        [0x2b0f] = ("Corsair VANGUARD 96 Wireless", "keyboard"), [0x2b21] = ("Corsair VANGUARD 99 AIR Wireless", "keyboard"),
        [0x2b1c] = ("Corsair NIGHTSWORD V2 Wireless", "mouse"),
    };
    public const string SlipstreamV2Unknown = "Corsair wireless device (Slipstream)";
    public static ushort? ParseSlipstreamPid(ReadOnlySpan<byte> r) => r.Length < 2 || (r[0] | r[1] << 8) == 0 ? null : (ushort)(r[0] | r[1] << 8);
    public static IReadOnlyDictionary<ushort, string> VoidPids { get; } = new Dictionary<ushort, string>
    { [0x0a51] = "Corsair Void Elite Wireless", [0x0a55] = "Corsair Void Elite Wireless" };
    // The rest of the Void / Void Pro / Void Elite / HS70 family as BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor,
    // GPL-3.0) src/drivers/corsair.cpp at 1f964ae1 lists it (kVoidPids, the same list as HeadsetControl
    // lib/devices/corsair_void_rich.hpp SUPPORTED_PRODUCT_IDS); the same C9 64 request on FFC5:0001. Neither names the
    // models per id, so the headset is named by its USB product string. Untested there and here. 1B1C (the vendor id
    // repeated as a product id in both lists) is left out.
    public static IReadOnlySet<ushort> VoidFamilyPids { get; } = new HashSet<ushort>
    { 0x1b27, 0x0a14, 0x0a16, 0x0a17, 0x0a1d, 0x0a1a, 0x1b2a, 0x1b23, 0x1b29, 0x0a52, 0x0a38, 0x0a4f, 0x0a2b, 0x0a75, 0x0a56 };
    public const string VoidFamilyName = "Corsair wireless headset";
    public static string BragiKey(int pid) => pid switch
    {
        0x1bb5 or 0x1ba6 => "corsair:m65", 0x0a40 or 0x0a3e or 0x0a3d => "corsair:virtuoso-se",
        0x0a64 or 0x0a62 => "corsair:virtuoso-xt", _ => $"corsair:{pid:x4}"
    };
    public static string BragiKind(int pid) => pid switch
    {
        0x1b7f or 0x1bb5 or 0x1ba6 or 0x1bdc or 0x2b00 or 0x1b81 or 0x1b65 or 0x1b66 or 0x1b94 => "mouse",
        0x2b07 or 0x1b62 => "keyboard", _ => "headset"
    };
    private static bool IsBare(int pid) => pid is 0x0a40 or 0x0a3e or 0x0a3d or 0x0a64 or 0x0a62 or 0x0a3f or 0x0a41 or 0x0a42 or 0x0a43 or 0x0a44;
    /// <summary>A headset on its cable that answers route 08 for itself, with the 64-byte 32-bit value frame: the
    /// Virtuoso XT (HeadsetControl corsair_virtuoso_xt.hpp) and, per BatteryTray headset.rs, the Virtuoso RGB
    /// Wireless cables 0A41 / 0A43. The wired SE refuses 08 and answers on 09 like a receiver.</summary>
    private static bool AnswersForItself(int pid) => pid is 0x0a62 or 0x0a41 or 0x0a43;
    // The Katar Pro Wireless (1B94) runs on AA cells and is never asked 0x10.
    private static bool HasCharge(int pid) => IsBare(pid) || pid is 0x1bb5 or 0x1ba6 or 0x2b00 or 0x1b81 or 0x1b65 or 0x1b66 or 0x1b62;
    public static bool InProbe(string? value) => value == "1";
    public static byte[] MakeRequest(int endpoint, int sub, int command)
    { var r = new byte[65]; r[1] = 2; r[2] = checked((byte)endpoint); r[3] = checked((byte)sub); r[4] = checked((byte)command); return r; }
    public static byte[] MakeSoftwareMode(int endpoint)
    { var r = MakeRequest(endpoint, 1, 3); r[6] = 2; return r; }
    public static byte[] Hs80UsbRequest(int target = 8)
    { var r = new byte[64]; r[0] = 2; r[1] = checked((byte)target); r[2] = 2; r[3] = 15; return r; }
    public static byte[] BragiRequest(int prop = 15, int route = 9)
    { var r = new byte[65]; r[1] = checked((byte)route); r[2] = 2; r[3] = checked((byte)prop); return r; }
    public static byte[] BragiSeRequest(int prop = 15, int route = 9)
    { var r = new byte[64]; r[0] = 2; r[1] = checked((byte)route); r[2] = 2; r[3] = checked((byte)prop); return r; }
    public static byte[] VoidRequest() => [0xc9, 0x64];
    public static byte[] SabreV3Frame(int prop, int endpoint = 1, int size = 513)
    { var r = new byte[size]; r[1] = checked((byte)endpoint); r[2] = 1; r[3] = 1; r[4] = 2; r[5] = checked((byte)prop); return r; }
    public static int? ParseHs80UsbBattery(ReadOnlySpan<byte> r, int target = 8)
    {
        if (r.Length < 6 || r[0] != 1 || r[1] != target - 8 || r[2] != 2 || r[3] != 0) return null;
        int raw = r[4] | r[5] << 8; return raw <= 1000 ? raw / 10 : null;
    }
    public static int? ParseLevel(ReadOnlySpan<byte> r)
    { if (r.Length < 6) return null; int v = r[4] | r[5] << 8; return v is > 0 and <= 1000 ? v / 10 : null; }
    public static int? ParseBragiRaw(ReadOnlySpan<byte> r)
    {
        if (r.Length >= 65) r = r[1..];
        if (r.Length < 5 || r[0] != 1) return null;
        if (r[1] == 2 && r[2] == 0) return r[3] | r[4] << 8;
        if (r.Length >= 6 && r[1] == 1 && r[2] == 2 && r[3] == 0) return r[4] | r[5] << 8;
        return null;
    }
    public static int? ParseBragi(ReadOnlySpan<byte> r) => ParseBragiRaw(r) is int v && v is > 0 and <= 1000 ? v / 10 : null;
    /// <summary>An answer from slot <paramref name="slot"/> (0 = the receiver or a device on its cable):
    /// <c>SS 02 ST VV VV VV VV</c>, SS the slot or the target address (08 + slot), ST 00 for a value.</summary>
    /// <returns>False when the frame isn't from that slot; <paramref name="value"/> is null when it refused the read.</returns>
    /// <remarks>qu1ncky/BatteryTray src/providers/devices/corsair.rs @0d0cb99 (MIT): reply layout, slot or address
    /// in byte 0 (ckb-next masks the low three bits), refusal status 05 for a missing property.</remarks>
    public static bool TryParseBragiSlot(ReadOnlySpan<byte> r, int slot, out uint? value)
    {
        value = null; if (r.Length >= 65) r = r[1..];
        if (r.Length < 7 || r[1] != 2 || r[0] != slot && r[0] != (8 | slot)) return false;
        if (r[2] == 0) value = (uint)(r[3] | r[4] << 8 | r[5] << 16 | r[6] << 24);
        return true;
    }
    private static uint? XtCableRaw(ReadOnlySpan<byte> r)
    {
        if (r.Length == 65 && r[0] == 0) r = r[1..];
        if (r.Length != 64 || r[0] != 1 || r[1] != 0 || r[2] != 2 || r[3] != 0) return null;
        return unchecked((uint)(r[4] | r[5] << 8 | r[6] << 16 | r[7] << 24));
    }
    public static int? ParseBragiXtCable(ReadOnlySpan<byte> r) => XtCableRaw(r) is uint v && v <= 1000 ? (int)v / 10 : null;
    public static bool? ParseBragiXtCableCharge(ReadOnlySpan<byte> r) => XtCableRaw(r) switch { 1 => true, 2 => false, _ => null };
    public static int? ParseBragiCableRaw(ReadOnlySpan<byte> r)
    {
        if (r.Length >= 5 && r[0] == 0 && r[1] == 2 && r[2] == 0) return r[3] | r[4] << 8;
        if (r.Length >= 4 && r[0] == 2 && r[1] == 0) return r[2] | r[3] << 8;
        return null;
    }
    public static int? ParseBragiCable(ReadOnlySpan<byte> r) => ParseBragiCableRaw(r) is int v && v is > 0 and <= 1000 ? v / 10 : null;
    public static int? ParseBragiChargeCableState(ReadOnlySpan<byte> r) => ParseBragiCableRaw(r) is int v && v is >= 0 and <= 3 ? v : null;
    public static bool? ParseBragiChargeCable(ReadOnlySpan<byte> r) => ParseBragiChargeCableState(r) is int v ? v == 1 : null;
    public static bool? ParseBragiCharge(ReadOnlySpan<byte> r) => ParseBragiRaw(r) switch { 1 => true, 2 => false, _ => null };
    /// <summary>The Bragi charge property 0x10 behind a receiver: 1 charging, 2 on battery, 3 charged; null otherwise.</summary>
    /// <remarks>ckb-next's Bragi battery enum, as OpenMouse-Project/mouse-protocol src/corsair/bragi.ts @fbb6b751
    /// (AGPL-3.0, facts only; <c>batteryState</c>, property <c>batteryStatus</c> 0x10) decodes it. The reply names no
    /// property, so a late level answer of 1-3 tenths would also pass as a state; BragiCharge leaves charging unknown
    /// when the number equals one of the read's level answers (docs/protocols.md).</remarks>
    public static int? ParseBragiChargeState(ReadOnlySpan<byte> r) => ParseBragiRaw(r) is int v && v is >= 1 and <= 3 ? v : null;
    /// <summary>State 3 (charged) is shown as charging, which Halo draws as full at 100 %, for the Bragi mice and
    /// keyboards behind a receiver (the source's Bragi device table). Headsets stay unknown on 3: HeadsetControl's
    /// Virtuoso reader only knows 1.</summary>
    private static bool ChargedIsCharging(int pid) => BragiKind(pid) != "headset";
    public static (int Level, bool Charging)? ParseVoid(ReadOnlySpan<byte> r)
    {
        if (r.Length < 5 || r[0] != 0x64 || r[3] != 0xb1 || r[4] == 0) return null;
        int level = r[2] & 0x7f; return level <= 100 ? (level, r[4] is 4 or 5) : null;
    }
    public static (int Status, byte[] Data)? SabreV3Reply(ReadOnlySpan<byte> r, int endpoint, int cmd)
    {
        for (int start = 0; start <= 1; start++)
        {
            if (start != 0 && (r.IsEmpty || r[0] != 0)) break;
            if (r.Length < start + 5) break;
            if (r[start] == endpoint && r[start + 3] == cmd) return (r[start + 4], r[(start + 5)..].ToArray());
        }
        return null;
    }
    public static int? ParseSabreV3Level(ReadOnlySpan<byte> r)
    { if (r.Length < 2) return null; int v = r[0] | r[1] << 8; return v is >= 10 and <= 1000 ? v / 10 : null; }
    public static bool? ParseSabreV3Charge(ReadOnlySpan<byte> r) => r.IsEmpty ? null : r[0] switch { 1 => true, 2 or 3 => false, _ => null };
    public static IReadOnlyList<HidDeviceInfo> ControlCollections(IReadOnlyList<HidDeviceInfo> infos, int iface = 4) => infos.Where(i => i.InterfaceNumber == iface && i.UsagePage == 0xff42 && i.Usage == 1).ToArray();
    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, int iface = 4) => ControlCollections(infos, iface).FirstOrDefault();
    public static IReadOnlyList<HidDeviceInfo> PickBragi(IReadOnlyList<HidDeviceInfo> infos) => infos.Where(i => i.UsagePage == 0xff42 && i.Usage == 1).OrderBy(i => i.InterfaceNumber == 0 ? 99 : i.InterfaceNumber).ToArray();
    public static int[] Routes(int pid) => pid switch
    {
        0x1bb5 => [8], 0x0a3d or 0x0a62 or 0x0a3f or 0x0a41 or 0x0a43 => [8, 9], 0x0a3e or 0x0a64 or 0x0a42 or 0x0a44 => [9, 8], _ => [9]
    };
}
