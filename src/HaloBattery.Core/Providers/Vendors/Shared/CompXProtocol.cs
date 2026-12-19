using HaloBattery.Core.Providers.Generic;

namespace HaloBattery.Core.Providers.Vendors.Shared;

// providers/compx.py: report8/17-byte CompX frame; python-pulsar-mouse-tool,
// OpenMouse drivers/atk and mouse.xyz get_Crc(). Caps uses ONLY the accepted
// desired-access-zero reader. This helper is not a provider; its only HID IO is
// SetOutputQuery (compx.set_output_query), on the transport it is handed.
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

    // providers/compx.py set_output_query (#571/#574): the same MakeRequest() frame sent as
    // HID SET_REPORT for dongles that refuse the interrupt-OUT write (ATK 373B:1278), the
    // reply read on the same handle. The interrupt-IN side also carries mouse movement, so
    // up to twelve reports are read until one carries the power command (the reference
    // tool tries twelve times): the first waits timeoutMs, later ones 60 ms.
    public const int SetReportTimeoutMs = 700, SetReportAttempts = 12, SetReportLaterTimeoutMs = 60;

    /// <summary>compx.set_output_query: the power reply, or null when the transport has no
    /// SET_REPORT path, the open or the SET_REPORT is refused, or nothing answers.</summary>
    public static byte[]? SetOutputQuery(HaloBattery.Core.Transport.IHidTransport transport, byte[] path, int timeoutMs = SetReportTimeoutMs, CancellationToken token = default)
        => SetOutputQuery(transport, path, MakeRequest(), timeoutMs, token);

    // Use the same channel and deadline for a model query, ignoring unrelated replies.
    internal static byte[]? SetOutputQuery(HaloBattery.Core.Transport.IHidTransport transport, byte[] path, byte[] request,
        int timeoutMs = SetReportTimeoutMs, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(transport); token.ThrowIfCancellationRequested();
        HaloBattery.Core.Transport.IHidOutputReportChannel? channel;
        try { channel = transport.OpenOutputReportChannel(path); }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { return null; }
        if (channel is null) return null;
        try
        {
            if (!channel.SetOutputReport(request)) return null;
            for (int attempt = 0; attempt < SetReportAttempts; attempt++)
            {
                token.ThrowIfCancellationRequested();
                byte[] data = channel.Read(PayloadLength, attempt == 0 ? timeoutMs : SetReportLaterTimeoutMs);
                if (data.Length >= 2 && data[0] == Header && data[1] == request[1]) return data;
            }
            return null;
        }
        catch (Exception e) when (e is not OperationCanceledException and not OutOfMemoryException) { return null; }
        finally { try { channel.Dispose(); } catch (Exception e) when (e is not OutOfMemoryException) { } }
    }
}
