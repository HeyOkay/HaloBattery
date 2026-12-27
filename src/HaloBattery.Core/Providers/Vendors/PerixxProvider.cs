using System.Buffers;
using System.Globalization;
using System.Text.Json;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Perixx PERIBOARD-835 II on its 2.4 GHz receiver 04F2:2219 (product string "Perixx PB-735"; Perixx
/// uses the same receiver for the PERIBOARD-735). The reporter's USB capture on #866
/// (https://github.com/HeyOkay/HaloBattery/issues/866#issuecomment-8095078927) shows that the keyboard sends its
/// level by itself: input report 07 with one data byte, the percentage, on interface 1's vendor collection
/// FF01:0001. It comes when the keyboard is switched on (four times within about 20 ms) and when the level
/// changes; there is no regular interval. Perixx Console's battery request (0A 89 93 on FF05:0001) is never
/// answered through this receiver, so this reader sends nothing at all.
/// <para>It follows the JblProvider / JblReader pattern: one read-only handle per receiver, read continuously on
/// a background thread (<see cref="PerixxListener"/>), owned by the coordinator's background lease. The watch
/// re-enumerates on a timer, on hotplug and right after each report, and publishes at once. The handle is closed
/// when the receiver goes, when the reader is turned off (the lease ends and <see cref="ForgetReadings"/>), and on
/// dispose; a read or open error closes it and it is reopened after a growing pause (5 s up to 60 s).</para>
/// <para>The last report is the current level for as long as the receiver stays plugged in (the keyboard only
/// reports changes). The last level is also kept in <see cref="SavedFileName"/> in Halo's data folder (level and
/// UTC time only), written when it changes and read once per start, so a restart shows it greyed until the
/// keyboard reports again. Unverified on hardware in Halo.</para></summary>
public sealed class PerixxProvider : IBackgroundDeviceProvider, IDisposable
{
    public const ushort VendorId = 0x04f2, ReceiverId = 0x2219, PushPage = 0xff01, PushUsage = 0x0001;
    public const int PushInterface = 1;
    public const byte LevelReport = 0x07;
    public const string Key = "perixx:2219", DeviceName = "Perixx PERIBOARD keyboard", ReceiverVia = "2.4 GHz receiver";
    public const string SavedFileName = "perixx-last-level.json";
    /// <summary>How many distinct ignored frames (first 8 bytes) go to Diagnostics per run.</summary>
    public const int IgnoredFrameNotes = 4;
    private const int EventLines = 40;

    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly Func<double> monotonic;
    private readonly PerixxLevelFile? file;
    private readonly TimeSpan watchInterval;
    private readonly object sync = new(), notesGate = new();
    private readonly SemaphoreSlim watchGate = new(1, 1), wake = new(0, 1);
    private readonly CancellationTokenSource lifetime = new();
    private readonly List<string> events = [], state = [];
    private readonly HashSet<string> ignoredSeen = new(StringComparer.Ordinal);
    // Guarded by sync.
    private PerixxListener? listener;
    private long generation;
    private bool everOpened, present, loaded, disposed;
    private int? live;
    private (int Level, DateTimeOffset Utc)? saved;
    private int failures;
    private double retryAt;
    private long takenReports;
    // Guarded by notesGate: written by the listener thread.
    private int? heardLevel;
    private long heardReports;

    public string Name => "perixx";
    public IReadOnlyList<string> Diagnostics { get { lock (notesGate) return [.. events, .. state]; } }
    public TimeSpan BackgroundStallTimeout => TimeSpan.FromMinutes(3);
    public bool ForgetsReadings => true;
    /// <summary>Where the last level is kept; null when it is kept in memory only.</summary>
    public string? SavedPath => file?.Path;

    /// <param name="dataDirectory">Halo's data folder (portable or profile aware, from ProfileResolver); null keeps
    /// the last level in memory only.</param>
    public PerixxProvider(IHidTransport transport, IClock? clock = null, string? dataDirectory = null,
        Func<double>? monotonicSeconds = null, TimeSpan? watchInterval = null)
    {
        ArgumentNullException.ThrowIfNull(transport);
        this.transport = transport; this.clock = clock ?? new SystemClock();
        monotonic = ProviderMonotonic.Resolve(monotonicSeconds, clock);
        file = string.IsNullOrEmpty(dataDirectory) ? null : new PerixxLevelFile(Path.Combine(dataDirectory, SavedFileName));
        this.watchInterval = watchInterval ?? TimeSpan.FromSeconds(30);
        if (this.watchInterval <= TimeSpan.Zero || this.watchInterval > TimeSpan.FromMinutes(1)) throw new ArgumentOutOfRangeException(nameof(watchInterval));
    }

    /// <summary>The receiver's interface 1 vendor collection FF01:0001 that carries the keyboard's reports, only on a
    /// receiver whose product string names Perixx (the same receiver id may be sold under another name).</summary>
    public static bool IsPushCollection(HidDeviceInfo d) =>
        d.VendorId == VendorId && d.ProductId == ReceiverId && d.InterfaceNumber == PushInterface
        && d.UsagePage == PushPage && d.Usage == PushUsage
        && (d.Product ?? "").Contains("Perixx", StringComparison.OrdinalIgnoreCase);

    /// <summary>Report 07 with at least one data byte: the level, 0-100. Anything else is not a reading.</summary>
    public static int? ParseLevel(ReadOnlySpan<byte> report)
    {
        if (report.Length < 2 || report[0] != LevelReport) return null;
        int level = report[1];
        return level <= 100 ? level : null;
    }

    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        return Task.FromResult(Refresh());
    }

    public async Task WatchAsync(Action<BackgroundDeviceUpdate> publish, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(publish);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, lifetime.Token);
        if (!await watchGate.WaitAsync(0, linked.Token).ConfigureAwait(false)) throw new InvalidOperationException("Perixx already has a watch lease.");
        try
        {
            while (true)
            {
                linked.Token.ThrowIfCancellationRequested();
                var values = Refresh();
                linked.Token.ThrowIfCancellationRequested();
                publish(new(values, values.Where(d => d.Online && d.Level is not null).Select(d => d.Key).ToHashSet(StringComparer.Ordinal)));
                await wake.WaitAsync(NextWait(), linked.Token).ConfigureAwait(false);
            }
        }
        finally
        {
            PerixxListener? closing;
            lock (sync) closing = Detach("the reader stopped listening");
            closing?.Dispose();
            watchGate.Release();
        }
    }

    public void RequestBackgroundRefresh() => Wake();

    /// <summary>Turned off or going to sleep: closes the handle (its thread does the closing, so no I/O here) and
    /// forgets the level heard in this session. The saved level stays, on disk and for the next greyed row.</summary>
    public void ForgetReadings()
    {
        lock (sync) { Detach("the reader was turned off or the PC is going to sleep"); live = null; failures = 0; retryAt = 0; }
    }

    public void Dispose()
    {
        lifetime.Cancel();
        PerixxListener? closing;
        lock (sync) { disposed = true; closing = Detach("Halo is closing"); }
        closing?.Dispose();
    }

    private TimeSpan NextWait()
    {
        lock (sync)
        {
            if (!present || listener is not null || retryAt <= 0) return watchInterval;
            double seconds = Math.Max(.25, retryAt - monotonic());
            return seconds < watchInterval.TotalSeconds ? TimeSpan.FromSeconds(seconds) : watchInterval;
        }
    }

    private void Wake() { try { wake.Release(); } catch (SemaphoreFullException) { } }

    private IReadOnlyList<DeviceStatus> Refresh()
    {
        lock (sync)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            lock (notesGate) state.Clear();
            LoadOnce();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                State("enumerate: " + error.Message);
                return present ? Rows() : [];
            }
            var candidate = infos.FirstOrDefault(IsPushCollection);
            if (candidate is null)
            {
                if (infos.Any(d => d.ProductId == ReceiverId))
                    State("receiver 04F2:2219 found, but no Perixx interface 1 FF01:0001 collection; nothing opened");
                Detach("receiver unplugged");
                present = false; live = null; failures = 0; retryAt = 0;
                return [];
            }
            present = true;
            if (listener is { } current && !current.Path.AsSpan().SequenceEqual(candidate.Path))
            {
                Detach("the receiver moved to another port"); live = null;
            }
            TakeHeard();
            if (listener is { Running: false })
            {
                listener = null; failures++; retryAt = monotonic() + Backoff(failures);
                Event($"listener stopped; reopening in {Backoff(failures):0} s");
            }
            else if (listener is not null) failures = 0;
            if (listener is null && monotonic() >= retryAt) Open(candidate);
            return Rows();
        }
    }

    private static double Backoff(int count) => Math.Min(60, 5 * Math.Pow(2, Math.Max(0, count - 1)));

    private void Open(HidDeviceInfo info)
    {
        long mine = Interlocked.Increment(ref generation);
        var started = PerixxListener.Start(transport, info.Path, report => Heard(mine, report), error => Stopped(mine, error), out string? failure);
        if (started is null)
        {
            failures++; retryAt = monotonic() + Backoff(failures);
            Event($"open interface {info.InterfaceNumber} {info.UsagePage:X4}:{info.Usage:X4}: {failure}; retrying in {Backoff(failures):0} s");
            return;
        }
        listener = started; retryAt = 0;
        Event($"{(everOpened ? "listening again" : "listening")} on interface {info.InterfaceNumber} {info.UsagePage:X4}:{info.Usage:X4} (read only, nothing is sent)");
        everOpened = true;
    }

    /// <summary>Stops the current listener (its thread closes the handle); the caller holds sync.</summary>
    private PerixxListener? Detach(string reason)
    {
        if (listener is not { } old) return null;
        listener = null; Interlocked.Increment(ref generation); old.Stop();
        Event($"listener closed ({reason})");
        return old;
    }

    // Listener thread.
    private void Heard(long from, byte[] report)
    {
        if (Volatile.Read(ref generation) != from) return;
        string hex = Hex(report, 8);
        if (ParseLevel(report) is int level)
        {
            lock (notesGate) { heardLevel = level; heardReports++; }
            Event($"push {hex} -> {level}%");
            Wake();
            return;
        }
        bool note;
        lock (notesGate) note = ignoredSeen.Count < IgnoredFrameNotes && ignoredSeen.Add(hex);
        if (note) Event($"ignored report {hex} ({report.Length} byte{(report.Length == 1 ? "" : "s")})");
    }

    // Listener thread, once, when it ends on its own (a read error).
    private void Stopped(long from, string error)
    {
        if (Volatile.Read(ref generation) != from) return;
        Event("read error: " + error + "; listener closed");
        Wake();
    }

    private void TakeHeard()
    {
        int? level; long count;
        lock (notesGate) { level = heardLevel; count = heardReports; }
        if (count == takenReports || level is not int value) return;
        takenReports = count; live = value;
        SaveIfChanged(value);
    }

    private void LoadOnce()
    {
        if (loaded) return;
        loaded = true;
        if (file is null) { Event("saved level: not kept (no data folder)"); return; }
        var (value, note) = file.Load();
        saved = value;
        Event(value is { } v ? $"saved level {v.Level}% from {PerixxLevelFile.Iso(v.Utc)}" : "saved level: " + note);
    }

    private void SaveIfChanged(int level)
    {
        if (saved is { } kept && kept.Level == level) return;
        var at = DateTimeOffset.FromUnixTimeMilliseconds((long)Math.Round(clock.UnixSeconds * 1000));
        saved = (level, at);
        if (file is null) return;
        string? error = file.Save(level, at);
        Event(error is null ? $"saved level {level}% at {PerixxLevelFile.Iso(at)}" : "saving the level failed: " + error);
    }

    private IReadOnlyList<DeviceStatus> Rows()
    {
        if (live is int level)
        {
            State($"showing {level}% (reported by the keyboard since Halo started)");
            return [Status(level, true)];
        }
        if (saved is { } kept)
        {
            State($"no report yet; showing the saved {kept.Level}% greyed until the keyboard reports (switch it off and on)");
            return [Status(kept.Level, false)];
        }
        State("no report yet and no saved level: no icon until the keyboard reports (switch it off and on)");
        return [];
    }

    private DeviceStatus Status(int level, bool online) =>
        new(Key, DeviceName, level, false, online, Name, Kind: "keyboard", Via: ReceiverVia, ChargingKnown: false);

    private void Event(string line)
    {
        lock (notesGate)
        {
            events.Add("[perixx] " + line);
            if (events.Count > EventLines) events.RemoveAt(0);
        }
    }

    private void State(string line) { lock (notesGate) state.Add("[perixx] " + line); }

    private static string Hex(byte[] report, int count) =>
        string.Join(" ", report.Take(count).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
}

