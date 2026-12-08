using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// SDL src/joystick/hidapi/SDL_hidapi_flydigi.c, SDL_hidapi.c collection filtering;
// ARCH07 before INFO01/02 with zeroed/numbered/padded documented request forms.
// Exact Python protocol/source: providers/flydigi.py. Only its known Vader5 model
// uses the step20 scale; no unverified model/scale is inferred from a reply id.
public sealed class FlydigiBatteryReader(IHidTransport hid)
{
    public const ushort Vid = 0x37D7;
    public static byte[] ArchRequest => [0, 0x5A, 0xA5, 7, 0, 0];
    public static byte[] InfoRequest => [0, 0x5A, 0xA5, 1, 2, 0];
    public sealed record Info(byte[] Body, int Device, int Connection, int Major, int Minor, int Battery);
    public static Info? ParseReply(ReadOnlySpan<byte> frame)
    {
        if (frame.Length < 17) return null;
        var body = frame[0] == 0x5A ? frame : frame[1..];
        return body.Length >= 17 && body[0] == 0x5A && body[1] == 0xA5 && body[2] == 1 ? new(body.ToArray(), body[5], body[6], body[15], body[16], body[11]) : null;
    }
    public static (int Level, bool Charging, string Approx)? Battery(int state, int step) => state is >= 0 and <= 2 && step <= 5
        ? (state == 2 ? 100 : step * 20, state is 1 or 2, state == 1 ? "charging" : state == 2 ? "fully charged" : "") : null;
    public IReadOnlyList<HidDeviceInfo> Collections()
    {
        try { return hid.Enumerate(Vid).Where(d => d.ProductId == 0x2401 && d.UsagePage == 0xFFA0).ToArray(); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return []; }
    }
    public ControllerBatteryReading? ReadBattery(byte[] path, List<string> diag, string name)
    {
        try
        {
            using var dev = ControllerHid.Open(hid, path);
            ControllerHid.Drain(dev, 32, 40);
            int sent = dev.Write(ArchRequest);
            if (sent < 0) diag.Add($"[Flydigi] architecture write failed ({sent})");
            byte[][] requests = [InfoRequest, ControllerHid.Pad(InfoRequest, 32), [3, 0x5A, 0xA5, 1, 2, 0], ControllerHid.Pad([3, 0x5A, 0xA5, 1, 2, 0], 32)];
            string[] shapes = ["", " (padded)", " (numbered)", " (numbered padded)"];
            for (int shape = 0; shape < requests.Length; shape++)
            {
                sent = dev.Write(requests[shape]);
                if (sent < 0) { diag.Add($"[Flydigi] write{shapes[shape]} failed ({sent})"); continue; }
                if (sent != requests[shape].Length) diag.Add($"[Flydigi] write{shapes[shape]} padded to {sent} bytes");
                for (int i = 0; i < 20; i++)
                {
                    var parsed = ParseReply(dev.Read(32, 25));
                    if (parsed is null) continue;
                    diag.Add($"[Flydigi] info reply{shapes[shape]}: device={parsed.Device} connection={parsed.Connection} firmware={parsed.Major}.{parsed.Minor} battery byte=0x{parsed.Battery:x2}");
                    var battery = Battery(parsed.Battery >> 4, parsed.Battery & 15);
                    if (battery is null) { diag.Add($"[Flydigi] unexpected battery byte 0x{parsed.Battery:x2}: not shown"); return null; }
                    return new(battery.Value.Level, battery.Value.Charging, battery.Value.Approx, name);
                }
            }
            diag.Add("[Flydigi] no info reply");
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[Flydigi] " + e.Message); }
        return null;
    }
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        foreach (var info in Collections())
        { var result = ReadBattery(info.Path, diag, "FlyDigi Vader 5 Pro"); if (result is not null) return result; }
        return null;
    }
}
