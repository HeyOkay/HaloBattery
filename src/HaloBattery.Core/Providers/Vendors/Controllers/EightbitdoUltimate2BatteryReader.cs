using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// Request and offsets: MiguelSanzBr/8bitdo-ultimate2-linux (MIT),
// src/ultimate2/protocol.py QUERY_PAD/ANSWER_PAD and device.py pad_status,
// reverse engineered official Ultimate Software V2; see providers/eightbitdo_ultimate2.py.
// The Ultimate 2C Wireless receiver in XInput mode (2DC8:310A, #758) has the same ff7a:0001 vendor
// collection, and BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0) at 1f964ae1,
// src/drivers/eightbitdo.cpp (PollVendorCollection), sends it the same read-only pad query.
// Protocol reference only; untested on a 2C by BatteryHub and by Halo.
public sealed class EightbitdoUltimate2BatteryReader(IHidTransport hid, IClock? clock = null)
{
    private readonly IClock clock = clock ?? new SystemClock();
    public const ushort Vid = 0x2DC8, Pid = 0x310B, Ultimate2cPid = 0x310A;
    public const string Name = "8BitDo Ultimate 2", Ultimate2cName = "8BitDo Ultimate 2C Wireless";
    public static bool IsSupported(int pid) => pid is Pid or Ultimate2cPid;
    public static string NameFor(int pid) => pid == Ultimate2cPid ? Ultimate2cName : Name;
    public static byte[] QueryPad => [0x81, 4, 0x21, 1, 0, 0, 6];
    public static byte[] AnswerPad => [2, 4, 4, 0, 0x21, 1];
    public static byte[] QueryInfo => [0x81, 4, 0, 1];
    public static byte[] AnswerInfo => [2, 4, 4, 0, 0, 1];
    public static byte[] Frame(ReadOnlySpan<byte> raw) => ControllerHid.Pad(raw, 64);
    public static ControllerBatteryReading? ParsePadAnswer(ReadOnlySpan<byte> data, string name = Name) => data.Length > 23 && data.StartsWith(AnswerPad) && data[18] is >= 1 and <= 100 ? new(data[18], false, "", name, false) : null;
    public static int? ParseInfoPid(ReadOnlySpan<byte> data) => data.Length > 23 && data.StartsWith(AnswerInfo) ? data[22] | data[23] << 8 : null;
    private byte[]? Ask(IHidDevice dev, byte[] raw, byte[] want, List<string> diag, string label)
    {
        ControllerHid.Drain(dev, 64, 16);
        int sent;
        try { sent = dev.Write(Frame(raw)); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add($"[8BitDo Ultimate 2] {label}: write failed: {e.Message}"); return null; }
        if (sent < 0) { diag.Add($"[8BitDo Ultimate 2] {label}: write refused ({sent})"); return null; }
        double deadline = clock.UnixSeconds + 0.25;
        int frames = 0;
        while (frames < 8)
        {
            int left = (int)((deadline - clock.UnixSeconds) * 1000);
            if (left < 1) break;
            byte[] data;
            try { data = dev.Read(64, Math.Min(left, 25)); }
            catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add($"[8BitDo Ultimate 2] {label}: read failed: {e.Message}"); return null; }
            if (data.Length == 0) continue;
            frames++;
            if (data.AsSpan().StartsWith(want)) return data;
            diag.Add($"[8BitDo Ultimate 2] {label}: other frame skipped");
        }
        diag.Add($"[8BitDo Ultimate 2] {label}: no answer within 0.25 s");
        return null;
    }
    public ControllerBatteryReading? Query(byte[] path, List<string> diag, string name = Name)
    {
        try
        {
            using var dev = ControllerHid.Open(hid, path);
            var info = Ask(dev, QueryInfo, AnswerInfo, diag, "device info");
            int? pid = ParseInfoPid(info);
            if (pid is not null) diag.Add($"[8BitDo Ultimate 2] answered by 0x{pid:x4}");
            var answer = Ask(dev, QueryPad, AnswerPad, diag, "controller query");
            if (answer is null) { diag.Add("[8BitDo Ultimate 2] the controller did not answer: on its cable, switched off, or this dongle does not pass the query on"); return null; }
            if (answer.Length <= 23) { diag.Add($"[8BitDo Ultimate 2] short controller answer ({answer.Length} bytes)"); return null; }
            var reading = ParsePadAnswer(answer, name);
            if (reading is not null) diag.Add($"[8BitDo Ultimate 2] -> {reading.Level}%, charging state not in the answer");
            return reading;
        }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("[8BitDo Ultimate 2] open: " + e.Message); return null; }
    }
    public ControllerBatteryReading? ReadConnected(List<string> diag, ushort pid = Pid)
    {
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = hid.Enumerate(Vid); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return null; }
        var candidates = IsSupported(pid) ? infos.Where(d => d.ProductId == pid && d.UsagePage == 0xFF7A && d.Usage == 1).ToArray() : [];
        if (candidates.Length == 0) diag.Add("[8BitDo Ultimate 2] no 0xFF7A:0x0001 collection");
        foreach (var info in candidates)
        { var reading = Query(info.Path, diag, NameFor(pid)); if (reading is not null) return reading; }
        return null;
    }
}
