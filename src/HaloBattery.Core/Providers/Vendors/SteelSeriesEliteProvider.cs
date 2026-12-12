using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed record SteelSeriesEliteHandle(HidDeviceInfo Info, IHidDevice Device);

/// <summary>Arctis Nova Elite 1038:2244 only. Source: immutable providers/steelseries_elite.py.
/// Output 01 b0 and report-07/direct layouts: elegos/Linux-Arctis-Manager nova_elite.yaml
/// at 4c4b503c34; loteran/Arctis-Sound-Manager nova_elite.yaml at 1e5d374659; real #138 capture.
/// No settings, feature reports, guessed PIDs or extra wake commands.</summary>
public sealed class SteelSeriesEliteProvider : IDeviceProvider
{
    public const ushort VendorId = 0x1038, ProductId = 0x2244;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly Dictionary<int, byte[]> paths = [];
    private readonly List<string> diagnostics = [];
    public string Name => "steelseries_elite";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public SteelSeriesEliteProvider(IHidTransport transport, IClock? clock = null)
    { ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock(); }
    public IReadOnlyDictionary<int, byte[]> SnapshotPaths() => paths.ToDictionary(r => r.Key, r => r.Value.ToArray());
    public static byte[] Request() { var r = new byte[64]; r[0] = 1; r[1] = 0xb0; return r; }
    public static (string Kind, int Value, bool Charging)? Parse(ReadOnlySpan<byte> r)
    {
        if (r.Length < 5 || r[0] != 7) return null;
        if (r[1] == 0xb7) return r[2] <= 100 ? ("battery", r[2], r[4] == 2) : null;
        return r[1] == 0xb5 ? ("power", r[4], false) : null;
    }
    public static (int? Level, bool Charging, int Power)? ParseReply(ReadOnlySpan<byte> r)
    {
        if (r.Length <= 15 || r[0] != 1 || r[1] != 0xb0) return null;
        return (r[6] <= 100 ? r[6] : null, r[15] == 2, r[14]);
    }
    public static (int Rank, int Page) Order(HidDeviceInfo info) =>
        (info.UsagePage == 0xffc0 ? 0 : info.UsagePage >= 0xff00 ? 1 : 2, info.UsagePage);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Label(HidDeviceInfo d) => $"{d.UsagePage:x4}:{d.Usage:x4}";
    private static string Hex(byte[] r, int n) => string.Join(" ", r.Take(n).Select(b => b.ToString("x2")));
    public static void Close(IEnumerable<SteelSeriesEliteHandle> handles)
    { foreach (var h in handles) try { h.Device.Dispose(); } catch (Exception) { } }
    private IReadOnlyList<SteelSeriesEliteHandle> OpenCore(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var opened = new List<SteelSeriesEliteHandle>();
        try
        {
            foreach (var d in infos.OrderBy(Order))
            {
                token.ThrowIfCancellationRequested(); IHidDevice dev;
                try { dev = transport.OpenPath(d.Path); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  open {Label(d)}: {e.Message}"); continue; }
                // Own the handle before any cancellation or mode change can throw.
                opened.Add(new(d, dev)); token.ThrowIfCancellationRequested();
                try { dev.SetNonBlocking(true); }
                catch (Exception e) when (e is not OperationCanceledException) { }
                token.ThrowIfCancellationRequested();
            }
            return opened;
        }
        catch { Close(opened); throw; }
    }
    public bool Write(IHidDevice dev, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested(); bool accepted;
        try { accepted = dev.Write(Request()) >= 0; }
        // Both the native -1 return and the frozen native wrapper's IOException
        // mean refusal here. Unlike the main provider, no normalization is needed.
        catch (Exception e) when (IsIo(e)) { accepted = false; }
        cancellationToken.ThrowIfCancellationRequested(); return accepted;
    }
    private byte[]? SendCore(int pid, IReadOnlyList<SteelSeriesEliteHandle> handles, CancellationToken token)
    {
        var vendor = handles.Where(h => h.Info.UsagePage >= 0xff00).ToArray();
        paths.TryGetValue(pid, out byte[]? cached);
        foreach (var h in vendor)
        {
            if (cached is null || !h.Info.Path.AsSpan().SequenceEqual(cached)) continue;
            if (Write(h.Device, token)) return cached.ToArray();
            paths.Remove(pid); break;
        }
        foreach (var h in vendor)
        {
            token.ThrowIfCancellationRequested();
            if (cached is not null && h.Info.Path.AsSpan().SequenceEqual(cached)) continue;
            if (Write(h.Device, token))
            {
                diagnostics.Add($"  01 b0: output report taken by {Label(h.Info)}");
                paths[pid] = h.Info.Path.ToArray(); return h.Info.Path.ToArray();
            }
            diagnostics.Add($"  01 b0: refused by {Label(h.Info)}");
        }
        diagnostics.Add("  01 b0: no collection took the request, listening only"); return null;
    }
    private async Task<((int Level, bool Charging)? Level, int? Power)> ListenCore(IReadOnlyList<SteelSeriesEliteHandle> handles, CancellationToken token)
    {
        (int Level, bool Charging)? level = null; int? power = null;
        double end = clock.UnixSeconds + 1;
        while (clock.UnixSeconds < end && (level is null || power is null))
        {
            token.ThrowIfCancellationRequested(); bool got = false;
            foreach (var h in handles)
            {
                byte[] r;
                try { token.ThrowIfCancellationRequested(); r = h.Device.Read(64, 0); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { continue; }
                if (r.Length == 0) continue;
                got = true;
                if (ParseReply(r) is { } reply)
                {
                    diagnostics.Add($"  01 b0 reply on {Label(h.Info)}: {Hex(r, 17)}");
                    if (reply.Level is int value) level = (value, reply.Charging);
                    power = reply.Power;
                    // Source continues the whole round, including direct offline.
                    continue;
                }
                var parsed = Parse(r);
                if (parsed is not { } frame) { diagnostics.Add($"  ignored on {Label(h.Info)}: {Hex(r, 17)}"); continue; }
                diagnostics.Add($"  {frame.Kind} frame on {Label(h.Info)}: {Hex(r, 8)}");
                if (frame.Kind == "battery") level = (frame.Value, frame.Charging);
                else { power = frame.Value; if (power == 1) return (level, power); }
            }
            if (!got)
            {
                token.ThrowIfCancellationRequested();
                await clock.DelayAsync(TimeSpan.FromMilliseconds(10), token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested();
            }
        }
        token.ThrowIfCancellationRequested(); return (level, power);
    }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        var before = SnapshotPaths();
        try { var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { paths.Clear(); foreach (var r in before) paths[r.Key] = r.Value; throw; }
        finally { pollGate.Release(); }
    }
    // These helpers expose the actual source operations for replay. A successful
    // Open transfers ownership to its caller, which must Close even after failure.
    public async Task<IReadOnlyList<SteelSeriesEliteHandle>> OpenAsync(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default)
    {
        IReadOnlyList<SteelSeriesEliteHandle>? opened = null;
        try { return await Guarded(() => Task.FromResult(opened = OpenCore(infos, cancellationToken)), cancellationToken).ConfigureAwait(false); }
        catch { if (opened is not null) Close(opened); throw; }
    }
    public Task<byte[]?> SendAsync(int pid, IReadOnlyList<SteelSeriesEliteHandle> handles, CancellationToken cancellationToken = default) =>
        Guarded(() => Task.FromResult(SendCore(pid, handles, cancellationToken)), cancellationToken);
    public Task<((int Level, bool Charging)? Level, int? Power)> ListenAsync(IReadOnlyList<SteelSeriesEliteHandle> handles, CancellationToken cancellationToken = default) =>
        Guarded(() => ListenCore(handles, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => PollCore(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var mine = infos.Where(d => d.VendorId == VendorId && d.ProductId == ProductId && d.InterfaceNumber == 3).ToArray();
        if (mine.Length == 0) return [];
        diagnostics.Add($"[SteelSeries] pid=2244 'Arctis Nova Elite', interface 3 collections: {mine.Length}");
        var handles = OpenCore(mine, token); ((int Level, bool Charging)? Level, int? Power) result;
        try { SendCore(ProductId, handles, token); result = await ListenCore(handles, token).ConfigureAwait(false); }
        finally { Close(handles); }
        token.ThrowIfCancellationRequested();
        if (result.Power == 1) { diagnostics.Add("  the headset is off or out of range"); return []; }
        if (result.Level is not { } reading) { diagnostics.Add("  no battery level (01 b0 reply or 07 b7 frame)"); return []; }
        return [new("steelseries:2244", "Arctis Nova Elite", reading.Level, reading.Charging || result.Power == 2, true, "steelseries", Kind: "headset")];
    }
}
