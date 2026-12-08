using HaloBattery.Core.Providers.Generic;

namespace HaloBattery.Core.Providers.Vendors.Shared;

// providers/compx.py: report8/17-byte CompX frame; python-pulsar-mouse-tool,
// OpenMouse drivers/atk and mouse.xyz get_Crc(). Caps uses ONLY the accepted
// desired-access-zero reader. This helper is not a provider and owns no HID IO.
// Cache includes unknown/null; paths are exact bytes, not normalized strings.
public sealed class CompXProtocol(IGenericHidReportCaps? caps = null)
{
    public const int PayloadLength = 17, ReadAttempts = 4, ReadTimeoutMs = 250;
    public const byte Header = 8, PowerCommand = 4;
    private readonly IGenericHidReportCaps reportCaps = caps ?? new GenericWindowsReportCaps();
    private readonly Dictionary<string, int?> cache = new(StringComparer.Ordinal);
    public static int Checksum(ReadOnlySpan<byte> payload)
    { int sum = 0; foreach (byte value in payload) sum += value; return (0x55 - sum) & 255; }
    public static int ChecksumValues(ReadOnlySpan<int> payload)
    { long sum = 0; foreach (int value in payload) sum += value; return (int)((0x55 - sum) & 255); }
    public static byte[] MakeRequest()
    { var frame = new byte[PayloadLength]; frame[0] = Header; frame[1] = PowerCommand; frame[^1] = (byte)Checksum(frame.AsSpan(0, 16)); return frame; }
    public static (int Level, bool Charging)? ParsePower(ReadOnlySpan<byte> r)
    {
        if (r.Length < PayloadLength || r[0] != Header || r[1] != PowerCommand || r[16] != Checksum(r[..16]) || r[6] > 100) return null;
        return (r[6], r[7] != 0);
    }
    public static int? VoltageMv(ReadOnlySpan<byte> r) => r.Length < 10 ? null : (r[8] << 8) | r[9];
    public int? QueryOutputLength(byte[] path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested(); int? result;
        try { result = reportCaps.Get(path)?.Output; }
        catch (Exception e) when (e is not OperationCanceledException) { result = null; }
        token.ThrowIfCancellationRequested(); return result;
    }
    public int? OutputLength(byte[] path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested(); string key = Convert.ToHexString(path); bool added = false;
        try
        {
            if (!cache.TryGetValue(key, out var value))
            { value = QueryOutputLength(path, token); token.ThrowIfCancellationRequested(); cache[key] = value; added = true; }
            token.ThrowIfCancellationRequested(); return value;
        }
        catch (OperationCanceledException) { if (added) cache.Remove(key); throw; }
    }

    public IReadOnlyDictionary<string, int?> SnapshotCaps() => new Dictionary<string, int?>(cache, StringComparer.Ordinal);
    public void RestoreCaps(IReadOnlyDictionary<string, int?> snapshot)
    { cache.Clear(); foreach (var item in snapshot) cache[item.Key] = item.Value; }

    // Additive metadata API for consumers whose source enumeration carries Input
    // and Feature lengths. Reuses the same desired-access-zero reader; no data
    // handles, vendor writes or changes to the existing output-length cache.
    public HaloBattery.Core.Transport.HidReportLengths? QueryReportLengths(byte[] path, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested(); HaloBattery.Core.Transport.HidReportLengths? result;
        try { result = reportCaps.Get(path); }
        catch (Exception e) when (e is not OperationCanceledException) { result = null; }
        token.ThrowIfCancellationRequested(); return result;
    }
}
