using System.Text;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/dji.py and tests/test_dji.py captured118/86/182-byte frames.
// ShadowBitBasher/DJI-Mic-Control PROTOCOL.md: passive DUML, both CRC16 seeds.
// No CRC8 gate, write, configuration command or guessed firmware fallback added.
public sealed record DjiTransmitter(int Unit, int Gauge, bool Charging, string Raw);
public readonly record struct DjiFrameSplit(IReadOnlyList<byte[]> Frames, byte[] Rest);
public static class DjiProtocol
{
    private static readonly int[] table = MakeTable();
    private static int[] MakeTable()
    {
        var result = new int[256];
        for (int i = 0; i < result.Length; i++)
        {
            int c = i; for (int bit = 0; bit < 8; bit++) c = (c & 1) != 0 ? (c >> 1) ^ 0x8408 : c >> 1; result[i] = c;
        }
        return result;
    }
    public static int Crc16(ReadOnlySpan<byte> data, int init = 0)
    { int crc = init; foreach (byte value in data) crc = (crc >> 8) ^ table[(crc ^ value) & 255]; return crc; }
    public static bool CrcOk(ReadOnlySpan<byte> frame) => Crc16(frame, 0x3692) == 0 || Crc16(frame) == 0xbb01;
    public static DjiFrameSplit SplitFrames(ReadOnlySpan<byte> buffer)
    {
        var frames = new List<byte[]>(); int i = 0;
        while (i + 3 < buffer.Length)
        {
            if (buffer[i] != 0x55 || buffer[i + 2] != 4) { i++; continue; }
            int length = buffer[i + 1]; if (length < 14) { i++; continue; }
            if (i + length > buffer.Length) break;
            frames.Add(buffer.Slice(i, length).ToArray()); i += length;
        }
        return new(frames, buffer[i..].ToArray());
    }
    public static string Dialect(ReadOnlySpan<byte> frame) => frame.Length > 11 && frame[9] == 0x5b && frame[10] == 3 ? frame[11] == 3 ? "v2" : "v1" : "?";
    private static string SourceAscii(ReadOnlySpan<byte> data)
    {
        // Python ascii errors="replace" produces U+FFFD for EACH invalid byte,
        // whereas Encoding.ASCII would produce '?'. Strip only NUL and space.
        var chars = new char[data.Length]; for (int i = 0; i < data.Length; i++) chars[i] = data[i] < 128 ? (char)data[i] : '\ufffd';
        return new string(chars).Trim('\0', ' ');
    }
    public static IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> IdentityRecords(ReadOnlySpan<byte> frame)
    {
        var units = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal); int i = 14, end = Math.Max(14, frame.Length - 2);
        while (i + 6 <= end)
        {
            int tag = frame[i], unit = frame[i + 1], length = frame[i + 5]; if (i + 6 + length > frame.Length) break;
            var data = frame.Slice(i + 6, length); string? name = unit switch { 0 => "rx", 1 => "tx1", 2 => "tx2", _ => null };
            if (name is not null)
            {
                // A known unit with an unrelated tag still has an empty record,
                // exactly as source setdefault; later identity packets merge it.
                if (!units.TryGetValue(name, out var info)) units[name] = info = new(StringComparer.Ordinal);
                if (tag == 1 && data.Length >= 18)
                {
                    info["firmware"] = $"{data[3]}.{data[2]}.{data[1]}.{data[0]}";
                    info["serial"] = SourceAscii(data.Slice(4, 14));
                }
                else if (tag == 6) info["product"] = SourceAscii(data);
            }
            i += 6 + length;
        }
        return units.ToDictionary(pair => pair.Key, pair => (IReadOnlyDictionary<string, string>)pair.Value, StringComparer.Ordinal);
    }
    public static IReadOnlySet<int> RecordTags(ReadOnlySpan<byte> frame)
    {
        var tags = new HashSet<int>(); int i = 14, end = Math.Max(14, frame.Length - 2);
        while (i + 6 <= end)
        {
            int tag = frame[i], length = frame[i + 5]; if (i + 6 + length > frame.Length) break;
            tags.Add(tag); i += 6 + length;
        }
        return tags;
    }
    public static IReadOnlyDictionary<string, DjiTransmitter>? DecodeStatus(ReadOnlySpan<byte> frame)
    {
        if (Dialect(frame) != "v2" || frame.Length is not (54 or 86 or 118)) return null;
        var result = new Dictionary<string, DjiTransmitter>(StringComparer.Ordinal);
        for (int i = 0; i < (frame.Length - 54) / 32; i++)
        {
            var slot = frame.Slice(52 + 32 * i, 32); int unit = slot[1]; if (unit is not (1 or 2)) continue;
            result["tx" + unit] = new(unit, (slot[7] >> 2) & 7, (slot[7] & 2) != 0,
                string.Join(" ", slot.ToArray().Select(value => value.ToString("x2"))));
        }
        return result;
    }
}
