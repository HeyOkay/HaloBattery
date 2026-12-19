using System.Globalization;
using System.Text;

namespace HaloBattery.Core.Providers.Vendors.Earbuds;

/// <summary>One CRC-valid frame of Huawei's earbud control protocol: the command and its
/// parameters (type -> value; a repeated type keeps the last value).</summary>
public sealed record HuaweiBudsFrame(ushort Command, IReadOnlyDictionary<byte, byte[]> Parameters)
{
    /// <summary>"1=53 2=535345 3=010101" - the parameters as hex, for diagnostics.</summary>
    public string Describe() => string.Join(" ", Parameters.OrderBy(pair => pair.Key)
        .Select(pair => pair.Key.ToString(CultureInfo.InvariantCulture) + "=" + (pair.Value.Length == 0 ? "-" : Convert.ToHexString(pair.Value))));
}

/// <summary>A battery frame: levels 0..100, or null when missing or out of range; the charging
/// flags as sent (left, right, case when there are three).</summary>
public sealed record HuaweiBudsBattery(int? Left, int? Right, int? Case, int? Overall, byte[] Flags)
{
    /// <summary>Charging is only known when three flags (left, right, case) were sent.</summary>
    public bool ChargingKnown => Flags.Length == 3;
    public bool BudsCharging => ChargingKnown && (Flags[0] != 0 || Flags[1] != 0);
    public bool CaseCharging => ChargingKnown && Flags[2] != 0;

    /// <summary>The earbud that runs out first. An earbud reported as 0 next to a live one is taken
    /// as absent (as the Python test build); with no earbud levels the overall level is used.</summary>
    public int? BudsLevel
    {
        get
        {
            int[] pair = new[] { Left, Right }.Where(value => value is not null).Select(value => value!.Value).ToArray();
            int[] live = pair.Where(value => value > 0).ToArray();
            if (live.Length > 0) return live.Min();
            return Overall ?? (pair.Length > 0 ? pair.Min() : null);
        }
    }

    /// <summary>The case is shown only while it reports a level above 0; 0 is treated as not
    /// reported, as the Python test build does.</summary>
    public int? CaseLevel => Case is > 0 ? Case : null;

    public string Describe()
    {
        static string Pct(int? value) => value is int level ? level.ToString(CultureInfo.InvariantCulture) + "%" : "?";
        return $"left {Pct(Left)}, right {Pct(Right)}, case {Pct(Case)}, overall {Pct(Overall)}, " +
            $"charging flags {(Flags.Length == 0 ? "-" : Convert.ToHexString(Flags))}";
    }
}

/// <summary>
/// HUAWEI FreeBuds' private control protocol on a Bluetooth Classic RFCOMM channel (#663).
/// Big-endian frame, CRC-16/XMODEM over everything before the CRC:
/// <c>5A &lt;len:2&gt; 00 &lt;command:2&gt; &lt;TLV...&gt; &lt;crc:2&gt;</c>, len = 1 + 2 + len(TLVs);
/// each TLV is <c>&lt;type:1&gt; &lt;length:1&gt; &lt;value&gt;</c>.
/// Source: hrbtnog/freebuds-client (MIT) docs/PROTOCOL.md and src/freebuds/core/protocol.py,
/// captured on a FreeBuds Pro 5; cross-checked with melianmiko/OpenFreebuds (protocol reference
/// only, no code taken). The only request this app ever sends is <see cref="BatteryRequest"/>.
/// </summary>
public static class HuaweiBudsProtocol
{
    public const byte Start = 0x5A;
    public const ushort CommandBattery = 0x0108, CommandBatteryNotify = 0x0127;
    /// <summary>A length field claiming more than this is not a frame start.</summary>
    public const int MaxFrame = 1024;

    /// <summary>GET_BATTERY (0x0108) asking for parameters 1, 2 and 3 with empty values:
    /// <c>5A 00 09 00 01 08 01 00 02 00 03 00 FB B9</c>.</summary>
    public static IReadOnlyList<byte> BatteryRequest { get; } =
        Array.AsReadOnly(Encode(CommandBattery, [(1, []), (2, []), (3, [])]));

    public static ushort Crc16Xmodem(ReadOnlySpan<byte> data)
    {
        int crc = 0;
        foreach (byte value in data)
        {
            crc ^= value << 8;
            for (int bit = 0; bit < 8; bit++)
                crc = (crc & 0x8000) != 0 ? ((crc << 1) ^ 0x1021) & 0xFFFF : (crc << 1) & 0xFFFF;
        }
        return (ushort)crc;
    }

