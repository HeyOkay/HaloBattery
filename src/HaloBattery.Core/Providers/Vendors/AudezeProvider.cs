using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Vendors.Shared;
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
//
// The dongle has ONE input report slot, shared with every other app that talks to it: a fresh
// report is handed out once (len > 0) and reads as len 0 after that. Audeze's own tray app
// (Audeze Overlay) polls the same dongle, so it often takes Halo's answer, and Halo sees its replies
// (owner's 4B19 with the Overlay running: of four battery queries, one got its answer, one saw only
// the Overlay's `83 2C` reply, two saw nothing in 25 reads). So the query is sent again when no
// answer arrives (BatterySends x ReadsPerSend), a battery result in any fresh report counts (it is
// the headset's current level whoever asked), and a linked headset that gave no answer keeps its
// last level for HoldSeconds: drawn live for the first GraceSeconds (the Overlay takes about one answer
// in two or three, so a single miss is no news), then greyed. The live-drawn row is a held reading, not
// a measurement (PollingPaused): history, the battery estimate and alerts take only real answers. With no level yet to show, the reader asks
// the coordinator for a quick re-check (IRefreshIntervalProvider), a few times per serial. Only a
// dongle that passed nothing at all (every report a truly empty echo: len 0 AND nothing but zeros from byte 3, the stuck state) gets the 20-packet sequence
// and, after two such polls, the unplug hint. A len 0 report with leftover bytes is not that state:
// with the Overlay running, whole rounds of 25 reads were len 0 with changing leftovers while the
// headset worked, because the Overlay read every fresh reply first.
public sealed record AudezeSnapshot(IReadOnlySet<string> DownLogged,
    IReadOnlyDictionary<(ushort Pid, string Serial), bool> ShortUseless,
    IReadOnlyDictionary<(ushort Pid, string Serial), int> EchoPolls,
    IReadOnlyDictionary<string, double> UpSince, bool LastEchoOnly, bool Pending,
    IReadOnlyDictionary<string, (int Level, double When, ushort Pid, string Endpoints)> Held, IReadOnlyDictionary<string, int> Rechecks, double? RefreshInterval);
