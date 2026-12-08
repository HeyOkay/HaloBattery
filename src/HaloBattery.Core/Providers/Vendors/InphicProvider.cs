using System.ComponentModel;
using System.Globalization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/inphic.py + test_device_pr181_inphic.py/test_pending_pr407.py.
// Named sources INPHIC HUB160 passive40 pushes; blak0p attack-shark-linux X6/R1;
// measured X11163/X3Max228/R1567/Delux407. NEVER write/output/feature/mode requests.
public sealed record InphicSnapshot(IReadOnlyDictionary<ushort, (int? Level, double When)> Last, IReadOnlyDictionary<ushort, bool> Charging,
    IReadOnlyDictionary<ushort, byte[]> Chosen, IReadOnlyDictionary<ushort, string[]> History, IReadOnlyDictionary<ushort, double> Swept, IReadOnlyDictionary<ushort, int> Model);
public sealed class InphicProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, (string Name, int[] Models)> Pids { get; } = new Dictionary<ushort, (string, int[])>
    { [0xfa65] = ("Inphic In9 Pro", [0x95, 0x90, 0x93, 0x99, 0x3f]), [0xfa60] = ("Attack Shark X11 / R1 / X3 Max", [0x55, 0x10, 0x4e]) };
    public static IReadOnlyDictionary<(ushort Pid, int Model), string> ModelNames { get; } = new Dictionary<(ushort, int), string> { [(0xfa65, 0x3f)] = "Delux M900 Pro" };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, (int? Level, double When)> last = [];
    private readonly Dictionary<ushort, bool> charging = [];
    private readonly Dictionary<ushort, byte[]> chosen = [];
    private readonly Dictionary<ushort, List<string>> history = [];
    private readonly Dictionary<ushort, double> swept = [];
    private readonly Dictionary<ushort, int> model = [];
    public string Name => "inphic";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public InphicProvider(IHidTransport transport, IClock? clock = null) { this.transport = transport; this.clock = clock ?? new SystemClock(); }
    public InphicSnapshot SnapshotState() => new(new Dictionary<ushort, (int?, double)>(last), new Dictionary<ushort, bool>(charging), chosen.ToDictionary(p => p.Key, p => p.Value.ToArray()), history.ToDictionary(p => p.Key, p => p.Value.ToArray()), new Dictionary<ushort, double>(swept), new Dictionary<ushort, int>(model));
    private void Restore(InphicSnapshot before)
    {
        last.Clear(); foreach (var p in before.Last) last[p.Key] = p.Value; charging.Clear(); foreach (var p in before.Charging) charging[p.Key] = p.Value;
        chosen.Clear(); foreach (var p in before.Chosen) chosen[p.Key] = p.Value.ToArray(); history.Clear(); foreach (var p in before.History) history[p.Key] = new(p.Value);
        swept.Clear(); foreach (var p in before.Swept) swept[p.Key] = p.Value; model.Clear(); foreach (var p in before.Model) model[p.Key] = p.Value;
    }
    public static (int? Level, bool Charging)? ParseFrame(ReadOnlySpan<byte> frame, IReadOnlyCollection<int> models)
    {
        if (frame.Length == 0) return null; if (frame[0] == 3) frame = frame[1..];
        if (frame.Length < 4 || !models.Contains(frame[0]) || frame[1] != 0x40) return null;
        if (frame[0] == 0x10) { int level = frame[3] * 10; return level is >= 1 and <= 100 ? (level, frame[2] == 3) : null; }
        if (frame[2] == 3) return (null, true);
        if (frame[2] == 2) return frame[0] == 0x4e ? (null, true) : (100, true);
        return frame[3] is >= 1 and <= 100 ? (frame[3], false) : null;
    }
    public static (int Rank, int Order) CandidateRank(HidDeviceInfo info) => info.UsagePage == 10 && info.Usage == 0 ? (0, 0) : info.UsagePage == 0xff00 && info.Usage == 1 ? (1, 0) : (2, 0);
    public static IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var result = new List<HidDeviceInfo>();
        foreach (var d in infos) { if (d.UsagePage == 1 && d.Usage is 2 or 6 || !seen.Add(Convert.ToHexString(d.Path))) continue; result.Add(d); }
        return result.OrderBy(d => CandidateRank(d).Rank).ToArray();
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] r, int length = 20) => string.Join(" ", r.Take(length).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
    private string Meaning((int? Level, bool Charging)? got) => got is { } value ? $"  -> level {value.Level?.ToString(CultureInfo.InvariantCulture) ?? "None"}, {(value.Charging ? "charging" : "on battery")}" : "  (not a battery frame)";
    private void Remember(ushort pid, byte[] r, (int? Level, bool Charging)? got, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        string stamp = DateTimeOffset.FromUnixTimeSeconds(checked((long)Math.Floor(now))).LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string line = stamp + " " + Hex(r) + Meaning(got); if (!history.TryGetValue(pid, out var rows)) history[pid] = rows = [];
        rows.Add(line); if (rows.Count > 12) rows.RemoveRange(0, rows.Count - 12);
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public Task<(int? Level, bool Charging)?> ListenAsync(HidDeviceInfo info, int attempts, IReadOnlyCollection<int> models, ushort pid, CancellationToken cancellationToken = default) => Guarded(() => Listen(info, attempts, models, pid, cancellationToken), cancellationToken);
    private (int? Level, bool Charging)? Listen(HidDeviceInfo info, int attempts, IReadOnlyCollection<int> models, ushort pid, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(info.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            (int? Level, bool Charging)? pending = null;
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested(); var r = dev.Read(100, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                var got = ParseFrame(r, models); Remember(pid, r, got, token); diagnostics.Add("    report: " + Hex(r) + Meaning(got)); if (got is not { } parsed) continue;
                model[pid] = r[0] == 3 ? r[1] : r[0];
                if (parsed.Level is not null) return pending is not null ? (parsed.Level, true) : parsed;
                pending = parsed;
            }
            if (pending is not null) return pending;
            diagnostics.Add("    no frame in the window (the mouse announces every couple of seconds)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private DeviceStatus? PollPid(ushort pid, string name, int[] models, IReadOnlyList<HidDeviceInfo> mine, CancellationToken token)
    {
        string key = $"inphic:{pid:x4}"; diagnostics.Add($"[Inphic] pid={pid:x4} '{name}' product='{(mine[0].Product ?? "").Trim()}'");
        var order = Candidates(mine).ToArray(); chosen.TryGetValue(pid, out var knownPath); bool known = knownPath is not null && order.Any(d => d.Path.AsSpan().SequenceEqual(knownPath));
        bool haveLast = last.TryGetValue(pid, out var old); token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        double? sinceHeard = haveLast ? now - old.When : null; double sinceSweep = now - swept.GetValueOrDefault(pid);
        bool sweep = knownPath is null ? sinceSweep >= 60 : !known ? sinceSweep >= 600 : sinceHeard is double silenceAge && silenceAge >= 600 && sinceSweep >= 600;
        if (sweep) swept[pid] = now;
        if (knownPath is not null) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(knownPath)).ToArray();
        var budget = sweep ? order.Take(4).ToArray() : knownPath is not null ? order.Take(1).ToArray() : order.Where(d => d.UsagePage == 10 && d.Usage == 0).Take(1).ToArray();
        if (budget.Length == 0 && !sweep && knownPath is null) diagnostics.Add("  detection back-off; the next sweep comes later");
        (int? Level, bool Charging)? got = null;
        foreach (var d in budget)
        {
            bool isChosen = knownPath is not null && d.Path.AsSpan().SequenceEqual(knownPath), patience = d.UsagePage == 10 && d.Usage == 0;
            int attempts = isChosen || patience ? pid == 0xfa65 ? 12 : 5 : 2;
            diagnostics.Add($"  listening on iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
            got = Listen(d, attempts, models, pid, token); token.ThrowIfCancellationRequested(); if (got is null) continue;
            if (knownPath is null || !knownPath.AsSpan().SequenceEqual(d.Path)) chosen[pid] = d.Path.ToArray(); break;
        }
        if (model.TryGetValue(pid, out int seenModel) && ModelNames.TryGetValue((pid, seenModel), out string? observedName)) name = observedName;
        if (got is { } reading)
        {
            double stamp = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[pid] = (reading.Level ?? (haveLast ? old.Level : null), stamp); charging[pid] = reading.Charging;
            return new(key, name, last[pid].Level, reading.Charging, true, Name, Kind: "mouse");
        }
        if (haveLast) { double age = clock.UnixSeconds - old.When; token.ThrowIfCancellationRequested(); if (age < 300) return new(key, name, old.Level, charging.GetValueOrDefault(pid), age < 90, Name, Kind: "mouse"); }
        return null;
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x1d57); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>();
        foreach (var item in Pids) { var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue; var value = PollPid(item.Key, item.Value.Name, item.Value.Models, mine, token); if (value is not null) output.Add(value); }
        if (history.Count != 0) { diagnostics.Add("  recent frames (newest last):"); foreach (ushort pid in history.Keys.Order()) { diagnostics.Add($"    pid={pid:x4}"); foreach (string line in history[pid]) diagnostics.Add("      " + line); } }
        token.ThrowIfCancellationRequested(); return output;
    }
}
