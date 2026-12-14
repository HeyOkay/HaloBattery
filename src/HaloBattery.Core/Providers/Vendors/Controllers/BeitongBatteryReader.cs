using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// Level is null only when the pad says "charging" without a percentage (GameSir Nova / SAPJoy FF).
// Identity is a per-pad identity read from the pad's own answer (the SAPJoy controller address), or
// null when the answer names no pad; a kept level is only reused for the same identity.
public sealed record ControllerBatteryReading(int? Level, bool Charging, string Approx, string Name, bool ChargingKnown = true, string? Identity = null);

// Request source: owner's beitong-battery-20261110.pcapng, SHA256
// ac71c6a2f6e4b012f97bb130ab4f05ca2ca2fc5b2b3415c143a063859536e9ec,
// iControl 1.0.5 status request, frame 713; see providers/beitong.py.
//
// KP20 / BTP-KP20 (20bc:5128) and KP70 / BTP-KP70A (20bc:5130) receivers: clean-room port of the
// protocol facts in BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at commit
// 1f964ae1, src/drivers/beitong.cpp; protocol reference only, no code copied. The same 00ff:0003
// collection, report 02 and "get base info" request 02 15; the reply is 02 15 <level> 00 <charge>.
// The KP20 scrambles every byte after the report id with a fixed nibble cipher
// (enc(x) = S[x >> 4] << 4 | (x & 0x0F) ^ 0x08, S = 0 A 6 F 1 C 2 9 E 3 7 D 4 B 5 8), so the request
// goes out as 02 AD; zero padding stays plain zeros. BatteryHub reverse engineered it from BEITONG
// iControl 1.0.5 (kp20.js) and a BTP-KP20 receiver's USB traffic and tested the KP20 on hardware.
// The KP70 dongle speaks the same request and reply in plain text; BatteryHub has it from a user's
// measurement on a KP70 (charge state = low nibble of byte 4). Halo has not tested either.
public sealed class BeitongBatteryReader(IHidTransport hid)
{
    public const ushort Vid = 0x20BC, Pid = 0x515C, Kp20Pid = 0x5128, Kp70Pid = 0x5130;
    public static bool IsSupported(int pid) => pid is Pid or Kp20Pid or Kp70Pid;
    public static string? ModelName(int pid) => pid switch { Pid => "BEITONG KP40D", Kp20Pid => "BEITONG KP20", Kp70Pid => "BEITONG KP70", _ => null };
    private static readonly byte[] Nibble = [0x0, 0xA, 0x6, 0xF, 0x1, 0xC, 0x2, 0x9, 0xE, 0x3, 0x7, 0xD, 0x4, 0xB, 0x5, 0x8];
    public static byte Encode(byte x) => (byte)(Nibble[x >> 4] << 4 | ((x & 0x0F) ^ 0x08));
    public static byte Decode(byte x) => (byte)(Array.IndexOf(Nibble, (byte)(x >> 4)) << 4 | ((x & 0x0F) ^ 0x08));
    /// <summary>The 64-byte status request for a KP20 (scrambled) or KP70 (plain) receiver.</summary>
    public static byte[] RequestFor(int pid) => ControllerHid.Pad([2, pid == Kp20Pid ? Encode(0x15) : (byte)0x15], 64);
    /// <summary>KP20 / KP70 base-info reply; null for other frames, the KP70 echo of the request
    /// (all zero after byte 1) or a level above 100. Charging is known only for state 0 or 1.</summary>
    public static ControllerBatteryReading? ParseReceiverReply(ReadOnlySpan<byte> frame, int pid)
    {
        if (pid is not (Kp20Pid or Kp70Pid) || frame.Length < 5 || frame[0] != 2) return null;
        bool plain = pid == Kp70Pid;
        byte Dec(byte value) => plain ? value : Decode(value);
        if (Dec(frame[1]) != 0x15) return null;
        if (plain && !frame[2..].ContainsAnyExcept((byte)0)) return null;
        int level = Dec(frame[2]);
        if (level > 100) return null;
        int charge = Dec(frame[4]);
        if (plain) charge &= 0x0F;
        return new(level, charge == 1, "", ModelName(pid)!, charge is 0 or 1);
    }
    public static byte[] StatusRequest => ControllerHid.Pad([2, 0x15], 64);
    public static ControllerBatteryReading? ParseReply(ReadOnlySpan<byte> frame) =>
        frame.Length == 64 && frame[0] == 2 && frame[1] == 0x15 && frame[2] <= 100 && frame[4] is 0x50 or 0x51
        ? new(frame[2], frame[4] == 0x51, "", "BEITONG KP40D") : null;

