using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/moondrop.py; WalkPlay GM01 Pro read4B/80/27 battery and4B/80/31
// link commands on35D8:0133 consumer page. The 64-byte consumer collection
// can enumerate on interface 4 (observed on Windows 11: interface 3 is
// FF02:0002, interface 4 collection 3 is 000C:0001 with 64-byte reports).
// Interface 3 keeps the original rule (any consumer usage); interface 4 is
// read only for usage 1, the collection that capture answered on, because
// page 0x0C alone admits other consumer collections and unknown report
// lengths pass the length checks by design. This is a HEADSET. The source has
// no battery cache despite introductory wording about a retained level.
public sealed class MoondropProvider : IDeviceProvider
{
    public const ushort VendorId = 0x35d8, ProductId = 0x0133;
    public const string Key = "moondrop:gm01", ModelName = "MOONDROP GM01 Pro";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IHyperXSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "moondrop";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public MoondropProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); sessions = AuroraHidBackend.Sessions(transport); }
    public static byte[] MakeRequest(int command, int outputLength)
    { var r = new byte[Math.Max(outputLength, 4)]; r[0] = 0x4b; r[1] = 0x80; r[2] = (byte)command; return r; }
    public static (bool Link, int Level)? ParseBattery(ReadOnlySpan<byte> r) => r.Length >= 10 && r[0] == 0x4b && r[1] == 0x80 && r[2] == 0x27 && r[3] >= 6 && r[9] <= 100 ? (r[8] != 0, r[9]) : null;
    public static bool? ParseLink(ReadOnlySpan<byte> r) => r.Length >= 5 && r[0] == 0x4b && r[1] == 0x80 && r[2] == 0x31 && r[3] >= 1 ? r[4] != 0 : null;
    public static bool IsCablePath(byte[] path)
    {
        // Python bytes repr preserves this printable ASCII substring. Never
        // delete non-ASCII bytes, which could fabricate a contiguous &col token.
        for (int i = 0; i + 3 < path.Length; i++) if (path[i] == '&' && (path[i + 1] | 32) == 'c' && (path[i + 2] | 32) == 'o' && (path[i + 3] | 32) == 'l') return false;
        return true;
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public Task<byte[]?> QueryAsync(IHyperXSession device, int command, int outputLength, CancellationToken cancellationToken = default) => Guarded(() => Query(device, command, outputLength, cancellationToken), cancellationToken);
    private byte[]? Query(IHyperXSession device, int command, int outputLength, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); device.Write(MakeRequest(command, outputLength)); token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + .4;
        while (clock.UnixSeconds < end)
        {
            token.ThrowIfCancellationRequested(); var r = device.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
            diagnostics.Add("  " + VendorHid.Hex(r, 16)); if (r.Length >= 3 && r[0] == 0x4b && r[1] == 0x80 && r[2] == command) return r;
        }
        return null;
    }
    public Task<(bool Link, int? Level)?> ReadAsync(byte[] path, int outputLength, CancellationToken cancellationToken = default) => Guarded(() => Read(path, outputLength, cancellationToken), cancellationToken);
    private (bool Link, int? Level)? Read(byte[] path, int outputLength, CancellationToken token)
    {
        IHyperXSession device; token.ThrowIfCancellationRequested();
        try { device = sessions.Open(path); } catch (IOException e) { diagnostics.Add("  open: " + e.Message); return null; }
        try
        {
            token.ThrowIfCancellationRequested(); var r = Query(device, 0x27, outputLength, token); if (r is not null && ParseBattery(r) is { } battery) return (battery.Link, battery.Level);
            r = Query(device, 0x31, outputLength, token); if (r is not null && ParseLink(r) is bool link) return (link, null);
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally { try { device.Dispose(); } catch { } }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var found = infos.Where(d => d.ProductId == ProductId && d.UsagePage == 0xc && (d.InterfaceNumber == 3 || (d.InterfaceNumber == 4 && d.Usage == 1))).ToArray(); if (found.Length == 0) return [];
        var lengths = HidReportLengthLookup.For(caps);
        foreach (var d in found)
        {
            // moondrop.py (#687): length_at_least - a length Windows could not tell is not zero.
            token.ThrowIfCancellationRequested();
            if (!lengths.LengthAtLeast(d.Path, HidReportField.Output, 4) || !lengths.LengthAtLeast(d.Path, HidReportField.Input, 10)) continue;
            token.ThrowIfCancellationRequested();
            int outputLength = lengths.ReportLength(d.Path, HidReportField.Output) is int known && known != 0 ? known : 64;   // report_length(...) or 64
            if (Read(d.Path, outputLength, token) is not { } reading) continue;
            token.ThrowIfCancellationRequested(); if (!reading.Link) return [new(Key, ModelName, null, false, false, Name, Kind: "headset", Via: "2.4 GHz receiver")];
            if (reading.Level is int level) diagnostics.Add($"  -> {level}%");
            return [new(Key, ModelName, reading.Level, false, true, Name, Kind: "headset", Via: "2.4 GHz receiver")];
        }
        token.ThrowIfCancellationRequested();
        // The cable inference keeps its pre-interface-4 scope: only an interface 3 consumer
        // path without a &col marker suggests the headset's own USB cable. No capture shows
        // the cable on interface 4, so a silent interface 4 collection is an offline row.
        return found.Any(d => d.InterfaceNumber == 3 && IsCablePath(d.Path)) ? [new(Key, ModelName, null, true, true, Name, Kind: "headset", Via: "USB cable")] : [new(Key, ModelName, null, false, false, Name, Kind: "headset")];
    }
}
