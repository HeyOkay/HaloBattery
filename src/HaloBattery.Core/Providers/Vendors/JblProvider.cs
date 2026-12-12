using System.Runtime.ExceptionServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/jbl.py / test_jbl.py, plugato/JBL_Baterry_Monitor (0ECB2088).
// Source name deliberately equals both independent Wave2 JBL profiles. Coordinator
// owner-index isolates them. Poll owns a scoped reader; Watch owns persistent readers.
// This is the source passive-read protocol, with no request or inferred charging.
public sealed record JblSnapshot(IReadOnlyDictionary<string, int> Last, IReadOnlyDictionary<string, bool> Power, IReadOnlySet<string> Readers);
public sealed class JblProvider : IBackgroundDeviceProvider, IDisposable, IAsyncDisposable
{
    public const ushort VendorId = 0x0ecb, ProductId = 0x2088;
    public const double ProbeListenSeconds = 10;
    public static IReadOnlyDictionary<ushort, string> Pids { get; } = new Dictionary<ushort, string> { [ProductId] = "JBL Quantum 910 Wireless" };
    private readonly IHidTransport transport;
    private readonly Func<byte[], IJblReader> readerFactory;
    private readonly TimeSpan listenFirst, watchInterval;
    private readonly Dictionary<string, int> last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, bool> power = new(StringComparer.Ordinal);
    private readonly Dictionary<string, IJblReader> readers = new(StringComparer.Ordinal);
    private readonly List<string> diagnostics = [];
    private readonly SemaphoreSlim pollGate = new(1, 1), watchGate = new(1, 1), wakeSignal = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object lifecycle = new();
    private readonly AsyncLocal<bool> inPublish = new();
    private bool watching, disposed;
    private IReadOnlyList<DeviceStatus> published = [];
    public string Name => "jbl";
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public JblProvider(IHidTransport transport, IClock? clock = null, double listenFirst = 0,
        Func<byte[], IJblReader>? readerFactory = null, TimeSpan? watchInterval = null)
    {
        this.transport = transport; this.listenFirst = TimeSpan.FromSeconds(listenFirst);
        this.watchInterval = watchInterval ?? TimeSpan.FromSeconds(60);
        // Source readers buffer reports without waking poll, including failures.
        // Retry/grey cadence belongs to scheduled or explicit refreshes, never a
        // failed-reader self-restart loop or a duplicate wake for the same level.
        this.readerFactory = readerFactory ?? (path => new JblReader(transport, path));
    }
    public static int? ParseLevel(ReadOnlySpan<byte> r) => r.Length > 1 && r[0] == 8 && r[1] <= 100 ? r[1] : null;
    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos) => infos.FirstOrDefault(d => d.UsagePage == 0xff13 && d.Usage == 1) ?? infos.FirstOrDefault();
    public JblSnapshot SnapshotState() => new(new Dictionary<string, int>(last, StringComparer.Ordinal), new Dictionary<string, bool>(power, StringComparer.Ordinal), new HashSet<string>(readers.Keys, StringComparer.Ordinal));
    private void Restore(JblSnapshot before)
    { last.Clear(); foreach (var p in before.Last) last.Add(p.Key, p.Value); power.Clear(); foreach (var p in before.Power) power.Add(p.Key, p.Value); }
    private static void RestoreTakes(List<(IJblReader Reader, JblReaderTake Take)> takes)
    { foreach (var (reader, value) in takes.AsEnumerable().Reverse()) reader.Restore(value); }
    private static async Task Retire(IEnumerable<IJblReader> source)
    {
        var all = source.Distinct(ReferenceEqualityComparer.Instance).Cast<IJblReader>().ToArray(); Exception? failure = null;
        foreach (var reader in all) try { reader.Stop(); } catch (Exception e) { failure ??= e; }
        foreach (var reader in all)
        {
            try { await reader.Completion.ConfigureAwait(false); } catch (Exception e) { failure ??= e; }
            finally { try { reader.Dispose(); } catch (Exception e) { failure ??= e; } }
        }
        if (failure is not null) ExceptionDispatchInfo.Capture(failure).Throw();
    }
    private async Task CloseReaders()
    { var old = readers.Values.ToArray(); readers.Clear(); await Retire(old).ConfigureAwait(false); }
    private async Task<int?> Listen(byte[] path, List<(IJblReader Reader, JblReaderTake Take)> takes, CancellationToken token)
    {
        string key = Convert.ToHexString(path);
        if (!readers.TryGetValue(key, out var reader))
        {
            token.ThrowIfCancellationRequested(); reader = readerFactory(path.ToArray()); readers[key] = reader; token.ThrowIfCancellationRequested();
            if (listenFirst != TimeSpan.Zero) { await reader.WaitHeardAsync(listenFirst, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
        }
        token.ThrowIfCancellationRequested(); var got = reader.Take(); takes.Add((reader, got)); token.ThrowIfCancellationRequested(); diagnostics.AddRange(got.Lines);
        if (got.Power is bool on) power[key] = on;
        if (!reader.Alive)
        {
            // Source consumes the old reader's diagnostics then restarts it without
            // another listen-first wait; no reading is fabricated by the restart.
            await Retire([reader]).ConfigureAwait(false); readers.Remove(key); token.ThrowIfCancellationRequested();
            var replacement = readerFactory(path.ToArray()); readers[key] = replacement; token.ThrowIfCancellationRequested();
        }
        return got.Level;
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(List<(IJblReader Reader, JblReaderTake Take)> takes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>(); var present = new HashSet<string>(StringComparer.Ordinal);
        foreach (var (pid, name) in Pids)
        {
            var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
            var d = Pick(mine); if (d is null) continue;
            if (!mine.Any(p => p.UsagePage == 0xff13 && p.Usage == 1)) diagnostics.Add($"  no ff13:0001 collection among {mine.Length}; using the first");
            string key = Convert.ToHexString(d.Path), statusKey = $"jbl:{pid:x4}"; present.Add(key);
            diagnostics.Add($"[JBL] pid={pid:x4} '{name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            int? level = await Listen(d.Path, takes, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (level is int value) { last[key] = value; result.Add(new(statusKey, name, value, false, true, Name, Kind: "headset")); continue; }
            if (last.TryGetValue(key, out int kept)) { diagnostics.Add("  nothing new; keeping the last level, greyed out"); result.Add(new(statusKey, name, kept, false, false, Name, Kind: "headset")); }
            else diagnostics.Add(power.TryGetValue(key, out bool on) && !on ? "  nothing heard yet and no earlier level (the headset was last seen switched off)" : "  nothing heard yet and no earlier level");
        }
        var absent = readers.Keys.Where(p => !present.Contains(p)).ToArray(); var retired = absent.Select(k => readers[k]).ToArray(); foreach (var p in absent) readers.Remove(p);
        await Retire(retired).ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result;
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
        var before = SnapshotState(); var takes = new List<(IJblReader Reader, JblReaderTake Take)>(); bool scoped = false;
        try
        {
            lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); if (watching) { linked.Token.ThrowIfCancellationRequested(); return published.ToArray(); } scoped = true; }
            var result = await PollCore(takes, linked.Token).ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested();
            scoped = false; await CloseReaders().ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); return result;
        }
        catch { Restore(before); RestoreTakes(takes); throw; }
        finally { try { if (scoped) await CloseReaders().ConfigureAwait(false); } finally { pollGate.Release(); } }
    }
    public void RequestBackgroundRefresh()
    { lock (lifecycle) { if (disposed || !watching) return; } try { wakeSignal.Release(); } catch (SemaphoreFullException) { } }
    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish); using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        if (!await watchGate.WaitAsync(0, linked.Token).ConfigureAwait(false)) throw new InvalidOperationException("JBL already has a passive watch lease."); bool admitted = false;
        try
        {
            await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
            try { lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); watching = true; admitted = true; } } finally { pollGate.Release(); }
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested(); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
                var before = SnapshotState(); var takes = new List<(IJblReader Reader, JblReaderTake Take)>(); IReadOnlyList<DeviceStatus> oldPublished;
                lock (lifecycle) oldPublished = published;
                try
                {
                    IReadOnlyList<DeviceStatus> values;
                    try { values = await PollCore(takes, linked.Token).ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); lock (lifecycle) published = values.ToArray(); }
                    finally { pollGate.Release(); }
                    linked.Token.ThrowIfCancellationRequested(); inPublish.Value = true;
                    try { publish(new(values, values.Where(d => d.Online && d.Level is not null).Select(d => d.Key).ToHashSet(StringComparer.Ordinal))); }
                    finally { inPublish.Value = false; }
                }
                catch
                {
                    await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    try { Restore(before); RestoreTakes(takes); lock (lifecycle) published = oldPublished; } finally { pollGate.Release(); }
                    throw;
                }
                await wakeSignal.WaitAsync(watchInterval, linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                if (admitted)
                {
                    await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    try { await CloseReaders().ConfigureAwait(false); }
                    finally { lock (lifecycle) watching = false; pollGate.Release(); }
                }
            }
            finally { watchGate.Release(); }
        }
    }
    public async Task CloseAsync()
    {
        lifetime.Cancel(); if (inPublish.Value) return;
        await watchGate.WaitAsync().ConfigureAwait(false);
        try { await pollGate.WaitAsync().ConfigureAwait(false); try { await CloseReaders().ConfigureAwait(false); } finally { pollGate.Release(); } }
        finally { watchGate.Release(); }
    }
    public void Dispose() { lock (lifecycle) disposed = true; CloseAsync().GetAwaiter().GetResult(); }
    public async ValueTask DisposeAsync() { lock (lifecycle) disposed = true; await CloseAsync().ConfigureAwait(false); }
}
