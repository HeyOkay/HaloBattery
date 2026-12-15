using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/hyperx.py + test_device_pr198_hyperx.py/test_experimental_hid.py.
// Named sources: Sapd/HeadsetControl hyperx_cloud_2_wireless[_kingston].hpp,
// LennardKittner/HyperHeadset cloud_ii_wireless.rs, Agustin-Jerusalinsky/
// hyperx-cloud-II-battery; Kingston prepare06/62 is a real control-input read.
public sealed partial class HyperXProvider : IDeviceProvider
{
    // BatteryHub ports (krisgfx9/Wireless-Device-Battery-Monitor, GPL-3.0, src/drivers/hyperx.cpp at 1f964ae1;
    // protocol reference only, untested there and here): 0C8C is the Cloud Flight for PlayStation, read with the
    // Cloud II Wireless 06 FF BB request on the same FF90:0303 collection (BatteryHub device request #2561);
    // 16EA / 16EB are the Cloud Flight S, read with the Kingston 62-byte frame on FF13:0001 (issue #348 there,
    // after LennardKittner/HyperHeadset), without the 1718 dongle's report-6 pre-read (see KingstonPrimes).
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [0x0696] = "HyperX Cloud II Wireless", [0x018b] = "HyperX Cloud II Wireless", [0x0c8c] = "HyperX Cloud Flight (PlayStation)" };
    public static IReadOnlyDictionary<ushort, string> KingstonPids { get; } = new Dictionary<ushort, string> { [0x1718] = "HyperX Cloud II Wireless", [0x16ea] = "HyperX Cloud Flight S", [0x16eb] = "HyperX Cloud Flight S" };
    /// <summary>Only the Cloud II Kingston dongle (1718) drops a write unless a report-6 input report was read
    /// first on the same handle; BatteryHub sends the Cloud Flight S frames without that pre-read.</summary>
    public static bool KingstonPrimes(ushort pid) => pid == 0x1718;
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IHyperXSessionFactory sessions;
    private readonly Func<double> monotonic;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    public string Name => "hyperx";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public HyperXProvider(IHidTransport transport, IClock? clock = null, IHyperXSessionFactory? sessions = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeHyperXSessionFactory.FromTransport(transport);
        monotonic = Shared.ProviderMonotonic.Resolve(null, clock);
    }
    public static byte[] MakeRequest(int cmd) { var r = new byte[52]; r[0] = 6; r[1] = 255; r[2] = 0xbb; r[3] = checked((byte)cmd); return r; }
    public static int? ParseLevel(ReadOnlySpan<byte> r) => r.Length <= 7 || !r[..4].SequenceEqual(new byte[] { 6, 255, 0xbb, 2 }) || r[7] > 100 ? null : r[7];
    public static bool? ParseCharging(ReadOnlySpan<byte> r) => r.Length <= 4 || !r[..4].SequenceEqual(new byte[] { 6, 255, 0xbb, 3 }) ? null : r[4] == 1;
    public static byte[] KingstonRequest(int cmd, int payload = 0)
    { var r = new byte[62]; new byte[] { 6, 0, 2, 0, 0x9a, 0, 0, 0x68, 0x4a, 0x8e, 0x0a, 0, 0, 0, 0xbb, checked((byte)cmd), checked((byte)payload) }.CopyTo(r, 0); return r; }
    public static byte[]? ParseKingstonReply(ReadOnlySpan<byte> r, int cmd) => r.Length < 8 || r[0] != 0x0b || r[2] != 0xbb || r[3] != cmd ? null : r.ToArray();
    public static int? ParseKingstonLevel(ReadOnlySpan<byte> r) => r.Length <= 7 || r[7] > 100 ? null : r[7];
    public static bool? ParseKingstonCharging(ReadOnlySpan<byte> r) => r.Length <= 4 ? null : r[4] switch { 0 => false, 1 or 2 => true, _ => null };
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] r) => string.Join(" ", r.Take(32).Select(b => b.ToString("x2")));
    private static void Close(IHyperXSession? dev) { if (dev is not null) try { dev.Dispose(); } catch { } }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    { await gate.WaitAsync(token).ConfigureAwait(false); try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } finally { gate.Release(); } }
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        var d = infos.FirstOrDefault(d => d.UsagePage == 0xff90 && d.Usage == 0x303);
        if (d is null) diagnostics.Add("  no usage ff90:0303 collection (found: " + string.Join(", ", infos.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")"); return d;
    }
    public HidDeviceInfo? PickKingston(IReadOnlyList<HidDeviceInfo> infos)
    {
        var vendor = infos.Where(d => d.UsagePage == 0xff13).ToArray(); var d = vendor.FirstOrDefault(d => d.Usage == 1) ?? vendor.FirstOrDefault();
        if (d is null) diagnostics.Add("  no ff13 vendor collection (found: " + string.Join(", ", infos.Select(d => $"{d.UsagePage:x4}:{d.Usage:x4}")) + ")"); return d;
    }
    public Task<byte[]?> QueryAsync(byte[] path, int cmd, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cmd, false, cancellationToken), cancellationToken);
    public Task<byte[]?> QueryKingstonAsync(byte[] path, int cmd, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cmd, true, cancellationToken), cancellationToken);
    public Task<byte[]?> QueryKingstonAsync(byte[] path, int cmd, bool prime, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cmd, true, cancellationToken, prime), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<byte[]?> Query(byte[] path, int cmd, bool kingston, CancellationToken token, bool prime = true)
    {
        IHyperXSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("  open: " + e.Message); return null; }
            if (kingston && prime)
            {
                if (!dev.CanGetInputReport) { diagnostics.Add("  Kingston control-input capability unavailable; not writing"); return null; }
                try { token.ThrowIfCancellationRequested(); dev.GetInputReport(6, 62); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { }
            }
            token.ThrowIfCancellationRequested(); int written = dev.Write(kingston ? KingstonRequest(cmd) : MakeRequest(cmd)); token.ThrowIfCancellationRequested();
            if (written < 0) { diagnostics.Add($"  cmd {cmd:x2}: write failed"); return null; }
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.1), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            var reply = dev.Read(kingston ? 64 : 20, 1000); token.ThrowIfCancellationRequested();
            if (reply.Length != 0) diagnostics.Add($"  cmd {cmd:x2} reply: " + Hex(reply));
            if (!kingston) { if (reply.Length == 0) { diagnostics.Add($"  cmd {cmd:x2}: no reply"); return null; } return reply.ToArray(); }
            var parsed = ParseKingstonReply(reply, cmd); if (parsed is null) diagnostics.Add($"  cmd {cmd:x2}: no reply for this command"); return parsed;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add($"  cmd {cmd:x2} error: {e.Message}"); return null; }
        finally { Close(dev); }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x03f0); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal); var hp = infos;
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key && !seen.Contains(Convert.ToHexString(d.Path))).ToArray(); if (mine.Length == 0) continue;
            var d = Pick(mine); if (d is null) continue; seen.Add(Convert.ToHexString(d.Path));
            diagnostics.Add($"[HyperX] pid={item.Key:x4} '{item.Value}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            int? level = ParseLevel(await Query(d.Path, 2, false, token).ConfigureAwait(false)); if (level is null) continue;
            bool charging = ParseCharging(await Query(d.Path, 3, false, token).ConfigureAwait(false)) ?? false;
            output.Add(new($"hyperx:{item.Key:x4}", item.Value, level, charging, true, Name, Kind: "headset"));
        }
        token.ThrowIfCancellationRequested();
        try { infos = transport.Enumerate(0x0951); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate(kingston): " + e.Message); infos = []; }
        token.ThrowIfCancellationRequested();
        foreach (var item in KingstonPids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue; var d = PickKingston(mine); if (d is null) continue;
            diagnostics.Add($"[HyperX] pid=0951:{item.Key:x4} '{item.Value}' (Kingston) iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            bool prime = KingstonPrimes(item.Key);
            int? level = ParseKingstonLevel(await Query(d.Path, 2, true, token, prime).ConfigureAwait(false)); if (level is null) continue;
            bool charging = ParseKingstonCharging(await Query(d.Path, 3, true, token, prime).ConfigureAwait(false)) ?? false;
            output.Add(new($"hyperx:{item.Key:x4}", item.Value, level, charging, true, Name, Kind: "headset"));
        }
        // BatteryHub ports in HyperXProvider.Stinger.cs; they reuse the two enumerations above.
        await PollStingerCore(hp.Concat(infos), output, token).ConfigureAwait(false);
        PollStinger2(hp, output, token);
        token.ThrowIfCancellationRequested(); return output;
    }
}
