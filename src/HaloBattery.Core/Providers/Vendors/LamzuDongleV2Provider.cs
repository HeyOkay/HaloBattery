using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// #766: LAMZU's own-vendor (37B0) receivers. LAMZU's web driver
// (www.xvalleyinno.top/LAMZU, Config/env-models.json) lists 37B0:0048 as the 4K/8K
// receiver of every LM20 model (Maya X, Maya M, Maya, Orcus V2, LX11 and Inca V2 (LM20)),
// so the reporter's "LAMZU Orbital 8K Dongle" can't name the mouse and gets its own
// neutral icon. The driver is the same Aurora web driver as WL MOUSE HUB, and the
// receiver has the Maya X's layout (vendor collection ffff:0000 on interface 2), so it is
// read with the Maya X / WLmouse feature exchange (LamzuProvider). Kept apart from
// LamzuProvider so the Maya X's recorded 373E enumeration stays as it is. The LAMZU
// Tachi (37B0:000C) stays with LamzuSwProvider and its hold.
// The same table gives each LM20 model's USB-cable id (PIDWired): Maya X 0044 (the #766
// reporter's "LAMZU Maya X V2", same ffff:0000-on-interface-2 layout), Maya 0050, Maya M 0052,
// Orcus V2 0056, LX11 0058 and Inca V2 005A. A cable is read with the same exchange under its
// own icon (lamzu:37b0<pid>). The dongle is always asked as well. No pairing bytes are known, so
// a cable takes the Orbital icon only on the handoff the #766 reporter saw: the dongle answered,
// then the cable (by its HID path) appeared in the same poll the dongle went silent or the next
// one, and it is the only cable that did. That is evidence, not proof, of pairing. A cable that
// was already plugged in while the dongle answered is another mouse and keeps its own icon when
// the dongle later goes silent (#810 review); so does any cable once the dongle answers next to it.
// The pairing query below (8B) is known only for the 0001/0003 receivers; nobody has sent it to
// 0048, so the Orbital dongle keeps the handoff rule and is never asked it.
//
// qu1ncky/BatteryTray src/providers/devices/compx_page.rs @0d0cb99 (MIT; facts only, ids from the
// same LAMZU model table, untested there): the other 37B0 receivers and cables answer the same 0x83
// exchange. Each id has its own icon (lamzu:37b0<pid>) and its own asleep hold; none takes part in
// the Orbital handoff, and no cable folds into a receiver. The shared receivers 0001 (8K) and 0003
// (1K) also say which mouse they hold: page 00 command 8B, target 01 (the receiver), argument 02,
// answered `a1 00 01 06 00 8b <2 bytes> <vid BE> <pid BE>` with the mouse's cable id (OpenMouse's
// capture of a Paro behind an Aurora receiver, quoted there). That id names the receiver's icon.
// The Tachi's ids stay out: 000C is held (LamzuSwProvider) and 000B / 0005 are the same mouse.
public sealed class LamzuDongleV2Provider(IHidTransport transport, IClock? clock = null) : IDeviceProvider
{
    public const ushort VendorId = 0x37b0, OrbitalDongle = 0x0048;
    public const string OrbitalKey = "lamzu:37b00048";
    public static IReadOnlyDictionary<ushort, string> Lm20Cables { get; } = new Dictionary<ushort, string>
    {
        [0x0044] = "LAMZU Maya X V2 (wired)", [0x0050] = "LAMZU Maya (wired)", [0x0052] = "LAMZU Maya M (wired)",
        [0x0056] = "LAMZU Orcus V2 (wired)", [0x0058] = "LAMZU LX11 (wired)", [0x005a] = "LAMZU Inca V2 (wired)",
    };
    /// <summary>BatteryTray compx_page.rs @0d0cb99: the model behind each other 37B0 id, and whether
    /// the id is the mouse on its cable.</summary>
    public static IReadOnlyDictionary<ushort, (string Model, bool Cable)> AuroraIds { get; } = new Dictionary<ushort, (string, bool)>
    {
        [0x003b] = ("LAMZU Maya X", false), [0x003a] = ("LAMZU Maya X", true), [0x001f] = ("LAMZU Maya X V2", true),
        [0x001e] = ("LAMZU Tachi Lite", false), [0x001c] = ("LAMZU Tachi Lite", true),
        [0x000f] = ("LAMZU Inca", false), [0x0010] = ("LAMZU Inca", false), [0x0009] = ("LAMZU Inca", true),
        [0x0013] = ("LAMZU Maya", false), [0x0015] = ("LAMZU Maya", false), [0x0011] = ("LAMZU Maya", true), [0x003c] = ("LAMZU Maya", true),
        [0x002c] = ("LAMZU Maya M", true),
        [0x000d] = ("LAMZU Paro", false), [0x000e] = ("LAMZU Paro", false), [0x0007] = ("LAMZU Paro", true),
        [0x0019] = ("LAMZU Thorn", false), [0x001b] = ("LAMZU Thorn", false), [0x0017] = ("LAMZU Thorn", true),
        [0x0023] = ("LAMZU Thorn V2", false), [0x0032] = ("LAMZU Thorn V2", false),
        [0x0021] = ("LAMZU Thorn V2", true), [0x0030] = ("LAMZU Thorn V2", true), [0x0040] = ("LAMZU Thorn V2", true),
        [0x0027] = ("LAMZU Atlantis OG Champion", false), [0x0025] = ("LAMZU Atlantis OG Champion", true),
        [0x002b] = ("LAMZU Atlantis Mini", false), [0x002a] = ("LAMZU Atlantis Mini", false), [0x0028] = ("LAMZU Atlantis Mini", true),
        [0x0042] = ("LAMZU Orcus", true), [0x0054] = ("LAMZU Mini", false), [0x0046] = ("LAMZU Mini", true),
    };
    /// <summary>Receivers sold with several models (BatteryTray's shared receivers): a neutral name.</summary>
    public static IReadOnlyDictionary<ushort, string> SharedReceivers { get; } = new Dictionary<ushort, string>
    {
        [0x0001] = "LAMZU mouse (8K receiver)", [0x0003] = "LAMZU mouse (1K receiver)",
        [0x002e] = "LAMZU mouse (receiver)", [0x0036] = "LAMZU mouse (receiver)",
    };
    /// <summary>The shared receivers asked which mouse they hold (the ones the source asks).</summary>
    public static IReadOnlySet<ushort> NamesItsMouse { get; } = new HashSet<ushort> { 0x0001, 0x0003 };
    public static IReadOnlyDictionary<ushort, string> Names { get; } = new Dictionary<ushort, string>(
        new Dictionary<ushort, string> { [OrbitalDongle] = "LAMZU Orbital 8K Dongle" }
            .Concat(Lm20Cables)
            .Concat(AuroraIds.Select(p => KeyValuePair.Create(p.Key, p.Value.Model + (p.Value.Cable ? " (wired)" : " (receiver)"))))
            .Concat(SharedReceivers));
    /// <summary>An LM20 cable, the only cables that can take the Orbital dongle's icon.</summary>
    public static bool IsCable(ushort pid) => Lm20Cables.ContainsKey(pid);
    /// <summary>00 00 00 01 06 00 8b 02: page 00 command 8B to the receiver itself (target 01), six
    /// data bytes wanted, argument 02; report id 0 first, zero-padded to 65 bytes.</summary>
    public static byte[] MakePairedRequest() { var r = new byte[65]; r[3] = 1; r[4] = 6; r[6] = 0x8b; r[7] = 2; return r; }
    /// <summary>The paired mouse's (vid, pid) from a done (a1) 8B answer with at least six data bytes,
    /// with or without the report-id byte; null for anything else (the request reading back, a busy
    /// or refused status, another command or page).</summary>
    public static (ushort Vid, ushort Pid)? ParsePaired(ReadOnlySpan<byte> response)
    {
        var body = response.Length > 0 && response[0] == 0 ? response[1..] : response;
        if (body.Length < 12 || body[0] != 0xa1 || body[4] != 0 || body[5] != 0x8b || body[3] < 6) return null;
        return ((ushort)(body[8] << 8 | body[9]), (ushort)(body[10] << 8 | body[11]));
    }
    /// <summary>The model a paired (vid, pid) names: a LAMZU id from these tables or the Maya X's
    /// 373E ids; null when no table knows it.</summary>
    public static string? PairedModel(ushort vid, ushort pid) =>
        vid == VendorId ? AuroraIds.TryGetValue(pid, out var m) ? m.Model : Lm20Cables.TryGetValue(pid, out var c) ? c[..^" (wired)".Length] : null
        : vid == LamzuProvider.VendorId && LamzuProvider.Pids.ContainsKey(pid) ? LamzuProvider.NameOf(pid) : null;
    // Each id has its own icon; a cable moves onto the Orbital icon only on the handoff (Poll).
    public static string KeyFor(ushort pid) => $"lamzu:37b0{pid:x4}";
    private readonly IClock clock = clock ?? new SystemClock();
    private readonly IHyperXSessionFactory sessions = AuroraHidBackend.Sessions(transport);
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    // From: the id whose reading this is, so a cable moving between its own icon and the Orbital one
    // leaves no greyed copy behind.
    private readonly Dictionary<string, (string Name, int Level, bool Charging, double When, ushort From)> last = new(StringComparer.Ordinal);
    // Handoff evidence, keyed to each device's battery-collection path and committed only at the end of a
    // poll whose enumeration worked: the dongle's path and the poll it last answered in, and per cable the
    // poll it first appeared in and, from its first answer on, whether it is the dongle's mouse.
    private long polls;
    private (string Path, long? Answered)? dongle;
    private Dictionary<string, (long Seen, bool? Handoff)> cables = new(StringComparer.Ordinal);
    // By a shared receiver's battery-collection path: the model its last 8B answer named. A missed
    // answer keeps it; a valid answer naming a mouse no table knows forgets it (a re-pair to an unlisted
    // mouse takes the neutral name back, #830 review), and so does the receiver leaving (or changing
    // path). Committed with the rest.
    private Dictionary<string, string> paired = new(StringComparer.Ordinal);
    public string Name => "lamzu";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public (string Name, int Level, bool Charging, double When)? SnapshotState(string key = OrbitalKey) => last.TryGetValue(key, out var v) ? (v.Name, v.Level, v.Charging, v.When) : null;
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = last.ToArray();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch { last.Clear(); foreach (var (k, v) in before) last[k] = v; throw; } finally { gate.Release(); }
    }
    private async Task<(int Level, bool Charging)?> Read(byte[] path, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            try { device.SendFeatureReport(LamzuProvider.MakeRequest()); }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    send: " + e.Message); return null; }
            token.ThrowIfCancellationRequested();
            for (int attempt = 0; attempt < 10; attempt++)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] response;
                try { response = device.GetFeatureReport(0, 65); }
                catch (Exception e) when (VendorHid.IsIo(e)) { response = []; }
                token.ThrowIfCancellationRequested();
                if (LamzuProvider.ParseFeature(response) is { } result) { diagnostics.Add("    reply: " + VendorHid.Hex(response, 12)); return result; }
                if (attempt == 0 && response.Length > 0) diagnostics.Add("    other reply: " + VendorHid.Hex(response, 12));
            }
            diagnostics.Add("    no a1 reply to request 0x83 (mouse asleep or off)"); return null;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    open: " + e.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
    }
    // One 8B request, then up to five looks 50 ms apart (the source sends it once and looks five times).
    private async Task<(ushort Vid, ushort Pid)?> ReadPaired(byte[] path, CancellationToken token)
    {
        IHyperXSession? device = null;
        try
        {
            token.ThrowIfCancellationRequested(); device = sessions.Open(path); token.ThrowIfCancellationRequested();
            try { device.SendFeatureReport(MakePairedRequest()); }
            catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    paired send: " + e.Message); return null; }
            for (int attempt = 0; attempt < 5; attempt++)
            {
                await clock.DelayAsync(TimeSpan.FromMilliseconds(50), token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
                byte[] response;
                try { response = device.GetFeatureReport(0, 65); }
                catch (Exception e) when (VendorHid.IsIo(e)) { response = []; }
                token.ThrowIfCancellationRequested();
                if (ParsePaired(response) is { } ids) { diagnostics.Add("    paired reply: " + VendorHid.Hex(response, 13)); return ids; }
            }
            diagnostics.Add("    no a1 reply to the paired-mouse request 0x8b"); return null;
        }
        catch (Exception e) when (VendorHid.IsIo(e)) { diagnostics.Add("    paired open: " + e.Message); return null; }
        finally { if (device is not null) try { device.Dispose(); } catch { } }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private async Task<IReadOnlyList<DeviceStatus>> Poll(CancellationToken token)
    {
        diagnostics.Clear(); token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested(); long poll = polls + 1; var groups = infos.Where(d => Names.ContainsKey(d.ProductId)).GroupBy(d => d.ProductId).ToArray();
        if (groups.Length == 0) { polls = poll; dongle = null; cables = new(StringComparer.Ordinal); paired = new(StringComparer.Ordinal); return []; }
        var result = new List<DeviceStatus>(); var answered = new List<(ushort Pid, string Path, int Level, bool Charging)>();
        var seen = new Dictionary<string, (long Seen, bool? Handoff)>(StringComparer.Ordinal); string? donglePath = null; bool dongleSilent = false, dongleAnswered = false;
        var pairedNow = new Dictionary<string, string>(StringComparer.Ordinal); var named = new Dictionary<string, string>(StringComparer.Ordinal);
        // Every id is asked, the dongle too: a cable answering says nothing about the dongle's mouse.
        foreach (var group in groups.OrderBy(g => !IsCable(g.Key)).ThenBy(g => g.Key))
        {
            bool orbital = group.Key == OrbitalDongle || IsCable(group.Key);
            diagnostics.Add($"[Lamzu {(orbital ? "Orbital" : "Aurora")}] pid=37b0:{group.Key:x4} '{(group.First().Product ?? "").Trim()}'");
            var endpoint = LamzuProvider.VendorCollection(group.ToArray()); if (endpoint is null) { diagnostics.Add("  no interface 2 collection with usage page ffff: nothing sent"); continue; }
            string path = Convert.ToHexString(endpoint.Path);
            // Only the Orbital dongle and the LM20 cables take part in the handoff; another receiver is not the dongle.
            if (IsCable(group.Key)) seen[path] = cables.TryGetValue(path, out var known) ? known : (poll, null); else if (group.Key == OrbitalDongle) donglePath = path;
            if (paired.TryGetValue(path, out string? held)) pairedNow[path] = held;
            var reading = await Read(endpoint.Path, token).ConfigureAwait(false); token.ThrowIfCancellationRequested();
            if (reading is { } r)
            {
                answered.Add((group.Key, path, r.Level, r.Charging)); if (group.Key == OrbitalDongle) dongleAnswered = true;
                if (NamesItsMouse.Contains(group.Key) && await ReadPaired(endpoint.Path, token).ConfigureAwait(false) is { } ids)
                {
                    token.ThrowIfCancellationRequested();
                    if (PairedModel(ids.Vid, ids.Pid) is { } model) { pairedNow[path] = model; diagnostics.Add($"    holds {ids.Vid:x4}:{ids.Pid:x4}: {model}"); }
                    // A valid answer naming an unlisted mouse is a re-pair too: the held model is another mouse's.
                    else { pairedNow.Remove(path); diagnostics.Add($"    holds {ids.Vid:x4}:{ids.Pid:x4}, not in the model table: neutral name"); }
                }
                if (pairedNow.TryGetValue(path, out string? model2)) named[path] = model2;
            }
            else if (group.Key == OrbitalDongle) dongleSilent = true;
        }
        // The dongle's last answer counts only while it is the same dongle. A dongle that answers next to a
        // cable, or that left or changed path, ends any cable's claim on its icon.
        long? live = dongle is { } before && before.Path == donglePath ? before.Answered : null;
        if (dongleAnswered || dongle?.Path != donglePath) foreach (var (p, c) in seen.ToArray()) if (c.Handoff == true) seen[p] = (c.Seen, false);
        // The observed handoff (#766): the dongle was answering, then this cable appeared in the poll the dongle
        // went silent or the next one (it was never plugged in while the dongle answered). A cable that was
        // already there while the dongle answered is another mouse (#810 review). Decided once, at the cable's
        // first answer; two such cables at once can't say which one left the dongle, so neither takes it.
        // Every enumerated cable path in that window counts, answered or not (#810 review): a slow cable
        // whose first reply comes a poll later still makes a faster new cable's claim ambiguous.
        var deciding = answered.Where(a => IsCable(a.Pid) && seen[a.Path].Handoff is null).Select(a => a.Path).ToArray();
        var eligible = seen.Where(c => dongleSilent && live is { } l && l < c.Value.Seen && c.Value.Seen - l <= 2).Select(c => c.Key).ToArray();
        bool taken = seen.Values.Any(c => c.Handoff == true);
        foreach (var p in deciding)
        {
            bool handoff = !taken && eligible.Length == 1 && eligible[0] == p; seen[p] = (seen[p].Seen, handoff);
            diagnostics.Add(handoff ? "  a cable appeared as the Orbital dongle went silent: the cable is shown on the dongle's icon"
                : "  a cable answered without a handoff from the Orbital dongle: it keeps its own icon");
        }
        foreach (var (pid, path, level, charging) in answered)
        {
            bool fold = IsCable(pid) && dongleSilent && seen[path].Handoff == true;
            string name = named.TryGetValue(path, out string? model) ? model : Names[pid], key = fold ? OrbitalKey : KeyFor(pid);
            if (IsCable(pid)) { string left = key == OrbitalKey ? KeyFor(pid) : OrbitalKey; if (last.TryGetValue(left, out var gone) && gone.From == pid) last.Remove(left); }
            last[key] = (name, level, charging, clock.UnixSeconds, pid);
            result.Add(new(key, name, level, charging, true, Name, Kind: "mouse"));
        }
        token.ThrowIfCancellationRequested();
        foreach (var key in groups.Select(g => KeyFor(g.Key)).Distinct())
            if (result.All(r => r.Key != key) && last.TryGetValue(key, out var old) && clock.UnixSeconds - old.When < 300)
                result.Add(new(key, old.Name, old.Level, old.Charging, false, Name, Kind: "mouse", Asleep: true));
        polls = poll; cables = seen; paired = pairedNow; dongle = donglePath is null ? null : (donglePath, dongleAnswered ? poll : live);
        return result;
    }
}
