using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>GLW read-only func-config protocol from providers/mchose_k99.py,
/// M HUB/Wireless-Device-Battery-Monitor PR #1957 and tests/test_device_458_mchose_k99.py.
/// Battery requests can wake this keyboard: only its real Raw Input activity permits them.
/// The frozen coordinator's existing background contract owns the native listener lease;
/// ordinary one-shot/headless polls close their listener before returning.</summary>
public sealed class MchoseK99Provider : IBackgroundDeviceProvider, IDisposable
{
    private const string Key = "mchose_k99:3033";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonicSeconds;
    private readonly IKeyboardActivityGate activity;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly TimeSpan watchInterval;
    private readonly SemaphoreSlim pollGate = new(1, 1), watchGate = new(1, 1), wakeSignal = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly object lifecycle = new();
    private readonly List<string> diagnostics = [];
    private (int Level, bool Charging, double When)? last;
    private double? fresh, tried;
    private bool? paused;
    private long revision;
    private bool watching, disposed;
    private IReadOnlyList<DeviceStatus> published = [];
    public string Name => "mchose_k99";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    public IKeyboardActivityGate Activity => activity;
    public MchoseK99Provider(IHidTransport transport, IClock? clock = null, IKeyboardActivityGate? activity = null,
        Func<double>? monotonicSeconds = null, TimeSpan? watchInterval = null, bool? nativeWriteErrorsAsNegative = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.monotonicSeconds = monotonicSeconds ?? (clock is null or SystemClock
            ? () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency : () => this.clock.UnixSeconds);
        this.activity = activity ?? new KeyboardActivityGate(this.monotonicSeconds);
        this.watchInterval = watchInterval ?? TimeSpan.FromSeconds(60);
        if (this.watchInterval <= TimeSpan.Zero || this.watchInterval > TimeSpan.FromMinutes(1)) throw new ArgumentOutOfRangeException(nameof(watchInterval));
        // Python's native wrapper maps write OSError to -1; this source ignores that
        // return value. Preserve raw injected exceptions, and normalize only proven
        // native backends (or the registry's explicit capability for its native cache).
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
    }
    public static byte[] Body() => MakeRequest();
    public static byte[] MakeRequest() { var result = new byte[64]; new byte[] { 0x55, 5, 0, 56, 56, 0, 0, 0 }.CopyTo(result, 0); return result; }
    public static byte[] WireRequest() => [0, .. MakeRequest()];
    public static (int Level, bool Charging, int Raw)? ParseReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length >= 65 && reply[0] == 0 && reply[1] == 0xaa) reply = reply[1..];
        if (reply.Length < 64 || reply[0] != 0xaa || reply[1] != 5) return null;
        int size = reply[4], offset = reply[5] | reply[6] << 8;
        if (size < 33 || offset != 0 || 8 + size > reply.Length) return null;
        int checksum = reply[4] + reply[5] + reply[6] + reply[7]; foreach (byte value in reply.Slice(8, size)) checksum += value;
        if ((checksum & 255) != reply[3]) return null;
        int raw = reply[40], level = raw & 127; return level <= 100 ? (level, (raw & 128) != 0, raw) : null;
    }
    public static HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos)
    {
        foreach (var pair in new[] { (Page: 1, Usage: 0), (Page: 0xff31, Usage: 0x74) })
        foreach (var info in infos) if (info.ProductId == 0x3033 && info.UsagePage == pair.Page && info.Usage == pair.Usage) return info;
        return null;
    }
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        await pollGate.WaitAsync(linked.Token).ConfigureAwait(false); bool scoped = false;
        try
        {
            lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); if (watching) return published.ToArray(); scoped = true; }
            return await PollCore(linked.Token).ConfigureAwait(false);
        }
        finally { if (scoped) activity.Close(); pollGate.Release(); }
    }
    public async Task<(int Level, bool Charging, int Raw)?> ReadAsync(byte[] path, CancellationToken token = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
        await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
        try { var result = await ReadCore(path, linked.Token).ConfigureAwait(false); linked.Token.ThrowIfCancellationRequested(); return result; }
        finally { pollGate.Release(); }
    }
    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        var savedLast = last; double? savedFresh = fresh, savedTried = tried; bool? savedPaused = paused; long savedRevision = revision; bool held = false;
        try
        {
            diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(0x3837); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("enumerate: " + error.Message); return []; }
            token.ThrowIfCancellationRequested(); var info = Pick(infos);
            // #952 review (same gap as the Lofree Hyzen): Close alone keeps the paths, the last activity and the
            // next-wake floor, so a receiver plugged back in on the same path reused typing from before the unplug.
            if (info is null) { activity.Configure([]); activity.Close(); return []; }
            activity.Configure(infos.Where(candidate => candidate.ProductId == 0x3033).Select(candidate => candidate.Path)); token.ThrowIfCancellationRequested();
            if (!activity.Start(token) || !activity.Active())
            {
                paused = true; diagnostics.Add("  queries paused: waiting for keyboard activity"); return [IdleStatus(true)];
            }
            paused = false; double now = monotonicSeconds();
            if (fresh is double at && now - at is >= 0 and < 300) { diagnostics.Add("  cached: next query after fresh interval"); return [Status()]; }
            if (tried is double attempt && now - attempt is >= 0 and < 30) { diagnostics.Add("  last query failed; retrying later"); return [IdleStatus(false)]; }
            tried = now; var got = await ReadCore(info.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (got is null) { diagnostics.Add("  no answer (keyboard asleep or off)"); return [IdleStatus(false)]; }
            diagnostics.Add($"  -> {got.Value.Level}% charging={got.Value.Charging} raw={got.Value.Raw:x2}");
            last = (got.Value.Level, got.Value.Charging, clock.UnixSeconds); fresh = monotonicSeconds(); revision++;
            activity.Hold(300); held = true; token.ThrowIfCancellationRequested(); return [Status()];
        }
        catch (OperationCanceledException)
        {
            last = savedLast; fresh = savedFresh; tried = savedTried; paused = savedPaused; revision = savedRevision;
            if (held) activity.Hold(0); throw;
        }
    }
    private DeviceStatus Status()
    {
        var value = last ?? throw new InvalidOperationException("No K99 reading is cached.");
        return new(Key, "MCHOSE K99 V3", value.Level, value.Charging, true, Name, Kind: "keyboard", WakeOnInput: true);
    }
    private DeviceStatus IdleStatus(bool isPaused) => new(Key, "MCHOSE K99 V3", last?.Level, false, false, Name,
        Kind: "keyboard", WakeOnInput: true, ChargingKnown: false, PollingPaused: isPaused);
    private async Task<(int Level, bool Charging, int Raw)?> ReadCore(byte[] path, CancellationToken token)
    {
        IHidDevice? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            try { device.SetNonBlocking(true); } catch (Exception error) when (error is not OperationCanceledException) { }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    try { _ = device.Write(WireRequest()); }
                    catch (IOException) when (nativeWriteErrorsAsNegative) { /* source ignores the native negative result */ }
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("  write (65B): " + error.Message); continue; }
                double deadline = clock.UnixSeconds + .15;
                while (clock.UnixSeconds < deadline)
                {
                    token.ThrowIfCancellationRequested(); var reply = device.Read(65, 250); token.ThrowIfCancellationRequested();
                    if (reply.Length == 0) continue; var parsed = ParseReply(reply); if (parsed is not null) return parsed;
                }
                await clock.DelayAsync(TimeSpan.FromMilliseconds(30), token).ConfigureAwait(false);
            }
            return null;
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("  open/read: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    }
    public void RequestBackgroundRefresh()
    {
        lock (lifecycle) { if (disposed || !watching) return; }
        try { wakeSignal.Release(); } catch (SemaphoreFullException) { }
    }
    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        if (!await watchGate.WaitAsync(0, linked.Token).ConfigureAwait(false)) throw new InvalidOperationException("K99 already has an activity watch lease.");
        bool admitted = false;
        try
        {
            await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
            try { lock (lifecycle) { ObjectDisposedException.ThrowIf(disposed, this); watching = true; admitted = true; } }
            finally { pollGate.Release(); }
            activity.Wake += RequestBackgroundRefresh;
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested(); await pollGate.WaitAsync(linked.Token).ConfigureAwait(false);
                IReadOnlyList<DeviceStatus> values; bool measured;
                try
                {
                    long before = revision; values = await PollCore(linked.Token).ConfigureAwait(false); measured = revision != before;
                    lock (lifecycle) published = values.ToArray();
                }
                finally { pollGate.Release(); }
                linked.Token.ThrowIfCancellationRequested();
                publish(new(values, measured ? new HashSet<string>(StringComparer.Ordinal) { Key } : new HashSet<string>(StringComparer.Ordinal)));
                // The coordinator owns this long-lived lease; it does not schedule
                // another PollAsync while it is active. A 60 s topology/paused-status
                // heartbeat preserves the source default interval and stall health.
                // Activity/explicit refresh can wake it sooner; no UI timer is used.
                await wakeSignal.WaitAsync(watchInterval, linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            activity.Wake -= RequestBackgroundRefresh;
            if (admitted)
            {
                await pollGate.WaitAsync(CancellationToken.None).ConfigureAwait(false);
                try { activity.Close(); lock (lifecycle) watching = false; }
                finally { pollGate.Release(); }
            }
            watchGate.Release();
        }
    }
    public void Close() => activity.Close();
    public void Dispose()
    {
        lock (lifecycle) { if (disposed) return; disposed = true; }
        lifetime.Cancel(); activity.Dispose();
    }
}

