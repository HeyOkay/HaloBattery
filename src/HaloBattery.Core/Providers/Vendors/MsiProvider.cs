using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/msi.py: sourced00/0F/20 battery output, passiveA0/raw/07, and
// reporter's HidSharp2.6.4 direct VERSA PRO/STRIKE PRO hardware tests for
//00/0D/B0/01/00/00/00/05. ONLY VID0DB0 and explicit models below.
//1462:7D97 MYSTIC LIGHT is not this protocol and must never be queried.
public sealed record MsiModel(string Key, string Name, bool Cable, string Mode, ushort Page, ushort Usage);
public sealed record MsiProModel(string Key, string Name, string Kind);
public sealed record MsiCachedReading(byte[] Path, double Timestamp, DeviceStatus Status);
public sealed class MsiProvider : IDeviceProvider
{
    public const ushort VendorId = 0x0db0;
    public static IReadOnlyDictionary<ushort, MsiModel> Models { get; } = new Dictionary<ushort, MsiModel>
    {
        [0x9e22] = new("msi:9e22", "MSI VERSA 300 ELITE WIRELESS", false, "query", 0xff0d, 0x00b0),
        [0x0d3c] = new("msi:0d31", "MSI Clutch GM31 Lightweight Wireless", false, "query", 0xff00, 1),
        [0x0d3b] = new("msi:0d31", "MSI Clutch GM31 Lightweight Wireless", true, "query", 0xff00, 1),
        [0x0d4c] = new("msi:0d41", "MSI Clutch GM41 Lightweight Wireless", false, "passive", 0xff10, 6),
        [0x0d4b] = new("msi:0d41", "MSI Clutch GM41 Lightweight Wireless", true, "passive", 0xff10, 6),
    };
    public static IReadOnlyDictionary<ushort, MsiProModel> ProModels { get; } = new Dictionary<ushort, MsiProModel>
    { [0x1fc6] = new("msi:1fc6", "MSI VERSA PRO WIRELESS", "mouse"), [0x1620] = new("msi:1620", "MSI STRIKE PRO WIRELESS", "keyboard") };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps caps;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, MsiCachedReading> proCache = new(StringComparer.Ordinal);
    public string Name => "msi";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public MsiProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null, Func<double>? monotonicSeconds = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.caps = caps ?? new GenericWindowsReportCaps(); sessions = AuroraHidBackend.Sessions(transport); monotonic = monotonicSeconds ?? (() => (double)Stopwatch.GetTimestamp() / Stopwatch.Frequency); }
    public IReadOnlyDictionary<string, MsiCachedReading> SnapshotState() => proCache.ToDictionary(p => p.Key, p => p.Value with { Path = p.Value.Path.ToArray() }, StringComparer.Ordinal);
    public void RestoreState(IReadOnlyDictionary<string, MsiCachedReading> snapshot) { proCache.Clear(); foreach (var item in snapshot) proCache[item.Key] = item.Value with { Path = item.Value.Path.ToArray() }; }
    public static byte[] MakeRequest(int length = 65) { var r = new byte[Math.Max(length, 3)]; r[1] = 0x0f; r[2] = 0x20; return r; }
    public static byte[] MakeProRequest() { var r = new byte[65]; r[1] = 0x0d; r[2] = 0xb0; r[3] = 1; r[7] = 5; return r; }
    public static (int Level, bool Charging)? ParseQuery(ReadOnlySpan<byte> response)
    {
        if (response.Length < 15) return null;
        if (response[0] == 0 && response[1] == 0x0f) response = response[1..];
        if (response[0] != 0x0f || response[1] != 0x20) return null;
        // TODO(v2-behavior): source strips a zero from original length15 and
        // then indexes14. Preserve its IndexError as IndexOutOfRangeException
        // for this representable malformed frame pending maintainer decision.
        int level = response[14] & 0x7f; return level > 100 ? null : (level, (response[14] & 0x80) != 0);
    }
    public static int Gm41Percent(int raw) => Math.Clamp((int)(((long)raw * 51 + 1810) / 100), 0, 100);
    public static (int Level, bool Charging)? ParsePassive(ReadOnlySpan<byte> response) => response.Length >= 4 && response[0] == 0xa0 && response[2] == 7 ? (Gm41Percent(response[1]), false) : null;
    public static (int Level, bool Charging)? ParseProReply(ReadOnlySpan<byte> response)
    {
        if (response.Length < 64) return null; int shift = response.Length == 64 ? -1 : 0;
        if (response[7 + shift] != 5 || response[9 + shift] is 0 or > 100 || response[10 + shift] is not (1 or 2)) return null;
        return (response[9 + shift], response[10 + shift] == 1);
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private static void Close(IHyperXSession? device) { if (device is not null) try { device.Dispose(); } catch { } }
    public Task<(int Level, bool Charging)?> QueryProAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => QueryPro(info, cancellationToken), cancellationToken);
    private (int Level, bool Charging)? QueryPro(HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? device = null; string name = string.IsNullOrEmpty(info.Product) ? "MSI PRO" : info.Product;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); int written = device.Write(MakeProRequest()); token.ThrowIfCancellationRequested();
            if (written < 0) { diagnostics.Add($"{name}: HID write failed ({written})"); return null; }
            if (written != 65) diagnostics.Add($"{name}: HID write returned {written} bytes (expected 65); continuing");
            double end = monotonic() + 1; bool dumped = false;
            while (monotonic() < end)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(65, 250); token.ThrowIfCancellationRequested(); if (response.Length == 0) continue;
                var got = ParseProReply(response); if (got is null && !dumped) { diagnostics.Add($"{name}: unknown reply: " + VendorHid.Hex(response, 32)); dumped = true; }
                if (got is not null) return got;
            }
            diagnostics.Add($"{name}: no valid reply within 1000 ms");
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add($"{name}: HID error: {e.Message}"); }
        finally { Close(device); }
        return null;
    }
    public Task<(int Level, bool Charging)?> QueryAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Query(info, QueryOutputLength(info, cancellationToken), cancellationToken), cancellationToken);
    // msi.py _query (#687): out_len = report_length(d, "output_report_byte_length") or 65.
    private int QueryOutputLength(HidDeviceInfo info, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int? length = HidReportLengthLookup.For(caps).ReportLength(info.Path, HidReportField.Output); token.ThrowIfCancellationRequested();
        return length is int known && known != 0 ? known : 65;
    }
    private (int Level, bool Charging)? Query(HidDeviceInfo info, int outputLength, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); device.Write(MakeRequest(outputLength)); token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + 1;
            while (clock.UnixSeconds < end)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(64, 250); token.ThrowIfCancellationRequested(); if (response.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(response, 32)); if (ParseQuery(response) is { } reading) return reading;
            }
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally { Close(device); }
        return null;
    }
    public Task<(int Level, bool Charging)?> PassiveAsync(HidDeviceInfo info, CancellationToken cancellationToken = default) => Guarded(() => Passive(info, cancellationToken), cancellationToken);
    private (int Level, bool Charging)? Passive(HidDeviceInfo info, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(info.Path); token.ThrowIfCancellationRequested(); double end = clock.UnixSeconds + 2;
            while (clock.UnixSeconds < end)
            {
                token.ThrowIfCancellationRequested(); var response = device.Read(64, 250); token.ThrowIfCancellationRequested(); if (response.Length == 0) continue;
                diagnostics.Add("  reply: " + VendorHid.Hex(response, 32)); if (ParsePassive(response) is { } reading) return reading;
            }
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("  error: " + e.Message); }
        finally { Close(device); }
        return null;
    }
    private void KeepIfFresh(string key, MsiCachedReading? cached, List<DeviceStatus> output)
    { if (cached is null) return; if (monotonic() - cached.Timestamp <= 300) output.Add(cached.Status with { Online = false, PollingStale = true }); else proCache.Remove(key); }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("HIDAPI enumeration error: " + e.Message); return []; }
        // Native Enumerate(0DB0) guarantees this ownership. Preserve it even
        // through an injected/misbehaving backend:1462 MSI lighting is unrelated.
        token.ThrowIfCancellationRequested(); infos = infos.Where(d => d.VendorId == VendorId).ToArray();
        var output = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal); var lengths = HidReportLengthLookup.For(caps);
        foreach (var (pid, model) in Models)
        {
            if (seen.Contains(model.Key)) continue;
            foreach (var d in infos)
            {
                if (d.ProductId != pid || d.InterfaceNumber != 1 || d.UsagePage != model.Page || d.Usage != model.Usage) continue;
                // msi.py (#687): length_at_least - a length Windows could not tell is not zero.
                (int Level, bool Charging)? got; token.ThrowIfCancellationRequested();
                if (model.Mode == "query")
                {
                    if (!lengths.LengthAtLeast(d.Path, HidReportField.Output, 65) || !lengths.LengthAtLeast(d.Path, HidReportField.Input, 65)) continue;
                    got = Query(d, QueryOutputLength(d, token), token);
                }
                else { if (!lengths.LengthAtLeast(d.Path, HidReportField.Input, 7)) continue; token.ThrowIfCancellationRequested(); got = Passive(d, token); }
                if (got is not { } reading) continue; seen.Add(model.Key);
                output.Add(new(model.Key, model.Name, reading.Level, reading.Charging, reading.Level > 0 || reading.Charging || !model.Cable, Name, Kind: "mouse", Via: model.Cable ? "USB cable" : "2.4 GHz receiver")); break;
            }
        }
        var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (pid, model) in ProModels)
        {
            var candidates = infos.Where(d => d.ProductId == pid).ToArray(); var endpoint = candidates.FirstOrDefault(d => d.InterfaceNumber == 1 && d.UsagePage == 0xff && d.Usage == 1);
            proCache.TryGetValue(model.Key, out var cached);
            if (endpoint is null)
            {
                diagnostics.Add(model.Name + ": no matching HID interface");
                if (candidates.Length != 0) { present.Add(model.Key); KeepIfFresh(model.Key, cached, output); } else proCache.Remove(model.Key);
                continue;
            }
            present.Add(model.Key);
            if (cached is not null && !cached.Path.AsSpan().SequenceEqual(endpoint.Path)) { proCache.Remove(model.Key); cached = null; }
            if (QueryPro(endpoint, token) is not { } reading) { KeepIfFresh(model.Key, cached, output); continue; }
            var status = new DeviceStatus(model.Key, model.Name, reading.Level, reading.Charging, true, Name, Kind: model.Kind, Via: "2.4 GHz receiver");
            proCache[model.Key] = new(endpoint.Path.ToArray(), monotonic(), status); output.Add(status);
        }
        foreach (string key in proCache.Keys.ToArray()) if (!present.Contains(key)) proCache.Remove(key);
        token.ThrowIfCancellationRequested(); return output;
    }
}
