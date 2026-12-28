using System.ComponentModel;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

public sealed partial class CorsairProvider : IDeviceProvider
{
    private readonly IHidTransport transport;
    private readonly IGenericHidReportCaps? reportCaps;
    private readonly Func<double> monotonicSeconds;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    // #729: the device each Slipstream v2 receiver (by HID path) last named, so the same device on its own
    // cable can keep the receiver's icon while the receiver is silent. Dropped when the receiver is gone.
    // #729: the device the Slipstream v2 receiver at a path last named, and in which poll.
    private readonly Dictionary<string, (ushort Pid, long Poll)> slipstreamPaired = new(StringComparer.Ordinal);
    // #729 follow-up: the last level the Slipstream v2 receiver at Path answered (with the name, kind and product id
    // it was shown with, and when, in monotonic seconds), kept greyed while that receiver gives no level.
    private (string Path, int Level, ushort? Pid, string Name, string Kind, double At)? slipstreamHeld;
    // #860 review: per cable path, the poll it was first seen, whether it took the receiver's icon (null until
    // its first answer decides it) and the receiver path it took it from.
    private readonly Dictionary<string, (long Seen, bool? Fold, string? Receiver)> slipstreamCables = new(StringComparer.Ordinal);
    // #860 review: per cable path, its own key while it stays plugged in. The first cable of a model has
    // corsair:<pid>; another cable of the same model plugged in at the same time gets corsair:<pid>:2, :3, ...
    private readonly Dictionary<string, (string Key, int Slot)> slipstreamCableKeys = new(StringComparer.Ordinal);