    public static byte[] Encode(ushort command, IEnumerable<(byte Type, byte[] Value)> parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        var body = new List<byte> { (byte)(command >> 8), (byte)command };
        foreach (var (type, value) in parameters)
        {
            if (value.Length > 255) throw new ArgumentException("A parameter value holds at most 255 bytes.", nameof(parameters));
            body.Add(type); body.Add((byte)value.Length); body.AddRange(value);
        }
        int length = body.Count + 1;
        if (length + 5 > MaxFrame) throw new ArgumentException("Frame too long.", nameof(parameters));
        var frame = new List<byte>(length + 5) { Start, (byte)(length >> 8), (byte)length, 0x00 };
        frame.AddRange(body);
        ushort crc = Crc16Xmodem(frame.ToArray());
        frame.Add((byte)(crc >> 8)); frame.Add((byte)crc);
        return frame.ToArray();
    }

    /// <summary>Takes every complete, CRC-valid frame from the front of <paramref name="buffer"/>
    /// and leaves an incomplete one there for the next read. Bytes before a frame start, a header
    /// that cannot be a frame and a frame with a wrong CRC are skipped one byte at a time, so a
    /// real frame right behind them is still found; a CRC-valid frame whose parameters overrun it
    /// is dropped whole.</summary>
    public static IReadOnlyList<HuaweiBudsFrame> Split(List<byte> buffer)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        var frames = new List<HuaweiBudsFrame>();
        while (true)
        {
            int start = buffer.IndexOf(Start);
            if (start < 0) { buffer.Clear(); return frames; }
            buffer.RemoveRange(0, start);
            if (buffer.Count < 6) return frames;
            int length = (buffer[1] << 8) | buffer[2];
            int total = length + 5;
            if (buffer[3] != 0x00 || length < 3 || total > MaxFrame) { buffer.RemoveAt(0); continue; }
            if (buffer.Count < total) return frames;
            byte[] frame = buffer.GetRange(0, total).ToArray();
            if (Crc16Xmodem(frame.AsSpan(0, total - 2)) != (ushort)((frame[^2] << 8) | frame[^1])) { buffer.RemoveAt(0); continue; }
            buffer.RemoveRange(0, total);
            var parameters = new Dictionary<byte, byte[]>();
            bool whole = true;
            for (int i = 6; i < total - 2;)
            {
                if (i + 2 > total - 2 || i + 2 + frame[i + 1] > total - 2) { whole = false; break; }
                parameters[frame[i]] = frame.AsSpan(i + 2, frame[i + 1]).ToArray();
                i += 2 + frame[i + 1];
            }
            if (whole) frames.Add(new((ushort)((frame[4] << 8) | frame[5]), parameters));
        }
    }

    public static bool IsBattery(HuaweiBudsFrame frame) =>
        frame.Command is CommandBattery or CommandBatteryNotify;

    /// <summary>The battery of a 0x0108 reply or 0x0127 notification: parameter 1 = overall level,
    /// 2 = left, right, case, 3 = charging flags in the same order. Null when the frame carries
    /// neither three earbud/case levels nor an overall level. A level above 100 is unknown.</summary>
    public static HuaweiBudsBattery? ParseBattery(HuaweiBudsFrame frame)
    {
        ArgumentNullException.ThrowIfNull(frame);
        if (!IsBattery(frame)) return null;
        byte[] trio = frame.Parameters.GetValueOrDefault((byte)2) ?? [];
        byte[] overall = frame.Parameters.GetValueOrDefault((byte)1) ?? [];
        if (trio.Length != 3 && overall.Length != 1) return null;
        static int? Level(byte value) => value <= 100 ? value : null;
        return new(trio.Length == 3 ? Level(trio[0]) : null, trio.Length == 3 ? Level(trio[1]) : null,
            trio.Length == 3 ? Level(trio[2]) : null, overall.Length == 1 ? Level(overall[0]) : null,
            frame.Parameters.GetValueOrDefault((byte)3) ?? []);
    }

    /// <summary>"5A 00 09 ..." - at most <paramref name="limit"/> bytes, then the total count.</summary>
    public static string Hex(IReadOnlyList<byte> data, int limit = 64)
    {
        var text = new StringBuilder();
        for (int i = 0; i < Math.Min(data.Count, limit); i++)
        {
            if (i > 0) text.Append(' ');
            text.Append(data[i].ToString("X2", CultureInfo.InvariantCulture));
        }
        if (data.Count > limit) text.Append(CultureInfo.InvariantCulture, $" ... ({data.Count} bytes)");
        return text.ToString();
    }
}