    /// <summary>Reads the receiver the single XInput slot belongs to; the KP40D keeps its own path.</summary>
    public ControllerBatteryReading? ReadConnected(int pid, List<string> diag)
    {
        if (pid == Pid) return ReadConnected(diag);
        if (pid is not (Kp20Pid or Kp70Pid)) return null;
        var cols = hid.Enumerate(Vid).Where(d => d.ProductId == pid && d.UsagePage == 0xFF && d.Usage == 3).ToArray();
        if (cols.Length != 1) { diag.Add($"[Beitong] {pid:x4}: {cols.Length} vendor collection(s): not read"); return null; }
        try
        {
            using var dev = ControllerHid.Open(hid, cols[0].Path);
            ControllerHid.Drain(dev, 64, 10);
            int sent = dev.Write(RequestFor(pid));
            if (sent < 0) { diag.Add($"[Beitong] {pid:x4}: status write failed ({sent})"); return null; }
            for (int i = 0; i < 20; i++)
            {
                var reading = ParseReceiverReply(dev.Read(64, 25), pid);
                if (reading is not null) { diag.Add($"[Beitong] {pid:x4} status -> {reading.Level}%, charging={(reading.ChargingKnown ? reading.Charging.ToString() : "unknown")}"); return reading; }
            }
            diag.Add($"[Beitong] {pid:x4}: no valid status reply");
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[Beitong] " + e.Message); }
        return null;
    }

    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        var cols = hid.Enumerate(Vid).Where(d => d.ProductId == Pid && d.InterfaceNumber == 1 && d.UsagePage == 0xFF && d.Usage == 3).ToArray();
        if (cols.Length != 1) { diag.Add($"[Beitong] {cols.Length} vendor collection(s): not read"); return null; }
        try
        {
            using var dev = ControllerHid.Open(hid, cols[0].Path);
            for (int i = 0; i < 10; i++) if (dev.Read(64, 2).Length == 0) break;
            int sent = dev.Write(StatusRequest);
            if (sent < 64) { diag.Add($"[Beitong] status write failed ({sent})"); return null; }
            for (int i = 0; i < 20; i++)
            {
                var frame = dev.Read(64, 25);
                var reading = ParseReply(frame);
                if (reading is not null) { diag.Add($"[Beitong] status -> {reading.Level}%, charging={reading.Charging}"); return reading; }
            }
            diag.Add("[Beitong] no valid status reply");
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[Beitong] " + e.Message); }
        return null;
    }
}

internal static class ControllerHid
{
    internal static bool IsIo(Exception e) => e is IOException or ArgumentException or UnauthorizedAccessException;
    internal static byte[] Pad(ReadOnlySpan<byte> data, int length) { var result = new byte[Math.Max(length, data.Length)]; data.CopyTo(result); return result; }
    internal static IHidDevice Open(IHidTransport hid, byte[] path) => new OwnedDevice(hid.OpenPath(path));
    // All five Python readers suppress close failures in finally. A disconnected
    // handle's cleanup must not replace a successfully validated battery answer.
    private sealed class OwnedDevice(IHidDevice inner) : IHidDevice
    {
        public int Write(ReadOnlySpan<byte> report) => inner.Write(report);
        public int SendFeatureReport(ReadOnlySpan<byte> report) => inner.SendFeatureReport(report);
        public byte[] GetFeatureReport(byte reportId,int length) => inner.GetFeatureReport(reportId,length);
        public byte[] Read(int length,int timeoutMilliseconds) => inner.Read(length,timeoutMilliseconds);
        public void SetNonBlocking(bool value) => inner.SetNonBlocking(value);
        public byte[]? GetReportDescriptor(int maximumLength=4096) => inner.GetReportDescriptor(maximumLength);
        public HidReportLengths? GetReportLengths() => inner.GetReportLengths();
        public void Dispose() { try { inner.Dispose(); } catch { /* Python finally: close errors are intentionally ignored. */ } }
    }
    internal static void Drain(IHidDevice dev, int size, int count)
    {
        for (int i = 0; i < count; i++)
        {
            try { if (dev.Read(size, 2).Length == 0) break; }
            catch (Exception e) when (IsIo(e)) { break; }
        }
    }
}
