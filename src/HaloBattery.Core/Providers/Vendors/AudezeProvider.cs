using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/audeze.py; Sapd/HeadsetControl lib/devices/audeze_maxwell.hpp
// UNIQUE_REQUESTS / audeze_maxwell2.hpp. Exact table, 62-byte output06/control-input07.
// This includes the sourced seventh 00 packet. Only KNOWN FF13:0001 is written.
// Reuse the accepted SAME-HANDLE control-input adapter, without shared/native edits.
//
// Input report 07 is `07 <len> <route> <fragment...>`: only the first <len> bytes of the
// fragment (at most 59) are new. Everything after them is padding or leftovers of older
// replies, and a len 0 report means "nothing new yet" whatever its other bytes look like
// (HeadsetControl lib/devices/audeze_maxwell_device.hpp @ 580e62d43a1f). The fragment holds
// messages `05 <type> <body len, 2 bytes LE> <body>`: 5B response, 5D asynchronous result.
// The battery query `D6 0C 00` is answered `5B: D6 0C <status>` (00 ok; anything else is a
// refusal and no result follows), then `5D: D6 0C 00 00 <percent>`. A level is taken only
// from that 5D inside the valid fragment: scanning the whole report read a leftover copy of
// an old 5D forever (PR #15 comment: a Maxwell stuck at 64 % on the Xbox dongle 4B18; the
// owner's 4B19 returns len 0 reports still carrying the previous reply).
public sealed record AudezeSnapshot(IReadOnlySet<string> DownLogged,
    IReadOnlyDictionary<(ushort Pid, string Serial), bool> ShortUseless,
    IReadOnlyDictionary<(ushort Pid, string Serial), int> EchoPolls,
    IReadOnlyDictionary<string, double> UpSince, bool LastEchoOnly, bool Pending);