/// <summary>A read-only handle on one collection, read on its own background thread until stopped or a read
/// fails. It never writes, sends or asks for a feature report. The handle is opened on the calling thread (so a
/// failure is known at once) and closed by the reading thread when it ends.</summary>
public sealed class PerixxListener : IDisposable
{
    public const int ReadTimeoutMilliseconds = 250;
    private readonly Thread thread;
    private readonly Action<byte[]> report;
    private readonly Action<string> stopped;
    private volatile bool stop, running = true;
    public byte[] Path { get; }
    public bool Running => running && !stop;

    private PerixxListener(byte[] path, IHidDevice device, Action<byte[]> report, Action<string> stopped)
    {
        Path = path.ToArray(); this.report = report; this.stopped = stopped;
        thread = new Thread(() => Run(device)) { IsBackground = true, Name = "Perixx keyboard reports" };
    }

    public static PerixxListener? Start(IHidTransport transport, byte[] path, Action<byte[]> report, Action<string> stopped, out string? error)
    {
        IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception failure) when (failure is not OperationCanceledException) { error = failure.Message; return null; }
        var listener = new PerixxListener(path, device, report, stopped);
        try { listener.thread.Start(); }
        catch (Exception failure) when (failure is OutOfMemoryException or ThreadStateException)
        {
            Close(device); error = failure.Message; return null;
        }
        error = null; return listener;
    }

    private void Run(IHidDevice device)
    {
        string? error = null;
        try
        {
            while (!stop)
            {
                var data = device.Read(64, ReadTimeoutMilliseconds);
                if (stop) break;
                if (data.Length != 0)
                    try { report(data); } catch (Exception) { /* a handler must not stop the listener */ }
            }
        }
        catch (Exception failure) { error = failure.Message; }
        finally
        {
            running = false; Close(device);
            if (error is not null && !stop) try { stopped(error); } catch (Exception) { }
        }
    }

    private static void Close(IHidDevice device) { try { device.Dispose(); } catch (Exception) { } }

    /// <summary>Asks the thread to end; it closes the handle within one read timeout. No I/O on the caller.</summary>
    public void Stop() => stop = true;

    /// <summary>Stops and waits (bounded) for the handle to be closed.</summary>
    public void Dispose()
    {
        Stop();
        if (Thread.CurrentThread != thread && thread.IsAlive) thread.Join(TimeSpan.FromSeconds(2));
    }
}

