using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/hyperx_cloud3.py + test_hyperx_cloud3.py/test_experimental_hid.py/
// test_original_mutation_regressions.py. LennardKittner/HyperHeadset cloud_iii_wireless;
// davidsantanaalves/HyperBatteryMonitor Cloud3WirelessAlternateReceiverDevice.cs;
// NGENUITY USBPcap155 CloudII Core. Feature fallback ONLY source Windows error text.
public sealed class HyperXCloud3Provider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string>
    { [0x05b7] = "HyperX Cloud III Wireless", [0x0fcc] = "HyperX Cloud III Wireless", [0x0c9d] = "HyperX Cloud III Wireless", [0x0795] = "HyperX Cloud II Core Wireless", [0x0995] = "HyperX Cloud II Core Wireless",
      // 069F: another Cloud II Core Wireless id that BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0)
      // src/drivers/hyperx.cpp at 1f964ae1 reads with this 66 <cmd> exchange (after HyperHeadset); untested there and here.
      [0x069f] = "HyperX Cloud II Core Wireless" };
    public static IReadOnlyDictionary<ushort, ushort> Canonical { get; } = new Dictionary<ushort, ushort> { [0x05b7] = 0x05b7, [0x0c9d] = 0x05b7, [0x0995] = 0x0995, [0x0795] = 0x0995 };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly List<string> diagnostics = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    public string Name => "hyperx_cloud3";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public HyperXCloud3Provider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport); }
    public static byte[] MakeRequest(int cmd) { var r = new byte[62]; r[0] = 0x66; r[1] = checked((byte)cmd); return r; }
    public static int? ParseBattery(ReadOnlySpan<byte> r) => r.Length <= 4 || r[0] != 0x66 || r[1] is not (0x89 or 0x0d) || r[2] == 0 && r[3] == 0 || r[4] > 100 ? null : r[4];
    public static bool? ParseCharging(ReadOnlySpan<byte> r) => r.Length <= 2 || r[0] != 0x66 || r[1] is not (0x8a or 0x0c) ? null : r[2] switch { 0 => false, 1 or 2 => true, _ => null };
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Error(IHyperXSession dev) { try { return dev.Error() ?? ""; } catch { return ""; } }
    private static string Hex(byte[] r, int length = 8) => string.Join(" ", r.Take(length).Select(b => b.ToString("x2")));
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        var d = infos.FirstOrDefault(d => d.UsagePage == 0xff13 && d.Usage == 1);
        if (d is null) diagnostics.Add("  no usage ff13:0001 collection (found: " + string.Join(", ", infos.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")"); return d;
    }
    public Task<bool> WriteAsync(IHyperXSession dev, byte[] packet, CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(Write(dev, packet, cancellationToken)), cancellationToken);
    private bool Write(IHyperXSession dev, byte[] packet, CancellationToken token)
    {
        string error;
        try { token.ThrowIfCancellationRequested(); int n = dev.Write(packet); token.ThrowIfCancellationRequested(); if (n >= 0) return true; error = ($"-> {n} " + Error(dev)).TrimEnd(); token.ThrowIfCancellationRequested(); }
        catch (Exception e) when (IsIo(e)) { error = e.Message; }
        if (!error.Contains("incorrect function", StringComparison.OrdinalIgnoreCase) && !error.Contains("0x00000001", StringComparison.OrdinalIgnoreCase)) { diagnostics.Add("  write: " + error); return false; }
        diagnostics.Add("  write: " + error + " -> retrying as a feature report");
        try
        {
            token.ThrowIfCancellationRequested(); int n = dev.SendFeatureReport(packet); token.ThrowIfCancellationRequested();
            if (n < 0) { diagnostics.Add(($"  feature report -> {n} " + Error(dev)).TrimEnd()); token.ThrowIfCancellationRequested(); return false; }
            diagnostics.Add("  feature report accepted"); return true;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("  feature report: " + e.Message); return false; }
    }
    public Task<byte[]?> QueryAsync(byte[] path, int cmd, int[] expected, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cmd, expected, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<byte[]?> Query(byte[] path, int cmd, int[] expected, CancellationToken token)
    {
        IHyperXSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            if (!Write(dev, MakeRequest(cmd), token)) return null;
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            for (int i = 0; i < 6; i++)
            {
                token.ThrowIfCancellationRequested(); var reply = dev.Read(64, 200); token.ThrowIfCancellationRequested(); if (reply.Length == 0) continue;
                if (reply[0] == 0x66 && reply.Length > 1 && expected.Contains(reply[1])) { diagnostics.Add($"  cmd {cmd:x2} reply: " + Hex(reply)); return reply.ToArray(); }
                diagnostics.Add($"  cmd {cmd:x2} ignored: " + Hex(reply));
            }
            diagnostics.Add($"  cmd {cmd:x2}: no reply carrying " + string.Join("/", expected.Select(e => e.ToString("x2")))); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  cmd {cmd:x2} error: {e.Message}"); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x03f0); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var found = new Dictionary<ushort, (int Level, bool Charging, string Name)>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key && !seen.Contains(Convert.ToHexString(d.Path))).ToArray(); if (mine.Length == 0) continue; var d = Pick(mine); if (d is null) continue;
            seen.Add(Convert.ToHexString(d.Path)); diagnostics.Add($"[HyperX] pid={item.Key:x4} '{item.Value}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            int? level = ParseBattery(await Query(d.Path, 0x89, [0x89, 0x0d], token).ConfigureAwait(false)); if (level is null) continue;
            bool charging = ParseCharging(await Query(d.Path, 0x8a, [0x8a, 0x0c], token).ConfigureAwait(false)) ?? false; ushort canon = Canonical.TryGetValue(item.Key, out ushort canonical) ? canonical : item.Key;
            if (!found.TryGetValue(canon, out var old)) found[canon] = (level.Value, charging, item.Value);
            else { if (charging && !old.Charging) found[canon] = (level.Value, charging, item.Value); diagnostics.Add("  two connection ids answered; one icon"); }
        }
        token.ThrowIfCancellationRequested(); return found.Select(r => new DeviceStatus($"hyperx:{r.Key:x4}", r.Value.Name, r.Value.Level, r.Value.Charging, true, "hyperx", Kind: "headset")).ToArray();
    }
}
