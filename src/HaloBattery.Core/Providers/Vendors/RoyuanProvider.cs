using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/royuan.py + test_device_560_royuan.py. Protocol-only
// reference dniminenn/sharkfin docs/PROTOCOL.md: receiver F7/bit7 status.
// No GPL implementation copied. Cable presence is the source's only charge signal.
// 3151:5038 (Python 9014ea0c/e156980b/86ba0acb): EPOMAKER Driver v4 3.2.22 lists it as a
// "dongle" on FFFF:0002 / interface 2 and its ___dongleCheck24GStatusByF7 sends the same
// 0xF7 feature report, so the request below is unchanged. Each receiver is its own
// keyboard with its own key, name and kept level. 3151:5030 is the 5038 keyboard on its
// cable (4fffcaa2, 39312776); while it charges there its level is not shown or kept
// (aeff0f47, 7d70547c, 49058bfe).
// The same reply also carries the receiver's mouse slot (RongyuanSlots); a mouse paired to one of
// these receivers gets its own row under "royuan:<pid>:mouse" once it has been seen online. The
// keyboard row, its key, requests and retries are unchanged. The mouse row reads one receiver's own
// reply only (RongyuanSlotMemory.Owner: the receiver it was last read from while listed, else the
// first FFFF:0002 collection, interface 2 first), never another same-id receiver's, so its level,
// path and name belong to one physical receiver. Its kept (greyed) level is dropped when the
// receiver leaves an enumeration that worked. The receiver holding the mouse row is asked in every
// poll it is listed, also when another same-id receiver answered the keyboard read first (one more
// receiver query, up to three exchanges when its keyboard doesn't answer); the keyboard row still comes from the first receiver that answers.
public sealed class RoyuanProvider : IDeviceProvider
{
    public const ushort VendorId = 0x3151, ProductId = 0x4011, CablePid = 0x4015, EpomakerPid = 0x5038, EpomakerCablePid = 0x5030;
    public const string DeviceKey = "royuan:4011", DeviceName = "ROYUAN 2.4G keyboard", EpomakerName = "Epomaker 2.4G keyboard";
    // royuan.py PIDS / CABLE_PIDS / NAMES, in Python's polling order.
    public static IReadOnlyList<ushort> ProductIds { get; } = [ProductId, EpomakerPid];
    public static ushort CableOf(ushort pid) => pid == ProductId ? CablePid : pid == EpomakerPid ? EpomakerCablePid : throw new ArgumentOutOfRangeException(nameof(pid));
    public static string NameOf(ushort pid) => pid == ProductId ? DeviceName : pid == EpomakerPid ? EpomakerName : throw new ArgumentOutOfRangeException(nameof(pid));
    public const string ChargingApprox = "charging (level not reported while charging)", ChargingMessage = "state.charging_level_unknown";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private Dictionary<ushort, (int Level, double When)> last = [];   // per receiver id
    private readonly RongyuanSlotMemory mice = new();
    private byte[]? lastReply;
    private readonly Dictionary<string, byte[]> receiverReplies = new(StringComparer.Ordinal);   // this poll's last reply per receiver path
    private readonly HashSet<string> askedReceivers = new(StringComparer.Ordinal);   // receiver paths queried for this id this poll
    public string Name => "royuan";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public RoyuanProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public (int Level, double When)? SnapshotLast(ushort pid = ProductId) => last.TryGetValue(pid, out var value) ? value : null;
    public static byte[] StatusRequest() { var r = new byte[65]; r[1] = 0xf7; r[8] = 8; return r; }
    public static (int Level, bool Online)? ParseStatus(ReadOnlySpan<byte> r)
    {
        ReadOnlySpan<byte> frame;
        if (r.Length >= 65 && r[0] == 0) frame = r.Slice(1, 64); else if (r.Length >= 64) frame = r[..64]; else return null;
        if (frame[6] is not (1 or 3) || frame[1] is < 1 or > 100) return null;
        return (frame[1], frame[3] == 0);
    }
    public static DeviceStatus Status(int? level, bool online, bool charging = false, bool chargingKnown = false) => Status(ProductId, level, online, charging, chargingKnown);
    /// <summary>royuan.py RoyuanProvider._status: note = charging with the level deliberately not shown.</summary>
    public static DeviceStatus Status(ushort pid, int? level, bool online, bool charging = false, bool chargingKnown = false, bool note = false) =>
        new($"royuan:{pid:x4}", NameOf(pid), level, charging, online, "royuan", Kind: "keyboard", ChargingKnown: chargingKnown,
            Approx: note ? ChargingApprox : "", UiMessage: note ? ChargingMessage : "");
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private int? Kept(ushort pid, CancellationToken token) { token.ThrowIfCancellationRequested(); if (!last.TryGetValue(pid, out var old)) return null; double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return now - old.When < 300 ? old.Level : null; }
    public int? KeptLevel(ushort pid = ProductId, CancellationToken cancellationToken = default)
    { gate.Wait(cancellationToken); try { return Kept(pid, cancellationToken); } finally { gate.Release(); } }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = new Dictionary<ushort, (int Level, double When)>(last); var miceBefore = mice.Snapshot();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last = before; mice.Restore(miceBefore); throw; } finally { gate.Release(); }
    }
    public Task<(int Level, bool Online)?> QueryAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => Query(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, bool Online)?> Query(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null; lastReply = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            for (int attempt = 0; attempt < 3; attempt++)
            {
                try
                {
                    token.ThrowIfCancellationRequested();
                    try { dev.SendFeatureReport(StatusRequest()); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
                    token.ThrowIfCancellationRequested();
                }
                catch (Exception e) when (IsIo(e)) { diagnostics.Add("    send: " + e.Message); return null; }
                token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(.02), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] reply;
                try { token.ThrowIfCancellationRequested(); reply = dev.GetFeatureReport(0, 65); token.ThrowIfCancellationRequested(); }
                catch (Exception e) when (IsIo(e)) { continue; }
                if (reply.Length != 0) lastReply = reply;
                if (ParseStatus(reply) is { } parsed) { diagnostics.Add($"    answer (attempt {attempt + 1}): " + Convert.ToHexString(reply.AsSpan(0, Math.Min(12, reply.Length)))); return parsed; }
            }
            diagnostics.Add("    no 0xF7 answer"); return null;
        }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        // royuan.py poll: each receiver has its own cable id (4015 for 4011, 5030 for 5038).
        var present = infos.Select(d => d.ProductId).ToHashSet();
        var output = new List<DeviceStatus>();
        foreach (ushort pid in ProductIds)
        {
            var mine = infos.Where(d => d.ProductId == pid && d.UsagePage == 0xffff && d.Usage == 2).ToArray();
            ushort cable = CableOf(pid); bool onCable = present.Contains(cable);
            if (onCable) diagnostics.Add($"[ROYUAN] cable keyboard {cable:x4} is present");
            if (mine.Length > 0)
            {
                receiverReplies.Clear(); askedReceivers.Clear(); output.Add(await PollReceiver(pid, mine, onCable, token).ConfigureAwait(false));
                await AskMouseHolder(pid, mine, token).ConfigureAwait(false);
                if (MouseRow(pid, mine, token) is { } mouse) output.Add(mouse);
            }
            else
            {
                mice.Forget(k => k == $"royuan:{pid:x4}:mouse");   // receiver gone: its kept mouse level too
                if (onCable && (pid == ProductId || Kept(pid, token) is not null))
                {
                    // 5030 is a wired board often used without its receiver: show it only while a
                    // recent level from that receiver is kept, not as a permanent charging icon.
                    diagnostics.Add("  no receiver status; the keyboard is on its cable");
                    output.Add(Status(pid, Kept(pid, token), true, true, true));
                }
            }
        }
        return output;
    }
    private async Task<DeviceStatus> PollReceiver(ushort pid, HidDeviceInfo[] mine, bool onCable, CancellationToken token)
    {
        // the configuration collection sits on interface 2; Python's sort is stable
        foreach (var d in mine.OrderBy(d => d.InterfaceNumber != 2))
        {
            diagnostics.Add($"[ROYUAN] pid={d.ProductId:x4} iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            askedReceivers.Add(Convert.ToHexString(d.Path));
            var got = await Query(d.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (lastReply is not null) receiverReplies[Convert.ToHexString(d.Path)] = lastReply; if (got is not { } reading) continue;
            if (onCable)
            {
                // A charging cell reads high and a wired keyboard is offline to its receiver:
                // only the confirmed 4011 receiver keeps showing (and keeping) that level.
                int? shown = pid == ProductId ? reading.Level : null;
                if (reading.Online && shown is not null) { double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[pid] = (reading.Level, when); }
                diagnostics.Add($"  -> {reading.Level}% on its USB cable" + (shown is not null ? "" : " (not shown while charging)"));
                return Status(pid, shown, true, true, true, note: shown is null);
            }
            if (reading.Online) { double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[pid] = (reading.Level, when); diagnostics.Add($"  -> {reading.Level}%"); return Status(pid, reading.Level, true); }
            int? kept = Kept(pid, token); diagnostics.Add("  keyboard offline (switched off or out of range)"); return Status(pid, kept, false);
        }
        diagnostics.Add("  no 0xF7 answer");
        return onCable ? Status(pid, Kept(pid, token), true, true, true) : Status(pid, Kept(pid, token), false);
    }
    /// <summary>The receiver holding the mouse row is asked even when another same-id receiver answered
    /// the keyboard read first (its keyboard level is not used), so a mouse on an attached receiver does
    /// not go grey behind it. No kept mouse, or its receiver already asked: nothing more is sent.</summary>
    private async Task AskMouseHolder(ushort pid, HidDeviceInfo[] mine, CancellationToken token)
    {
        var listed = mine.OrderBy(d => d.InterfaceNumber != 2).ToArray();
        if (mice.Holder($"royuan:{pid:x4}:mouse", listed.Select(d => Convert.ToHexString(d.Path)).ToArray()) is not { } holder || !askedReceivers.Add(holder)) return;
        diagnostics.Add($"[ROYUAN] pid={pid:x4}: asking the receiver that holds the mouse row");
        await Query(listed.First(d => Convert.ToHexString(d.Path) == holder).Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (lastReply is not null) receiverReplies[holder] = lastReply;
    }
    /// <summary>The 64-byte payload form gets its report-id byte back, so both forms index alike.</summary>
    private static byte[]? WithReportId(byte[]? r) => r is null ? null : r.Length >= 65 && r[0] == 0 ? r : r.Length >= 64 ? [0, .. r.AsSpan(0, 64)] : null;
    /// <summary>The mouse slot of one receiver's own last reply this poll (the receiver the row was last
    /// read from while it is listed, else the first one): no row until a mouse has been seen online
    /// there. Another same-id receiver's reply never fills it.</summary>
    private DeviceStatus? MouseRow(ushort pid, HidDeviceInfo[] mine, CancellationToken token)
    {
        string key = $"royuan:{pid:x4}:mouse"; var listed = mine.OrderBy(d => d.InterfaceNumber != 2).ToArray();
        string path = mice.Owner(key, listed.Select(d => Convert.ToHexString(d.Path)).ToArray()); var receiver = listed.First(d => Convert.ToHexString(d.Path) == path);
        var reply = WithReportId(receiverReplies.GetValueOrDefault(path)); int? level = reply is null ? null : RongyuanSlots.OnlineLevel(reply, RongyuanSlots.Mouse);
        if (level is not null) diagnostics.Add($"  mouse slot -> {level}%");
        string name = RongyuanSlots.SlotName(receiver.Product, RongyuanSlots.Mouse);
        return mice.Row(key, path, name, RongyuanSlots.Mouse, "royuan", level, () => { token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return now; });
    }
}
