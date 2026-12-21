using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/monsgeek.py + test_device_pr352_monsgeek.py. Named wire
// source: MonsGeek Driver v4 index.bc699543.js ___dongleCheck24GStatusByF7.
// Config FFFF:0002 only, keyboard link/type gate; checksum only gen2 PID5006.
// The same reply also carries the receiver's mouse slot (RongyuanSlots); a mouse paired to one of
// these receivers gets its own row under "monsgeek:<pid>:mouse" once it has been seen online. The
// keyboard row, its key, requests and retries are unchanged. The mouse row reads one receiver's own
// reply only (RongyuanSlotMemory.Owner: the receiver it was last read from while listed, else that
// id's first FFFF:0002 collection), never another same-id receiver's, so its level, path and name
// belong to one physical receiver. Its kept (greyed) level is dropped when that receiver leaves an
// enumeration that worked. The receiver holding the mouse row is asked in every poll it is listed,
// also when another same-id receiver answered the keyboard read first (one more receiver query,
// up to three exchanges when its keyboard doesn't answer); the
// keyboard row still comes from the first receiver that answers.
public sealed class MonsgeekProvider : IDeviceProvider
{
    public static IReadOnlyDictionary<ushort, (string Name, string Kind)> Dongles { get; } = new Dictionary<ushort, (string, string)>
    { [0x5026] = ("MonsGeek FUN60 Pro", "keyboard"), [0x5006] = ("Attack Shark X820 Ultra", "keyboard") };
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, (int Level, string Name, double When)> last = new(StringComparer.Ordinal);
    private readonly RongyuanSlotMemory mice = new();
    private byte[]? lastReply;
    public string Name => "monsgeek";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public MonsgeekProvider(IHidTransport transport, IClock? clock = null, bool? nativeWriteErrorsAsNegative = null)
    { this.transport = transport; this.clock = clock ?? new SystemClock(); this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative; }
    public IReadOnlyDictionary<string, (int Level, string Name, double When)> SnapshotLast() => new Dictionary<string, (int, string, double)>(last, StringComparer.Ordinal);
    public static byte[] MakeRequest(int? pid = null) { var r = new byte[65]; r[1] = 0xf7; if (pid == 0x5006) r[8] = 8; return r; }
    public static (int Level, int Mouse, int Kind)? ParseStatus(ReadOnlySpan<byte> r) => r.Length < 9 || r[7] is not (1 or 3) || r[4] != 0 || r[2] > 100 ? null : (r[2], r[3], r[7]);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Strip(string s) { int first = 0, end = s.Length; static bool Space(char c) => char.IsWhiteSpace(c) || c is >= '\u001c' and <= '\u001f'; while (first < end && Space(s[first])) first++; while (end > first && Space(s[end - 1])) end--; return s[first..end]; }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotLast(); var miceBefore = mice.Snapshot();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last.Clear(); foreach (var item in before) last[item.Key] = item.Value; mice.Restore(miceBefore); throw; } finally { gate.Release(); }
    }
    public Task<(int Level, int Mouse, int Kind)?> QueryAsync(byte[] path, ushort pid, CancellationToken cancellationToken = default) => Guarded(() => Query(path, pid, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<(int Level, int Mouse, int Kind)?> Query(byte[] path, ushort pid, CancellationToken token)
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
                    try { dev.SendFeatureReport(MakeRequest(pid)); } catch (IOException) when (nativeWriteErrorsAsNegative) { }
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
        try { infos = transport.Enumerate(0x3151); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); var output = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        var receivers = new List<(ushort Pid, string Product, string Path, byte[] Raw)>(); var replies = new Dictionary<string, byte[]>(StringComparer.Ordinal);   // by receiver path
        var asked = new HashSet<string>(StringComparer.Ordinal);   // receiver paths queried this poll
        foreach (var d in infos)
        {
            if (d.VendorId != 0x3151 || !Dongles.TryGetValue(d.ProductId, out var model)) continue;
            string product = Strip(d.Product ?? ""), name = product.Length != 0 ? product : model.Name, key = $"monsgeek:{d.ProductId:x4}";
            if (d.UsagePage == 0xffff && d.Usage == 2) receivers.Add((d.ProductId, product, Convert.ToHexString(d.Path), d.Path));
            if (seen.Contains(key) || d.UsagePage != 0xffff || d.Usage != 2) continue;
            diagnostics.Add($"[MonsGeek] pid={d.ProductId:x4} product='{product}' iface={d.InterfaceNumber} usage=ffff:{d.Usage:x4}");
            asked.Add(Convert.ToHexString(d.Path));
            var got = await Query(d.Path, d.ProductId, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (lastReply is not null) replies[Convert.ToHexString(d.Path)] = lastReply; if (got is not { } reading) continue;
            seen.Add(key); diagnostics.Add($"  -> {key}: {reading.Level}% (device type {reading.Kind})");
            double when = clock.UnixSeconds; token.ThrowIfCancellationRequested(); last[key] = (reading.Level, name, when);
            output.Add(new(key, name, reading.Level, false, true, Name, Kind: "keyboard", ChargingKnown: false));
        }
        double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        foreach (var item in last)
        {
            if (seen.Contains(item.Key) || now - item.Value.When >= 300) continue;
            output.Add(new(item.Key, item.Value.Name, item.Value.Level, false, false, Name, Kind: "keyboard", ChargingKnown: false));
        }
        // The mouse slot of one receiver's own last reply (the receiver the row was last read from
        // while it is listed, else the first one with this id): no row until a mouse has been seen
        // online there. Another same-id receiver's reply never fills it. A receiver this (working)
        // enumeration no longer lists loses its kept mouse level. The receiver holding the row is
        // asked even when another one answered the keyboard read first (its keyboard level is not
        // used), so a mouse on an attached receiver does not go grey behind it.
        mice.Forget(k => !receivers.Any(r => k == $"monsgeek:{r.Pid:x4}:mouse"));
        foreach (ushort pid in receivers.Select(r => r.Pid).Distinct().ToArray())
        {
            var listed = receivers.Where(r => r.Pid == pid).ToArray(); var paths = listed.Select(r => r.Path).ToArray();
            if (mice.Holder($"monsgeek:{pid:x4}:mouse", paths) is { } holder && asked.Add(holder))
            {
                diagnostics.Add($"[MonsGeek] pid={pid:x4}: asking the receiver that holds the mouse row");
                await Query(listed.First(r => r.Path == holder).Raw, pid, token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); if (lastReply is not null) replies[holder] = lastReply;
            }
            string path = mice.Owner($"monsgeek:{pid:x4}:mouse", paths);
            string product = listed.First(r => r.Path == path).Product;
            int? level = replies.TryGetValue(path, out var reply) ? RongyuanSlots.OnlineLevel(reply, RongyuanSlots.Mouse) : null;
            if (level is not null) diagnostics.Add($"  -> monsgeek:{pid:x4}:mouse: {level}%");
            if (mice.Row($"monsgeek:{pid:x4}:mouse", path, RongyuanSlots.SlotName(product, RongyuanSlots.Mouse), RongyuanSlots.Mouse, Name, level, () => { token.ThrowIfCancellationRequested(); double at = clock.UnixSeconds; token.ThrowIfCancellationRequested(); return at; }) is { } mouse) output.Add(mouse);
        }
        token.ThrowIfCancellationRequested(); return output;
    }
}
