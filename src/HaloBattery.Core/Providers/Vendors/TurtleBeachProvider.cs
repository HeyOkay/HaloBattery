using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public delegate Task<(int? Level, string? Name, bool? Charging)> TurtleBeachReader(byte[] path, CancellationToken token);
public delegate Task<(int? Level, string? Name, bool? Charging)> TurtleBeachStatusReader(byte[] path, ushort pid, CancellationToken token);
public sealed record TurtleBeachReadOverrides
{
    public TurtleBeachStatusReader? Status { get; init; }
    public TurtleBeachReader? Sinf { get; init; }
    public TurtleBeachReader? Coap { get; init; }
}

public sealed partial class TurtleBeachProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly ITurtleBeachSessionFactory sessions;
    private readonly TurtleBeachReadOverrides? reads;
    private readonly Action<int>? drainObserver;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, bool? Charging, double When)> last = new(StringComparer.Ordinal);
    public string Name => "turtlebeach";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public TurtleBeachProvider(IHidTransport transport, IClock? clock = null, ITurtleBeachSessionFactory? sessions = null,
        TurtleBeachReadOverrides? reads = null, Action<int>? drainObserver = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.sessions = sessions ?? NativeTurtleBeachSessionFactory.FromTransport(transport);
        this.reads = reads; this.drainObserver = drainObserver;
    }
    public IReadOnlyDictionary<string, (int Level, bool? Charging, double When)> SnapshotLast() => new Dictionary<string, (int, bool?, double)>(last, StringComparer.Ordinal);
    private void Note(string line) => diagnostics.Add(line);
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] data, int limit = 32) => string.Join(" ", data.Take(limit).Select(b => b.ToString("x2")));
    private static void Close(ITurtleBeachSession? session) { if (session is not null) try { session.Dispose(); } catch (Exception) { } }
    private async ValueTask Delay(double seconds, CancellationToken token)
    { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
    private static int Send(ITurtleBeachSession session, byte[] request, CancellationToken token)
    { token.ThrowIfCancellationRequested(); int result = session.Write(request); token.ThrowIfCancellationRequested(); return result; }
    private static byte[] Receive(ITurtleBeachSession session, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var frame = session.GetInputReport(ReportIdIn, MessageSize); token.ThrowIfCancellationRequested(); return frame; }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token, bool restoreCache = false)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        var before = restoreCache ? new Dictionary<string, (int, bool?, double)>(last, StringComparer.Ordinal) : null;
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException)
        {
            if (before is not null) { last.Clear(); foreach (var row in before) last[row.Key] = row.Value; }
            throw;
        }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => PollCore(false, cancellationToken), cancellationToken, restoreCache: true);
    // Explicit protocol-fixture/diagnostic opt-in, never selected by PollAsync,
    // probe flags, environment, enumeration or session-factory availability.
    public Task<IReadOnlyList<DeviceStatus>> PollExperimentalAsync(bool allowHeldTargets, CancellationToken cancellationToken = default)
    {
        if (!allowHeldTargets) throw new InvalidOperationException("Experimental held-target polling requires explicit opt-in.");
        return Guarded(() => PollCore(true, cancellationToken), cancellationToken, restoreCache: true);
    }
    public Task<(int? Level, string? Name, bool? Charging)> ReadStatusAsync(byte[] path, ushort pid = 0x229b, CancellationToken cancellationToken = default) =>
        Guarded(() => ReadStatus(path, pid, cancellationToken), cancellationToken);
    public Task<(int? Level, string? Name, bool? Charging)> ReadSinfAsync(byte[] path, CancellationToken cancellationToken = default) =>
        Guarded(() => ReadSinf(path, cancellationToken), cancellationToken);
    public Task<(int? Level, string? Name, bool? Charging)> ReadCoapAsync(byte[] path, CancellationToken cancellationToken = default) =>
        Guarded(() => ReadCoap(path, cancellationToken), cancellationToken);
    private async Task<(int? Level, string? Name, bool? Charging)> InvokeRead(TurtleBeachReader? reader, byte[] path,
        Func<byte[], CancellationToken, Task<(int? Level, string? Name, bool? Charging)>> actual, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var result = await (reader is null ? actual(path, token) : reader(path, token)).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
    private async Task<(int? Level, string? Name, bool? Charging)> ReadStatus(byte[] path, ushort pid, CancellationToken token)
    {
        if (CoapPids.Contains(pid)) return await InvokeRead(reads?.Coap, path, ReadCoap, token).ConfigureAwait(false);
        if (GsiOnlyPids.Contains(pid))
        {
            Note("    (asking GSI only, the request Swarm II sends this model)");
            return await ReadGsiOnly(path, token).ConfigureAwait(false);
        }
        var sinf = await InvokeRead(reads?.Sinf, path, ReadSinf, token).ConfigureAwait(false);
        if (sinf.Level is null && CoapFallbackPids.Contains(pid))
        {
            Note("    (the Swarm II asks gave nothing; trying the CoAP tunnel)");
            var coap = await InvokeRead(reads?.Coap, path, ReadCoap, token).ConfigureAwait(false);
            if (coap.Level is not null) return coap;
            Note("    (the CoAP tunnel gave nothing either)");
        }
        return sinf;
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(bool experimental, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception error) when (error is not OperationCanceledException) { Note("enumerate: " + error.Message); return []; }
        token.ThrowIfCancellationRequested(); var groups = new Dictionary<(ushort Pid, string Serial), List<HidDeviceInfo>>();
        foreach (var info in infos)
        {
            token.ThrowIfCancellationRequested(); ushort pid = info.ProductId;
            if (!Known.ContainsKey(pid))
            {
                string line = $"[TurtleBeach] pid={pid:x4} '{(info.Product ?? "").Trim()}' is not a known model, not talking to it";
                if (!diagnostics.Contains(line, StringComparer.Ordinal)) Note(line); continue;
            }
            if (!experimental && !EnabledPids.Contains(pid)) { Note($"[TurtleBeach] pid={pid:x4}: release hold; not opening"); continue; }
            var key = (pid, info.SerialNumber ?? "");
            if (!groups.TryGetValue(key, out var group)) groups[key] = group = []; group.Add(info);
        }
        var results = new List<(string Key, string Name, int? Level, bool? Charging)>();
        foreach (var row in groups.OrderBy(r => r.Key.Pid).ThenBy(r => r.Key.Serial, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested(); ushort pid = row.Key.Pid; var ifaces = row.Value; string name, key;
            if (CoapPids.Contains(pid)) { name = (ifaces[0].Product ?? "").Trim(); if (name.Length == 0) name = Known[pid]; key = Stealth700Key; }
            else if (DualPids.Contains(pid)) { name = Known[pid].Trim(); key = DualKeys.TryGetValue(pid, out var dual) ? dual : $"turtlebeach:{pid:x4}"; }
            else { name = Known[pid].Trim(); key = FamilyKey; }
            Note($"[TurtleBeach] {name} pid={pid:x4}, interfaces: {ifaces.Count}");
            var candidates = ifaces.Where(IsVendorInterface).ToArray();
            if (ExactCollectionPids.Contains(pid))
            {
                // The 223C (#935), the 226B (#856) and the 2287 dock (#919) are written to only on the documented FF13:0001 control
                // collection, on interface 3 where Windows exposes an interface number (-1 = not exposed). They never
                // fall back to another FF13 usage or another vendor page: those collections were never written to on
                // these models, so with the exact one absent they fail closed and open nothing. The older ids keep
                // their fallbacks below.
                candidates = candidates.Where(d => d.InterfaceNumber is -1 or ControlInterface).ToArray();
                if (candidates.Length == 0) Note("    no FF13:0001 control collection on interface 3 (not writing to any other collection)");
            }
            else
            {
                if (candidates.Length == 0) candidates = ifaces.Where(d => d.UsagePage == VendorUsagePage).ToArray();
                if (candidates.Length == 0) candidates = ifaces.Where(d => d.UsagePage >= 0xff00).ToArray();
                if (candidates.Length == 0) Note("    no vendor collection on this device (not writing to the standard collections)");
            }
            int? level = null; bool? charging = null;
            foreach (var candidate in candidates)
            {
                if (candidates.Length > 1) Note($"  iface={candidate.InterfaceNumber} usage={candidate.UsagePage:x4}:{candidate.Usage:x4}");
                token.ThrowIfCancellationRequested();
                var reading = reads?.Status is { } reader ? await reader(candidate.Path, pid, token).ConfigureAwait(false) : await ReadStatus(candidate.Path, pid, token).ConfigureAwait(false);
                token.ThrowIfCancellationRequested(); level = reading.Level; charging = reading.Charging; if (level is not null) break;
            }
            results.Add((key, name, level, charging));
        }
        if (results.Count == 0) return [];
        var output = new List<DeviceStatus>();
        foreach (var group in results.GroupBy(r => r.Key, StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested(); string key = group.Key, name = group.First().Name;
            var answer = group.FirstOrDefault(r => r.Level is not null); int? shown = answer.Level; bool? chg = answer.Charging;
            if (shown is int fresh) { token.ThrowIfCancellationRequested(); last[key] = (fresh, chg, clock.UnixSeconds); }
            else if (last.TryGetValue(key, out var cached) && clock.UnixSeconds - cached.When < AsleepKeep)
            {
                // The held charging flag belongs to the held level: it is shown with that greyed sample and expires with
                // it. Past AsleepKeep nothing current says the headset charges (#957 review), so the row below reports
                // charging unknown with no level, the dock's "no link" state, rather than the last sample's old flag
                // as a live connection. Same for every key (2287 dock, Stealth Pro II, the dual ids, the CoAP 700 Gen 3).
                Note($"  -> {key}: no fresh record; keeping {cached.Level}% greyed out");
                output.Add(Status(key, name, cached.Level, cached.Charging, false)); continue;
            }
            Note("  -> " + key + (shown is not null ? $": {shown}%" : ": no level from any source") + (answer.Charging == true ? ", charging" : ""));
            output.Add(Status(key, name, shown, chg, true));
        }
        token.ThrowIfCancellationRequested(); return output;
    }
    private DeviceStatus Status(string key, string name, int? level, bool? charging, bool online) =>
        // Python permits charging=None despite its bool annotation. Preserve its
        // unknown meaning in the frozen typed contract, without changing DeviceStatus.
        new(key, name, level, charging ?? false, online, Name, Kind: "headset", ChargingKnown: charging.HasValue);
}
