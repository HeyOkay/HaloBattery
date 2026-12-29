using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Exact M HUB K87/G98 Pro output protocol from providers/mchose_kb.py and
/// tests/test_device_pr352_mchose_kb.py. Manufacturer main-DQZs6ZzX.js SHA256
/// 61588300659c7802018831d78a98af1dfd7967d70a8d286bfbd3e4d424173227.
/// The 19-byte command body receives its checksum before HIDAPI: only 20-byte
/// replies/requests are sourced. No 19-byte wired exception is implemented.
/// MCHOSE G75 Pro on the shared Compx receiver 3554:FA09 (Python 494617d8 #612, 938b6da3 #636):
/// the same interface-1 FF02:0002 collection and the same getBattery frame, measured on a
/// G75 Pro (13 4A 01 00 02 2F 01 .. 90 = 47 %); the 0x4A command and its level byte on this
/// receiver were first published by baigegege/halobattery-mchose-zh (providers/compx.py).
/// The id is shared with AULA / LEOBOG keyboards that take the 17-byte Compx frame, so the
/// frame is sent only when Windows reports the 20-byte output report, a silent FA09 receiver
/// gets no placeholder icon, and the icon is named after the receiver.
/// 3554:FB40 is the same BY keyboard receiver layout per BatteryHub 1.1.4 src/drivers/aula.cpp
/// (kReceivers, 1f964ae1, GPL-3.0, protocol reference only; untested there and in Halo). It is
/// shared with IO by Red Square mice that take 17-byte Compx frames, so it gets the same
/// 20-byte output gate and no placeholder as FA09.
/// #937: the Redragon Ucal Pro (K673 Pro) on the same FA09 receiver and 20-byte collection does not
/// answer 13 4A. Its owner's captures show it answering the read-only identity query
/// 13 05 01 00 .. 19 with 13 05 01 00 0A 03 00 00 00 00 BA .. F0 (model bytes 5-10) and pushing a
/// battery notification 13 0A 01 00 04 05 LL FF .. SS (level byte 6, cable bit 0x10 of byte 7,
/// additive checksum over bytes 0-18), not after every request. Sources, facts only:
/// mmaatteusz/redragon-k673-pro-protocol docs/protocol.md and k673.py @5875b97c (no licence; the
/// owner's hardware captures) and ferloom/Wireless-Device-Battery-Monitor src/drivers/aula.rs
/// @3b206260 (BatteryHub 3.0, GPL-3.0; confirmed on the owner's keyboard). Both ask only a
/// "2.4G Wireless Receiver" on interface 1 FF02:0002 with 20-byte reports, and identify the keyboard
/// by the model bytes, never by the shared id alone.
/// #937 test build 2: every identity query reaches the keyboard and keeps it awake (test build 1 asked at every poll
/// and its owner saw the keyboard never go to sleep). So a K673 identity query, the identifying one after a silent
/// 13 4A included, is sent only while the keyboard is in use (Raw Input activity on the receiver's keyboard
/// collections within KeyboardActivityGate.ActiveWindow, as MchoseK99Provider and AtkKeyboardProvider ask), at most
/// once every 5 minutes after a battery notification and 30 s after a query that brought none.
/// #937 test build 3: the K673 Pro also drops its link on every 13 4A (its owner saw a disconnect at every 15 s poll
/// until he typed and the keyboard was identified). So after one unanswered 13 4A an FA09 path whose model is unknown
/// is not sent 13 4A again until the identity query names another model, or the keyboard is in use and the identity
/// query went unanswered (then 13 4A at most every 30 s, for a keyboard without that query), or the receiver comes back
/// after a replug or on another path. A path whose 13 4A answered (G75 Pro / AULA) keeps the ungated 13 4A.
/// #967 review: a K673 level held through the 5-minute wait is drawn live but marked PollingPaused (not a new sample);
/// a pending key wake belongs to the listener session it was seen in (a failed Start, a changed keyboard path set or
/// turning the type off ends it); a cancelled poll rolls back only the published levels, never the record that a 13 4A
/// or identity query went out or what an identity reply said. What an identity reply says is kept the moment it is
/// parsed, before the wait for the battery notification that may follow it (#967 review, second round).</summary>
public sealed class MchoseKbProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
    IKeyboardActivityGate? activity = null) : ITurnOffAwareProvider, IDisposable
{
    public const ushort Vendor = 0x41e4;
    public const int ReportSize = 20;
    /// <summary>#937: the tray name of a receiver whose identity reply names a K673 Pro.</summary>
    public const string K673Name = "Redragon Ucal Pro (K673 Pro)";
    /// <summary>#937: how long a receiver that left the identity query unanswered is not asked it again, and how long
    /// after an accepted battery notification a K673 Pro keeps that level live and is not asked again.</summary>
    public const double K673RetrySeconds = 300;
    /// <summary>#937: the earliest a K673 Pro is asked again after a query that brought no battery notification.</summary>
    public const double K673QueryFloorSeconds = 30;
    /// <summary>#937: how long one identity exchange listens: about the sources' 0.6 s for an unknown receiver and
    /// their 1.3 s resend interval for an identified K673 Pro (set off the 100 ms read steps).</summary>
    private const double IdentifySeconds = .55, K673ReadSeconds = 1.25;
    private readonly IHidTransport transport = transport ?? throw new ArgumentNullException(nameof(transport));
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly Func<double> monotonic = ProviderMonotonic.Resolve(null, clock);
    private readonly CompXProtocol compx = new(caps);
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name)> retained = new(StringComparer.Ordinal);
    /// <summary>#937: per FA09 collection path, what its identity query said (see K673Identity).</summary>
    private readonly Dictionary<string, K673Identity> identities = new(StringComparer.Ordinal);
    /// <summary>#937: per FA09 collection path, the last K673 battery notification and when it came.</summary>
    private readonly Dictionary<string, (int Level, int Flags, double When)> k673Last = new(StringComparer.Ordinal);
    /// <summary>#937: per FA09 collection path, when the last identity query went out (monotonic seconds).</summary>
    private readonly Dictionary<string, double> k673Asked = new(StringComparer.Ordinal);
    /// <summary>#937: per FA09 candidate path whose 13 4A went unanswered while its model is unknown, when the last 13 4A
    /// went out (monotonic seconds). A path listed here is not sent 13 4A again until it is identified or in use.</summary>
    private readonly Dictionary<string, double> fourAHeld = new(StringComparer.Ordinal);
    /// <summary>#937: FA09 candidate paths whose 13 4A answered: they keep the ungated 13 4A and are never held.</summary>
    private readonly HashSet<string> fourAAnswered = new(StringComparer.Ordinal);
    /// <summary>K673: identified as a K673 Pro; otherwise another model answered (RetryAt infinite) or nothing
    /// answered (asked again at RetryAt, monotonic seconds).</summary>
    private sealed record K673Identity(bool K673, double RetryAt);
    /// <summary>#937: the keyboard-activity gate, created on first use so the Apple / VGN wrappers that only call
    /// ReadAsync never get a listener; disposed here only when this provider created it.</summary>
    private IKeyboardActivityGate? gate = activity;
    private readonly bool ownsGate = activity is null;
    private readonly object lifecycle = new();
    private bool gateStarted, consulted, held, disposed, subscribed;
    /// <summary>#937: the gate's Wake fired (a key on the receiver's keyboard) since the last K673 query. Active() alone
    /// sees only the 10 s before a poll, so one key between 15 s polls would otherwise be missed. Written on the Raw
    /// Input thread, so only the flag is set there.</summary>
    private bool woke;
    /// <summary>#967 review: a listener session is the activity listener running without a break on one keyboard path
    /// set. gatePaths is the normalized set last configured (null before the first one and after the listener was stopped
    /// and its paths forgotten). A failed Start, a changed path set or turning the type off ends the session, and a
    /// pending wake ends with it (EndSession), as in the Lofree Hyzen reader (#952): a key seen before the listener
    /// failed, or on paths the receiver no longer has, never authorizes a query after it recovers.</summary>
    private string? gatePaths;
    /// <summary>#967 review: counts ended sessions, so a cancelled poll gives a wake back only within its own session.</summary>
    private int session;
    /// <summary>#967 review: an identity query was written during this poll, so its wake is spent even if the poll is cancelled.</summary>
    private bool identitySent;
    /// <summary>#967 review: set by TurnedOff (any thread); the held levels go under the poll gate (Forget).</summary>
    private int forget;
    public string Name => "mchose_kb";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    /// <summary>mchose_kb.py PRODUCTS: (vendor id, product id) to tray name.</summary>
    public static IReadOnlyDictionary<(ushort Vid, ushort Pid), string> Products { get; } = new Dictionary<(ushort, ushort), string>
    { [(Vendor, 0x2001)] = "MCHOSE K87", [(Vendor, 0x2004)] = "MCHOSE G98 Pro", [(0x3554, 0xfa09)] = "Compx 2.4 GHz keyboard", [(0x3554, 0xfb40)] = "Compx 2.4 GHz keyboard" };
    /// <summary>mchose_kb.py PLACEHOLDER: receivers that keep a "no reading yet" icon while silent.</summary>
    public static bool HasPlaceholder(ushort vid, ushort pid) => vid == Vendor && pid is 0x2001 or 0x2004;
    /// <summary>mchose_kb.py SHARED: written to only when Windows reports the 20-byte output report.</summary>
    public static bool IsShared(ushort vid, ushort pid) => vid == 0x3554 && pid is 0xfa09 or 0xfb40;
    /// <summary>mchose_kb.py VENDORS, sorted as Python sorts them.</summary>
    public static IReadOnlyList<ushort> Vendors { get; } = Products.Keys.Select(id => id.Vid).Distinct().Order().ToArray();
    /// <summary>mchose_kb.py _key: MCHOSE's own ids keep their original keys.</summary>
    public static string Key(int vid, int pid) => vid == Vendor ? $"mchose_kb:{pid:x4}" : $"mchose_kb:{vid:x4}{pid:x4}";
    public static byte[] Request()
    {
        var result = new byte[20]; result[0] = 0x13; result[1] = 0x4a; result[2] = 1; result[19] = 0x5e; return result;
    }
    /// <summary>#937: the read-only identity query, 13 05 01 00, zeros, additive checksum 19.</summary>
    public static byte[] IdentityRequest()
    {
        var result = new byte[20]; result[0] = 0x13; result[1] = 5; result[2] = 1; result[19] = 0x19; return result;
    }
    public static (int Level, int Flags)? ParseReply(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 20 || reply[0] != 0x13 || reply[1] != 0x4a || reply[2] != 1 || reply[3] != 0) return null;
        int sum = 0; foreach (byte value in reply[..19]) sum += value;
        if ((sum & 0xff) != reply[19] || reply[5] > 100) return null;
        return (reply[5], reply[6]);
    }
    private static bool Checksum(ReadOnlySpan<byte> reply)
    {
        int sum = 0; foreach (byte value in reply[..19]) sum += value; return (sum & 0xff) == reply[19];
    }
    /// <summary>#937: the six model bytes (5-10) of an identity reply 13 05 01 00 .., or null; an all-zero model is no answer.</summary>
    public static byte[]? ParseIdentity(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 20 || reply[0] != 0x13 || reply[1] != 5 || reply[2] != 1 || reply[3] != 0 || !Checksum(reply)) return null;
        var model = reply[5..11].ToArray(); return model.Any(b => b != 0) ? model : null;
    }
    /// <summary>#937: the K673 Pro's model bytes in its identity reply.</summary>
    public static bool IsK673(ReadOnlySpan<byte> model) => model.SequenceEqual(K673Model);
    private static ReadOnlySpan<byte> K673Model => [3, 0, 0, 0, 0, 0xba];
    private static ReadOnlySpan<byte> K673BatteryPrefix => [0x13, 0x0a, 1, 0, 4, 5];
    /// <summary>#937: a K673 battery notification 13 0A 01 00 04 05 LL FF .. SS: (level 0-100, flags byte); other
    /// 0A subtypes, bad checksums and levels over 100 are null.</summary>
    public static (int Level, int Flags)? ParseK673Battery(ReadOnlySpan<byte> reply)
    {
        if (reply.Length != 20 || !reply[..6].SequenceEqual(K673BatteryPrefix) || !Checksum(reply) || reply[6] > 100) return null;
        return (reply[6], reply[7]);
    }
    /// <summary>#937: bit 0x10 of the flags byte is cable power (01 on battery, 11 / 10 with the cable).</summary>
    public static bool K673Cable(int flags) => (flags & 0x10) != 0;
    public static bool? ParseCharging(int flags) => ((flags >> 4) & 15) switch { 0 => false, 1 => true, _ => null };
    private static bool IsIo(Exception error) => error is IOException or ArgumentException or Win32Exception;
    /// <summary>#937: an FA09 control the sources ask the identity query on (interface 1 FF02:0002 is checked by the
    /// caller, the 20-byte output report by the shared-id gate): the receiver's product string must be
    /// "2.4G Wireless Receiver".</summary>
    private static bool K673Candidate(HidDeviceInfo info) => info.VendorId == 0x3554 && info.ProductId == 0xfa09 &&
        string.Equals(info.Product?.Trim(), "2.4G Wireless Receiver", StringComparison.OrdinalIgnoreCase);
    /// <summary>#937: the receiver's keyboard collections (0001:0006; the reporter's receiver has one on interface 0
    /// and one on interface 1), whose Raw Input activity lets a K673 query go out.</summary>
    private static bool K673Keyboard(HidDeviceInfo info) => info.UsagePage == 1 && info.Usage == 6 && K673Candidate(info);
    private IKeyboardActivityGate Gate
    {
        get
        {
            lock (lifecycle)
            {
                ObjectDisposedException.ThrowIf(disposed, this); gate ??= new KeyboardActivityGate(monotonic);
                if (!subscribed) { gate.Wake += OnWake; subscribed = true; }
                return gate;
            }
        }
    }
    private void OnWake() => Volatile.Write(ref woke, true);
    private void EndSession() { session++; Volatile.Write(ref woke, false); }
    /// <summary>#937: true while the keyboard on an FA09 receiver was used within the last 10 s. The listener stays
    /// on between polls while a K673 Pro (or a receiver that may be one) is plugged in, so typing between polls counts.</summary>
    private bool Typing(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token)
    {
        var watch = Gate; consulted = true;
        var paths = infos.Where(K673Keyboard).Select(info => info.Path).ToArray();
        string watched = string.Join("\n", paths.Select(KeyboardActivityGate.Normalize).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal));
        // #967 review: a changed path set ends the session (Configure forgets the old paths' activity, but not this
        // provider's pending wake). The wake goes before Configure: one raised after it comes from a key on the new paths.
        // The first configuration ends nothing (no path was configured before it, so no key could have raised a wake).
        if (watched != gatePaths) { if (gatePaths is not null) EndSession(); gatePaths = watched; }
        watch.Configure(paths); token.ThrowIfCancellationRequested();
        bool started = watch.Start(token); gateStarted = true;
        // #967 review: without a running listener no key can be seen, so the session ends and a wake from before it
        // goes too: the recovered listener lets a query out only after a new key.
        if (!started) EndSession();
        token.ThrowIfCancellationRequested();
        return started && (watch.Active() || Volatile.Read(ref woke));
    }
    /// <summary>#967 review: turning the type off stops ordinary polls, but the Raw Input listener this reader keeps open
    /// between polls would keep listening. Close it now and forget the keyboard's paths, activity and wake floor
    /// (Configure([]) before Close, which alone keeps them); the held K673 levels go under the poll gate (Forget), when a
    /// poll in flight ends or at the first poll after the type is turned on again. Flag first, then close: a cancelled
    /// poll that restarts the listener after this close still sees the flag when it ends. The per-path wire-safety
    /// state (a verified K673 Pro identity, an unanswered 13 4A, a 13 4A that answered) is kept: turning the type on
    /// again must not cost a K673 Pro another 13 4A and its link; a receiver that left meanwhile is dropped at the first
    /// poll that no longer lists its path, as before.</summary>
    public void TurnedOff()
    {
        Interlocked.Exchange(ref forget, 1); Volatile.Write(ref woke, false);
        IKeyboardActivityGate? listener; lock (lifecycle) listener = disposed ? null : gate;
        if (listener is not null) StopListening(listener);
    }
    private static void StopListening(IKeyboardActivityGate listener) { listener.Configure([]); listener.Close(); }
    private void Forget()
    {
        if (Interlocked.Exchange(ref forget, 0) == 0) return;
        k673Last.Clear(); EndSession(); gatePaths = null; gateStarted = false;
        IKeyboardActivityGate? listener; lock (lifecycle) listener = disposed ? null : gate;
        if (listener is not null) StopListening(listener);
    }
    private static string Paused => "    K673 queries paused: waiting for keyboard activity";
    public Task<(int Level, int Flags)?> ReadAsync(byte[] path, CancellationToken token = default) => Guarded(() => ReadCore(path, token), token);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => PollCore(cancellationToken), cancellationToken);
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            Forget();
            var snapshot = new Dictionary<string, (int Level, string Name)>(retained, StringComparer.Ordinal);
            var k673Snapshot = new Dictionary<string, (int Level, int Flags, double When)>(k673Last, StringComparer.Ordinal);
            held = false; identitySent = false; bool wokeSnapshot = Volatile.Read(ref woke); int sessionSnapshot = session;
            try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
            catch (OperationCanceledException)
            {
                // #967 review: only the published levels (and the wake floor a level set) are rolled back. What went out on
                // the wire can't be undone, so the per-path safety state stays as the cancelled poll left it: a 13 4A that
                // got no reply keeps the path held (or the next idle poll would send it again and drop a K673's link), a
                // verified K673 identity stays verified (never sent 13 4A again; it is kept as soon as the reply is parsed,
                // so a poll cancelled while ReadK673 still waits for the battery notification keeps it too), a 13 4A that
                // answered keeps its path ungated, and the identity query's 30 s floor keeps counting from the query that went
                // out (k673Asked is set before the write).
                retained.Clear(); foreach (var pair in snapshot) retained.Add(pair.Key, pair.Value);
                k673Last.Clear(); foreach (var pair in k673Snapshot) k673Last.Add(pair.Key, pair.Value);
                if (held) try { gate?.Hold(0); } catch (Exception error) when (error is not OperationCanceledException) { }
                // A wake comes back only if no identity query used it and its listener session is still the same one.
                if (wokeSnapshot && !identitySent && session == sessionSnapshot) Volatile.Write(ref woke, true);
                throw;
            }
        }
        finally { try { Forget(); } finally { pollGate.Release(); } }
    }
    private IReadOnlyList<DeviceStatus> PollCore(CancellationToken token)
    {
        diagnostics.Clear(); consulted = false; var infos = new List<HidDeviceInfo>();
        foreach (ushort vendor in Vendors)
        {
            token.ThrowIfCancellationRequested();
            try { infos.AddRange(transport.Enumerate(vendor)); }
            catch (Exception error) when (error is not OperationCanceledException) { diagnostics.Add($"enumerate {vendor:x4}: " + error.Message); }
        }
        token.ThrowIfCancellationRequested(); var result = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        var k673Paths = new HashSet<string>(StringComparer.Ordinal);
        foreach (var info in infos)
        {
            token.ThrowIfCancellationRequested();
            if (!Products.TryGetValue((info.VendorId, info.ProductId), out string? name) ||
                info.UsagePage != 0xff02 || info.Usage != 2 || info.InterfaceNumber != 1) continue;
            string key = Key(info.VendorId, info.ProductId); if (seen.Contains(key)) continue;
            if (IsShared(info.VendorId, info.ProductId) && compx.OutputLength(info.Path, token) is var length && length != ReportSize)
            {
                diagnostics.Add($"[MCHOSE-KB] {info.VendorId:x4}:{info.ProductId:x4} output={(length?.ToString() ?? "None")} is not the {ReportSize}-byte report; not an MCHOSE receiver, nothing sent");
                continue;
            }
            bool k673Candidate = K673Candidate(info); string path = Convert.ToHexString(info.Path);
            if (k673Candidate) k673Paths.Add(path);
            if (k673Candidate && identities.TryGetValue(path, out var identity) && identity.K673)
            {
                // #937: a receiver whose identity reply named a K673 Pro gets the identity query only, never 13 4A, and
                // only while the keyboard is used, at most every 5 minutes after a level and 30 s after a miss.
                diagnostics.Add($"[MCHOSE-KB] {info.VendorId:x4}:{info.ProductId:x4} {K673Name}: identity query only (13 05)");
                bool typing = Typing(infos, token); double now = monotonic();
                if (k673Last.TryGetValue(path, out var last) && now - last.When is >= 0 and < K673RetrySeconds)
                {
                    diagnostics.Add($"    cached: next K673 query after the 5-minute interval ({last.Level}% from {now - last.When:0} s ago)");
                    // #967 review: drawn like the live reading (Online), but not a new measurement: PollingPaused keeps it out of
                    // PollingCoordinator's FreshKeys, so history and notifications see only real notifications (the Lofree
                    // Hyzen's held reading does the same).
                    Volatile.Write(ref woke, false); seen.Add(key); result.Add(K673Status(key, last.Level, last.Flags) with { PollingPaused = true }); continue;
                }
                if (!typing) { diagnostics.Add(Paused); continue; }
                if (k673Asked.TryGetValue(path, out double at) && now - at is >= 0 and < K673QueryFloorSeconds)
                {
                    diagnostics.Add($"    last K673 query brought no level; asking again {K673QueryFloorSeconds:0} s after it at the earliest"); continue;
                }
                k673Asked[path] = now; Volatile.Write(ref woke, false);
                if (ReadK673(info, path, key, true, token) is { } known) { seen.Add(key); result.Add(known); }
                continue;
            }
            (int Level, int Flags)? got; string id = $"[MCHOSE-KB] {info.VendorId:x4}:{info.ProductId:x4}";
            if (k673Candidate && fourAHeld.TryGetValue(path, out double lastFourA))
            {
                // #937 test build 3: this path's 13 4A went unanswered and its model is still unknown. A K673 Pro drops its
                // link on every 13 4A, so none goes out while the keyboard is idle; once it is in use the identity query
                // comes first, and only when that goes unanswered (a keyboard without it) 13 4A, at most every 30 s.
                if (!Typing(infos, token))
                {
                    diagnostics.Add($"{id} 13 4A not repeated: no reply last time; waiting for keyboard activity to identify the keyboard");
                    diagnostics.Add(Paused); continue;
                }
                double askedAt = monotonic();
                if (!identities.TryGetValue(path, out var before) || askedAt >= before.RetryAt)
                {
                    // #967 review, second round: an identity query whose exchange never finished (its poll was cancelled before a
                    // reply, or the write failed) left no RetryAt, only k673Asked. The next one waits out the 30 s floor
                    // from it, and no 13 4A goes out instead: the model is still unknown and the answer may have been a K673's.
                    if (k673Asked.TryGetValue(path, out double previous) && askedAt - previous is >= 0 and < K673QueryFloorSeconds)
                    {
                        diagnostics.Add($"{id} 13 4A not repeated: the identity query {askedAt - previous:0} s ago got no complete answer; asking it again {K673QueryFloorSeconds:0} s after it at the earliest");
                        continue;
                    }
                    diagnostics.Add($"{id} 13 4A not repeated: no reply last time; asking the read-only identity query (13 05)");
                    k673Asked[path] = askedAt; Volatile.Write(ref woke, false);
                    if (ReadK673(info, path, key, false, token) is { } found) { seen.Add(key); result.Add(found); continue; }
                    // Identified (a K673 Pro, or another model whose 13 4A starts at the next poll), or the write failed.
                    if (!identities.TryGetValue(path, out var after) || after.K673 || after.RetryAt <= askedAt || double.IsPositiveInfinity(after.RetryAt)) continue;
                }
                double now = monotonic();
                if (now - lastFourA is >= 0 and < K673QueryFloorSeconds)
                {
                    diagnostics.Add($"{id} 13 4A not repeated: no identity reply; 13 4A again {K673QueryFloorSeconds:0} s after the last one at the earliest ({now - lastFourA:0} s ago)");
                    continue;
                }
                diagnostics.Add($"{id} no identity reply while the keyboard is in use; trying 13 4A (at most every {K673QueryFloorSeconds:0} s)");
                fourAHeld[path] = now; got = ReadCore(info.Path, token);
                if (got is null) { diagnostics.Add("    no reply to 13 4A either; not repeated before the keyboard is in use again"); continue; }
            }
            else
            {
                // #967 review: an FA09 candidate whose 13 4A never answered and whose model is unknown is held from the moment
                // its 13 4A goes out, so a poll cancelled after that write (a later device, the poll deadline) still leaves it
                // held: the next idle poll sends no 13 4A. A reply below lifts it again.
                bool mayHold = k673Candidate && !fourAAnswered.Contains(path) && !(identities.TryGetValue(path, out var prior) && double.IsPositiveInfinity(prior.RetryAt));
                got = ReadCore(info.Path, token, mayHold ? () => fourAHeld[path] = monotonic() : null);
                if (got is null)
                {
                    bool otherModel = identities.TryGetValue(path, out var asked) && double.IsPositiveInfinity(asked.RetryAt);
                    if (k673Candidate && !otherModel && !fourAAnswered.Contains(path))
                    {
                        // #937 test build 3: one unanswered 13 4A holds it on this path (see the held branch above).
                        fourAHeld[path] = monotonic();
                        diagnostics.Add($"{id} no reply to 13 4A; 13 4A not repeated until the keyboard is identified or in use");
                    }
                    if (k673Candidate && (asked is null || monotonic() >= asked.RetryAt))
                    {
                        // #937: the identity query after a silent 13 4A waits for typing.
                        if (!Typing(infos, token))
                        {
                            diagnostics.Add($"{id} no reply to 13 4A; the identity query (13 05) waits for keyboard activity");
                            diagnostics.Add(Paused); continue;
                        }
                        diagnostics.Add($"{id} no reply to 13 4A; asking the read-only identity query (13 05)");
                        k673Asked[path] = monotonic(); Volatile.Write(ref woke, false);
                        if (ReadK673(info, path, key, false, token) is { } found) { seen.Add(key); result.Add(found); }
                    }
                    continue;
                }
            }
            // #937: a 13 4A that answers keeps this path on the ungated 13 4A (G75 Pro / AULA).
            if (k673Candidate) { fourAHeld.Remove(path); fourAAnswered.Add(path); }
            token.ThrowIfCancellationRequested(); bool? charging = ParseCharging(got.Value.Flags);
            seen.Add(key); retained[key] = (got.Value.Level, name);
            result.Add(new(key, name, got.Value.Level, charging ?? false, true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: charging.HasValue));
            diagnostics.Add($"  -> {key}: {got.Value.Level}% (flags 0x{got.Value.Flags:x2})");
        }
        // #937: a receiver that left (unplugged, or another USB path) starts over.
        foreach (string gone in identities.Keys.Concat(fourAHeld.Keys).Concat(fourAAnswered).Where(path => !k673Paths.Contains(path)).Distinct().ToArray())
        { identities.Remove(gone); k673Last.Remove(gone); k673Asked.Remove(gone); fourAHeld.Remove(gone); fourAAnswered.Remove(gone); }
        // #937: no FA09 path needed the keyboard activity this poll (unplugged, another model, or a silent receiver
        // waiting out its 5 minutes): stop listening and forget the activity until one does.
        if (gateStarted && !consulted && gate is { } listener) { StopListening(listener); gateStarted = false; gatePaths = null; EndSession(); }
        // Python intentionally adds offline statuses only when NO model answered.
        // Its ASLEEP_KEEP constant is not used; the per-model level cache is indefinite.
        // Only MCHOSE's own receivers get a placeholder; the shared Compx one keeps a known level.
        if (seen.Count == 0)
        foreach (var (vid, pid) in infos.Select(info => (info.VendorId, info.ProductId)).Where(Products.ContainsKey).Distinct().Order())
        {
            string key = Key(vid, pid);
            if (retained.TryGetValue(key, out var saved)) result.Add(new(key, saved.Name, saved.Level, false, false, Name, Kind: "keyboard", WakeOnInput: true));
            else if (HasPlaceholder(vid, pid)) result.Add(new(key, Products[(vid, pid)], null, false, false, Name, Kind: "keyboard", WakeOnInput: true));
        }
        token.ThrowIfCancellationRequested(); return result;
    }
    /// <summary>#937: one identity query on an FA09 control, then its frames for up to 1.25 s (0.55 s while the model is
    /// unknown and nothing identified it yet). Identity and battery frames may come in either order; a battery
    /// notification counts only from a receiver identified as a K673 Pro (now or on an earlier poll). The caller
    /// decides whether a query may go out (keyboard activity, 5-minute and 30 s intervals).</summary>
    private DeviceStatus? ReadK673(HidDeviceInfo info, string path, string key, bool known, CancellationToken token)
    {
        IHidDevice? device = null; byte[]? model = null; (int Level, int Flags)? battery = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = transport.OpenPath(info.Path); token.ThrowIfCancellationRequested();
            try { device.SetNonBlocking(true); } catch (Exception error) when (error is not OperationCanceledException) { }
            try
            {
                identitySent = true; int sent = device.Write(IdentityRequest()); token.ThrowIfCancellationRequested();
                if (sent != 20) { diagnostics.Add($"    identity write refused/short ({sent})"); return null; }
            }
            catch (Exception error) when (IsIo(error)) { diagnostics.Add("    identity write: " + error.Message); return null; }
            double start = monotonic();
            while (true)
            {
                token.ThrowIfCancellationRequested(); double elapsed = monotonic() - start;
                bool k673 = known || (model is not null && IsK673(model));
                if (elapsed >= K673ReadSeconds || (!k673 && elapsed >= IdentifySeconds) || (k673 && battery is not null)) break;
                byte[] reply;
                try { reply = device.Read(20, 100); }
                catch (Exception error) when (IsIo(error)) { break; }
                // #967 review, second round: what the identity reply says is per-path wire-safety state, kept the moment it
                // is parsed and before the next cancellation point. Held only in `model` until after this loop, a poll
                // cancelled while waiting for the battery notification lost a K673 Pro's identity, and a later silent
                // identity query could then let the disconnecting 13 4A out again. Only the level stays local.
                if (ParseIdentity(reply) is { } named) { model = named; Identified(path, named); if (!IsK673(named)) break; }
                token.ThrowIfCancellationRequested(); if (reply.Length == 0) continue;
                if (ParseK673Battery(reply) is { } level) battery = level;
            }
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("    open/read: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
        token.ThrowIfCancellationRequested(); double now = monotonic();
        if (model is not null && !IsK673(model))
        {
            k673Last.Remove(path);
            diagnostics.Add($"    identity {Convert.ToHexString(model)}: not a K673 Pro; only 13 4A from now on");
            return null;
        }
        if (model is null && !known)
        {
            identities[path] = new(false, now + K673RetrySeconds);
            diagnostics.Add($"    no identity reply; asked again in {K673RetrySeconds:0} s at the earliest");
            return null;
        }
        if (model is not null && !known) diagnostics.Add($"    identity {Convert.ToHexString(model)}: {K673Name}");
        if (battery is { } reading)
        {
            k673Last[path] = (reading.Level, reading.Flags, now); retained[key] = (reading.Level, K673Name);
            // Not asked again for 5 minutes; Hold keeps the activity gate's wake floor in step.
            Gate.Hold(K673RetrySeconds); held = true;
            diagnostics.Add($"  -> {key}: {reading.Level}% (K673 battery notification, flags 0x{reading.Flags:x2})");
            return K673Status(key, reading.Level, reading.Flags);
        }
        // The keyboard pushes its battery notification after most identity requests, not all of them. A level younger
        // than 5 minutes is never asked for again, so a miss shows the last level greyed, like a silent keyboard.
        diagnostics.Add(model is null ? "    no answer (asleep, or out of range)" : "    identity answered without a battery notification");
        return null;
    }
    /// <summary>#967 review, second round: records what an identity reply named, at once. A K673 Pro is never sent 13 4A
    /// again (asked the identity query only); another model goes back to the ungated 13 4A. Either way the path's hold
    /// after an unanswered 13 4A ends.</summary>
    private void Identified(string path, ReadOnlySpan<byte> model)
    {
        identities[path] = new(IsK673(model), double.PositiveInfinity); fourAHeld.Remove(path);
    }
    private DeviceStatus K673Status(string key, int level, int flags) =>
        new(key, K673Name, level, K673Cable(flags), true, Name, Kind: "keyboard", WakeOnInput: true, ChargingKnown: true);
    public void Dispose()
    {
        IKeyboardActivityGate? owned;
        lock (lifecycle)
        {
            if (disposed) return; disposed = true; owned = ownsGate ? gate : null;
            if (subscribed && gate is not null) { gate.Wake -= OnWake; subscribed = false; }
        }
        owned?.Dispose();
    }
    /// <summary>writing (#967 review) runs just before each 13 4A goes out, so a cancelled poll can't forget that one did.</summary>
    private (int Level, int Flags)? ReadCore(byte[] path, CancellationToken token, Action? writing = null)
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
                    writing?.Invoke(); int sent = device.Write(Request()); token.ThrowIfCancellationRequested();
                    if (sent != 20) { diagnostics.Add($"    write refused/short ({sent})"); return null; }
                }
                catch (Exception error) when (IsIo(error)) { diagnostics.Add("    write: " + error.Message); return null; }
                double deadline = clock.UnixSeconds + .15;
                while (clock.UnixSeconds < deadline)
                {
                    token.ThrowIfCancellationRequested(); byte[] reply;
                    try { reply = device.Read(20, 100); }
                    catch (Exception error) when (IsIo(error)) { break; }
                    token.ThrowIfCancellationRequested(); if (reply.Length == 0) continue;
                    var parsed = ParseReply(reply); if (parsed is not null) return parsed;
                }
            }
            return null;
        }
        catch (Exception error) when (IsIo(error)) { diagnostics.Add("    open/read: " + error.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch (Exception) { } }
    }
}
