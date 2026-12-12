using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/audeze.py; Sapd/HeadsetControl lib/devices/audeze_maxwell.hpp
// UNIQUE_REQUESTS / audeze_maxwell2.hpp. Exact table, 62-byte output06/control-input07.
// This includes the sourced seventh 00 packet. Only KNOWN FF13:0001 is written.
// Reuse the accepted SAME-HANDLE control-input adapter, without shared/native edits.
public sealed record AudezeSnapshot(IReadOnlySet<string> DownLogged,
    IReadOnlyDictionary<(ushort Pid, string Serial), bool> ShortUseless,
    IReadOnlyDictionary<(ushort Pid, string Serial), int> EchoPolls,
    IReadOnlyDictionary<string, double> UpSince, bool LastEchoOnly, bool Pending);
public sealed class AudezeProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3329;
    public const int MessageSize = 62;
    public const string HeadsetName = "Audeze Maxwell";
    public const string StuckText = "no answer from the headset - unplug the dongle and plug it back in";
    public const string WakingText = "connected, battery level not reported yet";
    public static IReadOnlyDictionary<ushort, string> Known { get; } = new Dictionary<ushort, string>
    { [0x4b19] = "Audeze Maxwell", [0x4b18] = "Audeze Maxwell (Xbox)", [0x4b1a] = "Audeze Maxwell (USB cable)", [0x4b29] = "Audeze Maxwell 2", [0x4b28] = "Audeze Maxwell 2 (Xbox)" };
    public static IReadOnlySet<ushort> CablePids { get; } = new HashSet<ushort> { 0x4b1a };
    private static readonly byte[][] init =
    [
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x20],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x25],
        [0x06, 0x07, 0x80, 0x05, 0x5a, 0x03, 0x00, 0x07, 0x1c],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x28],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x83, 0x2c, 0x01],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x83, 0x2c, 0x07],
        [0x06, 0x07, 0x00, 0x05, 0x5a, 0x03, 0x00, 0x07, 0x1c],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x2d],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x2c],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x83, 0x2c, 0x0b],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x24],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x2f],
        [0x06, 0x07, 0x80, 0x05, 0x5a, 0x03, 0x00, 0xd6, 0x0c],
    ];
    private static readonly byte[][] status =
    [
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x22],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x83, 0x2c, 0x0b],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x24],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x01, 0x09, 0x2c],
        [0x06, 0x08, 0x80, 0x05, 0x5a, 0x04, 0x00, 0x83, 0x2c, 0x07],
    ];
    public static IReadOnlyList<byte[]> Init => init.Select(p => p.ToArray()).ToArray();
    public static IReadOnlyList<byte[]> Status => status.Select(p => p.ToArray()).ToArray();
    public static IReadOnlyList<byte[]> Requests => init.Concat(status).Select(p => p.ToArray()).ToArray();
    public static byte[] BatteryQuery => init[13].ToArray();
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly ITurtleBeachSessionFactory sessions;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly HashSet<string> downLogged = new(StringComparer.Ordinal);
    private readonly Dictionary<(ushort Pid, string Serial), bool> shortUseless = [];
    private readonly Dictionary<(ushort Pid, string Serial), int> echoPolls = [];
    private readonly Dictionary<string, double> upSince = new(StringComparer.Ordinal);
    private bool lastEchoOnly;
    public string Name => "audeze";
    public bool Pending { get; private set; }
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AudezeProvider(IHidTransport transport, IClock? clock = null, ITurtleBeachSessionFactory? sessions = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeTurtleBeachSessionFactory.FromTransport(transport); }
    public AudezeSnapshot SnapshotState() => new(new HashSet<string>(downLogged, StringComparer.Ordinal), new Dictionary<(ushort, string), bool>(shortUseless), new Dictionary<(ushort, string), int>(echoPolls), new Dictionary<string, double>(upSince, StringComparer.Ordinal), lastEchoOnly, Pending);
    private void Restore(AudezeSnapshot state)
    {
        downLogged.Clear(); downLogged.UnionWith(state.DownLogged); shortUseless.Clear(); foreach (var p in state.ShortUseless) shortUseless.Add(p.Key, p.Value);
        echoPolls.Clear(); foreach (var p in state.EchoPolls) echoPolls.Add(p.Key, p.Value); upSince.Clear(); foreach (var p in state.UpSince) upSince.Add(p.Key, p.Value);
        lastEchoOnly = state.LastEchoOnly; Pending = state.Pending;
    }
    // Python sorts strings by Unicode scalar value, including non-BMP serials.
    private static int CompareSerial(string left, string right)
    {
        var a = left.EnumerateRunes().GetEnumerator(); var b = right.EnumerateRunes().GetEnumerator();
        while (true) { bool moreA = a.MoveNext(), moreB = b.MoveNext(); if (!moreA || !moreB) return moreA.CompareTo(moreB); int order = a.Current.Value.CompareTo(b.Current.Value); if (order != 0) return order; }
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    public static byte[] Packet(ReadOnlySpan<byte> values) { var result = new byte[Math.Max(MessageSize, values.Length)]; values.CopyTo(result); return result; }
    public static int? FindLevel(ReadOnlySpan<byte> data)
    {
        for (int i = 0; i + 4 < data.Length; i++)
            if (data[i] == 0xd6 && data[i + 1] == 0x0c && data[i + 2] == 0 && data[i + 3] == 0 && data[i + 4] <= 100) return data[i + 4];
        return null;
    }
    public static int? NewestLevel(IEnumerable<byte[]> frames)
    { foreach (var f in frames.Reverse()) if (FindLevel(f) is int level) return level; return null; }
    public static bool EchoOnly(IReadOnlyList<byte[]> frames) => frames.Count >= 5 && frames.All(f => f.Length > 3 && f[0] == 7 && !f.Skip(3).Any(b => b != 0));
    public static bool IsVendorInterface(HidDeviceInfo d) => d.UsagePage == 0xff13 && d.Usage == 1;
    public static bool NoHeadsetLinked(IEnumerable<HidDeviceInfo> ifaces) => ifaces.Any(d => KeyboardReceiverIdentity.Strip(d.Product ?? "").EndsWith("dongle", StringComparison.OrdinalIgnoreCase));
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    private byte[]? ReadFrame(ITurtleBeachSession dev, CancellationToken token)
    {
        try { token.ThrowIfCancellationRequested(); var r = dev.GetInputReport(7, MessageSize); token.ThrowIfCancellationRequested(); return r.Length == 0 ? null : r; }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); return null; }
    }
    private async Task<(IReadOnlyList<byte[]> Frames, bool Answered)> Sequence(ITurtleBeachSession dev, IEnumerable<byte[]> requests, CancellationToken token)
    {
        var frames = new List<byte[]>(); int unanswered = 0;
        foreach (var request in requests)
        {
            try { token.ThrowIfCancellationRequested(); dev.Write(Packet(request)); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add($"    write {request[7]:x2}:{request[8]:x2}: {e.Message}"); break; }
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (ReadFrame(dev, token) is { } frame) frames.Add(frame);
            else if (frames.Count == 0 && ++unanswered >= 3) { diagnostics.Add("    the collection does not answer"); return (frames, false); }
        }
        for (int i = 0; i < 2; i++)
        {
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (ReadFrame(dev, token) is { } frame) frames.Add(frame);
        }
        return (frames, true);
    }
    public Task<(IReadOnlyList<byte[]> Frames, bool Answered)> SequenceAsync(ITurtleBeachSession dev, IEnumerable<byte[]> requests, CancellationToken cancellationToken = default) => Guarded(() => Sequence(dev, requests, cancellationToken), cancellationToken);
    public Task<(int? Level, bool? Charging)> ReadBatteryAsync(byte[] path, (ushort Pid, string Serial)? stateKey = null, CancellationToken cancellationToken = default) => Guarded(() => ReadBattery(path, stateKey, cancellationToken), cancellationToken);
    private async Task<(int? Level, bool? Charging)> ReadBattery(byte[] path, (ushort Pid, string Serial)? stateKey, CancellationToken token)
    {
        lastEchoOnly = false; ITurtleBeachSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return (null, null); }
            bool useShort = stateKey is not { } key || !shortUseless.GetValueOrDefault(key); bool answered = true; int? level = null; var frames = new List<byte[]>();
            if (useShort) { var first = await Sequence(dev, [init[13]], token).ConfigureAwait(false); frames.AddRange(first.Frames); answered = first.Answered; level = NewestLevel(frames); }
            if (level is null && answered)
            {
                diagnostics.Add((useShort ? "    the battery query alone gave no marker, " : "    skipping the battery query, ") + "sending the full 20-packet sequence");
                var more = await Sequence(dev, init.Concat(status), token).ConfigureAwait(false); frames.AddRange(more.Frames); level = NewestLevel(more.Frames);
            }
            token.ThrowIfCancellationRequested();
            if (stateKey is { } k) { if (level is not null) shortUseless[k] = false; else if (useShort) shortUseless[k] = true; }
            if (level is null)
            {
                diagnostics.Add($"    no battery marker in {frames.Count} frames" + (frames.Count == 0 ? "" : ", last: " + string.Join(" ", frames[^1].Take(32).Select(b => b.ToString("x2"))))); lastEchoOnly = EchoOnly(frames);
                if (lastEchoOnly) diagnostics.Add("    every reply is an empty echo of the request: the dongle is not passing the requests to the headset. Unplugging the dongle and plugging it back in fixes this");
                return (null, null);
            }
            return (level, false);
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); Pending = false; token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var groups = new Dictionary<(ushort Pid, string Serial), List<HidDeviceInfo>>();
        foreach (var d in infos)
        {
            if (!Known.ContainsKey(d.ProductId)) { string line = $"[Audeze] pid={d.ProductId:x4} '{(d.Product ?? "").Trim()}' is not a known Maxwell, not writing the sequence to it"; if (!diagnostics.Contains(line)) diagnostics.Add(line); continue; }
            var key = (d.ProductId, d.SerialNumber ?? ""); if (!groups.TryGetValue(key, out var group)) groups[key] = group = []; group.Add(d);
        }
        var order = groups.OrderBy(p => !CablePids.Contains(p.Key.Pid)).ThenBy(p => p.Key.Pid).ThenBy(p => p.Key.Serial, Comparer<string>.Create(CompareSerial)).ToArray();
        var result = new List<DeviceStatus>(); DeviceStatus? stuck = null;
        foreach (var ((pid, serial), ifaces) in order)
        {
            string name = Known[pid]; diagnostics.Add($"[Audeze] {name} pid={pid:x4}, interfaces: {ifaces.Count}");
            bool off = !CablePids.Contains(pid) && NoHeadsetLinked(ifaces); var candidates = ifaces.Where(IsVendorInterface).ToArray();
            if (candidates.Length == 0) { diagnostics.Add("    no vendor collection on this device (not writing to the standard collections)"); result.Add(new($"audeze:{serial}", HeadsetName, Source: Name, Kind: "headset")); continue; }
            int? level = null; bool echoed = false;
            if (off) diagnostics.Add("    the dongle reports no headset linked (switched off), skipping the read");
            else foreach (var d in candidates)
            {
                if (candidates.Length > 1) diagnostics.Add($"  iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
                var reading = await ReadBattery(d.Path, (pid, serial), token).ConfigureAwait(false); level = reading.Level; if (level is not null) break; echoed |= lastEchoOnly;
            }
            token.ThrowIfCancellationRequested(); var k = (pid, serial); int n = level is null && echoed ? echoPolls.GetValueOrDefault(k) + 1 : 0; echoPolls[k] = n;
            if (n >= 2 && stuck is null) { diagnostics.Add($"    stuck for {n} polls in a row: showing \"{StuckText}\""); stuck = new($"audeze:{serial}", HeadsetName, Source: Name, Approx: StuckText, Kind: "headset", UiMessage: "state.audeze_stuck"); }
            if (level is null) { downLogged.Add(serial); upSince.Remove(serial); continue; }
            downLogged.Remove(serial); double now = clock.UnixSeconds; if (!upSince.TryGetValue(serial, out double since)) upSince[serial] = since = now;
            if (level == 0 && now - since < 90)
            { diagnostics.Add($"    0% within {now - since:F0} s of the headset coming on: not measured yet, re-checking in a few seconds"); Pending = true; result.Add(new($"audeze:{serial}", HeadsetName, Source: Name, Approx: WakingText, Kind: "headset", UiMessage: "state.pending")); break; }
            if (order.Length > 1) diagnostics.Add($"  {name} answered, the other endpoint is not read");
            result.Add(new($"audeze:{serial}", HeadsetName, level, CablePids.Contains(pid), true, Name, Kind: "headset")); break;
        }
        if (result.Count == 0 && stuck is not null) result.Add(stuck);
        var present = groups.Keys.Select(k => k.Serial).ToHashSet(StringComparer.Ordinal); foreach (string serial in upSince.Keys.Where(s => !present.Contains(s)).ToArray()) upSince.Remove(serial);
        return result;
    }
}
