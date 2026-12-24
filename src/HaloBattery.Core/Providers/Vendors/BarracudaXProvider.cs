using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// providers/barracuda_x.py and its named source: mehdibouchami/
// razer-barracuda-x-battery src/Protocol.cs (MIT), Macronix framing credited
// to KhromotozzDevOut/razer-barracuda-battery-tray. Only 1532:0552, never 0550;
// the YS-Tech receivers 054E / 0550 are BarracudaXYsTechProvider's (#760).
public sealed record BarracudaXCandidate(HidDeviceInfo Info, int? InputLength = null, int? OutputLength = null);

// Python's process-global rolling sequence, injectable for independent fixtures.
public sealed class BarracudaXSequence
{
    private readonly object gate = new();
    private int sequence;
    internal static readonly BarracudaXSequence Shared = new();
    public int Next() { lock (gate) { sequence = sequence % 127 + 1; return sequence; } }
}

/// <summary>Reads 1532:0552. With <paramref name="listen"/> (the registry turns it on) it also keeps a read-only handle
/// open on the same collection and takes the notifications the headset sends by itself (see
/// <see cref="BarracudaXListener"/>): their percentage and charger state win over the voltage estimate while that
/// listener keeps running.</summary>
public sealed class BarracudaXProvider(IHidTransport transport, IClock? clock = null, BarracudaXSequence? sequence = null,
    bool listen = false, Func<double>? monotonicSeconds = null) : IDeviceProvider, IChargeSignalSource
{
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly Func<double> monotonic = Shared.ProviderMonotonic.Resolve(monotonicSeconds, clock);
    private BarracudaXListener? listener;
    private double lastPoll;
    public event Action<DeviceStatus>? ChargeChanged;
    /// <summary>A listener stops by itself once no poll has come for this long (the type was turned off, or Halo
    /// stopped polling), so no handle stays open for a reader nobody asks. The next poll starts a fresh one.</summary>
    public const double ListenLeaseSeconds = 900;
    private readonly BarracudaXSequence sequence = sequence ?? BarracudaXSequence.Shared;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private (int Level, double When)? last;
    public const ushort VendorId = 0x1532, ProductId = 0x0552, VendorPage = 0xff00;
    public string Name => "barracuda_x";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    private static readonly int[] Curve = [3300, 3680, 3750, 3790, 3830, 3870, 3910, 3960, 4020, 4080, 4150];

    public static byte[] RaceRequest(byte group, byte sequence, ReadOnlySpan<byte> body) => [0x50, 0x41, group, sequence, ..body];
    public static byte[] Wrap(byte reportId, ReadOnlySpan<byte> race)
    {
        // Sourced calls are seven bytes. Refuse unrepresentable length at the
        // typed byte boundary instead of wrapping a native byte silently.
        if (race.Length > 255) throw new ArgumentOutOfRangeException(nameof(race));
        return [reportId, 0x80, (byte)race.Length, ..race];
    }
    public static byte[]? FindFrame(ReadOnlySpan<byte> report, int offset, int length, byte group, byte sequence)
    {
        if (offset < 0 || length < 0) return null;
        var end = (int)Math.Min((long)offset + length, report.Length);
        var position = offset;
        while (position <= end - 10)
        {
            if (report[position] != 0x50 || report[position + 1] != 0x49) return null;
            var payloadLength = report[position + 8] | report[position + 9] << 8;
            var frameEnd = position + 10 + payloadLength;
            if (frameEnd > end) return null;
            var payload = report.Slice(position + 10, payloadLength);
            if (payload.Length >= 2 && payload[0] == group && payload[1] == (0x80 | sequence)) return payload.ToArray();
            position = frameEnd;
        }
        return null;
    }
    public static int? BatteryMillivolts(ReadOnlySpan<byte> payload)
    {
        if (payload.Length < 5 || payload[0] != 6 || payload[2] != 0) return null;
        var mv = payload[3] | payload[4] << 8;
        return mv is >= 2500 and <= 4500 ? mv : null;
    }
    public static int ToPercent(int millivolts)
    {
        if (millivolts <= Curve[0]) return 0;
        for (var index = 1; index < Curve.Length; index++)
            if (millivolts < Curve[index]) return (index - 1) * 10 + (millivolts - Curve[index - 1]) * 10 / (Curve[index] - Curve[index - 1]);
        return 100;
    }
    public static bool IsCharging(IReadOnlyList<int> samples) => samples.Count != 0 && (samples.Max() - samples.Min() >= 12 || samples.Min() >= 4180);
    public static BarracudaXCandidate? Pick(IEnumerable<BarracudaXCandidate> infos)
    {
        var vendor = infos.Where(info => info.Info.UsagePage == VendorPage).ToArray();
        return vendor.Where(info => info.InputLength > 0 && info.OutputLength > 0)
            .OrderBy(info => info.InputLength == 64 && info.OutputLength == 64 ? 0 : 1).FirstOrDefault() ?? vendor.FirstOrDefault();
    }
    public static HidDeviceInfo? Pick(IEnumerable<HidDeviceInfo> infos) => Pick(infos.Select(info => new BarracudaXCandidate(info)))?.Info;

    public async Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default)
    {
        await pollGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            diagnostics.Clear();
            IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(VendorId); }
            catch (Exception error) when (error is not OperationCanceledException) { listener?.Heard.Disarm(); diagnostics.Add("enumerate: " + error.Message); return []; }
            var candidate = Pick(infos.Where(info => info.ProductId == ProductId));
            if (candidate is null) { StopListening(); return []; }
            if (listen) EnsureListening(candidate.Path);
            var parsed = await AskAsync(candidate, cancellationToken).ConfigureAwait(false);
            if (parsed is { } result)
            {
                var (own, charger, count) = listener is { Running: true } running && running.Path.AsSpan().SequenceEqual(candidate.Path)
                    ? running.Heard.SnapshotForPoll(result.Charging) : (null, null, 0);
                if (count != 0) diagnostics.Add($"  headset notifications heard: {count}, level {(own is int p ? p + "%" : "none yet")}, charger {(charger is bool c ? c ? "on" : "off" : "unknown")}");
                int level = own ?? result.Level; bool charging = charger ?? result.Charging;
                if (own is int heard) diagnostics.Add($"  the headset's own level {heard}% (voltage estimate {result.Level}%)");
                last = (level, clock.UnixSeconds);
                return [Status(level, charging, true)];
            }
            listener?.Heard.Disarm();
            diagnostics.Add("  no answer (headset off, out of range, or the dongle refused)");
            return [Status(last is { } cache && clock.UnixSeconds - cache.When < 300 ? cache.Level : null, false, false)];
        }
        finally { pollGate.Release(); }
    }
    private void EnsureListening(byte[] path)
    {
        Volatile.Write(ref lastPoll, monotonic());
        if (listener is { } old) foreach (var line in old.TakeNotes()) diagnostics.Add(line);
        if (listener is { Running: true } running && running.Path.AsSpan().SequenceEqual(path)) return;
        listener?.Dispose();
        bool Leased() => monotonic() - Volatile.Read(ref lastPoll) < ListenLeaseSeconds;
        var source = listener = BarracudaXListener.Start(transport, path, Leased);
        source.Heard.ChargeChanged += (percent, charging) =>
        {
            if (source.Running && Leased()) ChargeChanged?.Invoke(Status(percent, charging, true));
        };
        foreach (var line in listener.TakeNotes()) diagnostics.Add(line);
    }
    private void StopListening() { listener?.Dispose(); listener = null; }
    private DeviceStatus Status(int? level, bool charging, bool online) => new("barracuda-x:0552", "Razer Barracuda X (2022)", level, charging, online, Name, Kind: "headset");

    public async Task<(int Level, bool Charging)?> AskAsync(HidDeviceInfo info, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        IHidDevice device;
        try { device = transport.OpenPath(info.Path); }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  open: " + error.Message); return null; }
        try
        {
            if (!EnterAppMode(device, cancellationToken)) { diagnostics.Add("  app mode handshake failed"); return null; }
            var samples = new List<int>(7);
            try
            {
                // Arm before the remote command, because a lost ACK does not
                // prove that the bridge stayed local (Python restoration fix).
                var remote = Race(device, 0x0e, [2, 0xe1, 1], cancellationToken);
                if (remote is null || remote.Length < 3 || remote[2] != 0) { diagnostics.Add("  remote mode refused"); return null; }
                for (var index = 0; index < 7; index++)
                {
                    if (index != 0) await clock.DelayAsync(TimeSpan.FromSeconds(.35), cancellationToken).ConfigureAwait(false);
                    var reply = Race(device, 6, [1, 0, 0x31], cancellationToken);
                    if (BatteryMillivolts(reply ?? []) is { } millivolts) samples.Add(millivolts);
                }
            }
            finally { RestoreLocal(device); }
            if (samples.Count == 0) { diagnostics.Add("  no voltage in any sample"); return null; }
            return (ToPercent(samples.Min()), IsCharging(samples));
        }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  error: " + error.Message); return null; }
        finally { try { device.Dispose(); } catch (Exception error) { diagnostics.Add("  close: " + error.Message); } }
    }
    private void RestoreLocal(IHidDevice device)
    {
        try
        {
            var reply = Race(device, 0x0e, [2, 0xe1, 0], CancellationToken.None);
            if (reply is null || reply.Length < 3 || reply[2] != 0) diagnostics.Add("  local mode restoration unconfirmed");
        }
        catch (Exception error) { diagnostics.Add("  local mode restoration failed: " + error.Message); }
    }
    private bool EnterAppMode(IHidDevice device, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        try { var sent = device.Write([1, 0x40]); if (sent < 0) { diagnostics.Add($"  app mode write refused ({sent})"); return false; } }
        catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add("  app mode write: " + error.Message); return false; }
        var deadline = clock.UnixSeconds + .8;
        while (clock.UnixSeconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            var reply = Read(device);
            if (reply.Length >= 2 && reply[0] == 1 && reply[1] == 0x40) return reply.Length >= 4 && reply[2] == 1 && reply[3] == 1;
            if (reply.Length == 1 && reply[0] == 1) return false;
        }
        return false;
    }
    private byte[]? Race(IHidDevice device, byte group, byte[] body, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var seq = (byte)sequence.Next();
        var sent = device.Write(Wrap(1, RaceRequest(group, seq, body)));
        if (sent < 0) { diagnostics.Add($"  write refused ({sent})"); return null; }
        var deadline = clock.UnixSeconds + .8;
        while (clock.UnixSeconds < deadline)
        {
            token.ThrowIfCancellationRequested();
            var reply = Read(device);
            if (reply.Length == 0) continue;
            byte[]? payload;
            if (reply[0] == 1)
            {
                if (reply.Length < 3 || reply[1] != 0x80) continue;
                payload = FindFrame(reply, 3, reply[2], group, seq);
            }
            else payload = FindFrame(reply, 0, reply.Length, group, seq);
            if (payload is not null) return payload;
        }
        return null;
    }
    private static byte[] Read(IHidDevice device)
    {
        var reply = device.Read(64, 200);
        if (reply.Length > 64) throw new IOException("HID reply exceeds requested 64-byte buffer");
        return reply;
    }
}

