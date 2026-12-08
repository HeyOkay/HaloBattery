using System.ComponentModel;
using System.Diagnostics;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/hyperx_cloud_core.py + test_hyperx_cloud_core.py. HyperHeadset cloud-core
// branch/issue59 feature request; source deliberately uses the CloudFlight20-point
// curve instead of failed-battery Core calibration. Every valid sample contributes.
public sealed class HyperXCloudCoreProvider : IDeviceProvider
{
    public static IReadOnlyList<ushort> VendorIds { get; } = new ushort[] { 0x03f0, 0x0951 };
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x173f] = "HyperX Cloud Core Wireless", [0x1740] = "HyperX Cloud Core Wireless" };
    public static IReadOnlyList<int> VoltageThresholds { get; } = new[] { 3328, 3584, 3674, 3704, 3732, 3744, 3754, 3764, 3774, 3784, 3794, 3804, 3824, 3840, 3860, 3890, 3910, 3940, 3960, 3970 };
    public static IReadOnlyList<int> VoltagePercentages { get; } = new[] { 5, 10, 15, 20, 25, 30, 35, 40, 45, 50, 55, 60, 65, 70, 75, 80, 85, 90, 95, 100 };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, Queue<int>> history = new(StringComparer.Ordinal);
    public string Name => "hyperx_cloud_core";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public HyperXCloudCoreProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null, Func<double>? monotonic = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport);
        this.monotonic = monotonic ?? (clock is not null && clock is not SystemClock ? () => clock.UnixSeconds : () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
    }
    public IReadOnlyDictionary<string, int[]> SnapshotHistory() => history.ToDictionary(h => h.Key, h => h.Value.ToArray(), StringComparer.Ordinal);
    public static byte[] BatteryRequest() { var r = new byte[64]; new byte[] { 255, 7, 0, 0xfd, 4, 0x0c, 0xf1, 2, 1, 4, 0xf0, 0x0c }.CopyTo(r, 0); return r; }
    public static int VoltageToPercent(int voltage)
    { int index = 0; for (int i = 1; i < VoltageThresholds.Count; i++) { if (VoltageThresholds[i] > voltage) break; index = i; } return VoltagePercentages[index]; }
    public static (int Voltage, bool? Charging)? ParseResponse(ReadOnlySpan<byte> r)
    {
        if (r.Length < 13 || r[0] != 255 || r[1] != 0x12) return null;
        int voltage = r[11] | (r[12] << 8); if (voltage is < 2500 or > 4500) return null;
        return (voltage, r[9] switch { 5 => true, 3 => false, _ => (bool?)null });
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotHistory();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { history.Clear(); foreach (var item in before) history[item.Key] = new(item.Value); throw; }
        finally { gate.Release(); }
    }
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        var d = infos.FirstOrDefault(d => d.UsagePage == 0xff00 && d.Usage == 1);
        if (d is null) diagnostics.Add("  no usage ff00:0001 collection (found: " + string.Join(", ", infos.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")"); return d;
    }
    public Task<(int Voltage, bool? Charging)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Voltage, bool? Charging)?> Query(byte[] path, CancellationToken token)
    {
        IHyperXSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            int wrote;
            try { token.ThrowIfCancellationRequested(); wrote = dev.SendFeatureReport(BatteryRequest()); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  feature write: " + e.Message); return null; }
            if (wrote < 0) { diagnostics.Add("  feature write refused"); return null; }
            double deadline = monotonic() + .25;
            while (monotonic() < deadline)
            {
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.GetFeatureReport(255, 64); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("  feature read: " + e.Message); return null; }
                if (ParseResponse(reply) is { } result) { diagnostics.Add("  reply: " + string.Join(" ", reply.Take(32).Select(b => b.ToString("x2")))); return result; }
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.01), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            }
            diagnostics.Add("  no battery answer in the feature-report window"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); var found = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal);
        foreach (ushort vid in VendorIds)
        {
            token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(vid); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"enumerate({vid:x4}): {e.Message}"); continue; }
            token.ThrowIfCancellationRequested();
            foreach (var item in Pids)
            {
                var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue; var d = Pick(mine); if (d is null) continue;
                const string key = "hyperx:173f"; diagnostics.Add($"[HyperX Cloud Core] pid={vid:x4}:{item.Key:x4} '{item.Value}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                var parsed = await Query(d.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (parsed is not { } sample) continue;
                if (!history.TryGetValue(key, out var values)) history[key] = values = new(); values.Enqueue(sample.Voltage); if (values.Count > 20) values.Dequeue();
                int average = values.Sum() / values.Count, level = VoltageToPercent(average); string approx = $"about {level}%"; diagnostics.Add($"  voltage {average} mV -> {approx}");
                var status = new DeviceStatus(key, item.Value, level, sample.Charging ?? false, true, Name, approx, Kind: "headset", ChargingKnown: sample.Charging.HasValue, UiMessage: "state.approx", UiParams: new Dictionary<string, object?> { ["level"] = level });
                if (!found.TryGetValue(key, out var old) || status.Charging && !old.Charging) found[key] = status;
            }
        }
        token.ThrowIfCancellationRequested(); return found.Values.ToArray();
    }
}
