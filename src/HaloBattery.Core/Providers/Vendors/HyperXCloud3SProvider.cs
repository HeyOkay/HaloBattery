using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/hyperx_cloud3s.py + test_hyperx_cloud3s.py. HyperHeadset
// cloud_iii_s_wireless.rs57dfa2b and issue36/PR42 NGENUITY USBPcap: OUTPUT ONLY
// 0C/02/03/01 requests. Feature reports are never a fallback for this device.
public sealed class HyperXCloud3SProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x02cc] = "HyperX Cloud III S Wireless", [0x06be] = "HyperX Cloud III S Wireless",
        // 03C6: the Cloud Stinger 3 Wireless answers this same 0C exchange in BatteryHub (krisgfx9/Wireless-Device-Battery-Monitor,
        // GPL-3.0) src/drivers/hyperx.cpp at 1f964ae1 ("confirmed on the headset by a user" there); untested here.
        [0x03c6] = "HyperX Cloud Stinger 3 Wireless" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, byte[]> paths = [];
    private readonly SemaphoreSlim gate = new(1, 1);
    public string Name => "hyperx_cloud3s";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public HyperXCloud3SProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport); }
    public static byte[] MakeRequest(int cmd) { var r = new byte[64]; new byte[] { 0x0c, 2, 3, 1, 0, checked((byte)cmd) }.CopyTo(r, 0); return r; }
    public static (string Kind, int Value)? Parse(ReadOnlySpan<byte> r)
    {
        if (r.Length < 7) return null;
        if (r[0] == 0x0c) { if (r[5] == 6) return r[6] <= 100 ? ("battery", r[6]) : null; if (r[5] == 0x48) return ("charging", r[6]); }
        if (r[0] == 0x0d) { if (r[4] == 1) return r[5] <= 100 ? ("battery", r[5]) : null; if (r[4] == 10) return ("charging", r[5]); }
        return null;
    }
    public static bool? ChargingFlag(int? state) => state switch { 0 => false, 1 or 2 => true, _ => null };
    public static (int Rank, int Page) Order(HidDeviceInfo info) => (info.UsagePage >= 0xff00 ? 0 : 1, info.UsagePage);
    public IReadOnlyDictionary<ushort, byte[]> SnapshotPaths() => paths.ToDictionary(p => p.Key, p => p.Value.ToArray());
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Label(HidDeviceInfo d) => $"{d.UsagePage:x4}:{d.Usage:x4}";
    private static string Hex(byte[] r) => string.Join(" ", r.Take(8).Select(b => b.ToString("x2")));
    private static void Close(IEnumerable<(HidDeviceInfo Info, IHyperXSession Session)> handles) { foreach (var item in handles) try { item.Session.Dispose(); } catch { } }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotPaths();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { paths.Clear(); foreach (var item in before) paths[item.Key] = item.Value; throw; }
        finally { gate.Release(); }
    }
    private List<(HidDeviceInfo Info, IHyperXSession Session)> Open(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var handles = new List<(HidDeviceInfo Info, IHyperXSession Session)>();
        try
        {
            foreach (var info in infos.OrderBy(d => Order(d).Rank).ThenBy(d => Order(d).Page))
            {
                IHyperXSession? acquired = null;
                try
                {
                    token.ThrowIfCancellationRequested(); acquired = sessions.Open(info.Path); token.ThrowIfCancellationRequested();
                    try { token.ThrowIfCancellationRequested(); acquired.SetNonBlocking(true); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (e is not OperationCanceledException) { }
                    token.ThrowIfCancellationRequested(); handles.Add((info, acquired)); acquired = null;
                }
                catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add($"  open {Label(info)}: {e.Message}"); }
                finally { if (acquired is not null) try { acquired.Dispose(); } catch { } }
            }
            return handles;
        }
        catch { Close(handles); throw; }
    }
    private static bool Write(IHyperXSession dev, int cmd, CancellationToken token)
    { try { token.ThrowIfCancellationRequested(); int n = dev.Write(MakeRequest(cmd)); token.ThrowIfCancellationRequested(); return n >= 0; } catch (Exception e) when (IsIo(e)) { return false; } }
    private byte[]? Send(ushort pid, IReadOnlyList<(HidDeviceInfo Info, IHyperXSession Session)> handles, int cmd, CancellationToken token)
    {
        paths.TryGetValue(pid, out var cached);
        foreach (var item in handles)
        {
            if (cached is null || !item.Info.Path.AsSpan().SequenceEqual(cached)) continue;
            if (Write(item.Session, cmd, token)) return cached;
            token.ThrowIfCancellationRequested(); paths.Remove(pid); break;
        }
        // Source retries a refused cached handle again in this whole fallback
        // loop, unlike SteelSeries Elite. All collections, not only vendor pages.
        foreach (var item in handles)
        {
            if (Write(item.Session, cmd, token)) { diagnostics.Add($"  cmd {cmd:x2}: output report taken by {Label(item.Info)}"); token.ThrowIfCancellationRequested(); paths[pid] = item.Info.Path.ToArray(); return item.Info.Path; }
            diagnostics.Add($"  cmd {cmd:x2}: refused by {Label(item.Info)}");
        }
        return null;
    }
    private async Task<(bool Taken, int? Value)> Ask(ushort pid, IReadOnlyList<(HidDeviceInfo Info, IHyperXSession Session)> handles, int cmd, string want, CancellationToken token)
    {
        if (Send(pid, handles, cmd, token) is null) return (false, null);
        double end = clock.UnixSeconds + 1;
        while (clock.UnixSeconds < end)
        {
            bool got = false;
            foreach (var item in handles)
            {
                byte[] r;
                try { token.ThrowIfCancellationRequested(); r = item.Session.Read(64, 0); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { continue; }
                if (r.Length == 0) continue; got = true;
                var parsed = Parse(r);
                if (parsed is { } value && value.Kind == want) { diagnostics.Add($"  cmd {cmd:x2} reply on {Label(item.Info)}: " + Hex(r)); return (true, value.Value); }
                diagnostics.Add($"  cmd {cmd:x2} ignored: " + Hex(r));
            }
            if (!got) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.01), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
        }
        diagnostics.Add($"  cmd {cmd:x2}: no reply (if NGENUITY also shows nothing, unplug the dongle and plug it in again)"); return (true, null);
    }
    public Task<(bool Taken, int? Value)> AskAsync(ushort pid, IReadOnlyList<(HidDeviceInfo Info, IHyperXSession Session)> handles, int cmd, string want, CancellationToken cancellationToken = default) => Guarded(() => Ask(pid, handles, cmd, want, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x03f0); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            diagnostics.Add($"[HyperX] pid={item.Key:x4} '{item.Value}', collections: {mine.Length}");
            var handles = Open(mine, token); int? level; int? state;
            try
            {
                (_, level) = await Ask(item.Key, handles, 6, "battery", token).ConfigureAwait(false); if (level is null) continue;
                (_, state) = await Ask(item.Key, handles, 0x48, "charging", token).ConfigureAwait(false);
            }
            finally { Close(handles); }
            token.ThrowIfCancellationRequested(); bool charging = ChargingFlag(state) ?? false;
            output.Add(new($"hyperx:{item.Key:x4}", item.Value, level, charging, true, "hyperx", Kind: "headset"));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
