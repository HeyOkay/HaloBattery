using System.ComponentModel;
using System.Globalization;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

// Immutable providers/inphic.py + test_device_pr181_inphic.py/test_pending_pr407.py.
// Named sources INPHIC HUB160 passive40 pushes; blak0p attack-shark-linux X6/R1;
// measured X11163/X3Max228/R1567/Delux407. NEVER write/output/feature/mode requests.
public sealed record InphicSnapshot(IReadOnlyDictionary<ushort, (int? Level, double When)> Last, IReadOnlyDictionary<ushort, bool> Charging,
    IReadOnlyDictionary<ushort, byte[]> Chosen, IReadOnlyDictionary<ushort, string[]> History, IReadOnlyDictionary<ushort, double> Swept, IReadOnlyDictionary<ushort, int> Model,
    IReadOnlyDictionary<ushort, int> Owner, IReadOnlyDictionary<ushort, ushort> CableIcon, IReadOnlySet<ushort> OnCable,
    IReadOnlyDictionary<ushort, (byte[] Frame, byte[] Path)>? LastFrame = null);
public sealed class InphicProvider : IDeviceProvider
{
    // 0x07: an Attack Shark X11 revision on fa60; 0x41: the Inphic IN6 on fa60 and on its
    // charging cable fa41 (#691; Python 9d357b89 aeaa9405 0572a8f2 1fa5683b 5bb55e9e ee4ead0f).
    // 0x30 on fa65: a Delux M900 Pro announcing 03 30 40 01 4f (#741), the model byte also
    // recorded by coderlife-book/delux-m900-pro-battery (MIT) for this receiver.
    private static readonly int[] Fa65Codes = [0x95, 0x90, 0x93, 0x99, 0x3f, 0x30, 0x73, 0x74, 0x08], Fa60Codes = [0x55, 0x10, 0x4e, 0x07, 0x41, 0x24, 0x47];
    /// <summary>Model codes from qu1ncky/BatteryTray src/providers/xenta.rs @0d0cb99 (MIT; facts
    /// only, own code), with the model each one is listed for: the codes seen on real mice (E5
    /// Attack Shark V3 Pro, hardware-tested there on FA60; 20 Delux M600 Pro; 50 Delux M900 Pro;
    /// 66 FURYCUBE G3; 05 FURYCUBE F1 Pro / F3) and the model table of these brands' common web
    /// driver (bk-gmice.com). BatteryTray reads every known code on both FA60 and FA65, so these are
    /// accepted on both. Only 0x0e (Attack Shark G3 Pro) on fa60 is hardware-verified in Halo; the rest are unverified.</summary>
    public static IReadOnlyDictionary<int, string> BatteryTrayModels { get; } = new Dictionary<int, string>
    {
        [0xe5] = "Attack Shark V3 Pro", [0x20] = "Delux M600 Pro", [0x50] = "Delux M900 Pro", [0x66] = "FURYCUBE G3",
        [0x05] = "FURYCUBE F1 Pro / F3", [0xc2] = "FURYCUBE F1", [0xc3] = "FURYCUBE G9", [0xc9] = "FURYCUBE G9 Pro",
        [0x77] = "FURYCUBE G11", [0x9f] = "FURYCUBE G13S", [0x01] = "Attack Shark X3 Pro", [0x4d] = "Attack Shark X3",
        [0x85] = "Attack Shark X6", [0xb1] = "Attack Shark X1", [0xbe] = "Attack Shark X11 Pro", [0x02] = "Attack Shark X8 SE",
        [0x06] = "Attack Shark X8 Plus", [0xea] = "Attack Shark V3", [0x0e] = "Attack Shark G3 Pro", [0x3d] = "Delux M900 Mini",
        [0x92] = "Inphic IN6 SE", [0x42] = "Inphic IN9", [0xbc] = "MAMBASNAKE M3"
    };
    /// <summary>BatteryTray xenta.rs @0d0cb99: the mouse on its USB cable, with the receiver it
    /// comes with (FA55 Attack Shark X11, 2155 the Attack Shark mouse of Attack-Shark-Battery-KDE,
    /// FA71 Delux M600 Pro, 2126 Attack Shark X8 Pro on the 8K receiver, 2015 IO Nova SE). Each
    /// cable has its own icon: no frame says which receiver the mouse was paired with, so it is
    /// never folded into a receiver's icon. It accepts the codes of its receiver.</summary>
    public static IReadOnlyDictionary<ushort, ushort> BatteryTrayCables { get; } = new Dictionary<ushort, ushort>
    {
        [0xfa55] = 0xfa60, [0x2155] = 0xfa60, [0xfa71] = 0xfa60, [0x2126] = 0xfa65, [0x2015] = 0xfa60
    };
    public static IReadOnlyDictionary<ushort, (string Name, int[] Models)> Pids { get; } = new Dictionary<ushort, (string, int[])>
    {
        [0xfa65] = ("Inphic In9 Pro", [.. Fa65Codes, .. BatteryTrayModels.Keys]), [0xfa60] = ("Attack Shark X11 / R1 / X3 Max", [.. Fa60Codes, .. BatteryTrayModels.Keys]),
        [0xfa41] = ("Inphic IN6", [0x41]),
        // Attack Shark G3 Pro on its USB cable (Beken / "G3PRO Mouse", 000a:0000): hardware capture
        // sends 03 0e 40 03 <lvl> every ~2 s while charging with the level byte frozen; fa60 stays
        // enumerated and goes silent on cable, so 212c folds onto fa60's icon like fa41.
        [0x212c] = ("Attack Shark G3 Pro", [0x0e]),
        // OpenMouse-Project/mouse-protocol docs/vortexseries-ignix-f3-pro.md and
        // src/vortexseries/index.ts @fbb6b751 (AGPL-3.0, facts only): the VortexSeries IGNIX F3 Pro
        // on its USB cable (BEKEN / "USB Gaming Mouse") pushes this report on its 000a:0000
        // collection with model byte 0xBC, "03 bc 40 03 64" while charging (tested there on one
        // unit). Its own icon: no frame says which receiver the mouse is paired with.
        [0x211b] = ("VortexSeries IGNIX F3 Pro (USB cable)", [0xbc]),
        // BatteryHub src/drivers/misc_mice.cpp PollXenta @ 1f964ae1: an Attack Shark X6 reported
        // the FA61 receiver (device request, untested) with model 10, level in tens.
        [0xfa61] = ("Attack Shark X6", [0x10]),
        [0xfa55] = ("Attack Shark X11 (USB cable)", [.. Fa60Codes, .. BatteryTrayModels.Keys]),
        [0x2155] = ("Attack Shark mouse (USB cable)", [.. Fa60Codes, .. BatteryTrayModels.Keys]),
        [0xfa71] = ("Delux M600 Pro (USB cable)", [.. Fa60Codes, .. BatteryTrayModels.Keys]),
        [0x2126] = ("Attack Shark X8 Pro (USB cable)", [.. Fa65Codes, .. BatteryTrayModels.Keys]),
        [0x2015] = ("IO Nova SE (USB cable)", [.. Fa60Codes, .. BatteryTrayModels.Keys])
    };
    /// <summary>Codes added from BatteryHub src/drivers/misc_mice.cpp (PollXenta, kXentaModels)
    /// and docs/inphic.md @ 1f964ae1 (GPL-3.0, protocol reference only, clean-room port). Their
    /// on-battery level only counts once two frames in a row carry it, as BatteryHub does for these
    /// receivers: the first frame after a link-up can claim a false 100 %. FA65 73 (Inphic IN10R
    /// MAX, "03 73 41 01 64") is hardware-tested there, 74 (IN10 MAX) comes from Inphic HUB's model
    /// table, 08 (Attack Shark X8 Pro, "03 08 40 01 41") was read on the "8K HS Receiver" variant;
    /// FA60 24 (Attack Shark V6, "03 24 41 01 64") and 47 (IO Nova SE, "03 47 40 01 64") were read
    /// by users. None is hardware-tested in Halo. BatteryTray (xenta.rs @0d0cb99) applies the same
    /// rule to every code, so its codes and every code on its cable ids get it too, except
    /// (fa60, 0x0e) which is hardware-verified on Attack Shark G3 Pro (broadcasts every ~4 s).</summary>
    public static IReadOnlySet<(ushort Pid, int Model)> ConfirmedModels { get; } = new HashSet<(ushort, int)>(
        new (ushort, int)[] { (0xfa65, 0x73), (0xfa65, 0x74), (0xfa65, 0x08), (0xfa60, 0x24), (0xfa60, 0x47), (0xfa61, 0x10) }
            .Concat(new ushort[] { 0xfa65, 0xfa60 }.SelectMany(pid => BatteryTrayModels.Keys.Select(code => (pid, code))).Where(pair => pair != (0xfa60, 0x0e)))
            .Concat(BatteryTrayCables.Keys.SelectMany(pid => Pids[pid].Models.Select(code => (pid, code)))));
    /// <summary>Single-frame codes whose reading still belongs to the receiver connection it came
    /// from: the Attack Shark G3 Pro on fa60 is shown from one frame (it broadcasts only every ~4 s),
    /// but its frame and HID path are recorded like a ConfirmedModels code, so a receiver that
    /// leaves or comes back on another path drops the kept level instead of showing it as the new
    /// receiver's (#872 review).</summary>
    public static IReadOnlySet<(ushort Pid, int Model)> PathBoundModels { get; } = new HashSet<(ushort, int)> { (0xfa60, 0x0e) };
    private static bool TiedToPath(ushort pid, int code) => ConfirmedModels.Contains((pid, code)) || PathBoundModels.Contains((pid, code));
    /// <summary>Models whose firmware sends event byte 41 instead of 40 (BatteryHub accepts both for
    /// every Xenta frame; Halo only for the models captured with it). 66: a FURYCUBE G3's
    /// "03 66 41 01 50" (BatteryTray xenta.rs @0d0cb99, from furycube-g3-linux-bridge).</summary>
    public static IReadOnlySet<int> Event41Models { get; } = new HashSet<int> { 0x73, 0x74, 0x24, 0x66 };
    /// <summary>Event byte 43: a FURYCUBE F1 Pro's frames carry it with code 05 ("03 05 43 01 57",
    /// its owner's frame in BatteryTray xenta.rs @0d0cb99). Only that code.</summary>
    public static IReadOnlySet<int> Event43Models { get; } = new HashSet<int> { 0x05 };
    /// <summary>inphic.py CABLE_ICON: cable id -> (receiver id, the model code both must carry).</summary>
    public static IReadOnlyDictionary<ushort, (ushort Receiver, int Model)> CableIcons { get; } = new Dictionary<ushort, (ushort, int)>
    {
        [0xfa41] = (0xfa60, 0x41), [0x212c] = (0xfa60, 0x0e)
    };
    /// <summary>Ids that are the mouse itself on its USB cable, with their own icon (the IGNIX F3
    /// Pro's 211B): their reading belongs to the cable path it came from.</summary>
    public static IReadOnlySet<ushort> OwnCables { get; } = new HashSet<ushort> { 0x211b };
    /// <summary>inphic.py ONE_CODE_PER_MOUSE: receivers whose model code names the mouse.</summary>
    private static bool OneCodePerMouse(ushort icon) => CableIcons.Values.Any(cable => cable.Receiver == icon);
    public static IReadOnlyDictionary<(ushort Pid, int Model), string> ModelNames { get; } = new Dictionary<(ushort, int), string>(
        new Dictionary<(ushort, int), string>
        {
            [(0xfa65, 0x3f)] = "Delux M900 Pro", [(0xfa65, 0x30)] = "Delux M900 Pro", [(0xfa60, 0x07)] = "Attack Shark X11", [(0xfa60, 0x41)] = "Inphic IN6", [(0xfa41, 0x41)] = "Inphic IN6",
            [(0xfa65, 0x73)] = "Inphic IN10R MAX", [(0xfa65, 0x74)] = "Inphic IN10 MAX", [(0xfa65, 0x08)] = "Attack Shark X8 Pro",
            [(0xfa60, 0x24)] = "Attack Shark V6", [(0xfa60, 0x47)] = "IO Nova SE", [(0x212c, 0x0e)] = "Attack Shark G3 Pro"
        }.Concat(new ushort[] { 0xfa65, 0xfa60 }.SelectMany(pid => BatteryTrayModels.Select(m => new KeyValuePair<(ushort, int), string>((pid, m.Key), m.Value)))));
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<ushort, (int? Level, double When)> last = [];
    private readonly Dictionary<ushort, bool> charging = [];
    private readonly Dictionary<ushort, byte[]> chosen = [];
    private readonly Dictionary<ushort, List<string>> history = [];
    private readonly Dictionary<ushort, double> swept = [];
    private readonly Dictionary<ushort, int> model = [];
    private readonly Dictionary<ushort, int> owner = [];          // icon -> model shown
    private readonly Dictionary<ushort, ushort> cableIcon = [];   // cable id -> icon used
    private readonly HashSet<ushort> onCable = [];                // cable ids present
    // pid -> newest frame of a ConfirmedModels code and the HID path it came from
    private readonly Dictionary<ushort, (byte[] Frame, byte[] Path)> lastFrame = [];
    public string Name => "inphic";
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public InphicProvider(IHidTransport transport, IClock? clock = null) { this.transport = transport; this.clock = clock ?? new SystemClock(); }
    public InphicSnapshot SnapshotState() => new(new Dictionary<ushort, (int?, double)>(last), new Dictionary<ushort, bool>(charging), chosen.ToDictionary(p => p.Key, p => p.Value.ToArray()), history.ToDictionary(p => p.Key, p => p.Value.ToArray()), new Dictionary<ushort, double>(swept), new Dictionary<ushort, int>(model),
        new Dictionary<ushort, int>(owner), new Dictionary<ushort, ushort>(cableIcon), new HashSet<ushort>(onCable), lastFrame.ToDictionary(p => p.Key, p => (p.Value.Frame.ToArray(), p.Value.Path.ToArray())));
    private void Restore(InphicSnapshot before)
    {
        last.Clear(); foreach (var p in before.Last) last[p.Key] = p.Value; charging.Clear(); foreach (var p in before.Charging) charging[p.Key] = p.Value;
        chosen.Clear(); foreach (var p in before.Chosen) chosen[p.Key] = p.Value.ToArray(); history.Clear(); foreach (var p in before.History) history[p.Key] = new(p.Value);
        swept.Clear(); foreach (var p in before.Swept) swept[p.Key] = p.Value; model.Clear(); foreach (var p in before.Model) model[p.Key] = p.Value;
        owner.Clear(); foreach (var p in before.Owner) owner[p.Key] = p.Value; cableIcon.Clear(); foreach (var p in before.CableIcon) cableIcon[p.Key] = p.Value;
        onCable.Clear(); onCable.UnionWith(before.OnCable);
        lastFrame.Clear(); if (before.LastFrame is not null) foreach (var p in before.LastFrame) lastFrame[p.Key] = (p.Value.Frame.ToArray(), p.Value.Path.ToArray());
    }
    public static (int? Level, bool Charging)? ParseFrame(ReadOnlySpan<byte> frame, IReadOnlyCollection<int> models)
    {
        if (frame.Length == 0) return null; if (frame[0] == 3) frame = frame[1..];
        if (frame.Length < 4 || !models.Contains(frame[0]) || !EventAccepted(frame[0], frame[1])) return null;
        // Model 10 keeps state 03 as charging: the R1 sent 03 10 40 03 07 while charging (#567);
        // BatteryTray xenta.rs @0d0cb99 calls that byte the DPI stage, without a capture.
        if (frame[0] == 0x10) { int level = frame[3] * 10; return level is >= 1 and <= 100 ? (level, frame[2] == 3) : null; }
        if (frame[2] == 3) return (null, true);
        // BatteryTray xenta.rs @0d0cb99: on the cable or the dock (state 02 or 03) the level byte is
        // frozen. Halo keeps INPHIC HUB's "02 = full" for its own codes and applies BatteryTray's
        // reading only to the codes taken from it (and to the X3 Max, from its own capture).
        // 0x0e stays in BatteryTrayModels so both state 02 and 03 return (null, true) without taking the frozen cable level byte.
        if (frame[2] == 2) return frame[0] == 0x4e || BatteryTrayModels.ContainsKey(frame[0]) ? (null, true) : (100, true);
        // 85 is the web driver's X6, whose 10 sibling counts in tens: a level up to 10 may be tens
        if (frame[0] == 0x85 && frame[3] <= 10) return null;
        return frame[3] is >= 1 and <= 100 ? (frame[3], false) : null;
    }
    private static bool EventAccepted(int model, byte value) => value == 0x40 || value == 0x41 && Event41Models.Contains(model) || value == 0x43 && Event43Models.Contains(model);
    public static (int Rank, int Order) CandidateRank(HidDeviceInfo info) => info.UsagePage == 10 && info.Usage == 0 ? (0, 0) : info.UsagePage == 0xff00 && info.Usage == 1 ? (1, 0) : (2, 0);
    public static IReadOnlyList<HidDeviceInfo> Candidates(IReadOnlyList<HidDeviceInfo> infos)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var result = new List<HidDeviceInfo>();
        foreach (var d in infos) { if (d.UsagePage == 1 && d.Usage is 2 or 6 || !seen.Add(Convert.ToHexString(d.Path))) continue; result.Add(d); }
        return result.OrderBy(d => CandidateRank(d).Rank).ToArray();
    }
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] r, int length = 20) => string.Join(" ", r.Take(length).Select(b => b.ToString("x2", CultureInfo.InvariantCulture)));
    private string Meaning((int? Level, bool Charging)? got) => got is { } value ? $"  -> level {value.Level?.ToString(CultureInfo.InvariantCulture) ?? "None"}, {(value.Charging ? "charging" : "on battery")}" : "  (not a battery frame)";
    private void Remember(ushort pid, byte[] r, (int? Level, bool Charging)? got, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        string stamp = DateTimeOffset.FromUnixTimeSeconds(checked((long)Math.Floor(now))).LocalDateTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        string line = stamp + " " + Hex(r) + Meaning(got); if (!history.TryGetValue(pid, out var rows)) history[pid] = rows = [];
        rows.Add(line); if (rows.Count > 12) rows.RemoveRange(0, rows.Count - 12);
    }
    private async Task<T> Guarded<T>(Func<T> operation, CancellationToken token)
    {
        await gate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = operation(); token.ThrowIfCancellationRequested(); return result; }
        catch { Restore(before); throw; } finally { gate.Release(); }
    }
    public Task<(int? Level, bool Charging)?> ListenAsync(HidDeviceInfo info, int attempts, IReadOnlyCollection<int> models, ushort pid, CancellationToken cancellationToken = default) => Guarded(() => Listen(info, attempts, models, pid, cancellationToken), cancellationToken);
    private (int? Level, bool Charging)? Listen(HidDeviceInfo info, int attempts, IReadOnlyCollection<int> models, ushort pid, CancellationToken token)
    {
        IHidDevice? dev = null;
        try
        {
            try { token.ThrowIfCancellationRequested(); dev = transport.OpenPath(info.Path); token.ThrowIfCancellationRequested(); }
            catch (Exception e) when (e is IOException or ArgumentException or Win32Exception) { diagnostics.Add("    open: " + e.Message); return null; }
            (int? Level, bool Charging)? pending = null;
            for (int i = 0; i < attempts; i++)
            {
                token.ThrowIfCancellationRequested(); var r = dev.Read(100, 250); token.ThrowIfCancellationRequested(); if (r.Length == 0) continue;
                var got = ParseFrame(r, models); Remember(pid, r, got, token); diagnostics.Add("    report: " + Hex(r) + Meaning(got)); if (got is not { } parsed) continue;
                int incoming = r[0] == 3 ? r[1] : r[0];
                if (model.TryGetValue(pid, out int prior) && prior != incoming)
                {
                    pending = null;
                    lastFrame.Remove(pid);
                }
                model[pid] = incoming;
                if (ConfirmedModels.Contains((pid, model[pid])))
                {
                    // The same five status bytes twice in a row (across polls too) on the same
                    // HID path confirm an on-battery level; charging and full frames need no
                    // second frame. A frame from another path is a new link (PR #787 review).
                    byte[] frame = (r[0] == 3 ? r : [3, .. r]).Take(5).ToArray();
                    bool agreed = lastFrame.TryGetValue(pid, out var previous) && previous.Path.AsSpan().SequenceEqual(info.Path) && previous.Frame.AsSpan().SequenceEqual(frame);
                    lastFrame[pid] = (frame, info.Path.ToArray());
                    if (parsed.Level is not null && !parsed.Charging && !agreed)
                    {
                        diagnostics.Add("    waiting for a second matching frame before showing this level");
                        continue;
                    }
                }
                else if (PathBoundModels.Contains((pid, incoming)))
                    lastFrame[pid] = ((r[0] == 3 ? r : [3, .. r]).Take(5).ToArray(), info.Path.ToArray());
                if (parsed.Level is not null) return pending is not null ? (parsed.Level, true) : parsed;
                pending = parsed;
            }
            if (pending is not null) return pending;
            diagnostics.Add("    no frame in the window (the mouse announces every couple of seconds)"); return null;
        }
        catch (Exception e) when (IsIo(e)) { diagnostics.Add("    read error: " + e.Message); return null; }
        finally { if (dev is not null) try { dev.Dispose(); } catch { } }
    }
    /// <summary>inphic.py _icon: a cable id joins its receiver's icon only while the receiver's
    /// frames are its own model, or it has sent none and no other cable for that receiver is
    /// present (PR #715 review).</summary>
    private ushort Icon(ushort pid, IReadOnlySet<ushort> present)
    {
        if (!CableIcons.TryGetValue(pid, out var cable)) return pid;
        if (model.TryGetValue(cable.Receiver, out int code)) return code == cable.Model ? cable.Receiver : pid;
        return CableIcons.Count(other => other.Value.Receiver == cable.Receiver && present.Contains(other.Key)) > 1
            ? pid
            : cable.Receiver;
    }
    private DeviceStatus? PollPid(ushort pid, string name, int[] models, IReadOnlyList<HidDeviceInfo> mine, IReadOnlySet<ushort> present, CancellationToken token)
    {
        ushort icon = Icon(pid, present);      // state is per icon, so the level survives
        if (CableIcons.ContainsKey(pid)) cableIcon[pid] = icon;   // the switch between receiver and cable
        string key = $"inphic:{icon:x4}";
        // the model of the icon's reading names the header too, as on the icon (#691);
        // a cable does not borrow another model's name from the shared receiver icon
        int? shown = CableIcons.TryGetValue(pid, out var cableDef)
            ? (owner.TryGetValue(icon, out int cableOwner) && cableOwner == cableDef.Model ? cableOwner : model.TryGetValue(pid, out int cableModel) ? cableModel : null)
            : (owner.TryGetValue(icon, out int shownOwner) ? shownOwner : model.TryGetValue(pid, out int shownModel) ? shownModel : null);
        diagnostics.Add($"[Inphic] pid={pid:x4} '{NameOf(icon, shown, name)}' product='{(mine[0].Product ?? "").Trim()}'");
        var order = Candidates(mine).ToArray(); chosen.TryGetValue(pid, out var knownPath); bool known = knownPath is not null && order.Any(d => d.Path.AsSpan().SequenceEqual(knownPath));
        bool haveLast = last.TryGetValue(icon, out var old); token.ThrowIfCancellationRequested(); double now = clock.UnixSeconds; token.ThrowIfCancellationRequested();
        double? sinceHeard = haveLast ? now - old.When : null; double sinceSweep = now - swept.GetValueOrDefault(pid);
        bool sweep = knownPath is null ? sinceSweep >= 60 : !known ? sinceSweep >= 600 : sinceHeard is double silenceAge && silenceAge >= 600 && sinceSweep >= 600;
        if (sweep) swept[pid] = now;
        if (knownPath is not null) order = order.OrderBy(d => !d.Path.AsSpan().SequenceEqual(knownPath)).ToArray();
        var budget = sweep ? order.Take(4).ToArray() : knownPath is not null ? order.Take(1).ToArray() : order.Where(d => d.UsagePage == 10 && d.Usage == 0).Take(1).ToArray();
        if (budget.Length == 0 && !sweep && knownPath is null) diagnostics.Add("  detection back-off; the next sweep comes later");
        (int? Level, bool Charging)? got = null;
        foreach (var d in budget)
        {
            bool isChosen = knownPath is not null && d.Path.AsSpan().SequenceEqual(knownPath), patience = d.UsagePage == 10 && d.Usage == 0;
            // 211B / 212C: USB cables announce about every 2 s, longer than 5 reads;
            // an active G3 Pro on fa60 announces every ~4 s, so extend to 18 reads (~4.5 s) unless 212c is plugged in or silent >= 300 s.
            bool g3ProActive = pid == 0xfa60 && owner.GetValueOrDefault((ushort)0xfa60) == 0x0e && haveLast && (now - old.When) < 300 && !present.Contains(0x212c);
            int attempts = isChosen || patience ? (g3ProActive ? 18 : pid is 0xfa65 or 0x211b or 0x212c ? 12 : 5) : 2;
            diagnostics.Add($"  listening on iface={d.InterfaceNumber} usage={d.UsagePage:x4}:{d.Usage:x4}");
            got = Listen(d, attempts, models, pid, token); token.ThrowIfCancellationRequested(); if (got is null) continue;
            if (knownPath is null || !knownPath.AsSpan().SequenceEqual(d.Path)) chosen[pid] = d.Path.ToArray(); break;
        }
        // A new model waiting for its second frame cannot inherit the old reading.
        if (haveLast && lastFrame.ContainsKey(pid) && model.TryGetValue(pid, out int observed)
            && owner.TryGetValue(icon, out int previousOwner) && previousOwner != observed)
        {
            haveLast = false;
            last.Remove(icon);
            owner.Remove(icon);
            charging.Remove(icon);
        }
        if (got is { } reading)
        {
            double stamp = clock.UnixSeconds; token.ThrowIfCancellationRequested();
            int? seen = model.TryGetValue(pid, out int code) ? code : null;
            int? shownBefore = owner.TryGetValue(icon, out int ownerCode) ? ownerCode : null;
            if (reading.Level is not null) last[icon] = (reading.Level, stamp);
            // a frame with no level: heartbeat, unless the kept level is another model's (PR #715 review).
            // On fa65 the In9 Pro changes its code with the frame type, so a code change alone is no
            // new mouse there; a code naming another model is (a re-paired Attack Shark V3 Pro's
            // level must not stay under the In9 Pro's name, PR #829 review).
            else if (haveLast && (shownBefore == seen || !OneCodePerMouse(icon) && NameOf(icon, shownBefore, name) == NameOf(icon, seen, name))) last[icon] = (old.Level, stamp);
            else last[icon] = (null, stamp);
            if (seen is int current) owner[icon] = current; else owner.Remove(icon);
            charging[icon] = reading.Charging;
            return new(key, NameOf(icon, seen, name), last[icon].Level, reading.Charging, true, Name, Kind: "mouse");
        }
        // No frame in the window: the last level stays lit for a while, then greys out, then goes.
        int? kept = owner.TryGetValue(icon, out int keptOwner) ? keptOwner : null;
        name = NameOf(icon, kept, name);
        if (CableIcons.TryGetValue(pid, out var cableOf) && icon != pid && kept is int other && other != cableOf.Model)
            return null;     // the receiver's icon holds another model's reading: not ours
        if (haveLast) { double age = clock.UnixSeconds - old.When; token.ThrowIfCancellationRequested(); if (age < 300) return new(key, name, old.Level, charging.GetValueOrDefault(icon), age < 90, Name, Kind: "mouse"); }
        return null;
    }
    private static string NameOf(ushort icon, int? code, string fallback) => code is int value && ModelNames.TryGetValue((icon, value), out string? named) ? named : fallback;
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => Poll(cancellationToken), cancellationToken);
    private IReadOnlyList<DeviceStatus> Poll(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); IReadOnlyList<HidDeviceInfo> infos;
        try { infos = transport.Enumerate(0x1d57); } catch (Exception e) when (e is not OperationCanceledException) { diagnostics.Add("enumerate: " + e.Message); return []; }
        token.ThrowIfCancellationRequested();
        var present = infos.Select(d => d.ProductId).ToHashSet();
        // A two-frame confirmation, and a path-bound single-frame reading, belong to one
        // uninterrupted receiver connection.
        foreach (var pid in lastFrame.Keys.ToArray())
        {
            var path = lastFrame[pid].Path;
            if (infos.Any(d => d.ProductId == pid && d.Path.AsSpan().SequenceEqual(path))) continue;
            lastFrame.Remove(pid);
            chosen.Remove(pid);
            swept.Remove(pid);
            model.Remove(pid);
            if (owner.TryGetValue(pid, out var code) && TiedToPath(pid, code))
            {
                last.Remove(pid);
                owner.Remove(pid);
                charging.Remove(pid);
            }
        }
        // An own-cable id's reading goes with its cable: unplugged, or another mouse's cable on the
        // id in the same poll (a level-less charging frame would otherwise keep the old level).
        foreach (ushort pid in OwnCables)
            if (chosen.TryGetValue(pid, out var from) && !infos.Any(d => d.ProductId == pid && d.Path.AsSpan().SequenceEqual(from)))
            { chosen.Remove(pid); swept.Remove(pid); last.Remove(pid); charging.Remove(pid); owner.Remove(pid); model.Remove(pid); }
        foreach (var cable in CableIcons)
        {
            // the cable came out: the mouse is back on battery until its receiver announces again,
            // or drop a cable-only entry that has no wireless level to return to
            if (!onCable.Contains(cable.Key) || present.Contains(cable.Key)) continue;
            ushort target = cableIcon.GetValueOrDefault(cable.Key, cable.Value.Receiver);
            cableIcon.Remove(cable.Key);
            if (CableIcons.Any(other => other.Key != cable.Key && present.Contains(other.Key) && Icon(other.Key, present) == target))
                continue;
            if (last.TryGetValue(target, out var prev) && prev.Level is null && owner.GetValueOrDefault(target) == cable.Value.Model)
            {
                last.Remove(target);
                owner.Remove(target);
                charging.Remove(target);
            }
            else
                charging[target] = false;
        }
        onCable.Clear(); onCable.UnionWith(CableIcons.Keys.Where(present.Contains));
        foreach (var cable in CableIcons.Values)
            // the model belongs to the receiver's current connection (PR #715 review)
            if (!present.Contains(cable.Receiver)) model.Remove(cable.Receiver);
        var byKey = new Dictionary<string, DeviceStatus>(StringComparer.Ordinal); var order = new List<string>();
        foreach (var item in Pids)
        {
            var mine = infos.Where(d => d.ProductId == item.Key).ToArray(); if (mine.Length == 0) continue;
            if (PollPid(item.Key, item.Value.Name, item.Value.Models, mine, present, token) is not { } status) continue;
            // receiver and cable on one icon: a live reading beats a kept one, and of two live
            // ones the charging one wins - the cable is in
            if (!byKey.TryGetValue(status.Key, out var seen)) { order.Add(status.Key); byKey[status.Key] = status; }
            else if ((status.Online, status.Charging).CompareTo((seen.Online, seen.Charging)) > 0) byKey[status.Key] = status;
        }
        var output = order.Select(key => byKey[key]).ToList();
        if (history.Count != 0) { diagnostics.Add("  recent frames (newest last):"); foreach (ushort pid in history.Keys.Order()) { diagnostics.Add($"    pid={pid:x4}"); foreach (string line in history[pid]) diagnostics.Add("      " + line); } }
        token.ThrowIfCancellationRequested(); return output;
    }
}
