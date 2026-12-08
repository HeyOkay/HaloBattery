using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// Source: owner nickfizz0208 in #269, ASUS vendor power query B0 12 04,
// GearLink SDK byte10 charging flag, hardware-confirmed in test build2;
// full provenance in providers/raikiri.py. No configuration writes.
public sealed class RaikiriBatteryReader(IHidTransport hid)
{
    public const ushort Vid = 0x0B05, Pid = 0x1C92;
    public static byte[] Query => ControllerHid.Pad([0xB0, 0x12, 4], 64);
    public static ControllerBatteryReading? ParseReply(ReadOnlySpan<byte> frame) =>
        frame.Length > 10 && frame[0] == 0xB0 && frame[1] == 0x12 && frame[2] == 4 && frame[5] <= 100
        ? new(frame[5], frame[10] != 0, "", "ROG Raikiri II") : null;
    public static HidDeviceInfo? Collection(IEnumerable<HidDeviceInfo> infos) => infos.FirstOrDefault(d => d.ProductId == Pid && d.UsagePage == 0xFF03 && d.Usage == 1 && d.InterfaceNumber == 4);
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        var info = Collection(hid.Enumerate(Vid));
        if (info is null) { diag.Add("[Raikiri] no 0b05:1c92 ff03:0001 collection"); return null; }
        try
        {
            using var dev = ControllerHid.Open(hid, info.Path);
            int sent = dev.Write(Query);
            if (sent < 0) { diag.Add($"[Raikiri] output write refused ({sent})"); return null; }
            for (int i = 0; i < 6; i++) { var reading = ParseReply(dev.Read(64, 250)); if (reading is not null) return reading; }
            diag.Add("[Raikiri] no battery reply");
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[Raikiri] " + e.Message); }
        return null;
    }
}
