using System.Text;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// #728: LeadJoy controllers on their LiteEMF 2.4 GHz dongle (4131:3519) in XInput mode. XInput
// calls the pad wired and Windows.Gaming.Input only has its 1000/1000 placeholder, so the level
// comes from the dongle's vendor collection FF80:0001 (interface 4; 64-byte input and output
// reports, no report ID). The cable shows the same id, so it is read the same way.
// Protocol (LeadJoy's PC tool device_manager_lib.dll, "Zhiwan" protocol, as documented by Voltide
// src/Providers/LeadjoyProvider.cs at e62007d with a Saber Plus capture, and JMechan/wirebatt
// src/protocols/leadjoy_zhiwan.rs; protocol reference only): LiteEMF short frames
//   A5 <length of the whole frame> CC <MessagePack> <sum of the preceding bytes>
//   request  A5 08 CC 81 A1 63 0E 0C                 = {"c":14} (battery)
//   answer   {"c":14,"e":0,"r":{"mb":77,"sb":0,"cs":0}}  mb = level %, cs 1 = charging
// Only this one query is sent; nothing is written to the controller's settings. LeadJoy's own app
// talks on the same collection, so its answers can interleave: frames for other commands are
// skipped by their "c". The same dongle id serves more than one LeadJoy model, so the name is
// neutral.
public sealed class LeadjoyBatteryReader(IHidTransport hid, IClock? clock = null)
{
    private readonly IClock clock = clock ?? new SystemClock();
    public const ushort Vid = 0x4131, Pid = 0x3519;
    public const string Name = "LeadJoy controller";
    public const ushort Page = 0xFF80, Usage = 0x0001;
    public const int ReportSize = 64;
    public const byte Head = 0xA5, Magic = 0xCC, BatteryCommand = 14;
    public const double AnswerTimeout = 0.4;
    private const int ReadTimeoutMs = 100, DrainReads = 16, MaxFrames = 12, Attempts = 2;

    /// <summary>The 65-byte write: report ID 0, then A5 08 CC {"c":14} and the checksum.</summary>
    public static byte[] Request()
    {
        var r = new byte[ReportSize + 1];
        byte[] frame = [Head, 0x08, Magic, 0x81, 0xA1, (byte)'c', BatteryCommand];
        frame.CopyTo(r, 1);
        r[1 + frame.Length] = (byte)frame.Sum(b => b);
        return r;
    }

    /// <summary>The frame's MessagePack map, when the frame is whole and its checksum matches.
    /// A read may or may not start with the zero report ID.</summary>
    public static Dictionary<string, object?>? Message(ReadOnlySpan<byte> data)
    {
        int start = data.Length > 0 && data[0] == Head ? 0 : data.Length > 1 && data[0] == 0 && data[1] == Head ? 1 : -1;
        if (start < 0 || data.Length < start + 5 || data[start + 2] != Magic) return null;
        int length = data[start + 1];
        if (length < 5 || start + length > data.Length) return null;
        int sum = 0;
        for (int i = start; i < start + length - 1; i++) sum += data[i];
        if ((byte)sum != data[start + length - 1]) return null;
        int pos = start + 3;
        try { return MessagePack.Read(data, ref pos, start + length - 1) as Dictionary<string, object?>; }
        catch (FormatException) { return null; }
    }

    public static ControllerBatteryReading? ParseAnswer(ReadOnlySpan<byte> data)
    {
        var message = Message(data);
        if (message is null || Number(message, "c") != BatteryCommand || Number(message, "e") != 0) return null;
        if (!message.TryGetValue("r", out var body) || body is not Dictionary<string, object?> r) return null;
        if (Number(r, "mb") is not { } level || level is < 1 or > 100) return null;
        long? cs = Number(r, "cs");
        return new((int)level, cs == 1, "", Name, cs is 0 or 1);
    }

