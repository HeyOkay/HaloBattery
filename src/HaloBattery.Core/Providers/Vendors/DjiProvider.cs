using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/dji.py; ShadowBitBasher/DJI-Mic-Control PROTOCOL.md
// (Unlicense) and captured118/182-byte v2 frames. READ-ONLY DUML push service.
// WinUSB is used ONLY with an already present/bound interface6, never installed.
public sealed class DjiProvider : IBackgroundDeviceProvider, IDisposable, IAsyncDisposable
{
    public const ushort VendorId = 0x2ca3, ProductId = 0x4011;
    public static IReadOnlyDictionary<int, int> GaugeToPercent { get; } = new Dictionary<int, int> { [1] = 100, [2] = 90, [3] = 75, [4] = 60, [5] = 35, [6] = 15, [7] = 5 };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IDjiUsbSessionFactory sessions;
    private readonly IHidPresenceSource? presence;
    private readonly bool lazy;
    private readonly DjiReceiverCache cache;
    private readonly TimeSpan watchInterval, firstPushWait;
    private readonly SemaphoreSlim pollGate = new(1, 1), watchGate = new(1, 1), wakeSignal = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object lifecycle = new();
    private readonly AsyncLocal<bool> inPublish = new();
    private readonly List<string> diagnostics = [];
    private DjiReceiver? reader;
    private bool started, watching, disposed;
    private IReadOnlyList<DeviceStatus> published = [];
    public string Name => "dji";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    public DjiReceiverCache Receiver => cache;
    public DjiReceiverCache Cache => cache;
    public bool Started => started;
    public DjiReceiverSnapshot SnapshotState() => cache.SnapshotState();
    public DjiProvider(IHidTransport transport, IClock? clock = null, IDjiUsbSessionFactory? sessions = null, IHidPresenceSource? presence = null,
        bool start = true, DjiReceiverCache? cache = null, TimeSpan? watchInterval = null, TimeSpan? firstPushWait = null)
    {
        this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeDjiUsbSessionFactory.FromTransport(transport); lazy = start; this.cache = cache ?? new DjiReceiverCache(this.clock);
        this.presence = presence ?? transport as IHidPresenceSource ?? (NativeDjiUsbSessionFactory.CanUseNativeTransport(transport) ? new CfgMgr32HidPresenceSource() : null);
        this.watchInterval = watchInterval ?? TimeSpan.FromSeconds(60); this.firstPushWait = firstPushWait ?? TimeSpan.FromSeconds(1.5);
    }
    public bool ReceiverPresent()
    {
        try
        {
            var paths = presence?.InterfacePaths();
            if (paths is not null) return HidEnumerationCache.PathsFor(paths, VendorId).Any(p => p.Contains("pid_4011", StringComparison.OrdinalIgnoreCase));
            return transport.Enumerate(VendorId).Any(d => d.ProductId == ProductId);
        }
        catch { return false; }
    }
    private async Task StopReader()
    {
        var old = reader; reader = null; started = false; if (old is null) return;
        old.Stop(); try { await old.Completion.ConfigureAwait(false); } finally { old.Dispose(); }
    }
    private async Task<(IReadOnlyList<DeviceStatus> Values, int StatusCount)> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (!sessions.Available) { diagnostics.Clear(); diagnostics.Add("[DJI] USB bulk backend is unavailable - the microphone provider is off"); return ([], 0); }
        if (lazy && !started)
        {
            bool present = ReceiverPresent(); token.ThrowIfCancellationRequested();
            if (!present) { diagnostics.Clear(); diagnostics.Add("[DJI] receiver 2ca3:4011 not plugged in - USB reader not started"); return ([], 0); }
            reader = new(sessions, cache); reader.Start(); started = true;
            using var cancel = token.Register(reader.Stop);
            await reader.WaitSettledAsync(firstPushWait, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
        }
        var snapshot = cache.SnapshotState(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>();
        foreach (string name in new[] { "tx1", "tx2" })
        {
            if (!snapshot.State.TryGetValue(name, out var tx) || tx.Gone is double gone && gone != 0 || now - tx.Seen > DjiReceiverCache.LiveSeconds) continue;
            var meta = snapshot.Info.GetValueOrDefault(name); string serial = meta?.GetValueOrDefault("serial") ?? "", product = meta?.GetValueOrDefault("product") ?? ""; if (product.Length == 0) product = "DJI Mic";
            int? level = GaugeToPercent.TryGetValue(tx.Gauge, out int percent) ? percent : null; string approx = level is int value ? $"about {value}% (gauge {tx.Gauge} of 7)" : "";
            result.Add(new("dji:" + (serial.Length == 0 ? name : serial), product + " " + name.ToUpperInvariant(), level, tx.Charging, true, Name, approx, Kind: "microphone"));
        }
        diagnostics.Clear(); diagnostics.Add("[DJI] " + (snapshot.Opened ? "receiver open, interface 6" : snapshot.Error.Length == 0 ? "receiver not found" : snapshot.Error));
        diagnostics.Add("[DJI] USB: existing WinUSB binding, read-only interface 6"); diagnostics.Add("[DJI] frames: " + (snapshot.Counts.Count == 0 ? "none" : string.Join(", ", snapshot.Counts.OrderBy(p => p.Key, StringComparer.Ordinal).Select(p => $"{p.Key} x{p.Value}")))); diagnostics.Add($"[DJI] dialect: {snapshot.Dialect}, connected=0x{snapshot.Bitmask:x2}");
        foreach (string name in new[] { "tx1", "tx2" })
        {
            if (!snapshot.State.TryGetValue(name, out var tx)) { diagnostics.Add($"[DJI] {name}: no slot (0 missed pushes: switched off, or out of range)"); continue; }
            var meta = snapshot.Info.GetValueOrDefault(name); diagnostics.Add($"[DJI] {name}: {meta?.GetValueOrDefault("product") ?? "?"} serial={meta?.GetValueOrDefault("serial") ?? "?"} fw={meta?.GetValueOrDefault("firmware") ?? "?"} gauge={tx.Gauge} charging={tx.Charging} seen={now - tx.Seen:F1}s ago"); if (tx.Raw.Length != 0) diagnostics.Add($"[DJI] {name} raw slot: {tx.Raw}");
        }
        token.ThrowIfCancellationRequested(); return (result, snapshot.Counts.GetValueOrDefault("status"));
    }
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); var before = cache.SnapshotState(); bool scoped = false, ownsTransaction = false;
        try
        {
            lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); if (watching) { linked.Token.ThrowIfCancellationRequested(); return published.ToArray(); } scoped = ownsTransaction = true; }
            using var stopOnCancel = linked.Token.Register(() => Volatile.Read(ref reader)?.Stop());
            var (result, _) = await PollCore(linked.Token).ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); scoped = false; await StopReader().ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); return result;
        }
        catch
        {
            // Join first: an in-flight bulk read cannot mutate the restored cache.
            if (ownsTransaction) { scoped = false; await StopReader().ConfigureAwait(false); cache.RestoreState(before with { Opened = false }); }
            throw;
        }
        finally { try { if (scoped) await StopReader().ConfigureAwait(false); } finally { pollGate.Release(); } }
    }
    public void RequestBackgroundRefresh()
    { lock (lifecycle) { if (disposed || !watching) return; } try { wakeSignal.Release(); } catch (SemaphoreFullException) { } }
    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish); using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        if (!await watchGate.WaitAsync(0, linked.Token).ConfigureAwait(false)) throw new InvalidOperationException("DJI already has a stream watch lease."); bool admitted = false; long previousStatusCount = -1;
        try
        {
            await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); try { lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); watching = true; admitted = true; } } finally { pollGate.Release(); }
            cache.ChargingChanged += RequestBackgroundRefresh;
            // Cancellation stops the producer immediately, even while the watch
            // is idle between snapshots. A read completing after cancel cannot
            // absorb into the cache before asynchronous owner cleanup catches up.
            using var stopOnCancel = linked.Token.Register(() => Volatile.Read(ref reader)?.Stop());
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested(); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); var before = cache.SnapshotState(); IReadOnlyList<DeviceStatus> oldPublished; lock (lifecycle) oldPublished = published;
                try
                {
                    IReadOnlyList<DeviceStatus> values; long count;
                    try { (values, count) = await PollCore(linked.Token).ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); lock (lifecycle) published = values.ToArray(); }
                    finally { pollGate.Release(); }
                    linked.Token.ThrowIfCancellationRequested(); inPublish.Value = true;
                    try { publish(new(values, count != previousStatusCount ? values.Where(s => s.Level is not null).Select(s => s.Key).ToHashSet(StringComparer.Ordinal) : new HashSet<string>(StringComparer.Ordinal))); previousStatusCount = count; }
                    finally { inPublish.Value = false; }
                }
                catch
                {
                    await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                    try { await StopReader().ConfigureAwait(false); cache.RestoreState(before with { Opened = false }); lock (lifecycle) published = oldPublished; } finally { pollGate.Release(); }
                    throw;
                }
                await wakeSignal.WaitAsync(watchInterval, linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            try
            {
                cache.ChargingChanged -= RequestBackgroundRefresh;
                if (admitted) { await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false); try { await StopReader().ConfigureAwait(false); } finally { lock (lifecycle) watching = false; pollGate.Release(); } }
            }
            finally { watchGate.Release(); }
        }
    }
    public async Task CloseAsync()
    {
        lifetime.Cancel(); if (inPublish.Value || reader?.IsOwnerThread == true) return;
        await watchGate.WaitAsync().ConfigureAwait(false); try { await pollGate.WaitAsync().ConfigureAwait(false); try { await StopReader().ConfigureAwait(false); } finally { pollGate.Release(); } } finally { watchGate.Release(); }
    }
    public void Dispose() { lock (lifecycle) disposed = true; CloseAsync().GetAwaiter().GetResult(); }
    public async ValueTask DisposeAsync() { lock (lifecycle) disposed = true; await CloseAsync().ConfigureAwait(false); }
}
