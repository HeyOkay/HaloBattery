using System.ComponentModel;
using System.Diagnostics;
using System.Security.Cryptography;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/steam.py. SDL742645fe controller_list.h682-685 and
// SDL_hidapi_steam_triton.c444-486,557-561. ONLY passive input/nonblocking;
// never rumble, feature reports, settings, initialization or lizard-mode writes.
public sealed record SteamSeen(int Count, byte[] Sample);
public sealed class SteamObservation
{
    public (int Level, bool Charging)? Battery { get; internal set; }
    public bool State { get; internal set; }
    public int? Wireless { get; internal set; }
    internal readonly Dictionary<int, SteamSeen> SeenValues = [];
    public IReadOnlyDictionary<int, SteamSeen> Seen => SeenValues;
}
public sealed record SteamSnapshot(IReadOnlyDictionary<string, (int Level, bool Charging)> Last, IReadOnlyDictionary<string, string> Aliases, IReadOnlySet<string> Ambiguous);
public sealed class SteamProvider : IDeviceProvider
{
    public const ushort VendorId = 0x28de, UsbController = 0x1302;
    public static IReadOnlyDictionary<ushort, string> Pucks { get; } = new Dictionary<ushort, string> { [0x1304] = "Steam Controller Puck (Proteus)", [0x1305] = "Steam Controller Puck (Nereid)" };
    public const string DeviceName = "Steam Controller", NotReported = "connected, battery level not reported yet";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly bool transportAvailable;
    private readonly int maxReports;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool Charging)> last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> ambiguous = new(StringComparer.Ordinal);
    public string Name => "steam";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    public SteamProvider(IHidTransport transport, IClock? clock = null, Func<double>? monotonicSeconds = null, bool transportAvailable = true, int maxReports = 4096)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.transportAvailable = transportAvailable; this.maxReports = maxReports;
        monotonic = monotonicSeconds ?? (clock is null or SystemClock ? () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency : () => clock.UnixSeconds);
    }
    public SteamSnapshot SnapshotState() => new(new Dictionary<string, (int, bool)>(last, StringComparer.Ordinal), LegacyKeyAliases, new HashSet<string>(ambiguous, StringComparer.Ordinal));
    public void RestoreState(SteamSnapshot state)
    { last.Clear(); foreach (var p in state.Last) last.Add(p.Key, p.Value); aliases.Clear(); foreach (var p in state.Aliases) aliases.Add(p.Key, p.Value); ambiguous.Clear(); ambiguous.UnionWith(state.Ambiguous); }
    public static bool? ParseCharge(int? value) => value switch { 1 => false, 2 or 4 => true, _ => null };
    public static (int Level, bool Charging)? ParseBattery(ReadOnlySpan<byte> data) => data.Length >= 15 && data[0] == 0x43 && ParseCharge(data[1]) is bool charging && data[2] <= 100 ? (data[2], charging) : null;
    public static (int Level, bool Charging)? ParseBatteryValues(IReadOnlyList<int?>? data) => data is { Count: >= 15 } && data[0] == 0x43 && ParseCharge(data[1]) is bool charging && data[2] is >= 0 and <= 100 ? (data[2]!.Value, charging) : null;
    public static string Endpoint(ReadOnlySpan<byte> path)
    {
        var lower = path.ToArray(); for (int i = 0; i < lower.Length; i++) if (lower[i] is >= 65 and <= 90) lower[i] += 32;
        int first = Array.IndexOf(lower, (byte)'#'), second = first < 0 ? -1 : Array.IndexOf(lower, (byte)'#', first + 1);
        ReadOnlySpan<byte> instance = lower;
        if (second >= 0)
        {
            int third = Array.IndexOf(lower, (byte)'#', second + 1); instance = lower.AsSpan(second + 1, (third < 0 ? lower.Length : third) - second - 1);
            int amp = instance.LastIndexOf((byte)'&'); if (amp >= 0) instance = instance[..amp];
        }
        return Convert.ToHexString(SHA256.HashData(instance)).ToLowerInvariant();
    }
    // Python UTF8 surrogatepass for source string paths; byte.lower remains
    // ASCII-only afterwards, never Unicode casefold or replacement encoding.
    public static string Endpoint(string path)
    {
        var bytes = new List<byte>();
        for (int i = 0; i < path.Length; i++)
        {
            int c = path[i];
            if (char.IsHighSurrogate(path[i]) && i + 1 < path.Length && char.IsLowSurrogate(path[i + 1])) c = char.ConvertToUtf32(path[i], path[++i]);
            if (c < 0x80) bytes.Add((byte)c);
            else if (c < 0x800) { bytes.Add((byte)(0xc0 | c >> 6)); bytes.Add((byte)(0x80 | c & 63)); }
            else if (c < 0x10000) { bytes.Add((byte)(0xe0 | c >> 12)); bytes.Add((byte)(0x80 | c >> 6 & 63)); bytes.Add((byte)(0x80 | c & 63)); }
            else { bytes.Add((byte)(0xf0 | c >> 18)); bytes.Add((byte)(0x80 | c >> 12 & 63)); bytes.Add((byte)(0x80 | c >> 6 & 63)); bytes.Add((byte)(0x80 | c & 63)); }
        }
        return Endpoint(bytes.ToArray());
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; } catch { RestoreState(before); throw; } finally { gate.Release(); }
    }
    private sealed record Pending(IHidDevice Device, int Count, bool Tried);
    public Task<IReadOnlyDictionary<string, SteamObservation>> ListenAsync(IReadOnlyList<byte[]> paths, CancellationToken cancellationToken = default) => Guarded(() => Listen(paths, cancellationToken), cancellationToken);
    private async Task<IReadOnlyDictionary<string, SteamObservation>> Listen(IReadOnlyList<byte[]> paths, CancellationToken token)
    {
        double start = monotonic(); var results = new Dictionary<string, SteamObservation>(StringComparer.Ordinal); foreach (var p in paths) results[Convert.ToHexString(p)] = new();
        var opened = new List<IHidDevice>(); var pending = new Dictionary<string, Pending>(StringComparer.Ordinal);
        try
        {
            foreach (var path in paths)
            {
                if (monotonic() >= start + 5) break;
                try
                {
                    token.ThrowIfCancellationRequested(); var dev = transport.OpenPath(path); opened.Add(dev); token.ThrowIfCancellationRequested(); dev.SetNonBlocking(true); token.ThrowIfCancellationRequested(); pending[Convert.ToHexString(path)] = new(dev, 0, false);
                }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open/nonblocking: " + e.Message); }
            }
            while (pending.Count != 0 && monotonic() < start + 5)
            {
                bool received = false;
                foreach (var (key, current) in pending.ToArray())
                {
                    var res = results[key]; double limit = res.State || res.Wireless == 2 ? 5 : .4;
                    if (current.Count >= maxReports || monotonic() >= start + 5 || current.Tried && monotonic() >= start + limit) { pending.Remove(key); continue; }
                    byte[] data;
                    try { pending[key] = current with { Tried = true }; token.ThrowIfCancellationRequested(); data = current.Device.Read(64, 0); token.ThrowIfCancellationRequested(); }
                    catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); res.State = false; res.Wireless = null; pending.Remove(key); continue; }
                    if (data.Length == 0) continue;
                    received = true; pending[key] = new(current.Device, current.Count + 1, true); int rid = data[0];
                    if (res.SeenValues.TryGetValue(rid, out var seen)) res.SeenValues[rid] = seen with { Count = seen.Count + 1 }; else res.SeenValues[rid] = new(1, data.ToArray());
                    if (rid is 0x42 or 0x45 or 0x47) res.State = true;
                    else if (rid is 0x79 or 0x46 && data.Length >= 2) { res.Wireless = data[1]; if (data[1] == 1) pending.Remove(key); }
                    else if (rid == 0x43)
                    {
                        if (ParseBattery(data) is { } battery) { res.Battery = battery; pending.Remove(key); }
                        else diagnostics.Add("    report 0x43 carries no level: " + string.Join(" ", data.Take(16).Select(b => b.ToString("x2"))));
                    }
                }
                if (pending.Count != 0 && !received) { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(5), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
            }
            return results;
        }
        finally { foreach (var dev in opened) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); aliases.Clear(); if (!transportAvailable) return []; token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var byInterface = new Dictionary<(ushort Pid, int Interface, string Endpoint), List<HidDeviceInfo>>(); var puckSeen = new List<HidDeviceInfo>();
        foreach (var d in infos)
        {
            if (d.VendorId != VendorId || !Pucks.ContainsKey(d.ProductId) && d.ProductId != UsbController || d.BusType == 2 || d.Path.Length == 0) continue;
            puckSeen.Add(d);
            if (d.ProductId == UsbController ? d.InterfaceNumber < 0 || d.UsagePage != 0xff00 || d.Usage != 1 : d.InterfaceNumber is < 2 or > 5) continue;
            var key = (d.ProductId, d.InterfaceNumber, Endpoint(d.Path)); if (!byInterface.TryGetValue(key, out var cols)) byInterface[key] = cols = []; cols.Add(d);
        }
        var slots = new List<(ushort Pid, int Interface, byte[] Path, string How, string Key)>();
        foreach (var ((pid, iface, endpoint), values) in byInterface.OrderBy(p => p.Key.Pid).ThenBy(p => p.Key.Interface).ThenBy(p => p.Key.Endpoint, StringComparer.Ordinal))
        {
            var cols = values.OrderBy(d => d.UsagePage).ThenBy(d => d.Usage).ToArray(); var pick = cols.FirstOrDefault(d => d.UsagePage == 0xff00 && d.Usage == 1); string how = "usage ff00:0001";
            if (pick is null) { pick = cols.FirstOrDefault(d => d.UsagePage >= 0xff00); if (pick is not null) how = $"vendor page {pick.UsagePage:x4}"; }
            if (pick is null) { pick = cols.FirstOrDefault(d => d.UsagePage == 1 && d.Usage == 5); how = "usage 0001:0005"; }
            if (pick is null) continue;
            if (how != "usage ff00:0001") diagnostics.Add($"[Steam] iface={iface}: no usage ff00:0001 on this interface; picked {how}");
            slots.Add((pid, iface, pick.Path, how, $"steam:{pid:x4}:{iface}:path-{endpoint}"));
        }
        // Alias ambiguity is computed over ALL eligible endpoints, before16cap.
        foreach (var group in slots.Where(s => Pucks.ContainsKey(s.Pid)).GroupBy(s => $"steam:{s.Pid:x4}:{s.Interface}"))
        { var targets = group.Select(s => s.Key).ToHashSet(StringComparer.Ordinal); if (targets.Count != 1) ambiguous.Add(group.Key); else if (!ambiguous.Contains(group.Key)) aliases[group.Key] = targets.Single(); }
        if (slots.Count > 16) diagnostics.Add("[Steam] more than 16 slot endpoints; listen capacity reached"); var selected = slots.Take(16).ToArray();
        if (selected.Length == 0 && puckSeen.Count != 0)
        {
            diagnostics.Add("[Steam] the puck is present but no slot collection was found on interfaces 2-5; its collections:");
            foreach (var d in puckSeen.OrderBy(d => d.InterfaceNumber).ThenBy(d => d.UsagePage).ThenBy(d => d.Usage)) diagnostics.Add($"    iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
        }
        var observed = await Listen(selected.Select(s => s.Path).ToArray(), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (var (pid, iface, path, how, key) in selected)
        {
            string via = pid == UsbController ? "usb" : "dongle"; var res = observed[Convert.ToHexString(path)]; diagnostics.Add($"[Steam] {DeviceName} slot iface={iface} pid={pid:x4}: {(Pucks.TryGetValue(pid, out string? label) ? label : "USB controller")}, listening on {how}");
            foreach (var (rid, seen) in res.Seen.OrderBy(p => p.Key)) diagnostics.Add($"    report 0x{rid:x2} x{seen.Count} len={seen.Sample.Length}: {string.Join(" ", seen.Sample.Take(20).Select(b => b.ToString("x2")))}");
            if (res.Wireless == 1) { diagnostics.Add("    the puck reports the controller disconnected"); last.Remove(key); continue; }
            bool active = res.State || res.Wireless == 2 || res.Seen.ContainsKey(0x43);
            if (active)
            {
                if (res.Battery is { } battery) last[key] = battery;
                if (!last.TryGetValue(key, out var kept)) { diagnostics.Add("    -> " + NotReported); result.Add(new(key, DeviceName, Source: Name, Approx: NotReported, Kind: "gamepad", Via: via, UiMessage: "state.pending")); }
                else { diagnostics.Add($"    -> {kept.Level}%{(kept.Charging ? ", charging" : "")}"); result.Add(new(key, DeviceName, kept.Level, kept.Charging, true, Name, Kind: "gamepad", Via: via)); }
            }
            else if (last.TryGetValue(key, out var grey)) { diagnostics.Add("    nothing in the window: keeping the last value"); result.Add(new(key, DeviceName, grey.Level, false, false, Name, Kind: "gamepad", Via: via)); }
            else diagnostics.Add("    nothing in the window (no controller in this slot)");
        }
        var current = selected.Select(s => s.Key).ToHashSet(StringComparer.Ordinal); foreach (var key in last.Keys.Where(k => !current.Contains(k)).ToArray()) last.Remove(key); return result;
    }
}