/// <summary>The battery part of one Maxwell input report: a level, or the status of a refused query.</summary>
public readonly record struct AudezeBatteryAnswer(int? Level, byte? Refused);
public sealed class AudezeProvider : IDeviceProvider, IRefreshIntervalProvider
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
    // Last good level per serial, when it was read (monotonic seconds), the endpoint that answered and the Maxwell
    // endpoints present for that serial at the time (EndpointsOf), for the grace and the greyed hold.
    private readonly Dictionary<string, (int Level, double When, ushort Pid, string Endpoints)> held = new(StringComparer.Ordinal);
    // Quick re-checks asked per serial since its last reading or relink (capped at QuickRechecks).
    private readonly Dictionary<string, int> rechecks = new(StringComparer.Ordinal);
    private readonly Func<double> monotonic;
    private bool lastEchoOnly;
    public string Name => "audeze";
    public bool Pending { get; private set; }
    /// <summary>Set for one poll when a linked headset gave no level and there is nothing to show yet: the coordinator
    /// polls this reader again <see cref="QuickRecheckSeconds"/> later instead of after the normal interval.</summary>
    public double? RefreshInterval { get; private set; }
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public AudezeProvider(IHidTransport transport, IClock? clock = null, ITurtleBeachSessionFactory? sessions = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.sessions = sessions ?? NativeTurtleBeachSessionFactory.FromTransport(transport); monotonic = ProviderMonotonic.Resolve(null, this.clock); }
    public AudezeSnapshot SnapshotState() => new(new HashSet<string>(downLogged, StringComparer.Ordinal), new Dictionary<(ushort, string), bool>(shortUseless), new Dictionary<(ushort, string), int>(echoPolls), new Dictionary<string, double>(upSince, StringComparer.Ordinal), lastEchoOnly, Pending, new Dictionary<string, (int, double, ushort, string)>(held, StringComparer.Ordinal), new Dictionary<string, int>(rechecks, StringComparer.Ordinal), RefreshInterval);
    private void Restore(AudezeSnapshot state)
    {
        downLogged.Clear(); downLogged.UnionWith(state.DownLogged); shortUseless.Clear(); foreach (var p in state.ShortUseless) shortUseless.Add(p.Key, p.Value);
        echoPolls.Clear(); foreach (var p in state.EchoPolls) echoPolls.Add(p.Key, p.Value); upSince.Clear(); foreach (var p in state.UpSince) upSince.Add(p.Key, p.Value);
        lastEchoOnly = state.LastEchoOnly; Pending = state.Pending; held.Clear(); foreach (var p in state.Held) held.Add(p.Key, p.Value);
        rechecks.Clear(); foreach (var p in state.Rechecks) rechecks.Add(p.Key, p.Value); RefreshInterval = state.RefreshInterval;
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
    // Each battery query is read up to ReadsPerSend times, 60 ms apart (about 0.5 s), and sent again up to
    // BatterySends times in all while no answer (result or refusal) has arrived. Worst case per poll:
    // 3 sends x 8 reads = 24 reads, about 1.5 s plus the I/O (build 1 waited up to 25 reads). The
    // 20-packet sequence (22 more reads, about 1.3 s) follows only in the stuck state where every report
    // was len 0. A linked headset with no answer keeps its last level for HoldSeconds (live, then greyed).
    public const int BatterySends = 3, ReadsPerSend = 8;
    public const double HoldSeconds = 300;
    // The tray polls each reader every `interval` seconds (ConfigStore.DefaultPollIntervalSeconds, 15 s by default)
    // counted from the end of the last poll, on a 1 s pump tick, so a Maxwell poll (up to ~2 s with resends) comes
    // about every 16-18 s. With Audeze Overlay open on the owner's 4B19 (test build 2 in the tray), about one poll in
    // two or three got no answer, in runs of up to three (a 54 s gap between answers). GraceSeconds keeps the last
    // level live through five missed polls in a row at that cadence; only then is it greyed, until HoldSeconds.
    public const double GraceSeconds = 90;
    // No level yet and nothing to show (first polls after start or relink, the Overlay taking the answers): ask the
    // coordinator to poll again after QuickRecheckSeconds (it honours 2.5-60 s, only after a successful poll, not
    // during a full-screen game), at most QuickRechecks times per serial until a reading or a relink resets it, so it
    // cannot spin: afterwards the normal interval applies.
    public const double QuickRecheckSeconds = 5;
    public const int QuickRechecks = 3;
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
    /// <summary>The report carries new bytes (len &gt; 0): the dongle passed something on, ours or another app's.</summary>
    public static bool HasNewBytes(byte[] report) => !Fragment(report).IsEmpty;
    /// <summary>A truly empty echo: report 07 with len 0 and nothing but zeros from byte 3 (the stuck signature of
    /// 2.1.0 and Python). A len 0 report with leftover bytes is not one: the dongle did pass replies on, and another
    /// app (Audeze Overlay) read them first.</summary>
    public static bool IsEmptyEcho(byte[] f) => f.Length > 3 && f[0] == 7 && f[1] == 0 && f.AsSpan(FragmentOffset).IndexOfAnyExcept((byte)0) < 0;
    /// <summary>Every reply was a truly empty echo: the dongle passed none of the requests to the headset.</summary>
    public static bool EchoOnly(IReadOnlyList<byte[]> frames) => frames.Count >= 5 && frames.All(IsEmptyEcho);
    /// <summary>The dongle passed nothing at all (no report, or only truly empty echoes): the only case for the
    /// 20-packet sequence. Fresh reports and len 0 reports with leftovers both show it passes requests on.</summary>
    private static bool PassedNothing(IEnumerable<byte[]> frames) => frames.All(f => IsEmptyEcho(f));
    public static bool IsVendorInterface(HidDeviceInfo d) => d.UsagePage == 0xff13 && d.Usage == 1;
    /// <summary>The Maxwell endpoints (cable, receivers) enumerated for <paramref name="serial"/>, as sorted product ids.
    /// A held reading carries its charging state only while this is unchanged: the reader knows charging only from
    /// which endpoint answered, so a cable that came or went since then makes it unknown.</summary>
    private static string EndpointsOf(IEnumerable<(ushort Pid, string Serial)> keys, string serial) =>
        string.Join(",", keys.Where(k => k.Serial == serial).Select(k => k.Pid).Order().Select(p => p.ToString("x4")));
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
    /// <summary>Writes <paramref name="requests"/> with one read after each and two more after the last. With
    /// <paramref name="awaitBattery"/>, keeps reading up to <see cref="ReadsPerSend"/> reads while no battery answer
    /// has come. <c>Ended</c>: a write failed or the last read returned no report, so sending again won't help.</summary>
    private async Task<(List<byte[]> Frames, bool Answered, int Reads, bool Ended)> Sequence(ITurtleBeachSession dev, IEnumerable<byte[]> requests, CancellationToken token, bool awaitBattery = false)
    {
        var frames = new List<byte[]>(); int unanswered = 0, reads = 0; byte[]? last = null; bool writeFailed = false;
        foreach (var request in requests)
        {
            try { token.ThrowIfCancellationRequested(); dev.Write(Packet(request)); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add($"    write {request[7]:x2}:{request[8]:x2}: {e.Message}"); writeFailed = true; break; }
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
            else if (frames.Count == 0 && ++unanswered >= 3) { diagnostics.Add("    the collection does not answer"); return (frames, false, reads, true); }
        }
        for (int i = 0; i < 2; i++)
        {
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
        }
        // The headset's answer usually comes within 60-120 ms, but the owner's 4B19 also answered only at
        // the fourth read; until then the dongle returns len 0 reports. While it keeps returning reports,
        // keep reading up to ReadsPerSend; a read that returns no report at all ends the wait.
        while (awaitBattery && last is not null && reads < ReadsPerSend && Newest(frames).Frame is null)
        {
            token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromMilliseconds(60), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            reads++; if ((last = ReadFrame(dev, token)) is { } frame) frames.Add(frame);
        }
        return (frames, true, reads, writeFailed || last is null);
    }
    public async Task<(IReadOnlyList<byte[]> Frames, bool Answered)> SequenceAsync(ITurtleBeachSession dev, IEnumerable<byte[]> requests, CancellationToken cancellationToken = default)
    { var r = await Guarded(() => Sequence(dev, requests, cancellationToken), cancellationToken).ConfigureAwait(false); return (r.Frames, r.Answered); }
    /// <summary>The battery query, sent again while neither a result nor a refusal has arrived (another app on the
    /// same dongle may have taken the answer), at most <see cref="BatterySends"/> times; see the bound above.</summary>
    private async Task<(List<byte[]> Frames, int Sends, int Reads)> AskBattery(ITurtleBeachSession dev, CancellationToken token)
    {
        var frames = new List<byte[]>(); int sends = 0, reads = 0;
        while (true)
        {
            var r = await Sequence(dev, [init[13]], token, awaitBattery: true).ConfigureAwait(false); sends++; reads += r.Reads; frames.AddRange(r.Frames);
            if (Newest(frames).Frame is not null || r.Ended || sends >= BatterySends) return (frames, sends, reads);
        }
    }
    public Task<(int? Level, bool? Charging)> ReadBatteryAsync(byte[] path, (ushort Pid, string Serial)? stateKey = null, CancellationToken cancellationToken = default) => Guarded(() => ReadBattery(path, stateKey, cancellationToken), cancellationToken);
    private async Task<(int? Level, bool? Charging)> ReadBattery(byte[] path, (ushort Pid, string Serial)? stateKey, CancellationToken token)
    {
        lastEchoOnly = false; ITurtleBeachSession? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = sessions.Open(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return (null, null); }
            bool useShort = stateKey is not { } key || !shortUseless.GetValueOrDefault(key); bool nothing = true; var frames = new List<byte[]>();
            (byte[]? Frame, AudezeBatteryAnswer Answer) found = (null, default);
            if (useShort)
            {
                var asked = await AskBattery(dev, token).ConfigureAwait(false); frames.AddRange(asked.Frames); found = Newest(asked.Frames); nothing = PassedNothing(asked.Frames);
                diagnostics.Add($"    battery: {asked.Sends} send{(asked.Sends == 1 ? "" : "s")}, {asked.Reads} reads");
                if (found.Frame is null && asked.Frames.Any(HasNewBytes)) diagnostics.Add("    other replies seen (another app may be using the headset)");
                else if (found.Frame is null && !nothing) diagnostics.Add("    only len 0 replies with leftovers (another app may have read the answer first)");
            }
            // A refusal is the headset's answer, and fresh reports or leftovers without ours mean the dongle passes
            // requests on (another app took the answer): the 20-packet sequence, for a dongle that passes nothing on,
            // won't help.
            if (found.Frame is null && nothing)
            {
                diagnostics.Add((useShort ? "    the battery query alone gave no answer, " : "    skipping the battery query, ") + "sending the full 20-packet sequence");
                var more = await Sequence(dev, init.Concat(status), token).ConfigureAwait(false); frames.AddRange(more.Frames); found = Newest(more.Frames);
            }
            token.ThrowIfCancellationRequested();
            // The battery query is skipped next poll only when this poll's dongle passed nothing at all (only truly
            // empty echoes). Any fresh report or leftover, here or in the 20-packet sequence, brings the query back,
            // so one unlucky poll never locks the headset into the 20-packet path.
            if (stateKey is { } k) shortUseless[k] = found.Frame is null && PassedNothing(frames);
            if (found.Answer.Refused is byte code) diagnostics.Add($"    battery query refused, status {code:x2}");
            if (found.Answer.Level is not int level)
            {
                diagnostics.Add($"    no battery result in {frames.Count} frames" + (frames.Count == 0 ? "" : ", last reply: " + Reply(frames[^1]))); lastEchoOnly = EchoOnly(frames);
                if (lastEchoOnly) diagnostics.Add("    every reply is an empty echo of the request (len 0, nothing but zeros): the dongle is not passing the requests to the headset. Unplugging the dongle and plugging it back in fixes this");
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
        diagnostics.Clear(); Pending = false; RefreshInterval = null; token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var groups = new Dictionary<(ushort Pid, string Serial), List<HidDeviceInfo>>();
        foreach (var d in infos)
        {
            if (!Known.ContainsKey(d.ProductId)) { string line = $"[Audeze] pid={d.ProductId:x4} '{(d.Product ?? "").Trim()}' is not a known Maxwell, not writing the sequence to it"; if (!diagnostics.Contains(line)) diagnostics.Add(line); continue; }
            var key = (d.ProductId, d.SerialNumber ?? ""); if (!groups.TryGetValue(key, out var group)) groups[key] = group = []; group.Add(d);
        }
        var order = groups.OrderBy(p => !CablePids.Contains(p.Key.Pid)).ThenBy(p => p.Key.Pid).ThenBy(p => p.Key.Serial, Comparer<string>.Create(CompareSerial)).ToArray();
        var result = new List<DeviceStatus>(); DeviceStatus? stuck = null; (string Serial, ushort Pid, int Level, double Age, string Endpoints)? hold = null; string? recheck = null;
        foreach (var ((pid, serial), ifaces) in order)
        {
            string name = Known[pid]; diagnostics.Add($"[Audeze] {name} pid={pid:x4}, interfaces: {ifaces.Count}");
            bool off = !CablePids.Contains(pid) && NoHeadsetLinked(ifaces); var candidates = ifaces.Where(IsVendorInterface).ToArray();
            if (candidates.Length == 0) { diagnostics.Add("    no vendor collection on this device (not writing to the standard collections)"); result.Add(new($"audeze:{serial}", HeadsetName, Source: Name, Kind: "headset")); continue; }
            int? level = null; bool echoed = false;
            if (off) { diagnostics.Add("    the dongle reports no headset linked (switched off), skipping the read"); held.Remove(serial); rechecks.Remove(serial); }
            else foreach (var d in candidates)
            {
                if (candidates.Length > 1) diagnostics.Add($"  iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
                var reading = await ReadBattery(d.Path, (pid, serial), token).ConfigureAwait(false); level = reading.Level; if (level is not null) break; echoed |= lastEchoOnly;
            }
            token.ThrowIfCancellationRequested(); var k = (pid, serial); int n = level is null && echoed ? echoPolls.GetValueOrDefault(k) + 1 : 0; echoPolls[k] = n;
            if (n >= 2 && stuck is null) { diagnostics.Add($"    stuck for {n} polls in a row: showing \"{StuckText}\""); stuck = new($"audeze:{serial}", HeadsetName, Source: Name, Approx: StuckText, Kind: "headset", UiMessage: "state.audeze_stuck"); }
            if (level is null)
            {
                downLogged.Add(serial); upSince.Remove(serial);
                // Linked but no answer this poll (another app took it, or a refusal): the last level for HoldSeconds after
                // the last good reading (live for GraceSeconds, then greyed). Switched off (above) clears it.
                if (!off && hold is null && held.TryGetValue(serial, out var last))
                { double age = monotonic() - last.When; if (age <= HoldSeconds) hold = (serial, last.Pid, last.Level, age, last.Endpoints); else held.Remove(serial); }
                // A candidate for a quick re-check, unless the dongle passed nothing (the stuck path keeps its two polls
                // at the normal interval before the unplug hint). It is used only when the poll shows no row at all
                // (below), so a serial whose last level is shown (live or greyed) never asks.
                if (!off && !echoed && recheck is null) recheck = serial;
                continue;
            }
            downLogged.Remove(serial); double now = clock.UnixSeconds; if (!upSince.TryGetValue(serial, out double since)) upSince[serial] = since = now;
            if (level == 0 && now - since < 90)
            { diagnostics.Add($"    0% within {now - since:F0} s of the headset coming on: not measured yet, re-checking in a few seconds"); Pending = true; result.Add(new($"audeze:{serial}", HeadsetName, Source: Name, Approx: WakingText, Kind: "headset", UiMessage: "state.pending")); break; }
            if (order.Length > 1) diagnostics.Add($"  {name} answered, the other endpoint is not read");
            result.Add(new($"audeze:{serial}", HeadsetName, level, CablePids.Contains(pid), true, Name, Kind: "headset")); held[serial] = (level.Value, monotonic(), pid, EndpointsOf(groups.Keys, serial)); rechecks.Remove(serial); break;
        }
        // The stuck hint (the dongle passed nothing for two polls) wins over the hold, live or greyed.
        if (result.Count == 0 && stuck is not null) result.Add(stuck);
        else if (result.Count == 0 && hold is { } h && h.Age < GraceSeconds)
        {
            // Within the grace a missed answer is the shared slot, not news: the last reading stays drawn live, but as a
            // held reading (PollingPaused), so the coordinator leaves it out of FreshKeys and the tray records no history
            // sample and runs no alert for it. Charging is the reading's own (cable = charging) only while the same
            // endpoints are present; after a cable/receiver change it is unknown, never inferred from the endpoint that
            // missed.
            bool same = h.Endpoints == EndpointsOf(groups.Keys, h.Serial);
            diagnostics.Add($"    no answer, showing the last level ({h.Age:F0} s old, greyed after {GraceSeconds:F0} s)" + (same ? "" : "; charging unknown, the cable or receiver changed since that reading"));
            result.Add(new($"audeze:{h.Serial}", HeadsetName, h.Level, same && CablePids.Contains(h.Pid), true, Name, Kind: "headset", ChargingKnown: same, PollingPaused: true));
        }
        else if (result.Count == 0 && hold is { } g)
        {
            diagnostics.Add($"    no answer, keeping the last level greyed ({g.Age:F0} s old)");
            result.Add(new($"audeze:{g.Serial}", HeadsetName, g.Level, false, false, Name, Kind: "headset", ChargingKnown: false, Asleep: true));
        }
        if (result.Count == 0 && recheck is { } r)
        {
            int asked = rechecks.GetValueOrDefault(r);
            if (asked < QuickRechecks)
            {
                rechecks[r] = ++asked; Pending = true; RefreshInterval = QuickRecheckSeconds;
                diagnostics.Add($"    no reading yet, re-checking in {QuickRecheckSeconds:F0} s ({asked} of {QuickRechecks})");
            }
            else diagnostics.Add($"    no reading yet, {QuickRechecks} quick re-checks used: back to the normal interval");
        }
        var present = groups.Keys.Select(k => k.Serial).ToHashSet(StringComparer.Ordinal); foreach (string serial in upSince.Keys.Where(s => !present.Contains(s)).ToArray()) upSince.Remove(serial);
        foreach (string serial in held.Keys.Where(s => !present.Contains(s)).ToArray()) held.Remove(serial);
        foreach (string serial in rechecks.Keys.Where(s => !present.Contains(s)).ToArray()) rechecks.Remove(serial);
        return result;
    }
}
