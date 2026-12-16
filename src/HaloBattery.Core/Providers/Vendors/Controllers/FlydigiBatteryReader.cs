using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// SDL src/joystick/hidapi/SDL_hidapi_flydigi.c, SDL_hidapi.c collection filtering;
// ARCH07 before INFO01/02 with zeroed/numbered/padded documented request forms.
// Exact Python protocol/source: providers/flydigi.py. Only its known Vader5 model
// uses the step20 scale; no unverified model/scale is inferred from a reply id.
//
// Apex 5 (37d7:2501): clean-room port of the protocol facts in BatteryHub
// (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at commit 1f964ae1, src/drivers/flydigi.cpp;
// protocol reference only, no code copied. Same FFA0:0001 collection and the same two SDL queries,
// but sent as output report 03 (SDL's FLYDIGI_V2_CMD_REPORT_ID): 03 5A A5 07 00 00 (architecture),
// then 03 5A A5 01 02 00 (info). The info reply must name an Apex 5 model id in byte 5 (128, 129,
// 133, 134, 135; 135 was seen by BatteryHub on a real Apex 5 on its receiver) and a link byte 6
// that fits the architecture answer (a "modern" 01 00 architecture allows 0-1, otherwise 1-2).
// Battery byte 11 as for the Vader 5 Pro (state << 4 | 0-5 step of 20 %). BatteryHub tested the
// Apex 5 on its 2.4 GHz receiver and a USB cable; Halo has not tested it.
public sealed class FlydigiBatteryReader(IHidTransport hid, IClock? clock = null, Func<double>? monotonicSeconds = null)
{
    public const ushort Vid = 0x37D7, Apex5Pid = 0x2501;
    public const string Apex5Name = "FlyDigi Apex 5";
    private static readonly byte[] Apex5Models = [128, 129, 133, 134, 135];
    public static byte[] Apex5ArchRequest => [3, 0x5A, 0xA5, 7, 0, 0];
    public static byte[] Apex5InfoRequest => [3, 0x5A, 0xA5, 1, 2, 0];
    private readonly Func<double> monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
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
    /// <summary>The Apex 5's vendor collections (enumerated separately from <see cref="Collections"/>,
    /// which stays the Vader 5 Pro's).</summary>
    public IReadOnlyList<HidDeviceInfo> Apex5Collections()
    {
        try { return hid.Enumerate(Vid).Where(d => d.ProductId == Apex5Pid && d.UsagePage == 0xFFA0 && d.Usage == 1).ToArray(); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return []; }
    }
    /// <summary>A 5A A5 frame answering <paramref name="command"/>, with or without a leading input report id.</summary>
    public static byte[]? Frame(ReadOnlySpan<byte> frame, byte command)
    {
        var body = frame.Length > 0 && frame[0] == 0x5A ? frame : frame.Length > 0 ? frame[1..] : frame;
        return body.Length >= 5 && body[0] == 0x5A && body[1] == 0xA5 && body[2] == command ? body.ToArray() : null;
    }
    /// <summary>Apex 5 info reply checked against the model ids and the link byte BatteryHub accepts.</summary>
    public static ControllerBatteryReading? ParseApex5(ReadOnlySpan<byte> info, bool modern)
    {
        if (info.Length < 12 || Array.IndexOf(Apex5Models, info[5]) < 0) return null;
        int connection = info[6];
        if (modern ? connection > 1 : connection is not (1 or 2)) return null;
        var battery = Battery(info[11] >> 4, info[11] & 15);
        return battery is { } b ? new(b.Level, b.Charging, b.Approx, Apex5Name) : null;
    }
    private byte[]? Answer(IHidDevice dev, byte command)
    {
        // 0.8 s per answer, as BatteryHub waits; the read count also bounds a clock that stands still.
        double deadline = monotonic() + 0.8;
        for (int reads = 0; reads < 40; reads++)
        {
            int left = (int)((deadline - monotonic()) * 1000);
            if (left < 1) break;
            var data = dev.Read(32, Math.Min(left, 50));
            if (data.Length > 0 && Frame(data, command) is { } body) return body;
        }
        return null;
    }
    public ControllerBatteryReading? ReadApex5(byte[] path, List<string> diag)
    {
        try
        {
            using var dev = ControllerHid.Open(hid, path);
            ControllerHid.Drain(dev, 32, 40);
            if (dev.Write(Apex5ArchRequest) < 0) { diag.Add("[Flydigi] Apex 5 architecture write failed"); return null; }
            var arch = Answer(dev, 7);
            bool modern = arch is not null && arch[3] == 1 && arch[4] == 0;
            if (dev.Write(Apex5InfoRequest) < 0) { diag.Add("[Flydigi] Apex 5 info write failed"); return null; }
            if (Answer(dev, 1) is not { } info) { diag.Add("[Flydigi] Apex 5: no info reply"); return null; }
            var reading = ParseApex5(info, modern);
            diag.Add(info.Length >= 12
                ? $"[Flydigi] Apex 5 info: model={info[5]} connection={info[6]} modern={modern} battery byte=0x{info[11]:x2} -> {(reading is null ? "refused" : reading.Level + "%")}"
                : $"[Flydigi] Apex 5 info reply too short ({info.Length} bytes)");
            return reading;
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[Flydigi] " + e.Message); }
        return null;
    }
    public ControllerBatteryReading? ReadApex5Connected(List<string> diag)
    {
        foreach (var info in Apex5Collections())
            if (ReadApex5(info.Path, diag) is { } reading) return reading;
        return null;
    }
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        foreach (var info in Collections())
        { var result = ReadBattery(info.Path, diag, "FlyDigi Vader 5 Pro"); if (result is not null) return result; }
        return null;
    }
}