/// <summary>The battery part of one Maxwell input report: a level, or the status of a refused query.</summary>
public readonly record struct AudezeBatteryAnswer(int? Level, byte? Refused);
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
    public const int FragmentOffset = 3, MaxFragment = MessageSize - FragmentOffset;
    // Audeze's app reads every 50 ms and gives up after 25 reads (HeadsetControl, same file).
    public const int BatteryReads = 25;
    /// <summary>The new bytes of an input report 07: <c>report[3 .. 3+len)</c>, len = byte 1 clamped to 59 and
    /// to the bytes received. Empty for a len 0 report, whose remaining bytes are leftovers.</summary>
    public static ReadOnlySpan<byte> Fragment(ReadOnlySpan<byte> report) =>
        report.Length <= FragmentOffset ? [] : report.Slice(FragmentOffset, Math.Min(Math.Min((int)report[1], MaxFragment), report.Length - FragmentOffset));
    /// <summary>What one input report says about the battery: the level of a <c>5D D6 0C 00 00 &lt;percent&gt;</c>
    /// result (clamped to 100), or the status of a refused <c>5B D6 0C &lt;status&gt;</c> response. A message cut
    /// off by the fragment end is ignored (the battery pair is 16 bytes and fits one report).</summary>
    public static AudezeBatteryAnswer ParseReport(ReadOnlySpan<byte> report)
    {
        var f = Fragment(report); int? level = null; byte? refused = null;
        for (int i = 0; i + 4 <= f.Length;)
        {
            if (f[i] != 0x05) { i++; continue; }
            int size = 4 + (f[i + 2] | f[i + 3] << 8);
            if (i + size > f.Length) break;
            var body = f.Slice(i + 4, size - 4);
            if (body.Length >= 3 && body[0] == 0xd6 && body[1] == 0x0c)
            {
                if (f[i + 1] == 0x5d && body.Length >= 5 && body[2] == 0 && body[3] == 0) level = Math.Min(body[4], (byte)100);
                else if (f[i + 1] == 0x5b && body[2] != 0) refused = body[2];
            }
            i += size;
        }
        return new(level, level is null ? refused : null);
    }
    public static int? FindLevel(ReadOnlySpan<byte> report) => ParseReport(report).Level;
    public static int? NewestLevel(IEnumerable<byte[]> frames)
    { foreach (var f in frames.Reverse()) if (FindLevel(f) is int level) return level; return null; }
    /// <summary>The newest report carrying a level, else the newest refusal, else none.</summary>
    private static (byte[]? Frame, AudezeBatteryAnswer Answer) Newest(IReadOnlyList<byte[]> frames)
    {
        for (int i = frames.Count - 1; i >= 0; i--) if (ParseReport(frames[i]) is { Level: not null } a) return (frames[i], a);
        for (int i = frames.Count - 1; i >= 0; i--) if (ParseReport(frames[i]) is { Refused: not null } a) return (frames[i], a);
        return (null, default);
    }
    private static string Reply(byte[] f) => $"len={(f.Length > 1 ? f[1] : 0)} " + string.Join(" ", f.Take(24).Select(b => b.ToString("x2")));
    /// <summary>Every reply carried nothing new (len 0): the dongle passed none of the requests to the headset.
    /// Leftover bytes behind the zero length don't count as an answer.</summary>
    public static bool EchoOnly(IReadOnlyList<byte[]> frames) => frames.Count >= 5 && frames.All(f => f.Length > 3 && f[0] == 7 && f[1] == 0);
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
    private async Task<(IReadOnlyList<byte[]> Frames, bool Answered)> Sequence(ITurtleBeachSession dev, IEnumerable<byte[]> requests, CancellationToken token, bool awaitBattery = false)
    {
        var frames = new List<byte[]>(); int unanswered = 0, reads = 0; byte[]? last = null;
        foreach (var request in requests)
        {
            try { token.ThrowIfCancellationRequested(); dev.Write(Packet(request)); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add($"    write {request[7]:x2}:{request[8]:x2}: {e.Message}"); break; }
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
            else if (frames.Count == 0 && ++unanswered >= 3) { diagnostics.Add("    the collection does not answer"); return (frames, false); }
        }
        for (int i = 0; i < 2; i++)
        {
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
        }
        // The headset's answer usually comes within 60-120 ms, but the owner's 4B19 also answered only at
        // the fourth read; until then the dongle returns len 0 reports. While it keeps returning reports,
        // keep reading up to BatteryReads in all; a read that returns no report at all ends the wait.
        while (awaitBattery && last is not null && reads < BatteryReads && Newest(frames).Frame is null)
        {
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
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
            bool useShort = stateKey is not { } key || !shortUseless.GetValueOrDefault(key); bool answered = true; var frames = new List<byte[]>();
            (byte[]? Frame, AudezeBatteryAnswer Answer) found = (null, default);
            if (useShort) { var first = await Sequence(dev, [init[13]], token, awaitBattery: true).ConfigureAwait(false); frames.AddRange(first.Frames); answered = first.Answered; found = Newest(first.Frames); }
            // A refusal is the headset's answer: the 20-packet sequence (for a dongle that passes nothing on) won't change it.
            if (found.Frame is null && answered)
            {
                diagnostics.Add((useShort ? "    the battery query alone gave no answer, " : "    skipping the battery query, ") + "sending the full 20-packet sequence");
                var more = await Sequence(dev, init.Concat(status), token).ConfigureAwait(false); frames.AddRange(more.Frames); found = Newest(more.Frames);
            }
            token.ThrowIfCancellationRequested();
            if (stateKey is { } k) { if (found.Frame is not null) shortUseless[k] = false; else if (useShort) shortUseless[k] = true; }
            if (found.Answer.Refused is byte code) diagnostics.Add($"    battery query refused, status {code:x2}");
            if (found.Answer.Level is not int level)
            {
                diagnostics.Add($"    no battery result in {frames.Count} frames" + (frames.Count == 0 ? "" : ", last reply: " + Reply(frames[^1]))); lastEchoOnly = EchoOnly(frames);
                if (lastEchoOnly) diagnostics.Add("    every reply is an empty echo of the request (len 0): the dongle is not passing the requests to the headset. Unplugging the dongle and plugging it back in fixes this");
                return (null, null);
            }
            diagnostics.Add("    level from reply: " + Reply(found.Frame!));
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