    /// <summary>The cable path's key, kept while it stays plugged in: the lowest slot no other plugged-in cable of
    /// the same model holds (1 = corsair:&lt;pid&gt;, n = corsair:&lt;pid&gt;:n).</summary>
    private string CableKey(string cablePath, ushort pid)
    {
        if (slipstreamCableKeys.TryGetValue(cablePath, out var mine)) return mine.Key;
        string baseKey = $"corsair:{pid:x4}";
        var taken = slipstreamCableKeys.Values.Where(v => v.Key == baseKey || v.Key.StartsWith(baseKey + ":", StringComparison.Ordinal))
            .Select(v => v.Slot).ToHashSet();
        int slot = 1; while (taken.Contains(slot)) slot++;
        var assigned = (slot == 1 ? baseKey : $"{baseKey}:{slot}", slot);
        slipstreamCableKeys[cablePath] = assigned;
        return assigned.Item1;
    }
    private long slipstreamPoll;
    public string Name => "corsair";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public CorsairProvider(IHidTransport transport, IClock? clock = null,
        IGenericHidReportCaps? reportCaps = null, Func<double>? monotonicSeconds = null, bool? nativeWriteErrorsAsNegative = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport;
        // Python halo/hid_transport.py:665-679 maps native write OSError to -1.
        // Frozen HidApiNative exposes it as IOException. Only a known native
        // backend (or explicit registry capability) gets that normalization. An
        // opaque caller-supplied cache may wrap a raw fake; never infer its inner
        // transport or change raw injected exception semantics. No caps query,
        // reflection or message-based error classification is involved.
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.monotonicSeconds = monotonicSeconds ?? (clock is null or SystemClock
            ? () => System.Diagnostics.Stopwatch.GetTimestamp() / (double)System.Diagnostics.Stopwatch.Frequency
            : () => clock.UnixSeconds);
        this.reportCaps = reportCaps ?? (transport is HidApiNative or HidEnumerationCache ? new GenericWindowsReportCaps() : null);
    }
    private double Now() => monotonicSeconds();
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private void Note(string line) => diagnostics.Add(line);
    private static string Hex(ReadOnlySpan<byte> bytes, int limit = 64) => string.Join(" ", bytes[..Math.Min(bytes.Length, limit)].ToArray().Select(value => value.ToString("x2")));
    private static byte[] Read(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var r = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return r; }
    private int Write(IHidDevice dev, byte[] frame, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        int n;
        try { n = dev.Write(frame); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { n = -1; }
        token.ThrowIfCancellationRequested();
        return n;
    }
    private void Close(IHidDevice? dev)
    { if (dev is not null) try { dev.Dispose(); } catch (Exception e) { Note("  close: " + e.Message); } }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false);
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) =>
        Guarded(() => PollCore(false, cancellationToken), cancellationToken);
    // Never called from PollAsync or from an ambient HALO_PROBE variable. This
    // separate diagnostic capability can audibly change receiver/headset mode.
    public Task<IReadOnlyList<DeviceStatus>> PollDiagnosticAsync(bool allowSoftwareModeWrites, CancellationToken cancellationToken = default)
    {
        if (!allowSoftwareModeWrites) throw new InvalidOperationException("Corsair diagnostic software-mode writes require explicit consent.");
        return Guarded(() => PollCore(true, cancellationToken), cancellationToken);
    }
    public Task<byte[]?> QueryLegacyAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QueryLegacy(path, false, cancellationToken), cancellationToken);
    public Task<(int Level, bool? Charging)?> QueryBragiAsync(byte[] path, double deadline, int pid, CancellationToken cancellationToken = default) => Guarded(() => QueryBragi(path, deadline, pid, false, cancellationToken) is { } got ? (got.Level, got.Charging) : ((int Level, bool? Charging)?)null, cancellationToken);
    public Task<(int Level, bool? Charging)?> QuerySabreV3Async(byte[] path, int pid, CancellationToken cancellationToken = default) => Guarded(() => QuerySabreV3(path, pid, cancellationToken), cancellationToken);
    public Task<(int Level, bool Charging)?> QueryVoidAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QueryVoid(path, cancellationToken), cancellationToken);
    public Task<int?> QueryHs80UsbAsync(IReadOnlyList<HidDeviceInfo> infos, int target = 8, CancellationToken cancellationToken = default) => Guarded(() => QueryHs80Usb(infos, target, cancellationToken), cancellationToken);

    private IReadOnlyList<DeviceStatus> PollCore(bool diagnostic, CancellationToken token)
    {
        diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(VendorId); }
        catch (Exception e) when (e is not OperationCanceledException) { Note("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var result = new List<DeviceStatus>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        bool Seen(HidDeviceInfo i) => seen.Contains(Convert.ToHexString(i.Path));
        void Mark(HidDeviceInfo i) => seen.Add(Convert.ToHexString(i.Path));
        var usb = infos.Where(i => i.ProductId == 0x0a69).ToArray();
        bool cable = infos.Any(i => i.ProductId is 0x0a69 or 0x0a6a); bool hs80Found = false;
        if (usb.Length != 0 && QueryHs80Usb(usb, 8, token) is int usbLevel)
        { result.Add(new("corsair:hs80", "Corsair HS80 RGB Wireless", usbLevel, true, true, Name, Kind: "headset")); hs80Found = true; }
        var receiver = infos.Where(i => i.ProductId == 0x0a6b).ToArray();
        if (receiver.Length != 0 && !hs80Found && QueryHs80Usb(receiver, 9, token) is int receiverLevel)
        { result.Add(new("corsair:hs80", "Corsair HS80 RGB Wireless", receiverLevel, cable, true, Name, Kind: "headset")); hs80Found = true; }
        if (cable && !hs80Found) result.Add(new("corsair:hs80", "Corsair HS80 RGB Wireless", null, true, true, Name, Kind: "headset"));
        // 0A73: another HS80 RGB Wireless receiver id (BatteryTray src/providers/headset.rs @0d0cb99, MIT; OpenLinkHub
        // devices.go lists it as a headset dongle). Read like 0A6B (target 09 on interface 3) but always asked and
        // under its own key: nothing ties it to the cable ids, so neither the cable reading nor cable presence is
        // folded into it, and its charging stays unknown. Untested there and here.
        var receiver73 = infos.Where(i => i.ProductId == 0x0a73).ToArray();
        if (receiver73.Length != 0 && QueryHs80Usb(receiver73, 9, token) is int level73)
            result.Add(new("corsair:0a73", "Corsair HS80 RGB Wireless", level73, false, true, Name, Kind: "headset", ChargingKnown: false));
        foreach (var (pid, name) in Pids)
        {
            token.ThrowIfCancellationRequested(); var mine = infos.Where(i => i.ProductId == pid && !Seen(i)).ToArray();
            if (mine.Length == 0) continue; var d = Pick(mine, ControlInterface(pid)); if (d is null) continue; Mark(d);
            Note($"[Corsair] pid={pid:x4} '{name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4}");
            if (diagnostic) ProbeCaps(mine, token);
            int? chargeState = null; bool askCharge = HasLegacyCharge(pid);
            var reply = QueryLegacy(d.Path, diagnostic, token, askCharge ? (dev, level, retried) => chargeState = QueryLegacyCharge(dev, level, retried, diagnostic, token) : null);
            if (reply is null && diagnostic) ProbeMatrix(mine, ControlInterface(pid), token);
            if (ParseLevel(reply) is not int level) continue;
            if (!askCharge) { result.Add(new($"corsair:{pid:x4}", name, level, false, true, Name, Kind: "headset")); continue; }
            // State 3 is "full": on the cable and charged. No answer leaves charging unknown.
            result.Add(new($"corsair:{pid:x4}", name, level, chargeState is 1 or 3, true, Name, Kind: "headset",
                ChargingKnown: chargeState is not null, Full: chargeState == 3));
        }
        var sabre = new Dictionary<ushort, (int Level, bool? Charging)>();
        bool sabreCable = infos.Any(i => i.ProductId == 0x2b43);
        foreach (var (pid, name) in SabreV3Pids)
        {
            token.ThrowIfCancellationRequested(); var d = infos.FirstOrDefault(i => i.ProductId == pid && !Seen(i) && i.UsagePage == 0xff42 && i.Usage == 1);
            if (d is null) continue; Mark(d); Note($"[Corsair SABRE v3] pid={pid:x4} '{name}' iface={d.InterfaceNumber}");
            if (QuerySabreV3(d.Path, pid, token) is { } got) sabre[pid] = got;
        }
        if (sabre.Count != 0)
        {
            ushort pid = sabre.ContainsKey(0x2b43) ? (ushort)0x2b43 : sabre.First().Key; var got = sabre[pid];
            bool? charging = got.Charging; if (charging is null && sabreCable) charging = true;
            result.Add(new("corsair:sabre-v3", SabreV3Pids[pid], got.Level, charging ?? false, true, Name,
                Kind: "mouse", Via: pid == 0x2b43 ? "USB cable" : "2.4 GHz receiver", ChargingKnown: charging.HasValue));
        }
        var slip = infos.FirstOrDefault(i => i.ProductId == SlipstreamV2Receiver && !Seen(i) && i.UsagePage == 0xff42 && i.Usage == 1);
        string? slipPath = slip is null ? null : Convert.ToHexString(slip.Path);
        foreach (var gone in slipstreamPaired.Keys.Where(k => k != slipPath).ToArray()) slipstreamPaired.Remove(gone);
        // #729 follow-up: a held level belongs to the receiver path it was read from; unplugged or replaced, it is gone.
        if (slipstreamHeld is { } heldBefore && heldBefore.Path != slipPath) slipstreamHeld = null;
        ushort? slipAnswered = null; bool slipSilent = false; long slipPoll = ++slipstreamPoll;
        int holdNoteAt = -1; string holdNote = "";
        if (slip is not null)
        {
            token.ThrowIfCancellationRequested(); Mark(slip); Note($"[Corsair Slipstream v2] pid=2b1b iface={slip.InterfaceNumber}");
            if (QuerySlipstreamV2(slip.Path, token, out var notALevel) is { } got)
            {
                var (name, kind) = got.Pid is ushort p && SlipstreamV2Devices.TryGetValue(p, out var known) ? known : (SlipstreamV2Unknown, "");
                Note("  paired product id: " + (got.Pid is ushort id ? id.ToString("x4") : "not answered"));
                if (got.Pid is ushort named) { slipstreamPaired[slipPath!] = (named, slipPoll); slipAnswered = named; }
                // A same-model device on USB is not evidence that this one is charging (#860 review: it can be
                // a second keyboard), so the receiver's own charge answer is all that counts.
                bool? charging = got.Charging;
                result.Add(new("corsair:2b1b", name, got.Level, charging ?? false, true, Name, Kind: kind, Via: "2.4 GHz receiver", ChargingKnown: charging.HasValue));
                slipstreamHeld = (slipPath!, got.Level, got.Pid, name, kind, Now());
            }
            else
            {
                // The hold below never makes the receiver count as answering: the cable rules see it silent, as before.
                slipSilent = true; holdNoteAt = diagnostics.Count;
                holdNote = notALevel is { } zero ? $"  battery: answered {zero.Value} (byte 1 = {zero.Byte1:x2}), not a level" : "  battery: no level from the receiver";
            }
        }
        // #729: the device itself on its USB cable, always read and shown on its own icon (#860 review: the
        // product id names the model, not the keyboard, so a cable next to an answering receiver can be a second
        // one). It takes the receiver's icon only on the handoff seen in the reporter's files, decided once per
        // cable path at its first answer: the receiver at the same path named this model in an earlier poll (at
        // most 2 polls before the cable appeared), is silent now, and no other cable of that model is plugged in.
        // The claim belongs to the receiver path it was taken from, and ends for good when that receiver answers
        // or goes away (also when another receiver, silent or not, takes its place) while the cable stays.
        // Several cables of one model each keep their own stable key (CableKey).
        var wires = infos.Where(i => SlipstreamV2Devices.ContainsKey(i.ProductId) && !Seen(i) && i.UsagePage == 0xff42 && i.Usage == 1)
            .OrderBy(w => Convert.ToHexString(w.Path), StringComparer.Ordinal).ToArray();
        var cablePaths = wires.Select(w => Convert.ToHexString(w.Path)).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in slipstreamCables.Keys.Where(p => !cablePaths.Contains(p)).ToArray()) slipstreamCables.Remove(gone);
        foreach (var gone in slipstreamCableKeys.Keys.Where(p => !cablePaths.Contains(p)).ToArray()) slipstreamCableKeys.Remove(gone);
        var cableModelsRead = new HashSet<ushort>(); bool receiverIconTaken = false;
        foreach (var wire in wires)
        {
            token.ThrowIfCancellationRequested(); Mark(wire);
            string cablePath = Convert.ToHexString(wire.Path);
            string ownKey = CableKey(cablePath, wire.ProductId);
            (long Seen, bool? Fold, string? Receiver) held = slipstreamCables.TryGetValue(cablePath, out var known) ? known : (slipPoll, null, null);
            bool alone = wires.Count(w => w.ProductId == wire.ProductId) == 1;
            if (held.Fold == true && (!slipSilent || !alone || held.Receiver != slipPath))
            { held = (held.Seen, false, null); Note("  the receiver answered, left or was replaced, or another cable came: this cable keeps its own icon from now on"); }
            slipstreamCables[cablePath] = held;
            Note($"[Corsair Slipstream v2 cable] pid={wire.ProductId:x4} iface={wire.InterfaceNumber}");
            if (QuerySlipstreamCable(wire.Path, token) is not { } wired) continue;
            cableModelsRead.Add(wire.ProductId);
            if (held.Fold is null)
            {
                bool handoff = alone && slipSilent && slipstreamPaired.TryGetValue(slipPath!, out var named) && named.Pid == wire.ProductId
                    && named.Poll < held.Seen && held.Seen - named.Poll <= 2;
                held = (held.Seen, handoff, handoff ? slipPath : null); slipstreamCables[cablePath] = held;
            }
            var (name, kind) = SlipstreamV2Devices[wire.ProductId];
            bool folded = held.Fold == true;
            if (folded) { receiverIconTaken = true; Note("  shown on the receiver's icon: the receiver went silent as this cable appeared, and it last named this device"); }
            int slot = slipstreamCableKeys[cablePath].Slot;
            result.Add(new(folded ? "corsair:2b1b" : ownKey, folded || slot == 1 ? name : $"{name} ({slot})", wired.Level, wired.Charging ?? false, true, Name,
                Kind: kind, Via: "USB cable", ChargingKnown: wired.Charging.HasValue));
        }
        // #729 follow-up: the receiver at the same path answered a level earlier and gives none now (the reporter's idle
        // VANGUARD 96: status 0, value 0), while the keyboard still types. Its last level stays on the receiver's icon,
        // greyed as asleep (last known value), not charging, for as long as that receiver stays plugged in; a level
        // answer makes it live again. Only a cable that took the receiver's icon through the handoff above replaces it
        // (its reading is newer, and the held level is forgotten). #956 review: a cable of the same model that keeps its
        // own icon (known separate, a late cable, or one whose identity its first answer hasn't decided yet) can be a
        // second keyboard, so the product id alone never erases the receiver's level: the greyed row stays next to it,
        // also after that cable is unplugged. The cost: one keyboard moved to its cable without the recognised handoff
        // shows the receiver's greyed copy next to its live cable row.
        if (holdNoteAt >= 0)
        {
            string why;
            if (slipstreamHeld is not { } held) why = "; no earlier level from this receiver to keep";
            else if (receiverIconTaken)
            { slipstreamHeld = null; why = "; not kept: the cable took the receiver's icon, and its reading is newer"; }
            else
            {
                result.Add(new("corsair:2b1b", held.Name, held.Level, false, false, Name, Kind: held.Kind, Via: "2.4 GHz receiver",
                    WakeOnInput: true, ChargingKnown: false, Asleep: true));
                why = $"; keeping {held.Level}% greyed (last answered {(int)((Now() - held.At) / 60)} min ago)";
                if (held.Pid is ushort model && cableModelsRead.Contains(model)) why += "; a cable of that model is on its own icon, not taken as this keyboard";
            }
            diagnostics.Insert(holdNoteAt, holdNote + why);
        }
        var found = new Dictionary<string, (int Level, bool Charging, bool Known, string Name, string Kind)>(StringComparer.Ordinal);
        var slots = new List<DeviceStatus>();
        var present = infos.Select(i => Convert.ToHexString(i.Path)).ToHashSet(StringComparer.Ordinal);
        foreach (var gone in hubSlots.Keys.Where(path => !present.Contains(path)).ToArray()) hubSlots.Remove(gone);
        foreach (var (pid, name) in BragiPids)
        {
            if (pid == 0x1ba6 && found.ContainsKey(BragiKey(0x1bb5))) continue;
            token.ThrowIfCancellationRequested(); var mine = infos.Where(i => i.ProductId == pid && !Seen(i)).ToArray(); if (mine.Length == 0) continue;
            Note($"[Corsair bragi] pid={pid:x4} '{name}'"); double deadline = Now() + 7;
            bool hub = IsSlipstreamHub(pid), slotsRead = false; ushort? child = null;
            foreach (var d in PickBragi(mine))
            {
                token.ThrowIfCancellationRequested(); if (Now() >= deadline) { Note("  (the read budget is spent; the remaining collections are skipped)"); break; }
                Mark(d);
                // A SLIPSTREAM receiver's other slots are read once per poll, on the first collection asked.
                Action<IHidDevice, bool>? after = hub && !slotsRead ? (dev, answered) => { slotsRead = true; child = ReadHubSlots(dev, pid, d.Path, answered, slots, token); } : null;
                var got = QueryBragi(d.Path, deadline, pid, diagnostic, token, after); if (got is null) continue;
                // Slot 1 keeps the receiver's key; with a known product id it is named after the device itself.
                var (shown, kind) = child is ushort c && BragiModel(c) is { } model ? model : (name, BragiKind(pid));
                string key = BragiKey(pid); bool charge = got.Value.Charging ?? false;
                // An ambiguous charge answer (the same frame as a level answer, see BragiCharge) shows as charging not known.
                if (!found.TryGetValue(key, out var old) || charge && !old.Charging) found[key] = (got.Value.Level, charge, !got.Value.ChargeAmbiguous, shown, kind);
                break;
            }
        }
        foreach (var (key, got) in found) result.Add(new(key, got.Name, got.Level, got.Charging, true, Name, Kind: got.Kind, ChargingKnown: got.Known));
        result.AddRange(slots);
        foreach (var (pid, model) in BragiCables)
        {
            token.ThrowIfCancellationRequested(); var mine = infos.Where(i => i.ProductId == pid && !Seen(i)).ToArray(); if (mine.Length == 0) continue;
            Note($"[Corsair bragi cable] pid={pid:x4} '{model.Name}'");
            foreach (var d in PickBragi(mine))
            {
                token.ThrowIfCancellationRequested(); Mark(d);
                if (QueryBragiCable(d.Path, pid, token) is { } status) { result.Add(status); break; }
            }
        }
        foreach (var (pid, name) in VoidPids)
        {
            var vend = infos.Where(i => i.ProductId == pid && !Seen(i) && i.UsagePage == 0xffc5 && i.Usage == 1).OrderBy(i => i.InterfaceNumber);
            foreach (var d in vend)
            {
                token.ThrowIfCancellationRequested(); Mark(d); var got = QueryVoid(d.Path, token); if (got is null) continue;
                result.Add(new($"corsair:void:{pid:x4}", name, got.Value.Level, got.Value.Charging, true, Name, Kind: "headset")); break;
            }
        }
        foreach (ushort pid in VoidFamilyPids)
        {
            var vend = infos.Where(i => i.ProductId == pid && !Seen(i) && i.UsagePage == 0xffc5 && i.Usage == 1).OrderBy(i => i.InterfaceNumber);
            foreach (var d in vend)
            {
                token.ThrowIfCancellationRequested(); Mark(d); Note($"[Corsair] pid={pid:x4} Void family iface={d.InterfaceNumber}");
                var got = QueryVoid(d.Path, token); if (got is null) continue;
                string name = d.Product?.Trim() is { Length: > 0 } product ? product : VoidFamilyName;
                result.Add(new($"corsair:void:{pid:x4}", name, got.Value.Level, got.Value.Charging, true, Name, Kind: "headset")); break;
            }
        }
        token.ThrowIfCancellationRequested(); return result;
    }

    private int? QueryHs80Usb(IReadOnlyList<HidDeviceInfo> infos, int target, CancellationToken token)
    {
        var collections = infos.Where(i => i.InterfaceNumber == 3 && i.UsagePage == 0xff42).OrderBy(i => i.Usage == 1 ? 0 : 1).ThenBy(i => i.Usage);
        foreach (var d in collections)
        {
            IHidDevice? dev = null;
            try
            {
                token.ThrowIfCancellationRequested(); dev = transport.OpenPath(d.Path); token.ThrowIfCancellationRequested(); Drain(dev, false, token);
                byte[] request = Hs80UsbRequest(target); if (Write(dev, request, token) != request.Length) continue;
                for (int attempt = 0; attempt < 3; attempt++) { var r = Read(dev, 64, 500, token); if (ParseHs80UsbBattery(r, target) is int level) return level; }
            }
            catch (Exception e) when (IsIo(e)) { Note("  HS80 query: " + e.Message); }
            finally { Close(dev); }
        }
        return null;
    }
    private int WriteFrame(IHidDevice dev, byte[] frame, bool diagnostic, CancellationToken token)
    {
        int n = Write(dev, frame[1..], token); if (n < 0) n = Write(dev, frame, token);
        if (diagnostic) Note($"  [w] {frame[2]:x2}/{frame[3]:x2}/{frame[4]:x2} -> {n}"); return n;
    }
    private int WriteLegacy(IHidDevice dev, int endpoint, int sub, int command, bool diagnostic, CancellationToken token) => WriteFrame(dev, MakeRequest(endpoint, sub, command), diagnostic, token);
    private void Drain(IHidDevice dev, bool diagnostic, CancellationToken token, string label = "")
    {
        for (int i = 0; i < 4; i++) { var r = Read(dev, 64, 30, token); if (r.Length == 0) return; if (diagnostic) Note($"  [drain{label}] {Hex(r)}"); }
    }
    private int? QueryLegacyCharge(IHidDevice dev, byte[] level, bool levelRetried, bool diagnostic, CancellationToken token)
    {
        // A failed charge ask must not cost the level that was already read.
        try
        {
            Drain(dev, diagnostic, token, " before charge");
            if (WriteLegacy(dev, 9, 2, 0x10, diagnostic, token) < 0) { Note("  charge: the write was refused"); return null; }
            for (int i = 0; i < 3; i++)
            {
                var r = Read(dev, 64, 500, token); if (r.Length == 0) break;
                Note($"  charge reply: {Hex(r)}"); if (ParseLegacyChargeState(r) is not int state) continue;
                // The 0x10 reply has the level reply's header and no property echo. Only when the level
                // took more than one ask can a level answer still be on its way, and then a repeat of the
                // level frame just read (raw 1-3) is most likely that answer, so it is skipped. After a
                // level answered on the first ask a matching frame is the charge state and is taken.
                // A late level reply with another value can't be told apart and is taken as the state;
                // a real state equal to a retried level is skipped (docs/protocols.md, HS80 MAX v2).
                if (levelRetried && RepeatsLevelReply(r, level)) { Note("  charge: repeats the level reply after a retried level ask, skipped"); continue; }
                return state;
            }
        }
        catch (Exception e) when (IsIo(e)) { Note("  charge query error: " + e.Message); return null; }
        Note("  charge: no usable answer"); return null;
    }
    private byte[]? QueryLegacy(byte[] path, bool diagnostic, CancellationToken token, Action<IHidDevice, byte[], bool>? afterLevel = null)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            if (diagnostic) Listen(dev, token);
            WriteLegacy(dev, 8, 2, 0x13, diagnostic, token); WriteLegacy(dev, 8, 2, 0x12, diagnostic, token);
            Drain(dev, diagnostic, token); int hbSent = WriteLegacy(dev, 9, 2, 0x12, diagnostic, token);
            int hbTimeout = diagnostic ? 3000 : 500; double hbStarted = Now(); var hb = Read(dev, 64, hbTimeout, token);
            if (hb.Length == 0)
            {
                Note(hbSent < 0 ? "  headset heartbeat: the write was refused before it left (nothing was sent)" : "  headset heartbeat: no reply (headset off or asleep)");
                return diagnostic ? ProbeFallback(dev, token) : null;
            }
            if (diagnostic) Note($"  headset heartbeat answered ({(Now() - hbStarted) * 1000:0} ms): {Hex(hb)}");
            Drain(dev, diagnostic, token);
            int[] timeouts = [2000, 4000, 4000];
            for (int attempt = 0; attempt < 3; attempt++)
            {
                WriteLegacy(dev, 9, 2, 15, diagnostic, token); int timeout = diagnostic ? timeouts[attempt] : 500; double t0 = Now();
                var r = Read(dev, 64, timeout, token);
                if (r.Length == 0) { Note($"  attempt {attempt + 1}: no reply"); continue; }
                if (diagnostic) Note($"  attempt {attempt + 1} reply ({(Now() - t0) * 1000:0} ms): {Hex(r)}");
                else Note($"  attempt {attempt + 1} reply: {Hex(r)}");
                if (ParseLevel(r) is not null) { afterLevel?.Invoke(dev, r, attempt > 0); return r; }
                if (diagnostic) Drain(dev, diagnostic, token, " between attempts");
            }
            Note("  no usable level in the replies"); return diagnostic ? ProbeFallback(dev, token) : null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }
    private (int Level, bool Charging)? QueryVoid(byte[] path, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            token.ThrowIfCancellationRequested(); dev = transport.OpenPath(path); token.ThrowIfCancellationRequested();
            byte[][] forms = [VoidRequest(), [.. VoidRequest(), .. new byte[63]]];
            foreach (var form in forms)
            {
                try { Write(dev, form, token); } catch (Exception e) when (IsIo(e)) { Note("  write: " + e.Message); continue; }
                for (int i = 0; i < 3; i++) { var r = Read(dev, 64, 500, token); if (r.Length == 0) break; if (ParseVoid(r) is { } got) return got; }
            }
            return null;
        }
        catch (Exception e) when (IsIo(e)) { Note("  query error: " + e.Message); return null; }
        finally { Close(dev); }
    }
}