    private static long? Number(Dictionary<string, object?> map, string key) =>
        map.TryGetValue(key, out var value) ? value switch { long n => n, bool b => b ? 1 : 0, _ => null } : null;

    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    /// <summary>Ask the dongle (or cable) about the controller; null when nothing answers.</summary>
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = hid.Enumerate(Vid); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return null; }
        var candidates = infos.Where(d => d.VendorId == Vid && d.InterfaceNumber == 4 && d.ProductId == Pid && d.UsagePage == Page && d.Usage == Usage).ToArray();
        if (candidates.Length == 0) { diag.Add("    [LeadJoy] no 0xFF80:0x0001 collection"); return null; }
        if (candidates.Length > 1 && candidates.Any(d => Encoding.Latin1.GetString(d.Path).Count(ch => ch == '#') < 3))
        {
            diag.Add("    [LeadJoy] multiple collections without Windows endpoint information");
            return null;
        }
        // #778 review: the cable and the dongle share 4131:3519, so two devices can each show this
        // collection while XInput has one pad, and nothing ties either of them to that slot. One
        // device is asked as before (the first collection that answers wins). With several, each
        // is asked; if more than one answers, the level is left unknown instead of letting
        // enumeration order pick whose battery the tray shows.
        var devices = candidates.GroupBy(d => Endpoint(d.Path), StringComparer.Ordinal).ToArray();
        if (devices.Length > 1) diag.Add($"    [LeadJoy] {devices.Length} devices with the vendor collection");
        ControllerBatteryReading? found = null;
        int answered = 0;
        foreach (var device in devices)
            foreach (var info in device)
                if (Read(info.Path, diag) is { } reading) { found ??= reading; answered++; break; }
        if (answered <= 1) return found;
        diag.Add($"    [LeadJoy] {answered} devices answered for one controller; level left unknown");
        return null;
    }

    /// <summary>The device a collection path belongs to. Windows names each collection of one
    /// interface "...&amp;mi_04&amp;col02#&lt;parent instance&gt;&amp;0001#{class}", so dropping
    /// "&amp;colNN" and the trailing collection index leaves one key per interface of one device.</summary>
    public static string Endpoint(ReadOnlySpan<byte> path)
    {
        var parts = Encoding.Latin1.GetString(path).ToLowerInvariant().Split('#');
        if (parts.Length < 4) return string.Join('#', parts);
        string hardware = parts[1], instance = parts[2];
        int col = hardware.LastIndexOf("&col", StringComparison.Ordinal);
        if (col >= 0 && col + 6 == hardware.Length && hardware[(col + 4)..].All(char.IsAsciiHexDigit)) parts[1] = hardware[..col];
        int index = instance.LastIndexOf('&');
        if (index >= 0 && index + 5 == instance.Length && instance[(index + 1)..].All(char.IsAsciiHexDigit)) parts[2] = instance[..index];
        return string.Join('#', parts);
    }

    public ControllerBatteryReading? Read(byte[] path, List<string> diag)
    {
        IHidDevice dev;
        try { dev = ControllerHid.Open(hid, path); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [LeadJoy] open: " + e.Message); return null; }
        using (dev)
        {
            ControllerHid.Drain(dev, ReportSize + 1, DrainReads);
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                int sent;
                try { sent = dev.Write(Request()); }
                catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [LeadJoy] write failed: " + e.Message); return null; }
                if (sent < 0) { diag.Add($"    [LeadJoy] write refused ({sent})"); return null; }
                double deadline = clock.UnixSeconds + AnswerTimeout;
                int frames = 0;
                while (frames < MaxFrames)
                {
                    int left = (int)((deadline - clock.UnixSeconds) * 1000);
                    if (left < 1) break;
                    byte[] data;
                    try { data = dev.Read(ReportSize + 1, Math.Min(left, ReadTimeoutMs)); }
                    catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [LeadJoy] read failed: " + e.Message); return null; }
                    if (data.Length == 0) continue;
                    frames++;
                    if (ParseAnswer(data) is { } got)
                    {
                        diag.Add("    [LeadJoy] answer: " + Hex(data, 32));
                        diag.Add($"    [LeadJoy] -> {got.Level}%, charging={(got.ChargingKnown ? got.Charging.ToString() : "unknown")}");
                        return got;
                    }
                    diag.Add("    [LeadJoy] other frame skipped: " + Hex(data, 16));
                }
            }
            diag.Add("    [LeadJoy] no battery answer (controller off or asleep, or LeadJoy's app is using the dongle)");
            return null;
        }
    }

    // The MessagePack subset the controller answers with: maps, short strings, integers, nil and
    // booleans. Anything else rejects the frame.
    private static class MessagePack
    {
        public static object? Read(ReadOnlySpan<byte> b, ref int p, int end)
        {
            byte t = Take(b, ref p, end);
            if (t <= 0x7F) return (long)t;
            if (t >= 0xE0) return (long)(sbyte)t;
            if ((t & 0xF0) == 0x80) return Map(b, ref p, end, t & 0x0F);
            if ((t & 0xE0) == 0xA0) return Text(b, ref p, end, t & 0x1F);
            return t switch
            {
                0xC0 => null,
                0xC2 => false,
                0xC3 => true,
                0xCC => (long)Unsigned(b, ref p, end, 1),
                0xCD => (long)Unsigned(b, ref p, end, 2),
                0xCE => (long)Unsigned(b, ref p, end, 4),
                0xD0 => (long)(sbyte)Unsigned(b, ref p, end, 1),
                0xD1 => (long)(short)Unsigned(b, ref p, end, 2),
                0xD2 => (long)(int)Unsigned(b, ref p, end, 4),
                0xD9 => Text(b, ref p, end, (int)Unsigned(b, ref p, end, 1)),
                _ => throw new FormatException($"MessagePack type 0x{t:x2}"),
            };
        }
        private static Dictionary<string, object?> Map(ReadOnlySpan<byte> b, ref int p, int end, int count)
        {
            var map = new Dictionary<string, object?>(StringComparer.Ordinal);
            for (int i = 0; i < count; i++)
            {
                if (Read(b, ref p, end) is not string key) throw new FormatException("MessagePack key is not a string");
                map[key] = Read(b, ref p, end);
            }
            return map;
        }
        private static string Text(ReadOnlySpan<byte> b, ref int p, int end, int length)
        {
            if (p + length > end) throw new FormatException("MessagePack string overrun");
            string s = Encoding.UTF8.GetString(b.Slice(p, length)); p += length; return s;
        }
        private static uint Unsigned(ReadOnlySpan<byte> b, ref int p, int end, int size)
        {
            uint v = 0;
            for (int i = 0; i < size; i++) v = v << 8 | Take(b, ref p, end);
            return v;
        }
        private static byte Take(ReadOnlySpan<byte> b, ref int p, int end) => p < end ? b[p++] : throw new FormatException("MessagePack overrun");
    }
}
