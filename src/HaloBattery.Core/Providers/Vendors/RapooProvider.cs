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
        [0x14a9] = ("Rapoo VT9 Pro V2", "mouse", 0x14a9), [0x185a] = ("Rapoo VT9 Pro", "mouse", 0x185a),
        // The VT9 Pro on its charging cable shares the receiver's icon (#109, Python 3cd834d8).
        [0x418a] = ("Rapoo VT9 Pro", "mouse", 0x185a),
        // BatteryHub src/drivers/rapoo.cpp @ 1f964ae1 (GPL-3.0, protocol reference only,
        // clean-room port; model names from Rapoo HUB's manifests): Nordic 54L VT mice that push
        // the same passive report 07 on FF00:0002 (state at byte 7, percent at byte 8). Receiver
        // and cable share one icon (the receiver id). BatteryHub tested the VT3 Max Gen 2
        // (1417 / 4617) and the VT9 Gen 2 (1414 / 4614); the rest are untested there. 1214
        // ("Rapoo Gaming Device") lists the same 13-byte FF00:0002 layout as the 1417 revision.
        // None is hardware-tested in Halo.
        [0x1410] = ("Rapoo VT0", "mouse", 0x1410), [0x4610] = ("Rapoo VT0", "mouse", 0x1410),
        [0x1420] = ("Rapoo VT0 Max", "mouse", 0x1420), [0x4620] = ("Rapoo VT0 Max", "mouse", 0x1420),
        [0x1415] = ("Rapoo VT1", "mouse", 0x1415), [0x4615] = ("Rapoo VT1", "mouse", 0x1415),
        [0x1444] = ("Rapoo VT1 Max", "mouse", 0x1444), [0x4644] = ("Rapoo VT1 Max", "mouse", 0x1444),
        [0x1422] = ("Rapoo VT2", "mouse", 0x1422), [0x4622] = ("Rapoo VT2", "mouse", 0x1422),
        [0x1423] = ("Rapoo VT2 Max", "mouse", 0x1423), [0x4623] = ("Rapoo VT2 Max", "mouse", 0x1423),
        [0x1412] = ("Rapoo VT3", "mouse", 0x1412), [0x4612] = ("Rapoo VT3", "mouse", 0x1412),
        [0x1417] = ("Rapoo VT3 Max (Gen-2)", "mouse", 0x1417), [0x4617] = ("Rapoo VT3 Max (Gen-2)", "mouse", 0x1417),
        [0x1b06] = ("Rapoo VT3 Max V2", "mouse", 0x1b06), [0x4b06] = ("Rapoo VT3 Max V2", "mouse", 0x1b06),
        [0x1411] = ("Rapoo VT3S", "mouse", 0x1411), [0x4611] = ("Rapoo VT3S", "mouse", 0x1411),
        [0x1421] = ("Rapoo VT3S Max", "mouse", 0x1421), [0x4621] = ("Rapoo VT3S Max", "mouse", 0x1421),
        [0x1416] = ("Rapoo VT7 Max", "mouse", 0x1416), [0x4616] = ("Rapoo VT7 Max", "mouse", 0x1416),
        [0x1414] = ("Rapoo VT9 (Gen-2)", "mouse", 0x1414), [0x4614] = ("Rapoo VT9 (Gen-2)", "mouse", 0x1414),
        [0x1418] = ("Rapoo VT9 Max", "mouse", 0x1418), [0x4618] = ("Rapoo VT9 Max", "mouse", 0x1418),
        [0x1214] = ("Rapoo wireless mouse", "mouse", 0x1214),
        // Older firmware with the 7-byte BB B0 status report (LegacyBbPids below), same source.
        [0x1215] = ("Rapoo VT3 Pro", "mouse", 0x1215), [0x4415] = ("Rapoo VT3 Pro", "mouse", 0x1215),
        [0x1233] = ("Rapoo VT1 Pro Max", "mouse", 0x1233), [0x4433] = ("Rapoo VT1 Pro Max", "mouse", 0x1233),
        [0x1244] = ("Rapoo VT3 Pro Max", "mouse", 0x1244),
        [0x1200] = ("Rapoo VT9 Air", "mouse", 0x1200)
    };
    /// <summary>Ids whose firmware pushes the 7-byte BB B0 status report instead of report 07
    /// (BatteryHub rapoo.cpp / rapoo_protocol.h @ 1f964ae1: VT3 Pro, the VT1 Pro Max from its
    /// owner's USB captures, the VT3 Pro Max from zbndev/rapoo_battery, the VT9 Air from
    /// wjyugutou/mouse_tool). Only these ids get that parser.</summary>
    public static IReadOnlySet<ushort> LegacyBbPids { get; } = new HashSet<ushort> { 0x1215, 0x4415, 0x1233, 0x4433, 0x1244, 0x1200 };
    /// <summary>BB B0 mode dpi-lo dpi-hi state percent: state 1 = on battery, 2 = charging; any
    /// other state (0 = transition) or a level above 100 (older firmware sends 7F while charging)
    /// is not a reading.</summary>
    public static (int Level, bool Charging)? ParseLegacyBb(ReadOnlySpan<byte> r) =>
        r.Length < 7 || r[0] != 0xbb || r[1] != 0xb0 || r[5] is not (1 or 2) || r[6] > 100 ? null : (r[6], r[5] == 2);
    public const ushort Vt9ProReceiver = 0x185a, Vt9ProCable = 0x418a;
    /// <summary>VT9 Pro paths listened to per poll, shared by the receiver (185a) and the cable
    /// (418a). Each path is 16 reads of 250 ms (~4 s), so a budget per id let one poll block ~24 s
    /// with both enumerated; one shared budget keeps a poll to ~12 s. Python's comment sizes its
    /// budget for one id inside its 20 s deadline but gives each id its own; this is the deliberate
    /// fix. While the cable is enumerated the receiver leaves one path for it.</summary>
    public const int Vt9MaxPathsPerPoll = 3;
    private static bool IsVt9Pro(ushort pid) => pid is Vt9ProReceiver or Vt9ProCable;
    /// <summary>
    /// rapoo.py vt9pro_candidates (#109, Python 1122545d): the VT9 Pro's vendor collections on
    /// interface 1 by exact path, never folded by usage (Windows lists ff00:0002 twice), the
    /// two known usages in order 0002, 000e.
    /// </summary>
    public static IReadOnlyList<HidDeviceInfo> Vt9ProCandidates(IReadOnlyList<HidDeviceInfo> infos, ushort pid)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var mine = new List<HidDeviceInfo>();
        foreach (var d in infos)
        {
            if (d.ProductId != pid || d.VendorId != 0x24ae || d.InterfaceNumber != 1 || d.UsagePage != 0xff00 || d.Usage is not (2 or 14)) continue;
            if (!seen.Add(Convert.ToHexString(d.Path))) continue;
            mine.Add(d);
        }
        return mine.OrderBy(d => d.Usage == 2 ? 0 : 1).ToArray();
    }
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
    private async Task<(int Level, bool Charging)?> Listen(byte[] path, int attempts, bool vt9Pro, CancellationToken token, bool legacyBb = false)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested(); var r = dev.Read(64, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                var reading = vt9Pro ? ParseVt9Pro(r) : legacyBb ? ParseLegacyBb(r) : ParseReport(r); diagnostics.Add("    report: " + string.Join(" ", r.Take(12).Select(b => b.ToString("x2"))) + (reading is null ? "  (not a battery shape)" : ""));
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
        token.ThrowIfCancellationRequested(); var found = new Dictionary<string, List<(int? Level, bool Charging, string Name, string Kind)>>(StringComparer.Ordinal);
        bool cableSeen = false, receiverSeen = false; var vt9Heard = new Dictionary<ushort, (int Level, bool Charging)>();
        int vt9PathsLeft = Vt9MaxPathsPerPoll; bool cableEnumerated = Vt9ProCandidates(infos, Vt9ProCable).Count != 0;
        foreach (var item in Pids)
        {
            ushort pid = item.Key; bool vt9 = IsVt9Pro(pid);
            var mine = vt9 ? Vt9ProCandidates(infos, pid).ToArray() : infos.Where(d => d.ProductId == pid).ToArray();
            if (pid == Vt9ProCable) cableSeen = mine.Length != 0;
            if (pid == Vt9ProReceiver) receiverSeen = mine.Length != 0;
            if (mine.Length == 0) { if (pid == Vt9ProReceiver) { last.Remove("rapoo:185a"); chosen.Remove(pid); quiet.Remove(pid); } continue; }
            string key = $"rapoo:{item.Value.Logical:x4}"; meta[key] = (item.Value.Name, item.Value.Kind); diagnostics.Add($"[Rapoo] pid={pid:x4} '{item.Value.Name}' '{(mine[0].Product ?? "").Trim()}'");
            var order = vt9 ? mine : Candidates(mine).ToArray(); chosen.TryGetValue(pid, out var knownPath); if (knownPath is { Length: > 0 }) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(knownPath)).ToArray();
            // VT9_PRO_MAX_PATHS = MAX_CANDIDATES = 3 (0002 twice + 000e, #109)
            int silence = quiet.GetValueOrDefault(pid); bool deep = knownPath is null && (silence == 0 || silence % 5 == 0); int paths = deep ? 3 : 1;
            if (vt9) paths = Math.Min(paths, vt9PathsLeft - (pid == Vt9ProReceiver && cableEnumerated ? 1 : 0));
            var budget = order.Take(Math.Max(paths, 0)).ToArray();
            if (budget.Length == 0) { diagnostics.Add("  VT9 Pro listening budget spent this poll"); continue; }
            if (vt9) vt9PathsLeft -= budget.Length;
            (int Level, bool Charging)? got = null;
            for (int n = 0; n < budget.Length; n++)
            {
                var d = budget[n]; diagnostics.Add($"  listening on iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
                got = await Listen(d.Path, vt9 ? 16 : n == 0 ? 12 : 4, vt9, token, LegacyBbPids.Contains(pid)).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                if (got is null) continue; chosen[pid] = d.Path.ToArray(); break;
            }
            if (got is { } reading)
            {
                quiet[pid] = 0; if (vt9) vt9Heard[pid] = reading;
                if (!found.TryGetValue(key, out var rows)) found[key] = rows = []; rows.Add((reading.Level, reading.Charging, item.Value.Name, item.Value.Kind));
            }
            else { quiet[pid] = silence + 1; diagnostics.Add(last.ContainsKey(key) ? "  nothing heard; keeping the last level, greyed out" : "  nothing heard yet and no earlier level"); }
        }
        // The charging cable (418a) may push nothing at all: its presence is the charging
        // signal. When the cable itself sends a valid frame, its own level and state win
        // (#109, review on #685; Python 4f3896f3, abb3ff73).
        const string Vt9Key = "rapoo:185a";
        if (cableSeen)
        {
            var label = meta.GetValueOrDefault(Vt9Key, (Name: "Rapoo VT9 Pro", Kind: "mouse"));
            if (vt9Heard.TryGetValue(Vt9ProCable, out var cable))
            {
                found[Vt9Key] = [(cable.Level, cable.Charging, label.Name, label.Kind)];
                diagnostics.Add($"[Rapoo] 418a on the cable answered: {cable.Level}%{(cable.Charging ? " charging" : ", not charging")}");
            }
            else if (vt9Heard.TryGetValue(Vt9ProReceiver, out var receiver))
            {
                found[Vt9Key] = [(receiver.Level, true, label.Name, label.Kind)];
                diagnostics.Add("[Rapoo] 418a on the cable, silent: charging");
            }
            else
            {
                bool known = last.TryGetValue(Vt9Key, out var previous);
                found[Vt9Key] = [(known ? previous.Level : null, true, label.Name, label.Kind)];
                diagnostics.Add("[Rapoo] 418a on the cable: charging" + (known ? " with the last level" : ", no level yet"));
            }
        }
        var output = new List<DeviceStatus>();
        foreach (var item in found)
        {
            // one device over two ids: a reading that reports charging wins
            var reading = item.Value.OrderBy(r => !r.Charging).First(); double when = clock.UnixSeconds; token.ThrowIfCancellationRequested();
            if (reading.Level is int level) last[item.Key] = (level, reading.Charging, when);
            output.Add(new(item.Key, reading.Name, reading.Level, reading.Charging, true, Name, Kind: reading.Kind));
        }
        double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        foreach (var item in last)
        {
            if (found.ContainsKey(item.Key)) continue;
            // The VT9 Pro's receiver only forwards a frame while the mouse is awake: its last
            // level is kept for as long as the receiver is plugged in (#109, Python 4f3896f3).
            if (item.Key == Vt9Key) { if (!receiverSeen) continue; }
            else if (now - item.Value.When >= 300) continue;
            var label = meta.GetValueOrDefault(item.Key, (Name: "Rapoo device", Kind: "mouse"));
            // A mouse that stopped answering is asleep or off, not on a charger: its last
            // reading keeps the level, never the charging flag (#109; providers/rapoo.py #569).
            output.Add(new(item.Key, label.Name, item.Value.Level, false, false, Name, Kind: label.Kind, WakeOnInput: true, Asleep: true));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
