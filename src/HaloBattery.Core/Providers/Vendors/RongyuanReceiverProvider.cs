using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>Rongyuan (RY) 2.4 GHz receivers of many brands (Attack Shark, Akko, MonsGeek and
/// others), each read for both the keyboard and the mouse it may carry.
/// Source: qu1ncky/BatteryTray src/providers/rongyuan.rs @0d0cb99 (MIT; facts only, no code
/// taken), whose id lists come from the ATTACK SHARK web driver (qmk.top). Tested there on two of
/// the receivers Halo already reads through other readers (3151:402D, 3151:5026); every id here is
/// unverified. The seven receivers Halo already reads (ROYUAN 4011/5038, MonsGeek 5026/5006, AJAZZ
/// 402D/5031, AM Infinity 5007) stay with their own readers and are not in these tables.
/// Exchange, on interface 2 vendor collection FFFF:0002 only: SetFeature report 0
/// `00 F7 00 ...` zero filled to the collection's feature length (65 when unknown), 20 ms, then
/// GetFeature report 0. A reply whose bytes [2]-[6] are all zero is the receiver not having filled
/// it yet: asked again, three times in all. Both slots come from that one reply
/// (<see cref="RongyuanSlots"/>), each with its own key "rongyuan:vvvv:pppp:keyboard|mouse".
/// Wired mice (<see cref="WiredMice"/>) have no battery query: they are never opened, only seen in
/// the enumeration. Their presence counts only as the observed handoff of a receiver's mouse: the
/// wired id's collection appears (same vendor id, absent while that slot last answered online) in
/// the poll the slot goes offline or the next one, and it is the only such newcomer. Then the
/// receiver's mouse row shows charging with no level (a charging cell reads high, and the cable
/// gives no level) until the slot answers again, the wired mouse leaves, or the receiver leaves or
/// changes path. Any other wired mouse gets no row: the same ids cover wired-only mice.
/// A kept (greyed) slot level belongs to the receiver path it was read from: a same-id receiver at
/// another path does not show it, and a receiver missing from an enumeration that worked loses its
/// kept levels (<see cref="RongyuanSlotMemory"/>).</summary>
public sealed class RongyuanReceiverProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, ushort[]> Receivers { get; } = new Dictionary<ushort, ushort[]>
    {
        [0x0db0] = [0x197e, 0x8e9a],
        [0x145f] = [0x0376, 0x038d],
        [0x14a5] = [0xc045],
        [0x25aa] = [0x2008, 0x4008, 0x4018],
        [0x3151] = [0x4014, 0x4017, 0x4021, 0x4027, 0x4038, 0x5008, 0x5020, 0x502b, 0x5037, 0x503d, 0x503f, 0x5040, 0x5042, 0x5045, 0x504b, 0x504e, 0x5050, 0x5052, 0x5055, 0x505a],
        [0x342d] = [0xe3e0, 0xe3e1, 0xe3e2, 0xe3e6, 0xe3e7, 0xe3e8, 0xe3f5, 0xe3f6, 0xe3f7, 0xe3fb, 0xe3fc, 0xe3fd],
        [0x347a] = [0xa302, 0xa305],
        [0x374a] = [0xa205, 0xa217, 0xa220, 0xa223, 0xa226, 0xa229, 0xa234, 0xa237, 0xa251, 0xa263, 0xa268, 0xa311, 0xa314, 0xa319, 0xa322, 0xa329, 0xa355],
        [0x379a] = [0x1804, 0x1807],
        [0x38a9] = [0x0002],
        [0x38ee] = [0x0000, 0x0002, 0x0004, 0x0039],
        [0x391d] = [0x1a04, 0x1a08, 0x1a0e, 0x1a13, 0x1a25, 0x1a2b, 0x1a34, 0x2017, 0x2a05],
        [0x39ab] = [0x7000, 0x7003, 0x7006, 0x7007, 0x7008, 0x7009],
    };
    public static IReadOnlyDictionary<ushort, ushort[]> WiredMice { get; } = new Dictionary<ushort, ushort[]>
    {
        [0x25aa] = [0x4005, 0x4006, 0x4007, 0x4019],
        [0x3151] = [0x400b, 0x4026, 0x402a, 0x5032, 0x5035, 0x503a, 0x5043, 0x5058],
        [0x347a] = [0xa301, 0xa304],
        [0x374a] = [0xa310, 0xa313, 0xa318, 0xa321, 0xa328, 0xa354],
        [0x379a] = [0x3357],
        [0x38a9] = [0x0019, 0x0021],
        [0x38ee] = [0x0038],
        [0x391d] = [0x1004, 0x1008, 0x100f, 0x1015, 0x1028, 0x102f, 0x103a],
        [0x39ab] = [0x6001, 0x6003, 0x6007, 0x6009],
    };
    public static IReadOnlyList<ushort> VendorIds { get; } = Receivers.Keys.Union(WiredMice.Keys).Order().ToArray();
    public const int DefaultLength = 65, Attempts = 3;
    public const double AttemptDelaySeconds = .02;
    public const string ChargingApprox = "charging (level not reported while charging)", ChargingMessage = "state.charging_level_unknown";
    private sealed record Link(string ReceiverPath, long Poll, IReadOnlySet<string> Cables, bool Decided = false);
    private sealed record Fold(string Cable, string ReceiverPath);
    private sealed record State(long Poll, IReadOnlyDictionary<string, Link> Online, IReadOnlyDictionary<string, Fold> Folds);
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly IGenericHidReportCaps? caps;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly RongyuanSlotMemory slots = new();
    private State state = new(0, new Dictionary<string, Link>(), new Dictionary<string, Fold>());
    /// <summary>Shares the ROYUAN toggle: ROYUAN is the Rongyuan platform's own brand.</summary>
    public string Name => "royuan";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public RongyuanReceiverProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null)
    {
        this.transport = transport ?? throw new ArgumentNullException(nameof(transport)); this.clock = clock ?? new SystemClock();
        this.caps = caps ?? (transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null);
    }
    public static bool IsReceiver(ushort vid, ushort pid) => Receivers.TryGetValue(vid, out var pids) && pids.Contains(pid);
    public static bool IsWiredMouse(ushort vid, ushort pid) => WiredMice.TryGetValue(vid, out var pids) && pids.Contains(pid);
    private static bool IsControl(HidDeviceInfo d) => d.InterfaceNumber == 2 && d.UsagePage == 0xffff && d.Usage == 2;
    public static byte[] MakeRequest(int length) { var r = new byte[length]; r[1] = 0xf7; return r; }
    /// <summary>A reply the receiver has filled: report id 0, at least 8 bytes, something in [2]-[6].</summary>
    public static bool IsFilled(ReadOnlySpan<byte> r) => r.Length >= 8 && r[0] == 0 && (r[2] | r[3] | r[4] | r[5] | r[6]) != 0;
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = state; var slotsBefore = slots.Snapshot();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { state = before; slots.Restore(slotsBefore); throw; } finally { gate.Release(); }
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or System.ComponentModel.Win32Exception;
    private int? RequestLength(HidDeviceInfo d, CancellationToken token)
    {
        if (caps is null) return DefaultLength;
        HidReportLengths? lengths; token.ThrowIfCancellationRequested();
        try { lengths = caps.Get(d.Path); } catch (Exception e) when (e is not OperationCanceledException) { lengths = null; }
        token.ThrowIfCancellationRequested();
        return lengths?.Feature switch { null or 0 => DefaultLength, < 8 => null, > 4096 => DefaultLength, int feature => feature };
    }
    private async Task<byte[]?> Query(HidDeviceInfo d, CancellationToken token)
    {
        if (RequestLength(d, token) is not int length) { diagnostics.Add("    feature report too short: nothing sent"); return null; }
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int attempt = 0; attempt < Attempts; attempt++)
            {
                int sent;
                try { token.ThrowIfCancellationRequested(); sent = dev.SendFeatureReport(MakeRequest(length)); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    send: " + e.Message); return null; }
                if (sent < 0) { diagnostics.Add($"    send refused ({sent})"); return null; }
                await clock.DelayAsync(TimeSpan.FromSeconds(AttemptDelaySeconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.GetFeatureReport(0, length); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read: " + e.Message); continue; }
                if (IsFilled(reply)) { diagnostics.Add($"    answer (attempt {attempt + 1}): " + VendorHid.Hex(reply, 12)); return reply; }
            }
            diagnostics.Add("    no 0xF7 answer"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch (Exception e) when (e is not OperationCanceledException) { } }
    }
    private static string PathKey(HidDeviceInfo d) => Convert.ToHexString(d.Path);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); long poll = state.Poll + 1;
        var receivers = new List<HidDeviceInfo>(); var cables = new List<HidDeviceInfo>(); var failed = new HashSet<string>(StringComparer.Ordinal);
        foreach (ushort vid in VendorIds)
        {
            IReadOnlyList<HidDeviceInfo> infos;
            try { token.ThrowIfCancellationRequested(); infos = transport.Enumerate(vid); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add($"enumerate {vid:x4}: " + e.Message); failed.Add($"{vid:x4}"); continue; }
            foreach (var d in infos)
            {
                if (d.VendorId != vid || !IsControl(d)) continue;
                if (IsReceiver(d.VendorId, d.ProductId)) receivers.Add(d);
                else if (IsWiredMouse(d.VendorId, d.ProductId)) { cables.Add(d); diagnostics.Add($"[Rongyuan] wired mouse {d.VendorId:x4}:{d.ProductId:x4} present (no battery query; presence only)"); }
            }
        }
        var cablePaths = cables.Select(PathKey).ToHashSet(StringComparer.Ordinal);
        var online = new Dictionary<string, Link>(state.Online, StringComparer.Ordinal); var folds = new Dictionary<string, Fold>(state.Folds, StringComparer.Ordinal);
        var output = new List<DeviceStatus>(); var keys = new HashSet<string>(StringComparer.Ordinal);
        var mice = new List<(string Key, string Name, HidDeviceInfo Receiver, int? Level)>();
        double Now() { token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return now; }
        foreach (var d in receivers)
        {
            string key = $"rongyuan:{d.VendorId:x4}:{d.ProductId:x4}";
            if (!keys.Add(key)) { diagnostics.Add($"[Rongyuan] {d.VendorId:x4}:{d.ProductId:x4}: a second receiver with this id is not read (one key per id)"); continue; }
            diagnostics.Add($"[Rongyuan] {d.VendorId:x4}:{d.ProductId:x4} product='{d.Product}'");
            byte[]? reply = await Query(d, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            int? keyboard = reply is null ? null : RongyuanSlots.OnlineLevel(reply, RongyuanSlots.Keyboard), mouse = reply is null ? null : RongyuanSlots.OnlineLevel(reply, RongyuanSlots.Mouse);
            if (keyboard is not null) diagnostics.Add($"    keyboard slot -> {keyboard}%");
            if (mouse is not null) diagnostics.Add($"    mouse slot -> {mouse}%");
            if (slots.Row(key + ":keyboard", PathKey(d), RongyuanSlots.SlotName(d.Product, RongyuanSlots.Keyboard), RongyuanSlots.Keyboard, Name, keyboard, Now) is { } row) output.Add(row);
            string mouseKey = key + ":mouse"; mice.Add((mouseKey, RongyuanSlots.SlotName(d.Product, RongyuanSlots.Mouse), d, mouse));
            if (mouse is not null)
            {
                online[mouseKey] = new(PathKey(d), poll, cables.Where(c => c.VendorId == d.VendorId).Select(PathKey).ToHashSet(StringComparer.Ordinal));
                if (folds.Remove(mouseKey)) diagnostics.Add($"    {mouseKey}: answers again; the wired handoff ends");
            }
        }
        // A receiver an enumeration that worked no longer lists loses its kept slot levels, so another
        // receiver with its id is not shown them later, even in the same port (same path). A failed
        // enumeration proves nothing: those are kept. Keys: "rongyuan:vvvv:pppp:slot".
        slots.Forget(k => k.Split(':') is [_, string vid, _, _] && !failed.Contains(vid) && !keys.Contains(k[..k.LastIndexOf(':')]));
        // A handoff lasts only while its wired mouse and the same receiver path stay present.
        foreach (var (key, fold) in folds.ToArray())
        {
            bool receiverHere = mice.Any(m => m.Key == key && PathKey(m.Receiver) == fold.ReceiverPath);
            if (cablePaths.Contains(fold.Cable) && receiverHere) continue;
            folds.Remove(key); diagnostics.Add($"    {key}: " + (receiverHere ? "the wired mouse left; the handoff ends" : "its receiver left or changed path; the handoff ends"));
        }
        // Each offline slot decides once, in the poll it went offline or the next one.
        var fresh = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (var m in mice)
        {
            if (m.Level is not null || folds.ContainsKey(m.Key) || !online.TryGetValue(m.Key, out var link) || link.Decided || link.ReceiverPath != PathKey(m.Receiver)) continue;
            long age = poll - link.Poll;
            if (age > 2) { online[m.Key] = link with { Decided = true }; continue; }
            var newcomers = cables.Where(c => c.VendorId == m.Receiver.VendorId).Select(PathKey).Where(p => !link.Cables.Contains(p) && !folds.Values.Any(f => f.Cable == p)).ToList();
            if (newcomers.Count != 0) fresh[m.Key] = newcomers;
        }
        foreach (var (key, newcomers) in fresh)
        {
            bool shared = newcomers.Any(p => fresh.Any(other => other.Key != key && other.Value.Contains(p)));
            var receiver = mice.First(m => m.Key == key).Receiver;
            if (newcomers.Count == 1 && !shared) { folds[key] = new(newcomers[0], PathKey(receiver)); diagnostics.Add($"    {key}: a wired mouse appeared as this slot went offline; shown as charging on its cable"); }
            else diagnostics.Add($"    {key}: {newcomers.Count} new wired mice{(shared ? " (also new to another receiver)" : "")}; no handoff");
            online[key] = online[key] with { Decided = true };
        }
        foreach (var m in mice)
        {
            if (folds.ContainsKey(m.Key)) output.Add(new(m.Key, m.Name, null, true, true, Name, ChargingApprox, Kind: RongyuanSlots.Mouse, ChargingKnown: true, UiMessage: ChargingMessage));
            else if (slots.Row(m.Key, PathKey(m.Receiver), m.Name, RongyuanSlots.Mouse, Name, m.Level, Now) is { } row) output.Add(row);
        }
        token.ThrowIfCancellationRequested(); state = new(poll, online, folds); return output;
    }
}
