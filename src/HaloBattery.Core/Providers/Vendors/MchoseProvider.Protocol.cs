namespace HaloBattery.Core.Providers.Vendors;

// Sources: immutable providers/mchose.py and tests/test_mchose.py,
// test_mchose_targets.py, test_device_pr215_mchose.py, test_device_pr306_mchose.py,
// test_pending_pr403_mchose.py. No commands are inferred from a vendor alone.
// RealTek5253: alexfrih/mchose-linux PROTOCOL.md (M HUB), owner M7 Ultra capture.
// 3837 legacy: owner #4/PR20 and A7V2Pro100A/cable4018 measurements.
// G7: @kek353 monitor/captures #8, only A8A5:2255 FF01 vendor page.
// A5: z750sasr/mchose-a5-pro-max-web-driver docs/PROTOCOL.md/lib/a5-protocol.ts;
// Klegus/mchose-macos same2023:F013/F015/F019 identities.
// Headset/MC: M HUB main-DQZs6ZzX.js SHA256
// 52b25bf9cdb449b84c69f50970c1612a2e33b3c98b7caffd03c1c8e9dca1ce1a,
// JoaoKSS/MCHOSE_v9_PRO_Controller; owner #193/#458 and PR403 c4eb9eeb.
// BatteryHub 1.1.4 (1f964ae1, GPL-3.0, protocol reference only; Halo has not tested these):
// src/drivers/mchose.cpp reads the same inverted 06 status on the Realtek 3837 dongles of the
// A5 V2 Ultra (100C) and K7 Ultra (1001), both tested there; the A5 V2 Ultra answers with the
// vid field 41E4 instead of 3837. src/drivers/mchose_modern.cpp reads the 0900 device-info frame
// on the K7 V2 Ultra+ receiver 1014 and its USB cable 4028 (both tested there), on FF01:0001.
// src/drivers/mchose_g3.cpp reads the G3 V2 (receiver 4245, cable 418C; tested there, from
// Jstdi001/MCHOSE-Monitor) with the G7's own 55 30 A5 0B 2E frame on FF01:0010.
// OpenMouse-Project/mouse-protocol src/mchose/index.ts, src/drivers/mchose/hid.ts and
// docs/mchose-protocol.md @fbb6b751 (AGPL-3.0, facts only, own code): the L7 Ultra+ on its USB
// cable enumerates as 3837:4016 (its own mouse id, as the A7 V2 Pro's 4018 does) and answers the
// same inverted 06 status on FF01:0001; both links were hardware-tested there. Its receiver is
// the 5253:1020 one, so the cable gets its own key and never folds into another icon. The same
// source reads the 06 flags byte per family: the L7 Ultra (mouse id 00B1) and L7 Ultra+ (4016)
// carry "mouse linked" in bit 3 (mode in bits 0-2; linked replies read 09 there and in
// BatteryHub's L7 Ultra+ receiver capture), and it shows no level from their receiver while that
// bit is clear. Its bit-4 flag for the other models is not used: an A7 V2 Ultra+ (its capture),
// our A7 V2 Pro and our M7 Ultra all answer flags 09 with the mouse awake.
public sealed partial class MchoseProvider
{
    public static IReadOnlyList<ushort> VendorIds { get; } = Array.AsReadOnly(new ushort[] { 0x5253, 0x3837, 0xa8a5, 0x2023 });
    public static byte[] Invert(ReadOnlySpan<byte> data)
    { var result = data.ToArray(); for (int i = 0; i < result.Length; i++) result[i] ^= 0xff; return result; }
    public static byte[] MakeRequest(int cmd, int report = 0x12, int length = 64)
    {
        var result = new byte[length + 1]; result[0] = checked((byte)report);
        result.AsSpan(1).Fill(0xff); if (length > 0) result[1] = (byte)(checked((byte)cmd) ^ 0xff); return result;
    }
    public static (int Level, int Charging, int Model, int Flags)? ParseStatus(ReadOnlySpan<byte> response, bool realtekDongle = false)
    {
        if (response.Length < 13 || response[0] is not (0x11 or 0x12) || response[1] != 0xf9) return null;
        int vid = (response[2] ^ 255) | (response[3] ^ 255) << 8;
        // BatteryHub mchose.cpp: a 3837 dongle may report the vid field 41E4 (A5 V2 Ultra).
        if (vid is not (0x5253 or 0x3837) && !(realtekDongle && vid == 0x41e4)) return null;
        int level = response[11] ^ 255;
        return level <= 100 ? (level, response[12] ^ 255, (response[4] ^ 255) | (response[5] ^ 255) << 8, response[10] ^ 255) : null;
    }
    public static int McXor(ReadOnlySpan<byte> data) { int value = 0; foreach (byte item in data) value ^= item; return value; }
    public static byte[] MakeMcRequest() { var r = new byte[64]; new byte[] { 0x4d, 1, 1, 0, 0, 9, 0, 0, 8 }.CopyTo(r, 0); return r; }
    public static byte[]? McPayload(ReadOnlySpan<byte> r, bool k87Trailer = false)
    {
        if (r.Length is < 10 or > 64 || r[0] != 0x4d || r[1] != 1 || r[2] != 1 || r[4] != 0 || r[5] != 9) return null;
        int end = 8 + r[3]; if (r[3] == 0 || end >= r.Length || r[end] != McXor(r[2..end])) return null;
        // mchose.py mc_payload (#618, review on #688): after the checksum the mice send only
        // zeros; on the K87 V3 path exactly `00 00 <checksum>` (then zeros) is accepted too.
        var tail = r[(end + 1)..].TrimEnd((byte)0);
        if (tail.Length != 0 && !(k87Trailer && tail.Length == 3 && tail[0] == 0 && tail[1] == 0 && tail[2] == r[end])) return null;
        return r[8..end].ToArray();
    }
    public static (int Level, bool Charging)? ParseMcInfo(ReadOnlySpan<byte> r, bool k87Trailer = false)
    {
        byte[]? p = McPayload(r, k87Trailer);
        return p is { Length: >= 13 } && p[0] == 0x37 && p[1] == 0x38 && p[11] is 0 or 1 && p[12] is > 0 and <= 100 ? (p[12], p[11] == 1) : null;
    }
    public static byte[] G7Request() { var r = new byte[65]; new byte[] { 0, 0x55, 0x30, 0xa5, 0x0b, 0x2e, 1, 1, 1 }.CopyTo(r, 0); return r; }
    public static (int Level, bool Charging)? ParseG7(ReadOnlySpan<byte> r) => r.Length >= 10 && r[0] == 0xaa && r[1] == 0x30 && r[8] <= 100 ? (r[8], r[9] != 0) : null;
    public static byte[] MakeA5Request() { var r = new byte[65]; r[3] = 2; r[4] = 2; r[6] = 0x83; return r; }
    public static (int Level, bool Charging)? ParseA5(ReadOnlySpan<byte> r)
    {
        if (r.Length < 9) return null; int at = r[0] == 0xa1 ? 0 : r[1] == 0xa1 ? 1 : -1;
        if (at < 0 || r.Length < at + 8 || r[at + 4] != 0 || r[at + 5] != 0x83 || r[at + 7] > 100) return null;
        return (r[at + 7], r[at + 6] > 0);
    }
    public static byte[] AudioRequest() { var r = new byte[64]; new byte[] { 0x55, 0xaa, 1, 0, 1, 0, 1, 0x0b, 0 }.CopyTo(r, 0); return r; }
    public static byte[] Status55Request() { var r = new byte[64]; r[0] = 0x55; r[1] = 0x65; r[2] = 1; return r; }
    public static bool AudioChecksumOk(ReadOnlySpan<byte> r)
    {
        if (r.Length < 8) return false; int flags = r[2], length = r[3];
        if (length < 1 || r.Length < 7 + length) return false;
        int acc = flags ^ length ^ r[4] ^ r[5] ^ r[6]; foreach (byte value in r[7..(7 + length - 1)]) acc ^= value;
        return r[7 + length - 1] == (flags == 1 ? acc : 0);
    }
    public static (int? Level, bool Charging)? ParseAudio(ReadOnlySpan<byte> r)
    {
        if (r.Length < 11 || r[0] != 0x55 || r[1] != 0xaa || r[5] != 0 || r[6] != 1 || r[7] != 0x0b || !AudioChecksumOk(r[1..]) || r[4] < 3) return null;
        if (r[8] == 0) return (null, false); int level = r[9] & 127; return level <= 100 ? (level, r[9] >> 7 == 1) : null;
    }
    public static (int? Level, bool Charging)? ParseStatus55(ReadOnlySpan<byte> r)
    {
        if (r.Length < 4 || r[0] != 0x55 || r[1] != 0x65) return null;
        if (r[3] == 26) return (null, false);
        return r[3] is 2 or 3 or 4 && r[2] <= 100 ? (r[2], r[3] == 3) : null;
    }
    // mchose.py HEADSET_PIDS / HEADSET_PAIR: R9 (3837:6013, #618) joins the V9 pair and the X9.
    private static bool IsHeadset(int pid) => pid is 0x6008 or 0x600a or 0x6045 or R9Pid || IsV9TurboBare(pid);
    // V9 Turbo Headset (3837:6009) and V9 Turbo (3837:600D): M HUB registers them with the
    // V9 Turbo+'s "bare" profile (55 65 01 on ff90:0001 or ff82:0001, no AA frame). Clean-room
    // port of BatteryHub src/drivers/mchose_v9turbo.cpp @ 1f964ae1 (GPL-3.0; protocol reference
    // only). BatteryHub tested only the Turbo+; these two ids are unverified on hardware.
    public const int V9TurboHeadsetPid = 0x6009, V9TurboPid = 0x600d;
    private static bool IsV9TurboBare(int pid) => pid is V9TurboHeadsetPid or V9TurboPid;
    private static bool IsNewMouse(int pid) => pid is 0x100b or 0x100a or 0x4018 or 0x100c or 0x1001 or L7UltraPlusCable;
    public const int L7UltraPlusCable = 0x4016, L7UltraModel = 0x00b1;
    /// <summary>A reply from a receiver (the host id is not the mouse id it reports) for an L7 Ultra or
    /// L7 Ultra+ whose flags byte has bit 3 clear: the receiver says the mouse is not linked.</summary>
    public static bool ReportsMouseUnlinked(int pid, int model, int flags) => model is L7UltraModel or L7UltraPlusCable && pid != model && (flags & 0x08) == 0;
    // mchose.py A5_PIDS: A5 Pro (wired) F017 and A5 Pro Max (1K receiver) F018 (1759c059).
    private static bool IsA5(int pid) => pid is 0xf013 or 0xf015 or 0xf017 or 0xf018 or 0xf019;
    // mchose.py MC_TARGETS / MC_KINDS: the K87 V3 keyboard receiver (3837:1015, #618) answers
    // the same no-data 0900 read on interface 2 ff80:0001; every other MC target is a mouse.
    public const int K87Pid = 0x1015, R9Pid = 0x6013;
    private static bool IsMcTarget(int pid) => pid is 0x1018 or K87Pid or 0x1014 or 0x4028;
    // The BatteryHub ids (1014/4028 0900 frame, 100C/1001 06 status) are read on FF01:0001 on any
    // interface, as BatteryHub matches them; M HUB's other new receiver ids (1016, 102C, 102D) stay held.
    // The L7 Ultra+ cable too: OpenMouse matches FF01:0001 on any interface.
    private static bool IsAnyInterface3837(int pid) => pid is 0x1014 or 0x4028 or 0x100c or 0x1001 or L7UltraPlusCable;
    // G3 V2 receiver and cable: one icon of its own, read with the G7 frame.
    public const int G3V2ReceiverPid = 0x4245, G3V2CablePid = 0x418c;
    private static bool IsG3V2(int pid) => pid is G3V2ReceiverPid or G3V2CablePid;
    private static bool IsMcKeyboard(int pid) => pid == K87Pid;
    private static int McTargetPage(int pid) => pid == K87Pid ? 0xff80 : 0xff01;
    public static string DeviceKey(int vid, int pid) => vid == 0x5253 ? "mchose"
        : IsHeadset(pid) ? $"mchose:{vid:x4}:{(pid == 0x600a ? 0x6008 : pid):x4}"
        : IsMcKeyboard(pid) || vid == 0x3837 && pid == L7UltraPlusCable ? $"mchose:{vid:x4}:{pid:x4}" : vid == 0x3837 && IsG3V2(pid) ? "mchose:3837:g3v2" : $"mchose:{vid:x4}";
}
