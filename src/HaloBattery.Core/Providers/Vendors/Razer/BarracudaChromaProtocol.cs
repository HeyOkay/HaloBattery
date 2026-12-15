using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Razer;

// Razer Barracuda X Chroma on its 2.4 GHz receiver (1532:0574). Clean-room port of the
// protocol facts in BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0)
// src/drivers/razer_headset.cpp at 1f964ae1 (PollBarracudaXChroma / HsQuery), which cites
// captures from tochtlani/synapseless PROTOCOL.md and itayavra/batterywatch#55. BatteryHub's
// README lists it as untested; Halo has not tested it either. Protocol reference only.
//   collection  interface 3, FF14:0001, 64-byte input/output reports
//   request     02 00 60 00 00 00 04 00 00 80 <cmd> 00 .. <xor of bytes 0..61 at 62>
//   reply       02 02 60 00 00 00 05 00 80 80 <cmd> 01 01 <value> .. <xor of bytes 1..61 at 62>
// cmd 21 = battery 0..100, cmd 2A = charging (1 = on the cable). The transaction byte stays 60
// and the whole reply header is checked, so stale events, the receiver's own replies and error
// replies (no headset on the link) are refused. Only these two read-only GETs are sent; the
// headset does not answer while it is off, which yields no status.
public static class BarracudaChromaProtocol
{
    public const ushort ProductId = 0x0574;
    public const byte BatteryCommand = 0x21, ChargingCommand = 0x2a;
    public const double ReplySeconds = .65;
    public static bool IsCandidate(HidDeviceInfo info) => info.InterfaceNumber == 3 && info.UsagePage == 0xff14 && info.Usage == 1;
    public static byte[] Frame(byte command)
    {
        var frame = new byte[64]; frame[0] = 2; frame[2] = 0x60; frame[6] = 4; frame[9] = 0x80; frame[10] = command;
        for (int i = 0; i < 62; i++) frame[62] ^= frame[i];
        return frame;
    }
    public static int? ParseReply(ReadOnlySpan<byte> r, byte command)
    {
        if (r.Length < 64 || r[0] != 2 || r[2] != 0x60 || r[10] != command) return null;
        byte checksum = 0; for (int i = 1; i < 62; i++) checksum ^= r[i];
        if (checksum != r[62]) return null;
        if (r[1] != 2 || r[3] != 0 || r[4] != 0 || r[5] != 0 || r[6] != 5 || r[7] != 0 || r[8] != 0x80 || r[9] != 0x80 || r[11] != 1 || r[12] != 1) return null;
        return r[13];
    }
    private static int? Query(IHidDevice device, Func<double> now, byte command, List<string> diagnostics, CancellationToken token)
    {
        for (int i = 0; i < 32; i++) { token.ThrowIfCancellationRequested(); if (device.Read(64, 0).Length == 0) break; }
        if (device.Write(Frame(command)) < 0) { diagnostics.Add($"    [Chroma] write {command:x2} refused"); return null; }
        double deadline = now() + ReplySeconds;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            int left = (int)Math.Ceiling((deadline - now()) * 1000);
            if (left <= 0) break;
            var data = device.Read(64, left);
            if (data.Length == 0) continue;
            if (ParseReply(data, command) is { } value) { diagnostics.Add($"    [Chroma] {command:x2}: {Convert.ToHexString(data.AsSpan(0, 14)).ToLowerInvariant()}"); return value; }
        }
        diagnostics.Add($"    [Chroma] {command:x2}: no reply (headset off or out of range)");
        return null;
    }
    /// <summary>Level and charging state, or null when the headset did not answer.</summary>
    public static (int Level, bool? Charging)? Read(IHidTransport transport, Func<double> now, byte[] path, List<string> diagnostics, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add("    [Chroma] open: " + error.Message); return null; }
        try
        {
            var level = Query(device, now, BatteryCommand, diagnostics, token);
            if (level is not { } value || value > 100) return null;
            var charge = Query(device, now, ChargingCommand, diagnostics, token);
            return (value, charge is null ? null : charge == 1);
        }
        catch (Exception error) when (error is IOException or ArgumentException or System.ComponentModel.Win32Exception) { diagnostics.Add("    [Chroma] HID: " + error.Message); return null; }
        finally { try { device.Dispose(); } catch (Exception error) when (error is not OperationCanceledException) { } }
    }
}
