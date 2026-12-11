using System.Globalization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors.Controllers;

// providers/eightbitdo_3c.py (#553): 8BitDo Ultimate 3C+ on its 2.4 GHz dongle (2dc8:2069).
// The frame is from the reporter of #553, who read it out of 8BitDo Ultimate Software V2 1.38
// (HIDManage.readGamePadNewVersion -> Dinput.loadVersion2, the 0x2069 case) and confirmed it on
// hardware (98 % on the dongle against 98 % over Bluetooth, then 89 % against 90 %).
//   usage page 0xFFA0, usage 0x0001, output report 0x81, input report 0x02 (64 bytes)
//   request   81 85 C0 00 00 ...                     zero-padded to 64 bytes
//   answer    02 05 ...   [6] payload length, [8..9] CRC-16/MODBUS of the payload
//             [18..19] the controller's own PID, [21] battery %, [22..23] firmware x100
// No charging flag: the level is a plain percentage and charging stays unknown. Only the
// 0xFFA0 collection is opened; the pad's XInput collection is never touched. The request is
// a query: nothing is written to the controller's settings. The idle dongle re-enumerates
// as 2dc8:207d, which needs no handling.
public sealed class Eightbitdo3cBatteryReader(IHidTransport hid, IClock? clock = null)
{
    private readonly IClock clock = clock ?? new SystemClock();
    public const ushort Vid = 0x2DC8, Pid = 0x2069, IdlePid = 0x207D;
    public const string Name = "8BitDo Ultimate 3C+";
    public const ushort Page = 0xFFA0, Usage = 0x0001;
    public const int ReportSize = 64;
    public static byte[] Query => [0x81, 0x85, 0xC0];
    private const int LengthByte = 6, CrcLo = 8, CrcHi = 9, PadPidLo = 18, PadPidHi = 19, LevelByte = 21, FirmwareLo = 22, FirmwareHi = 23;
    // The fields read run to byte 23, so the declared payload has to cover them and the read has to
    // contain it: a CRC over fewer bytes would leave the level unverified (review on #683).
    private const int PayloadEnd = 24, MinPayload = PayloadEnd - PadPidLo;
    public const double AnswerTimeout = 0.5;
    private const int ReadTimeoutMs = 50, DrainReads = 16, MaxFrames = 8;

    public static byte[] Frame(ReadOnlySpan<byte> raw) => ControllerHid.Pad(raw, ReportSize);
    /// <summary>CRC-16/MODBUS, as the V2 app computes it over the payload.</summary>
    public static int Crc16Modbus(ReadOnlySpan<byte> data)
    {
        int crc = 0xFFFF;
        foreach (byte value in data)
        {
            crc ^= value;
            for (int i = 0; i < 8; i++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xA001 : crc >> 1;
        }
        return crc;
    }
    /// <summary>The CRC-checked payload, or null when its length cannot be trusted; a short read
    /// is not a shorter payload.</summary>
    public static byte[]? Payload(ReadOnlySpan<byte> answer)
    {
        if (answer.Length <= LevelByte) return null;
        int length = answer[LengthByte];
        if (length < MinPayload || length > ReportSize - PadPidLo) return null;
        if (answer.Length < PadPidLo + length) return null;
        return answer.Slice(PadPidLo, length).ToArray();
    }
    /// <summary>The controller's plain percentage, CRC-checked; null for anything else. V2 retries
    /// up to five times, so report byte 1 may be 0x04 or 0x05.</summary>
    public static ControllerBatteryReading? ParseAnswer(ReadOnlySpan<byte> data)
    {
        if (data.Length < PayloadEnd) return null;
        if (data[0] != 0x02 || data[1] is not (0x04 or 0x05) || data[4] != 0xC0) return null;
        if (Payload(data) is not { } body) return null;
        if ((data[CrcLo] | data[CrcHi] << 8) != Crc16Modbus(body)) return null;
        int level = data[LevelByte];
        return level is >= 1 and <= 100 ? new(level, false, "", Name, false) : null;
    }
    public static int? PadPid(ReadOnlySpan<byte> data) => data.Length <= PadPidHi ? null : data[PadPidLo] | data[PadPidHi] << 8;
    private static string Hex(ReadOnlySpan<byte> data, int limit) => string.Join(" ", data[..Math.Min(limit, data.Length)].ToArray().Select(b => b.ToString("x2")));

    /// <summary>Ask the dongle about the controller once; null when nothing answers.</summary>
    public ControllerBatteryReading? ReadConnected(List<string> diag)
    {
        IReadOnlyList<HidDeviceInfo> infos;
        try { infos = hid.Enumerate(Vid); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { return null; }
        var candidates = infos.Where(d => d.ProductId == Pid && d.UsagePage == Page && d.Usage == Usage).ToArray();
        if (candidates.Length == 0) { diag.Add("    [8BitDo Ultimate 3C+] no 0xFFA0:0x0001 collection"); return null; }
        foreach (var info in candidates)
            if (Read(info.Path, diag) is { } reading) return reading;
        return null;
    }

    public ControllerBatteryReading? Read(byte[] path, List<string> diag)
    {
        IHidDevice dev;
        try { dev = ControllerHid.Open(hid, path); }
        catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [8BitDo Ultimate 3C+] open: " + e.Message); return null; }
        using (dev)
        {
            ControllerHid.Drain(dev, ReportSize, DrainReads);
            int sent;
            try { sent = dev.Write(Frame(Query)); }
            catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [8BitDo Ultimate 3C+] write failed: " + e.Message); return null; }
            if (sent < 0) { diag.Add($"    [8BitDo Ultimate 3C+] write refused ({sent})"); return null; }
            double deadline = clock.UnixSeconds + AnswerTimeout;
            int frames = 0;
            while (frames < MaxFrames)
            {
                int left = (int)((deadline - clock.UnixSeconds) * 1000);
                if (left < 1) break;
                byte[] data;
                try { data = dev.Read(ReportSize, Math.Min(left, ReadTimeoutMs)); }
                catch (Exception e) when (ControllerHid.IsIo(e)) { diag.Add("    [8BitDo Ultimate 3C+] read failed: " + e.Message); return null; }
                if (data.Length == 0) continue;
                frames++;
                if (ParseAnswer(data) is { } got)
                {
                    int firmware = data[FirmwareLo] | data[FirmwareHi] << 8;
                    diag.Add("    [8BitDo Ultimate 3C+] answer: " + Hex(data, 32));
                    diag.Add($"    [8BitDo Ultimate 3C+] controller pid 0x{PadPid(data):x4}, firmware {(firmware / 100.0).ToString("F2", CultureInfo.InvariantCulture)} -> {got.Level}%, charging state not in the answer");
                    return got;
                }
                diag.Add("    [8BitDo Ultimate 3C+] other frame skipped: " + Hex(data, 12));
            }
            diag.Add($"    [8BitDo Ultimate 3C+] no answer within {AnswerTimeout.ToString("F2", CultureInfo.InvariantCulture)} s (controller off, or in Bluetooth mode)");
            return null;
        }
    }
}
