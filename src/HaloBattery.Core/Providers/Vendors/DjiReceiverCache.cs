using HaloBattery.Core.Abstractions;
namespace HaloBattery.Core.Providers.Vendors;

// providers/dji.py _Receiver cache/absorb, source-only DUML push state. No I/O.
public sealed record DjiTxState(int Unit, int Gauge, bool Charging, string Raw, int Misses = 0, double Seen = 0, double? Gone = null);
public sealed record DjiReceiverSnapshot(IReadOnlyDictionary<string, DjiTxState> State,
    IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Info,
    IReadOnlyDictionary<string, int> Counts, string Dialect, string Error, bool Opened, int Bitmask);
public sealed class DjiReceiverCache
{
    private readonly object gate = new();
    private readonly IClock clock;
    private readonly Dictionary<string, DjiTxState> state = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Dictionary<string, string>> info = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> counts = new(StringComparer.Ordinal);
    private string dialect = "?", error = "";
    private bool opened;
    private int bitmask;
    private TaskCompletionSource settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
    internal const int LiveSeconds = 8;
    private int liveSlots;
    internal event Action? ChargingChanged;
    public event Action? Settled;
    public DjiReceiverCache(IClock? clock = null) { this.clock = clock ?? new SystemClock(); }
    public Task SettledTask { get { lock (gate) return settled.Task; } }
    public bool IsSettled { get { lock (gate) return settled.Task.IsCompleted; } }
    private DjiReceiverSnapshot Snapshot() => new(new Dictionary<string, DjiTxState>(state, StringComparer.Ordinal), info.ToDictionary(p => p.Key, p => (IReadOnlyDictionary<string, string>)new Dictionary<string, string>(p.Value, StringComparer.Ordinal), StringComparer.Ordinal), new Dictionary<string, int>(counts, StringComparer.Ordinal), dialect, error, opened, bitmask);
    public DjiReceiverSnapshot SnapshotState() { lock (gate) return Snapshot(); }
    private void Restore(DjiReceiverSnapshot before)
    {
        state.Clear(); foreach (var p in before.State) state.Add(p.Key, p.Value);
        info.Clear(); foreach (var p in before.Info) info.Add(p.Key, new(p.Value, StringComparer.Ordinal));
        counts.Clear(); foreach (var p in before.Counts) counts.Add(p.Key, p.Value); dialect = before.Dialect; error = before.Error; opened = before.Opened; bitmask = before.Bitmask;
    }
    public void RestoreState(DjiReceiverSnapshot before) { lock (gate) { Restore(before); liveSlots = 0; settled = new(TaskCreationOptions.RunContinuationsAsynchronously); if (before.Counts.GetValueOrDefault("status") > 0 || before.Error.Length != 0) settled.TrySetResult(); } }
    public void SetSessionState(bool value, string? failure = null)
    {
        TaskCompletionSource? signal = null;
        lock (gate) { opened = value; liveSlots = 0; if (failure is not null) { error = failure; if (failure.Length != 0) signal = settled; } }
        signal?.TrySetResult(); if (signal is not null) Settled?.Invoke();
    }
    public void Absorb(ReadOnlySpan<byte> frame, CancellationToken cancellationToken = default)
    {
        TaskCompletionSource? signal = null;
        bool chargingChanged = false;
        lock (gate)
        {
            var before = Snapshot();
            try
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (!DjiProtocol.CrcOk(frame)) { counts["bad-crc"] = counts.GetValueOrDefault("bad-crc") + 1; cancellationToken.ThrowIfCancellationRequested(); return; }
                string seenDialect = DjiProtocol.Dialect(frame); if (seenDialect != "?") dialect = seenDialect;
                var status = DjiProtocol.DecodeStatus(frame); string kind;
                if (status is not null) kind = "status";
                else { var tags = DjiProtocol.RecordTags(frame); kind = tags.Contains(1) || tags.Contains(6) ? "identity" : tags.Contains(5) ? "level" : frame.Length == 14 ? "ack" : "other"; }
                counts[kind] = counts.GetValueOrDefault(kind) + 1; double now = clock.UnixSeconds; cancellationToken.ThrowIfCancellationRequested();
                int connected = 0;
                if (kind == "status")
                {
                    bitmask = frame.Length > 44 ? frame[44] : 0;
                    // Compare only consecutive, connected samples from the same receiver session.
                    // A first report after a gap establishes a baseline without waking the watch.
                    foreach (var (name, tx) in status!)
                    {
                        int bit = 1 << (tx.Unit - 1);
                        connected |= bitmask & bit;
                        if ((liveSlots & connected & bit) != 0 && state.TryGetValue(name, out var previous)
                            && now - previous.Seen is >= 0 and <= LiveSeconds && previous.Charging != tx.Charging)
                            chargingChanged = true;
                        state[name] = new(tx.Unit, tx.Gauge, tx.Charging, tx.Raw, 0, now, null);
                    }
                    foreach (string name in state.Keys.ToArray())
                    {
                        int bit = name == "tx1" ? 1 : name == "tx2" ? 2 : 0; if (bit != 0 && (bitmask & bit) != 0) continue;
                        var old = state[name]; int misses = old.Misses + 1; state[name] = old with { Misses = misses, Gone = misses >= 3 ? now : old.Gone };
                    }
                    signal = settled;
                }
                else if (kind == "identity") foreach (var (name, fields) in DjiProtocol.IdentityRecords(frame))
                { if (!info.TryGetValue(name, out var existing)) info[name] = existing = new(StringComparer.Ordinal); foreach (var p in fields) existing[p.Key] = p.Value; }
                cancellationToken.ThrowIfCancellationRequested();
                if (signal is not null) liveSlots = connected;
            }
            catch { Restore(before); throw; }
        }
        // Source guarantees state/bitmask visible before settled notification;
        // never call observers while holding the cache lock.
        signal?.TrySetResult(); if (signal is not null) Settled?.Invoke();
        if (chargingChanged) ChargingChanged?.Invoke();
    }
}