/// <summary>The PERIBOARD's last reported level and when it was heard, as <c>{"level":55,"utc":"..."}</c> (nothing
/// else: no device path or serial). Written to a temporary file next to it and moved over it, so a crash leaves
/// either the old or the new file, never half of one.</summary>
public sealed class PerixxLevelFile(string path)
{
    public const int MaxBytes = 4096;
    public string Path { get; } = path;

    public static string Iso(DateTimeOffset utc) => utc.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    public ((int Level, DateTimeOffset Utc)? Value, string Note) Load()
    {
        try
        {
            var info = new FileInfo(Path);
            if (!info.Exists) return (null, "none");
            if (info.Length > MaxBytes) return (null, "unreadable (too large)");
            using var document = JsonDocument.Parse(File.ReadAllBytes(Path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("level", out var levelValue) || levelValue.ValueKind != JsonValueKind.Number
                || !levelValue.TryGetInt32(out int level) || level is < 0 or > 100
                || !root.TryGetProperty("utc", out var utcValue) || utcValue.ValueKind != JsonValueKind.String
                || !DateTimeOffset.TryParseExact(utcValue.GetString(), "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                    DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var utc))
                return (null, "unreadable (not a saved level)");
            return ((level, utc), "");
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return (null, "unreadable (" + error.Message + ")");
        }
    }

    /// <summary>Null when written, else why not.</summary>
    public string? Save(int level, DateTimeOffset utc)
    {
        string temporary = Path + ".tmp";
        try
        {
            var buffer = new ArrayBufferWriter<byte>();
            using (var writer = new Utf8JsonWriter(buffer))
            {
                writer.WriteStartObject();
                writer.WriteNumber("level", level);
                writer.WriteString("utc", Iso(utc));
                writer.WriteEndObject();
            }
            using (var stream = new FileStream(temporary, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(buffer.WrittenSpan);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, Path, overwrite: true);
            return null;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            try { if (File.Exists(temporary)) File.Delete(temporary); }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException) { }
            return error.Message;
        }
    }
}
