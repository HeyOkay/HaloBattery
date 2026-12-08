using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

public sealed record ControllerBatteryReading(int Level, bool Charging, string Approx, string Name, bool ChargingKnown = true);

// Request source: owner's beitong-battery-20261110.pcapng, SHA256
// ac71c6a2f6e4b012f97bb130ab4f05ca2ca2fc5b2b3415c143a063859536e9ec,
// iControl 1.0.5 status request, frame 713; see providers/beitong.py.
public sealed class BeitongBatteryReader(IHidTransport hid)
{
    public const ushort Vid = 0x20BC, Pid = 0x515C;
    public static byte[] StatusRequest => ControllerHid.Pad([2, 0x15], 64);
    public static ControllerBatteryReading? ParseReply(ReadOnlySpan<byte> frame) =>
        frame.Length == 64 && frame[0] == 2 && frame[1] == 0x15 && frame[2] <= 100 && frame[4] is 0x50 or 0x51
        ? new(frame[2], frame[4] == 0x51, "", "BEITONG KP40D") : null;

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