/// <summary>What the Barracuda X headset reported by itself through the 0552 dongle. Facts from qu1ncky/BatteryTray
/// src/providers/barracuda.rs @0d0cb99 (MIT; Snapshot / HeadsetEvents, found there by listening while plugging the cable
/// in and out and switching the headset off and on): RACE frames of type 08 in the dongle's input reports carry the
/// payload <c>id 02 01 value</c>. Id 20 is the link (01 connected, 00 lost), 21 the headset's own battery percentage,
/// 2A right after it the charger (01 charging, 00 not: unplugged, or stopped at full). The headset sends 21 / 2A only
/// when its level changes (it checks about every 20 s), so a level heard stays right while the listener keeps running
/// and the headset stays linked. A link event (lost or back) forgets both the level and the charger state: away from
/// the dongle the headset may have charged or drained, and once back it stays quiet until its level next changes, so
/// the poll's voltage estimate shows until the first new 21. The provider's greyed row for a failed poll keeps the
/// last level it showed.</summary>
public sealed class BarracudaXHeard
{
    private readonly object gate = new();
    private int? percent;
    private bool? charger;
    private bool? lastReported;
    internal event Action<int?, bool>? ChargeChanged;
    private int count;
    /// <summary>The notifications (id, value) in one Macronix input report <c>01 80 &lt;length&gt; frames..</c>.</summary>
    public static IReadOnlyList<(byte Id, byte Value)> Notifications(ReadOnlySpan<byte> report)
    {
        if (report.Length < 3 || report[0] != 1 || report[1] != 0x80 || report[2] > report.Length - 3) return [];
        var found = new List<(byte, byte)>(); int end = 3 + report[2], position = 3;
        while (position + 10 <= end && report[position] == 0x50 && report[position + 1] == 0x49)
        {
            int length = report[position + 8] | report[position + 9] << 8, frameEnd = position + 10 + length;
            if (frameEnd > end) break;
            if (report[position + 2] == 8 && length >= 4 && report[position + 11] == 2 && report[position + 12] == 1)
                found.Add((report[position + 10], report[position + 13]));
            position = frameEnd;
        }
        return found;
    }
    /// <summary>Takes the notifications out of one report; true when any of them was one of the three known ids.</summary>
    public bool Process(ReadOnlySpan<byte> report)
    {
        bool taken = false;
        int? level;
        bool? transition = null;
        var notifications = Notifications(report);
        lock (gate)
        {
            foreach (var (id, value) in notifications)
            {
                if (id == 0x20 && value <= 1) { percent = null; charger = null; lastReported = null; }
                else if (id == 0x21 && value <= 100) percent = value;
                else if (id == 0x2a && value <= 1) charger = value == 1;
                else continue;
                count++; taken = true;
            }
            // Use the final state of the complete report. A link reset invalidates
            // the baseline until a successful poll confirms this headset is online.
            if (lastReported is bool previous && charger is bool current && current != previous)
                transition = lastReported = current;
            level = percent;
        }
        if (transition is bool charging)
            try { ChargeChanged?.Invoke(level, charging); }
            catch (Exception) { /* A subscriber must not stop the passive reader. */ }
        return taken;
    }
    internal (int? Percent, bool? Charger, int Count) SnapshotForPoll(bool estimate)
    {
        lock (gate)
        {
            lastReported = charger ?? estimate;
            return (percent, charger, count);
        }
    }
    internal void Disarm() { lock (gate) lastReported = null; }
    public (int? Percent, bool? Charger, int Count) Snapshot() { lock (gate) return (percent, charger, count); }
}

