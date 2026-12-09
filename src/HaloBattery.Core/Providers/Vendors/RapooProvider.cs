using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/rapoo.py + test_device_pr215_rapoo.py/test_rapoo_vt9pro.py.
// Rapoo HUB Gen2 report07 / AHUB RapooDevice.dll KBForV700DIY BD01;
// VT9Pro185A BB/B0: reporter109 USBPcap32778389 and casparas123 testbuildd5a5a5d.
// ALL passive; no writes/features/queries. OlderBB protocol isolated from Gen2.
public sealed record RapooSnapshot(IReadOnlyDictionary<string, (int Level, bool Charging, double When)> Last, IReadOnlyDictionary<ushort, byte[]> Chosen,
    IReadOnlyDictionary<ushort, int> Quiet, IReadOnlyDictionary<string, (string Name, string Kind)> Meta);
public sealed class RapooProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, (string Name, string Kind, ushort Logical)> Pids { get; } = new Dictionary<ushort, (string, string, ushort)>
    {
        [0x1413] = ("Rapoo VT7 (Gen-2)", "mouse", 0x1413), [0x4613] = ("Rapoo VT7 (Gen-2)", "mouse", 0x1413),
        [0x1924] = ("Rapoo V700DIY-98", "keyboard", 0x4824), [0x4824] = ("Rapoo V700DIY-98", "keyboard", 0x4824),
        [0x14a9] = ("Rapoo VT9 Pro V2", "mouse", 0x14a9), [0x185a] = ("Rapoo VT9 Pro", "mouse", 0x185a)
    };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool Charging, double When)> last = new(StringComparer.Ordinal);
    private readonly Dictionary<ushort, byte[]> chosen = [];
    private readonly Dictionary<ushort, int> quiet = [];
    private readonly Dictionary<string, (string Name, string Kind)> meta = new(StringComparer.Ordinal);
    public string Name => "rapoo";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public RapooProvider(IHidTransport transport, IClock? clock = null) { this.transport = transport; this.clock = clock ?? new SystemClock(); }
    public RapooSnapshot SnapshotState() => new(new Dictionary<string, (int, bool, double)>(last, StringComparer.Ordinal), chosen.ToDictionary(p => p.Key, p => p.Value.ToArray()), new Dictionary<ushort, int>(quiet), new Dictionary<string, (string, string)>(meta, StringComparer.Ordinal));
    private void Restore(RapooSnapshot before) { last.Clear(); foreach (var p in before.Last) last[p.Key] = p.Value; chosen.Clear(); foreach (var p in before.Chosen) chosen[p.Key] = p.Value.ToArray(); quiet.Clear(); foreach (var p in before.Quiet) quiet[p.Key] = p.Value; meta.Clear(); foreach (var p in before.Meta) meta[p.Key] = p.Value; }
    public static (int Level, bool Charging)? ParseVt9Pro(ReadOnlySpan<byte> r)
    {
        if (r.Length is < 7 or > 64 || r[0] != 0xbb || r[1] != 0xb0 || r[4] != 3 || r[5] is not (1 or 2) || r[6] > 100) return null;
        foreach (byte value in r[7..]) if (value != 0) return null; return (r[6], r[5] == 2);
    }
    public static (int Level, bool Charging)? ParseBd(ReadOnlySpan<byte> r) => r.Length <= 8 || r[0] != 0xbd || r[1] != 1 || r[7] is not (1 or 2) || r[8] > 100 ? null : (r[8], r[7] == 2);
    public static (int Level, bool Charging)? ParseReport(ReadOnlySpan<byte> r) => r.Length != 0 && r[0] == 0xbd ? ParseBd(r) : r.Length <= 8 || r[0] != 7 || r[7] is not (1 or 2) || r[8] > 100 ? null : (r[8], r[7] == 2);
    public static (int Rank, int Order) CandidateRank(HidDeviceInfo d) => d.UsagePage == 0xff00 ? d.Usage == 2 ? (0, 0) : d.Usage == 14 ? (0, 1) : (1, 0) : (2, 0);
    public static IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos)
    {
        var seen = new HashSet<(ushort, ushort)>(); var output = new List<HidDeviceInfo>();
        foreach (var d in infos) { if (d.UsagePage == 1 && d.Usage is 2 or 6 || !seen.Add((d.UsagePage, d.Usage))) continue; output.Add(d); }
        return output.OrderBy(d => CandidateRank(d).Rank).ThenBy(d => CandidateRank(d).Order).ToArray();
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Charging)?> ListenAsync(byte[] path, int attempts = 12, bool vt9Pro = false, CancellationToken cancellationToken = default) => Guarded(() => Listen(path, attempts, vt9Pro, cancellationToken), cancellationToken);
    private async Task<(int Level, bool Charging)?> Listen(byte[] path, int attempts, bool vt9Pro, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested(); var r = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                var reading = vt9Pro ? ParseVt9Pro(r) : ParseReport(r); diagnostics.Add("    report: " + string.Join(" ", r.Take(12).Select(b => b.ToString("x2"))) + (reading is null ? "  (not a battery shape)" : ""));
                if (reading is not null) return reading;
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            }
            diagnostics.Add($"    nothing in ~{attempts * .25:F1} s (device off, or another collection)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x24ae); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var found = new Dictionary<string, List<(int Level, bool Charging, string Name, string Kind)>>(StringComparer.Ordinal);
        foreach (var item in Pids)
        {
            ushort pid = item.Key; var mine = infos.Where(d => d.ProductId == pid).ToArray();
            if (pid == 0x185a) mine = mine.Where(d => d.VendorId == 0x24ae && d.InterfaceNumber == 1 && d.UsagePage == 0xff00 && d.Usage is 2 or 14).ToArray();
            if (mine.Length == 0) { if (pid == 0x185a) { last.Remove("rapoo:185a"); chosen.Remove(pid); quiet.Remove(pid); } continue; }
            string key = $"rapoo:{item.Value.Logical:x4}"; meta[key] = (item.Value.Name, item.Value.Kind); diagnostics.Add($"[Rapoo] pid={pid:x4} '{item.Value.Name}' '{(mine[0].Product ?? "").Trim()}'");
            var order = Candidates(mine).ToArray(); chosen.TryGetValue(pid, out var knownPath); if (knownPath is { Length: > 0 }) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(knownPath)).ToArray();
            int silence = quiet.GetValueOrDefault(pid); bool deep = knownPath is null && (silence == 0 || silence % 5 == 0); var budget = order.Take(deep ? pid == 0x185a ? 2 : 3 : 1).ToArray();
            (int Level, bool Charging)? got = null;
            for (int n = 0; n < budget.Length; n++)
            {
                var d = budget[n]; diagnostics.Add($"  listening on iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                got = await Listen(d.Path, pid == 0x185a ? 16 : n == 0 ? 12 : 4, pid == 0x185a, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                if (got is null) continue; chosen[pid] = d.Path.ToArray(); break;
            }
            if (got is { } reading) { quiet[pid] = 0; if (!found.TryGetValue(key, out var rows)) found[key] = rows = []; rows.Add((reading.Level, reading.Charging, item.Value.Name, item.Value.Kind)); }
            else { quiet[pid] = silence + 1; diagnostics.Add(last.ContainsKey(key) ? "  nothing heard; keeping the last level, greyed out" : "  nothing heard yet and no earlier level"); }
        }
        var output = new List<DeviceStatus>();
        foreach (var item in found)
        {
            var reading = item.Value.OrderBy(r => !r.Charging).First(); double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[item.Key] = (reading.Level, reading.Charging, when);
            output.Add(new(item.Key, reading.Name, reading.Level, reading.Charging, true, Name, Kind: reading.Kind));
        }
        double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        foreach (var item in last)
        {
            if (found.ContainsKey(item.Key) || now - item.Value.When >= 300) continue;
            var label = meta.GetValueOrDefault(item.Key, (Name: "Rapoo device", Kind: "mouse"));
            // A mouse that stopped answering is asleep or off, not on a charger: its last
            // reading keeps the level, never the charging flag (#109; providers/rapoo.py #569).
            output.Add(new(item.Key, label.Name, item.Value.Level, false, false, Name, Kind: label.Kind, WakeOnInput: true, Asleep: true));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
