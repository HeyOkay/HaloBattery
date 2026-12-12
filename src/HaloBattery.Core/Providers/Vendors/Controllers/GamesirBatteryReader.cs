using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// GameSir Connect 1.11.9 proxyG7ProCE/proxyC2 parseGamepadState and
// getReadCurrentProfileCommand: 0F 0B (read-only), followed by input12 bytes35/36.
// Owner Aimlabs dongle/cable capture 2026-11-13; providers/gamesir.py.
public sealed class GamesirBatteryReader(IHidTransport hid)
{
    public const ushort Vid = 0x3537, WiredPid = 0x1053, CycloneChargingPid = 0x0575;
    public static byte[] StatusRequest => [0x0F, 0x0B];
    private static readonly Dictionary<int, string> Editions = new()
    {
        [0x10B7]="", [0x10B9]="", [0x10CB]="", [0x10CC]="", [0x10CD]="", [0x10CE]="",
        [0x10C5]="Aimlabs", [0x10C6]="Aimlabs", [0x10C7]="Nioh 3", [0x10C8]="Nioh 3",
        [0x10C9]="NBA 2K", [0x10CA]="NBA 2K", [0x10FD]="Golden Apple", [0x10FE]="Golden Apple"
    };
    public static bool IsSupported(int pid) => Editions.ContainsKey(pid) || pid is 0x100B or CycloneChargingPid;
    public static ControllerBatteryReading? ParseState(ReadOnlySpan<byte> frame, int pid = 0)
    {
        if (frame.Length <= 36 || frame[0] != 0x12 || frame[36] > 100) return null;
        string name = pid is 0x100B or CycloneChargingPid ? "GameSir Cyclone 2" : "GameSir G7 Pro 8K" + (Editions.TryGetValue(pid, out string? edition) && edition.Length > 0 ? " " + edition : "");
        return new(frame[36], frame[35] == 1, "", name);
    }
    public IReadOnlyList<HidDeviceInfo> SupportedCollections()
    {
        try
        {
            var infos = hid.Enumerate(Vid);
            var output = infos.Where(d => IsSupported(d.ProductId) && d.UsagePage == 0xFFF0 && d.Usage == 0x40 && (d.ProductId != CycloneChargingPid || (d.Product ?? "").Contains("cyclone", StringComparison.OrdinalIgnoreCase))).ToList();
            if (output.Any(d => d.ProductId == CycloneChargingPid))
                output.AddRange(infos.Where(d => d.ProductId == WiredPid && d.UsagePage == 0xFFF0 && !output.Contains(d)));
            return output;
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return []; }
    }
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        var cols = SupportedCollections();
        bool cyclone = cols.Any(d => d.ProductId == CycloneChargingPid);
        if (cols.Count == 0 || cols.Count > 2 || (cols.Count == 2 && !(cyclone && cols.Any(d => d.ProductId == WiredPid))))
        { diag.Add($"[GameSir] {cols.Count} vendor collection(s): not read"); return null; }
        foreach (var info in cols)
        {
            try
            {
                using var dev = ControllerHid.Open(hid, info.Path);
                int sent = dev.Write(StatusRequest);
                if (sent < 2) { diag.Add($"[GameSir] request write failed ({sent})"); continue; }
                for (int i = 0; i < 40; i++)
                {
                    var frame = dev.Read(64, 25);
                    if (frame.Length > 36 && frame[0] == 0x12 && frame[35] == 0 && frame[36] == 0) { diag.Add("[GameSir] zero state report; waiting for the real one"); continue; }
                    var reading = ParseState(frame, info.ProductId);
                    if (reading is not null) return info.ProductId == WiredPid && cyclone ? reading with { Name = "GameSir Cyclone 2" } : reading;
                }
                diag.Add($"[GameSir] pid={info.ProductId:x4}: no state report after the request");
            }
            catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[GameSir] " + e.Message); }
        }
        return null;
    }
}