/// <summary>A background reader on its own read-only handle to the dongle's vendor collection (Windows hands every
/// open handle its own copy of each input report, so Halo's own exchange on another handle is not disturbed). It never
/// writes. It stops on a read error, when disposed (dongle gone or moved), or once <c>keepGoing</c> says no poll came
/// for the lease time; a stopped listener's state is dropped with it.</summary>
public sealed class BarracudaXListener : IDisposable
{
    private readonly List<string> notes = [];
    private volatile bool stopped, running = true;
    public byte[] Path { get; }
    public BarracudaXHeard Heard { get; } = new();
    public bool Running => running && !stopped;
    private BarracudaXListener(byte[] path) => Path = path.ToArray();
    /// <summary>Opens the handle on the calling thread (so a failure is known at once), then reads on a background
    /// thread.</summary>
    public static BarracudaXListener Start(IHidTransport transport, byte[] path, Func<bool> keepGoing)
    {
        var listener = new BarracudaXListener(path); IHidDevice device;
        try { device = transport.OpenPath(path); }
        catch (Exception error) when (error is not OperationCanceledException) { listener.Note("  listener open: " + error.Message); listener.running = false; return listener; }
        listener.Note("  listening for the headset's own notifications");
        var thread = new Thread(() => listener.Run(device, keepGoing)) { IsBackground = true, Name = "Barracuda X notifications" };
        try { thread.Start(); }
        catch (Exception error) when (error is OutOfMemoryException or ThreadStateException) { listener.running = false; Close(device); }
        return listener;
    }
    private void Run(IHidDevice device, Func<bool> keepGoing)
    {
        try
        {
            while (!stopped && keepGoing())
            {
                var report = device.Read(64, 500);
                if (report.Length != 0) Heard.Process(report);
            }
        }
        catch (Exception error) { if (!stopped) Note("  listener stopped: " + error.Message); }
        finally { running = false; Close(device); }
    }
    private static void Close(IHidDevice device) { try { device.Dispose(); } catch (Exception) { } }
    private void Note(string line) { lock (notes) notes.Add(line); }
    public IReadOnlyList<string> TakeNotes() { lock (notes) { var copy = notes.ToArray(); notes.Clear(); return copy; } }
    public void Dispose() => stopped = true;
}
