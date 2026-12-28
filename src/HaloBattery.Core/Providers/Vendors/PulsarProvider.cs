using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Providers.Generic;
using HaloBattery.Core.Providers.Vendors.Pulsar;
using HaloBattery.Core.Providers.Vendors.Shared;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Providers.Vendors;

/// <summary>A kept reading; Level is null for a smoothed id charging with nothing to start from (#660).</summary>
public sealed record PulsarCachedReading(string Name, int? Level, bool Charging, double When, string Kind);
/// <summary>The ME5 (#607) and Pulsar (#660) level trackers, as comparable text snapshots.</summary>
public sealed record PulsarTrackerState(string Me5, IReadOnlyDictionary<string, string> Anchors, IReadOnlyDictionary<string, string> Charges, IReadOnlyDictionary<string, string> Batteries);
public sealed record PulsarSnapshotState(IReadOnlyDictionary<string, PulsarCachedReading> Last, IReadOnlyDictionary<string, string> Models,
    IReadOnlyDictionary<string, string> Aliases, IReadOnlySet<string> ViaCable, IReadOnlyDictionary<string, int?> Caps)
{
    public PulsarTrackerState? Trackers { get; init; }
    internal string? LeviatanReceiverPath { get; init; }
    internal TrackerSnapshot? Saved { get; init; }
    internal PulsarHandoff? Handoff { get; init; }
    internal PulsarNanoHandoff? Nano { get; init; }
}
/// <summary>#544 review: handoff evidence for the 8K NANO dongle's <c>12FF</c> cable. The dongle's control path
/// and the last poll it answered there; per cable control path, the poll and monotonic time it first enumerated,
/// the dongle path then, whether the dongle had answered in one of the two polls before (the mouse was on the
/// dongle while that cable was absent), and whether the cable took the dongle's icon (null until decided).
/// Rebuilt every poll and never changed afterwards, so a snapshot can keep the reference.</summary>
internal sealed record PulsarNanoHandoff(string? DonglePath, long? DongleAnswered,
    IReadOnlyDictionary<string, (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff)> Cables)
{
    public static readonly PulsarNanoHandoff Empty = new(null, null,
        new Dictionary<string, (long, double, string?, bool, bool?)>(StringComparer.Ordinal));
}
/// <summary>#761 review: handoff evidence for the cables in <c>HandoffCables</c>, by poll number. Per receiver
/// key, its control collection's path and the last poll it answered on that path; per cable control path, the
/// poll it first enumerated and whether it took the receiver's icon (null until its first answer; false
/// once a second cable of the id is enumerated next to it). The
/// dictionaries are rebuilt every poll and never changed afterwards, so a snapshot can keep the reference.</summary>
internal sealed record PulsarHandoff(long Poll, IReadOnlyDictionary<string, (string Path, long? Answered)> Receivers,
    IReadOnlyDictionary<string, (long Seen, bool? Handoff)> Cables)
{
    public static readonly PulsarHandoff Empty = new(0, new Dictionary<string, (string, long?)>(StringComparer.Ordinal),
        new Dictionary<string, (long, bool?)>(StringComparer.Ordinal));
}
internal sealed record TrackerSnapshot((double When, int Level)? Me5Anchor, Me5Charge? Me5Charge, Dictionary<string, (double When, int Level)> PulsarAnchor,
    Dictionary<string, Me5Charge> PulsarCharge, Dictionary<string, PulsarBattery> PulsarBattery);
public sealed partial class PulsarProvider : IDeviceProvider, IRefreshIntervalProvider
{
    private string? leviatanReceiverPath;
    private const string LeviatanKey = "pulsar:373b129d";
    private const string LeviatanWireless = "ATK F1 V3 LEVIATAN+ (2.4 GHz)";
    private readonly IHidTransport transport;
    private readonly IClock clock;
    private readonly bool nativeWriteErrorsAsNegative;
    private readonly Func<double> monotonic;
    private readonly Func<double?> awakeSeconds;
    private readonly CompXProtocol compx;
    private readonly BitMouseProtocol bitmouse;
    private readonly SemaphoreSlim pollGate = new(1, 1);
    private readonly List<string> diagnostics = [];
    private readonly Dictionary<string, PulsarCachedReading> last = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> models = new(StringComparer.Ordinal);
    private Dictionary<string, string> aliases = new(StringComparer.Ordinal);
    private readonly HashSet<string> viaCable = new(StringComparer.Ordinal);
    private PulsarHandoff handoff = PulsarHandoff.Empty;
    private PulsarNanoHandoff nano = PulsarNanoHandoff.Empty;
    // #607: the ME5 Pro's last reading on battery (monotonic seconds, level) and its charge.
    private (double When, int Level)? me5Anchor;
    private Me5Charge? me5Charge;
    // #660: by the receiver's key, the last level on battery (awake seconds, level),
    // the charge being followed and the falling level on battery (PulsarSmoothed).
    private readonly Dictionary<string, (double When, int Level)> pulsarAnchor = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Me5Charge> pulsarCharge = new(StringComparer.Ordinal);
    private readonly Dictionary<string, PulsarBattery> pulsarBattery = new(StringComparer.Ordinal);
    public string Name => "pulsar";
    /// <summary>#604: 15 s while a Redragon M916 Pro 4K receiver is enumerated, else null.</summary>
    public double? RefreshInterval { get; private set; }
    public IReadOnlyList<string> Diagnostics => diagnostics.ToArray();
    public IReadOnlyDictionary<string, string> LegacyKeyAliases => new Dictionary<string, string>(aliases, StringComparer.Ordinal);
    /// <param name="monotonic">time.monotonic() of the source; defaults to the fixture clock
    /// when a non-system clock is injected, else Stopwatch.</param>
    /// <param name="awakeSeconds">providers/pulsar.py me5_awake_seconds(): time spent awake
    /// (QueryUnbiasedInterruptTime), null when it cannot be read.</param>
    public PulsarProvider(IHidTransport transport, IClock? clock = null, IGenericHidReportCaps? caps = null,
        bool? nativeWriteErrorsAsNegative = null, Func<double>? monotonic = null, Func<double?>? awakeSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(transport); this.transport = transport; this.clock = clock ?? new SystemClock();
        this.nativeWriteErrorsAsNegative = nativeWriteErrorsAsNegative ?? transport is HidApiNative;
        this.monotonic = monotonic ?? (clock is not null && clock is not SystemClock ? () => clock.UnixSeconds : () => Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency);
        this.awakeSeconds = awakeSeconds ?? Me5AwakeSeconds;
        // Instance-owned cache has the Python helper's exact path/null semantics.
        // Future consumers may explicitly share this reusable helper only with a
        // common serialized transaction owner; rollback must not erase others.
        compx = new CompXProtocol(caps);
        bitmouse = new BitMouseProtocol(transport, clock, this.nativeWriteErrorsAsNegative, monotonic);
    }

    /// <summary>providers/pulsar.py me5_awake_seconds: time spent awake for the driver's
    /// charging timer, including long poll intervals (QueryUnbiasedInterruptTime, 100 ns units).</summary>
    public static double? Me5AwakeSeconds()
    {
        if (!OperatingSystem.IsWindows()) return Stopwatch.GetTimestamp() / (double)Stopwatch.Frequency;
        return QueryUnbiasedInterruptTime(out ulong ticks) ? ticks / 10_000_000.0 : null;
    }
    [LibraryImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool QueryUnbiasedInterruptTime(out ulong unbiasedTime);

    public PulsarSnapshotState SnapshotState()
    {
        var saved = new TrackerSnapshot(me5Anchor, me5Charge?.Clone(), new(pulsarAnchor, StringComparer.Ordinal),
            pulsarCharge.ToDictionary(item => item.Key, item => item.Value.Clone(), StringComparer.Ordinal),
            pulsarBattery.ToDictionary(item => item.Key, item => item.Value.Clone(), StringComparer.Ordinal));
        var trackers = new PulsarTrackerState(
            $"{(me5Anchor is { } anchor ? FormattableString.Invariant($"{anchor.When:R}/{anchor.Level}") : "None")} {me5Charge?.Describe() ?? "None"}",
            pulsarAnchor.ToDictionary(item => item.Key, item => FormattableString.Invariant($"{item.Value.When:R}/{item.Value.Level}"), StringComparer.Ordinal),
            pulsarCharge.ToDictionary(item => item.Key, item => item.Value.Describe(), StringComparer.Ordinal),
            pulsarBattery.ToDictionary(item => item.Key, item => item.Value.Describe(), StringComparer.Ordinal));
        return new(new Dictionary<string, PulsarCachedReading>(last, StringComparer.Ordinal),
            new Dictionary<string, string>(models, StringComparer.Ordinal), new Dictionary<string, string>(aliases, StringComparer.Ordinal),
            new HashSet<string>(viaCable, StringComparer.Ordinal), compx.SnapshotCaps()) { Trackers = trackers, Saved = saved, LeviatanReceiverPath = leviatanReceiverPath, Handoff = handoff, Nano = nano };
    }
    private void Restore(PulsarSnapshotState state)
    {
        leviatanReceiverPath = state.LeviatanReceiverPath; handoff = state.Handoff ?? PulsarHandoff.Empty; nano = state.Nano ?? PulsarNanoHandoff.Empty;
        last.Clear(); foreach (var item in state.Last) last[item.Key] = item.Value;
        models.Clear(); foreach (var item in state.Models) models[item.Key] = item.Value;
        aliases = new(state.Aliases, StringComparer.Ordinal); viaCable.Clear(); viaCable.UnionWith(state.ViaCable); compx.RestoreCaps(state.Caps);
        if (state.Saved is { } saved)
        {
            me5Anchor = saved.Me5Anchor; me5Charge = saved.Me5Charge?.Clone();
            pulsarAnchor.Clear(); foreach (var item in saved.PulsarAnchor) pulsarAnchor[item.Key] = item.Value;
            pulsarCharge.Clear(); foreach (var item in saved.PulsarCharge) pulsarCharge[item.Key] = item.Value.Clone();
            pulsarBattery.Clear(); foreach (var item in saved.PulsarBattery) pulsarBattery[item.Key] = item.Value.Clone();
        }
    }
    private void Note(string line) => diagnostics.Add(line);
    private static bool IsIo(Exception e) => e is IOException or ArgumentException or Win32Exception;
    private static string Hex(byte[] data, int length = 32) => string.Join(" ", data.Take(length).Select(b => b.ToString("x2")));
    private static string LengthText(int? length) => length?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "None";
    private static void Close(IHidDevice? dev) { if (dev is not null) try { dev.Dispose(); } catch (Exception) { } }
    private int Send(IHidDevice dev, byte[] request, bool feature, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); int result;
        try { result = feature ? dev.SendFeatureReport(request) : dev.Write(request); }
        catch (IOException) when (nativeWriteErrorsAsNegative) { result = -1; }
        token.ThrowIfCancellationRequested(); return result;
    }
    private static byte[] Read(IHidDevice dev, int length, int timeout, CancellationToken token)
    { token.ThrowIfCancellationRequested(); var reply = dev.Read(length, timeout); token.ThrowIfCancellationRequested(); return reply; }
    private async ValueTask Delay(double seconds, CancellationToken token)
    { token.ThrowIfCancellationRequested(); await clock.DelayAsync(TimeSpan.FromSeconds(seconds), token).ConfigureAwait(false); token.ThrowIfCancellationRequested(); }
    private async Task<T> Guarded<T>(Func<Task<T>> operation, CancellationToken token)
    {
        await pollGate.WaitAsync(token).ConfigureAwait(false); var before = SnapshotState();
        try { token.ThrowIfCancellationRequested(); var result = await operation().ConfigureAwait(false); token.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { Restore(before); throw; }
        finally { pollGate.Release(); }
    }
    public Task<IReadOnlyList<DeviceStatus>> PollAsync(CancellationToken cancellationToken = default) => Guarded(() => PollCore(cancellationToken), cancellationToken);
    public Task<byte[]?> QueryAsync(byte[] path, byte[]? request = null, PulsarQueryKind kind = PulsarQueryKind.Power, CancellationToken cancellationToken = default) => Guarded(() => Query(path, request, kind, cancellationToken), cancellationToken);
    public Task<int?> QuerySonixAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QuerySonix(path, cancellationToken), cancellationToken);
    public Task<bool?> QuerySonixChargingAsync(byte[] path, CancellationToken cancellationToken = default) => Guarded(() => QuerySonixCharging(path, cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollSonixAsync(CancellationToken cancellationToken = default) => Guarded(() => PollSonix(cancellationToken), cancellationToken);
    public Task<IReadOnlyList<DeviceStatus>> PollB4Async(CancellationToken cancellationToken = default) => Guarded(() => Task.FromResult(PollB4(cancellationToken)), cancellationToken);
    public Task<string> ModelAsync(string key, byte[] path, string link, CancellationToken cancellationToken = default) => Guarded(() => Model(key, path, link, cancellationToken), cancellationToken);
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, CancellationToken cancellationToken = default) => Pick(infos, false, cancellationToken);
    public HidDeviceInfo? Pick(IReadOnlyList<HidDeviceInfo> infos, bool strictControl, CancellationToken cancellationToken = default)
    {
        pollGate.Wait(cancellationToken); var before = compx.SnapshotCaps();
        try { var result = PickCore(infos, cancellationToken, strictControl); cancellationToken.ThrowIfCancellationRequested(); return result; }
        catch (OperationCanceledException) { compx.RestoreCaps(before); throw; }
        finally { pollGate.Release(); }
    }
    private HidDeviceInfo? PickCore(IReadOnlyList<HidDeviceInfo> infos, CancellationToken token, bool strictControl = false)
    {
        var control = infos.Where(d => d.UsagePage == 0xff02 && d.Usage == 2).ToArray();
        // G-Wolves XVI 0 cables: gwolves.json asks these ids on a 65-byte feature collection, so this
        // reader never falls back to any other collection (no ff02:0002 = nothing sent).
        if (infos.Count > 0 && ControlOnlyPids.Contains((infos[0].VendorId, infos[0].ProductId)))
            return control.FirstOrDefault(d => compx.OutputLength(d.Path, token) is null or CompXProtocol.PayloadLength);
        // #607: the ME5 Pro is read only on its interface-1 control collection.
        if (strictControl) return control.FirstOrDefault(d => d.InterfaceNumber == 1 && compx.OutputLength(d.Path, token) is null or CompXProtocol.PayloadLength);
        foreach (var d in control.Concat(infos))
        {
            int? length = compx.OutputLength(d.Path, token);
            if (length is null or 17)
            {
                if (control.Length == 0) Note($"  no control collection; using iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4} (output={LengthText(compx.OutputLength(d.Path, token))})");
                return d;
            }
            Note($"  {d.UsagePage:x4}:{d.Usage:x4} output={LengthText(compx.OutputLength(d.Path, token))} cannot take a 17-byte frame; skipped");
        }
        if (control.Length != 0) return control[0];
        Note($"  no interface 1 collection; falling back to the first of {infos.Count}"); return infos.FirstOrDefault();
    }

    /// <summary>providers/pulsar.py _me5_wired_level (#607/#651).</summary>
    private int Me5WiredLevel(int raw, bool charging, int? mv)
    {
        if (!charging) { me5Charge = null; me5Anchor = (monotonic(), raw); return raw; }
        if (awakeSeconds() is not { } now) { me5Charge = null; return PulsarLevels.Me5DisplayLevel(raw, true, mv); }
        if (me5Charge is null)
        {
            // A previous reading on battery is a better starting point than
            // the sharp voltage rise on plug-in. Ignore a stale sleeping mouse.
            int initial = me5Anchor is { } anchor && monotonic() - anchor.When <= 300 ? anchor.Level : PulsarLevels.Me5DisplayLevel(raw, true, mv);
            me5Charge = new Me5Charge(initial, now); me5Anchor = null;
        }
        return me5Charge.Update(raw, mv, now);
    }

    /// <summary>providers/pulsar.py _pulsar_level (#660/#694): Pulsar's displayed level for a
    /// smoothed id (key = the receiver's key); null while charging with no reading on
    /// battery to start from.</summary>
    private int? PulsarLevel(string key, int raw, bool charging, int? mv)
    {
        if (awakeSeconds() is not { } now)
        { pulsarCharge.Remove(key); pulsarBattery.Remove(key); return PulsarLevels.Me5DisplayLevel(raw, charging, mv); }
        bool validMv = PulsarLevels.ValidMv(mv);
        if (!charging)
        {
            pulsarCharge.Remove(key, out var charge);
            pulsarBattery.TryGetValue(key, out var battery);
            if (battery is not null && now - battery.Seen > PulsarLevels.PulsarAnchorSeconds)
            {
                // Over 30 minutes without a live sample: the mouse may have been charged
                // elsewhere meanwhile, and this tracker can only fall, so it would pin the
                // old level for good. Start over as app.js R() does with an old reading
                // (review on #694) - whether or not the greyed tray entry was kept.
                pulsarBattery.Remove(key); battery = null;
            }
            if (battery is null)
            {
                int target = validMv ? PulsarLevels.PulsarVoltageLevel(mv!.Value) : raw;
                int? start = charge is not null ? charge.Level   // unplugged: carry on from the charge
                    : PulsarLevels.PulsarChargeStart(pulsarAnchor.TryGetValue(key, out var stored) ? stored : null, target, now);
                battery = pulsarBattery[key] = new PulsarBattery(start ?? target, now);
            }
            int level = battery.Update(raw, mv, now);
            pulsarAnchor[key] = (now, level);
            return level;
        }
        pulsarBattery.Remove(key);
        if (!pulsarCharge.TryGetValue(key, out var running))
        {
            int target = validMv ? PulsarLevels.Me5VoltageLevel(mv!.Value) : raw;
            if (PulsarLevels.PulsarChargeStart(pulsarAnchor.TryGetValue(key, out var stored) ? stored : null, target, now) is not { } start) return null;
            running = pulsarCharge[key] = new Me5Charge(Math.Min(99, start), now, slowSeconds: 60);
        }
        return running.Update(raw, mv, now);
    }

    private async Task<IReadOnlyList<DeviceStatus>> PollCore(CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); diagnostics.Clear(); RefreshInterval = null; var output = (await PollSonix(token).ConfigureAwait(false)).ToList();
        output.AddRange(PollB4(token));
        double now = clock.UnixSeconds; var found = new HashSet<string>(StringComparer.Ordinal); var present = new HashSet<string>(StringComparer.Ordinal); var currentAliases = new Dictionary<string, string>(StringComparer.Ordinal);
        // The plugged-in cables that share their receiver's icon this poll (see CableReceiver).
        var cableOf = new Dictionary<string, string>(StringComparer.Ordinal);
        // #761 review: this poll's handoff evidence (see PulsarHandoff and HandoffCables).
        long poll = handoff.Poll + 1;
        var receiversNow = new Dictionary<string, (string Path, long? Answered)>(StringComparer.Ordinal);
        var cablesNow = new Dictionary<string, (long Seen, bool? Handoff)>(StringComparer.Ordinal);
        // #544 review: this poll's NANO dongle (control path, last poll it answered there) and 12FF cables.
        (string Path, long? Answered)? nanoDongleNow = null;
        var nanoCablesNow = new Dictionary<string, (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff)>(StringComparer.Ordinal);
        // #743 review: whether every F517 receiver this poll enumerated names a Revenger (null: none seen).
        bool? revengerReceivers = null;
        var protocols = Pids.ToDictionary(v => v.Key, v => v.Value.ToDictionary(p => p.Key, p => p.Value));
        foreach (var item in BitMouseProtocol.Pids)
        { if (!protocols.TryGetValue(item.Key.Vid, out var pids)) protocols[item.Key.Vid] = pids = []; pids[item.Key.Pid] = item.Value; }
        // OpenMouse ATK HUB catalog ids (PulsarProvider.AtkHub.cs), asked only on an exact 17-byte FF02:0002.
        foreach (var item in AtkHubPids) protocols[0x373b][item.Key] = item.Value;
        bool leviatanWirelessPresent = false;
        bool zeroCable = false, me5WiredReply = false; (double When, int Level)? me5Wireless = null;
        foreach (var vendor in protocols)
        {
            token.ThrowIfCancellationRequested(); IReadOnlyList<HidDeviceInfo> infos;
            try { infos = transport.Enumerate(vendor.Key); }
            catch (Exception e) when (e is not OperationCanceledException) { Note($"enumerate({vendor.Key:x4}): {e.Message}"); continue; }
            token.ThrowIfCancellationRequested();
            if (vendor.Key == 0x373b && leviatanReceiverPath is not null &&
                !infos.Any(d => d.ProductId == 0x12cc && Convert.ToHexString(d.Path) == leviatanReceiverPath))
                leviatanReceiverPath = null;
            // A cable id before its receiver's (stable order): both may answer in one poll,
            // and the cable's reply decides before any shared level tracker is updated (#694).
            // A HandoffCables id goes after its receiver instead: whether that receiver answered
            // this poll decides whether the cable may take its icon (#761 review).
            foreach (var product in vendor.Value.OrderBy(p => PollOrder($"pulsar:{vendor.Key:x4}{p.Key:x4}"))
                .ThenBy(p => vendor.Key == 0x373b && p.Key == 0x12cc))
            {
                ushort vid = vendor.Key, pid = product.Key; var mine = infos.Where(d => d.ProductId == pid).ToArray(); if (mine.Length == 0) continue;
                bool fb40 = vid == 0x3554 && pid == IoFb40Pid;
                var verifiedControl = fb40 ? IoFb40Control(mine, token) : null;
                if (fb40 && verifiedControl is null)
                { Note($"[Pulsar] pid={vid:x4}:{pid:x4}: not the IO mouse receiver layout (shared with BY keyboards); nothing sent"); continue; }
                bool redragon4k = IsRedragon4k(vid, pid);
                // The refresh re-reads every receiver this provider covers,
                // so it is slower than the ATK N9 Pro's single serial port.
                if (redragon4k) RefreshInterval = RedragonRefresh;
                string key = $"pulsar:{vid:x4}{pid:x4}";
                // #575: the ATK Zero on its cable wins over its receivers in the same poll.
                bool zero = (vid == 0x373b && pid == BitMouseProtocol.ZeroCable) || BitMouseProtocol.ZeroPids.Contains(pid);
                if (zero && pid != BitMouseProtocol.ZeroCable && zeroCable)
                { Note($"[Pulsar] pid={vid:x4}:{pid:x4}: ATK Zero is on the cable; receiver skipped"); continue; }
                present.Add(key); bool isBitMouse = BitMouseProtocol.Pids.ContainsKey((vid, pid)); bool me5 = IsMe5(vid, pid);
                if (key == RevengerReceiver) revengerReceivers = mine.All(IsRevenger);
                bool handoffCable = HandoffCables.Contains(key), nanoCable = key == NanoCable;
                // #544 review: every 12FF cable path is tracked, also when none of them can be read this poll.
                if (nanoCable) NanoCablesSeen(mine, infos, nanoDongleNow, nanoCablesNow, poll);
                if (!handoffCable && !nanoCable && CableReceiver(key, mine, infos) is { } cableReceiver)
                {
                    // An earlier poll may have kept this cable on its own key (next to another
                    // brand's receiver); now it shares the receiver's icon, so drop that row.
                    cableOf[key] = cableReceiver; last.Remove(key);
                }
                else if (!handoffCable && !nanoCable && ReceiverOf.TryGetValue(key, out string? sharedReceiver) && viaCable.Remove(sharedReceiver))
                {
                    // #743 review: another brand's receiver is now plugged in next to this cable.
                    // The receiver's kept reading came from this cable, so it is not that mouse's.
                    last.Remove(sharedReceiver);
                }
                // #604: only the CompX report-8 collection, never the feature-only FF04 one.
                var d = fb40 ? verifiedControl : redragon4k ? mine.FirstOrDefault(x => x.UsagePage == 0xff02 && x.Usage == 2 && compx.OutputLength(x.Path, token) is null or >= CompXProtocol.PayloadLength)
                    : key is RevengerCable or RevengerReceiver ? PickRevengerControl(mine, token)
                    : isBitMouse ? BitMouseProtocol.Pick(mine)
                    : vid == 0x373b && AtkHubPids.ContainsKey(pid) ? PickAtkHubControl(mine, token)
                    : PickCore(mine, token, me5 || Interface1ControlOnlyPids.Contains((vid, pid)));
                if (d is null) { Note($"[Pulsar] pid={vid:x4}:{pid:x4}: no collection to read among {mine.Length}"); continue; }
                string? handoffReceiver = null; string cablePath = ""; (long Seen, bool? Handoff) cable = default;
                if (handoffCable)
                {
                    // #761 review: the receiver names no brand, so it may serve another mouse that answers
                    // too. The cable takes its icon only on the observed handoff: the receiver was answering,
                    // then this cable appeared in the poll the receiver went silent or the next one. A cable
                    // that was already there while the receiver answered is another mouse. Decided once, at
                    // the cable's first answer; a receiver that answers next to the cable, or left, or changed
                    // path, ends the claim, and from then on both keep their own rows.
                    string receiverKey = ReceiverOf[key]; cablePath = Convert.ToHexString(d.Path);
                    cable = handoff.Cables.TryGetValue(cablePath, out var known) ? known : (poll, null);
                    bool receiverSilent = receiversNow.TryGetValue(receiverKey, out var rcv) && rcv.Answered != poll;
                    bool sameReceiver = receiverSilent && handoff.Receivers.TryGetValue(receiverKey, out var was) && was.Path == rcv.Path;
                    if (cable.Handoff == true && !sameReceiver)
                    { cable = (cable.Seen, false); Note($"    its receiver {receiverKey} answered, left or changed: the cable keeps its own icon from now on"); }
                    // Two cables of this id at once can't say which one left the receiver: neither takes it,
                    // also when one of them already did (review round 2 on #824). Whichever path PickCore reads,
                    // every cable enumerated keeps its own icon from then on, for as long as it stays plugged in.
                    // Each path is carried, so the one not read this poll can't come back later as a new cable
                    // inside the handoff window once the other is unplugged.
                    var controls = mine.Where(x => x.InterfaceNumber == 1 && x.UsagePage == 0xff02 && x.Usage == 2)
                        .Select(x => Convert.ToHexString(x.Path)).Distinct(StringComparer.Ordinal).ToArray();
                    bool single = controls.Length == 1;
                    if (!single)
                    {
                        if (controls.Append(cablePath).Any(p => handoff.Cables.TryGetValue(p, out var held) && held.Handoff == true))
                            Note($"    {controls.Length} cables of this id are plugged in: none of them shows on {receiverKey}'s icon from now on");
                        foreach (string other in controls)
                            cablesNow[other] = handoff.Cables.TryGetValue(other, out var carried) ? (carried.Seen, false) : (poll, false);
                        cable = (cable.Seen, false);
                    }
                    // A receiver that answered this poll has Answered == poll, never before the cable's Seen.
                    bool fold = cable.Handoff ?? (single && rcv.Answered is long live && live < cable.Seen && cable.Seen - live <= 2);
                    cablesNow[cablePath] = cable;
                    if (fold)
                    {
                        handoffReceiver = receiverKey;
                        if (cable.Handoff == true) { cableOf[key] = receiverKey; last.Remove(key); }
                    }
                    else if (viaCable.Remove(receiverKey)) last.Remove(receiverKey);   // that kept reading came from a cable
                }
                // #544 review: whether the 12FF cable may show on the NANO dongle's icon this poll (NanoCableStep).
                string nanoPath = ""; (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff) nanoState = default;
                bool nanoPending = false;
                if (nanoCable)
                {
                    (nanoPath, nanoState, nanoPending) = NanoCableStep(d, nanoDongleNow, nanoCablesNow, poll);
                    if (nanoState.Handoff == true) { cableOf[key] = NanoDongle; last.Remove(key); }
                }
                string name = product.Value;
                if (vid == 0x3554 && pid == 0xf5d5 && (d.Product ?? "").ToUpperInvariant().Contains("TSG", StringComparison.Ordinal)) name = "Taidu TSG808";
                if (vid == 0x3554 && pid == IoFb40Pid && (d.Product ?? "").Contains("Aurora Pro", StringComparison.OrdinalIgnoreCase)) name = "IO Aurora Pro (8K receiver)";
                // #743: the shared 8K dongle is named after the mouse only when its product string says Revenger.
                if (vid == 0x3554 && pid is 0xf517 or 0xf515 && IsRevenger(d)) name = RevengerName;
                // #544: on the NANO dongle's icon the cable keeps the dongle's neutral name. 12FF is named after the
                // X1 Ultra Max 2.0 in ATK HUB's catalog, but the owner's V1 X2 enumerates as 12FF too.
                if (key == NanoCable && cableOf.ContainsKey(key)) name = NanoDongleName;
                Note($"[Pulsar] pid={vid:x4}:{pid:x4} '{name}' iface={d.InterfaceNumber} {d.UsagePage:x4}:{d.Usage:x4} output={LengthText(compx.OutputLength(d.Path, token))}");
                bool usedSetReport = false;
                byte[]? reply = null; (int Level, bool Charging)? parsed;
                if (isBitMouse)
                    parsed = BitMouseProtocol.ZeroPids.Contains(pid)
                        ? await bitmouse.ReadZeroPowerAsync(d.Path, pid == BitMouseProtocol.ZeroCable, diagnostics, token).ConfigureAwait(false)
                        : await bitmouse.ReadPowerAsync(d.Path, BitMouseProtocol.Target(pid), diagnostics, token).ConfigureAwait(false);
                else if (SetReportPids.Contains((vid, pid)))
                {
                    // providers/pulsar.py (#571): WriteFile is refused, so only HID SET_REPORT.
                    Note("    sent with HID SET_REPORT (WriteFile is refused)");
                    reply = CompXProtocol.SetOutputQuery(transport, d.Path, token: token);
                    if (reply is null) Note("    SET_REPORT was refused or the dongle did not answer");
                    parsed = CompXProtocol.ParsePower(reply);
                }
                else if (SetReportFallbackPids.Contains((vid, pid)))
                {
                    // providers/pulsar.py (#571): try the normal write first.
                    reply = await Query(d.Path, null, PulsarQueryKind.Power, token).ConfigureAwait(false);
                    if (reply is null)
                    {
                        usedSetReport = true;
                        Note("    no interrupt-OUT reply; trying HID SET_REPORT");
                        reply = CompXProtocol.SetOutputQuery(transport, d.Path, token: token);
                    }
                    parsed = CompXProtocol.ParsePower(reply);
                }
                else
                {
                    reply = await Query(d.Path, null, me5 ? PulsarQueryKind.Me5Power : PowerKind(vid, pid), token,
                        PatientPowerPids.GetValueOrDefault((vid, pid))).ConfigureAwait(false); parsed = CompXProtocol.ParsePower(reply);
                    // Same-target source accepts only a boolean charging flag and
                    // refuses level 0 (mouse-api.js readBattery: level < 1).
                    if (redragon4k && parsed is { } redragon && (reply![7] is not (0 or 1) || redragon.Level < 1)) parsed = null;
                }
                token.ThrowIfCancellationRequested();
                if (vid == 0x373b && pid == 0x12cc)
                {
                    // ATK HUB 3.2.36 mouseCidMid and Windows hardware checks (docs/protocols.md).
                    // Keep the pairing separate from the winning power sample. A missed frame
                    // says nothing about a re-pair, even if the cable supplied the last level.
                    string path = Convert.ToHexString(d.Path);
                    if (parsed is not null)
                    {
                        var request = MakeModelRequest();
                        var modelReply = usedSetReport
                            ? CompXProtocol.SetOutputQuery(transport, d.Path, request, token: token)
                            : await Query(d.Path, request, PulsarQueryKind.Model, token).ConfigureAwait(false);
                        if (ParseModel(modelReply) is { } ids)
                        {
                            leviatanReceiverPath = ids is (1, 60) ? path : null;
                            Note($"  model: ({ids.Cid}, {ids.Mid}) -> {(leviatanReceiverPath is null ? name : LeviatanWireless)}");
                        }
                        else Note("  model: no valid reply");
                    }
                    if (leviatanReceiverPath == path)
                    {
                        leviatanWirelessPresent = true;
                        present.Remove(key);
                        key = LeviatanKey;
                        present.Add(key);
                        if (found.Contains(key)) continue; // A live cable reading wins.
                        name = LeviatanWireless;
                    }
                }
                if (HandoffReceivers.Contains(key))
                {
                    string path = Convert.ToHexString(d.Path);
                    receiversNow[key] = (path, parsed is not null ? poll
                        : handoff.Receivers.TryGetValue(key, out var before) && before.Path == path ? before.Answered : null);
                }
                if (key == NanoDongle)
                {
                    string path = Convert.ToHexString(d.Path);
                    nanoDongleNow = (path, parsed is not null ? poll : nano.DonglePath == path ? nano.DongleAnswered : null);
                }
                if (parsed is not { } reading) { if (reply is null || reply.Length == 0) Note("    no reply (asleep, or the mouse is idle)"); continue; }
                if (nanoCable && nanoState.Handoff is null)
                {
                    if (nanoPending)
                    {
                        Note($"    appeared while {NanoDongle} still answers: not shown until the dongle goes quiet (up to {NanoOverlapSeconds:0} s after the cable appeared), or on its own icon after that");
                        continue;
                    }
                    bool taken = nanoState.Eligible && nanoDongleNow?.Path == nanoState.Dongle;
                    nanoCablesNow[nanoPath] = nanoState with { Handoff = taken };
                    Note(taken ? $"    appeared as {NanoDongle} went quiet: shown on the dongle's icon as a held reading (display only: no settings moved, no history or alerts)"
                        : "    answered without a handoff from the NANO dongle: it keeps its own icon");
                    if (taken) { cableOf[key] = NanoDongle; last.Remove(key); name = NanoDongleName; }
                }
                if (handoffCable && cable.Handoff is null)
                {
                    bool taken = handoffReceiver is not null; cablesNow[cablePath] = (cable.Seen, taken);
                    Note(taken ? $"    appeared as its receiver {handoffReceiver} went silent: shown on the receiver's icon"
                        : "    answered without a handoff from its receiver: it keeps its own icon");
                    if (taken) { cableOf[key] = handoffReceiver!; last.Remove(key); }
                }
                if (zero && pid == BitMouseProtocol.ZeroCable) zeroCable = true;
                if (!cableOf.ContainsKey(key) && currentAliases.ContainsValue(key))
                {
                    // the cable answered first this poll: its reply wins, and this one
                    // must not touch the shared charge/discharge tracker (review on #694)
                    Note("    already read on its cable this poll; not used"); continue;
                }
                int? mv = CompXProtocol.VoltageMv(reply); int? level = reading.Level; bool onCable = reading.Charging;
                if (me5)
                {
                    int raw = reading.Level;
                    if (pid == 0xfb2d) { me5WiredReply = true; level = Me5WiredLevel(raw, onCable, mv); }
                    else
                    {
                        level = PulsarLevels.Me5DisplayLevel(raw, onCable, mv);
                        if (!onCable) me5Wireless = (monotonic(), raw);
                    }
                    Note($"  HID {raw}%, {MvText(mv)} mV, displayed {level}%");
                }
                else if (PulsarSmoothed.Contains((vid, pid)))
                {
                    int raw = reading.Level;
                    level = PulsarLevel(cableOf.GetValueOrDefault(key, key), raw, onCable, mv);
                    Note($"  HID {raw}%, {MvText(mv)} mV, displayed " + (level is not null ? $"{level}%" : "no level (charging; no reading on battery to start from)"));
                }
                else if (mv is int volts && volts != 0) Note($"  {volts} mV");
                if (vid == 0x3710 && ModelPids.TryGetValue(pid, out string? link)) name = await Model(key, d.Path, link, token).ConfigureAwait(false) is { Length: > 0 } modelName ? modelName : name;
                string kind = Kinds.TryGetValue((vid, pid), out var icon) ? icon : "mouse";
                bool held = false;
                if (cableOf.TryGetValue(key, out string? receiver))
                {
                    // #544 review: the NANO cable's fold is display only. 12FF names a model, not this mouse (a
                    // standalone X1 Ultra Max 2.0 has the same key), so an alias here would let DeviceKeyMigration and
                    // the history migrations move another mouse's name, icon and history to the dongle for good.
                    // Second review: the handoff is evidence, not proof, so the cable's reading on the dongle's icon is
                    // published as a held row (Online and PollingPaused, drawn like live). PollingCoordinator leaves a
                    // paused row out of FreshKeys, so the tray records no history sample and processes no alert for
                    // the dongle's key from it; a later split can't leave another mouse's samples under 11FE.
                    held = key == NanoCable;
                    if (!held) currentAliases[key] = receiver;
                    key = receiver; output.RemoveAll(s => s.Key == key); viaCable.Add(key);
                }
                else if (currentAliases.ContainsValue(key)) continue;
                else viaCable.Remove(key);
                token.ThrowIfCancellationRequested(); last[key] = new(name, level, onCable, now, kind); found.Add(key);
                if (level is null)
                {
                    // a smoothed id charging with nothing to start from (#660)
                    output.Add(new(key, name, null, true, true, Name, CableText, Kind: kind, PollingPaused: held, UiMessage: "state.cable")); continue;
                }
                output.Add(new(key, name, level, onCable, true, Name, Kind: kind, ChargingKnown: !(zero && pid != BitMouseProtocol.ZeroCable), PollingPaused: held));
            }
        }
        // A mouse that stopped answering is not necessarily a mouse that went away
        // (idle it stops answering), so its last reading stays greyed out for as long
        // as its receiver is still in the USB tree, however long it sleeps. Only a
        // receiver pulled out drops the device: Windows re-creates a removed icon at
        // a new tray position (the 2026-10-03 screen-off report).
        aliases = currentAliases; handoff = new(poll, receiversNow, cablesNow); nano = new(nanoDongleNow?.Path, nanoDongleNow?.Answered, nanoCablesNow);
        if (!present.Contains("pulsar:3554fb2d"))
        {
            me5Charge = null;
            // The receiver may be unplugged before the cable enumerates.
            // The wired reader checks the age of this last live battery sample.
            if (me5Wireless is not null) me5Anchor = me5Wireless;
        }
        else if (!me5WiredReply && me5Charge is not null) me5Charge.NextTick = null;   // a silent cable may be asleep
        var pluggedCables = cableOf.Values.ToHashSet(StringComparer.Ordinal);
        foreach (var key in pulsarCharge.Keys.ToArray())
        {
            // silent (asleep) or gone: do not count the gap as charging time
            if (!found.Contains(key)) pulsarCharge[key].NextTick = null;
            if (!present.Contains(key) && !pluggedCables.Contains(key)) pulsarCharge.Remove(key);
        }
        foreach (var key in pulsarBattery.Keys.ToArray())
            if (!present.Contains(key) && !pluggedCables.Contains(key)) pulsarBattery.Remove(key);
        foreach (var entry in last.ToArray())
        {
            token.ThrowIfCancellationRequested(); string key = entry.Key; var cached = entry.Value; if (found.Contains(key)) continue;
            string name = cached.Name; bool charging = cached.Charging;
            if (key == LeviatanKey && leviatanWirelessPresent)
                name = LeviatanWireless;
            if (viaCable.Contains(key) && !pluggedCables.Contains(key))
            {
                if (key == RevengerReceiver && revengerReceivers is bool allRevenger && !(allRevenger && cached.Name == RevengerName))
                {
                    // #743 review: the cable that gave this reading is gone, and the F517 receiver now
                    // plugged in is another brand's (or names nothing), or the cable was not a Revenger.
                    // The shared id says nothing about which mouse it is, so the level is not carried.
                    Note($"[Pulsar] {key}: the kept reading came from the F515 cable, and the F517 receiver plugged in is not known to be the same Revenger; dropped");
                    last.Remove(key); viaCable.Remove(key); continue;
                }
                // off the cable: the receiver's name (or the model it reported), not charging
                ushort vid = Convert.ToUInt16(key.Substring(7, 4), 16), pid = Convert.ToUInt16(key.Substring(11, 4), 16);
                if (models.TryGetValue(key, out string? model) && model.Length > 0) name = model;
                else if (key == RevengerReceiver) name = RevengerName;   // its own receiver names a Revenger
                else if (Pids.TryGetValue(vid, out var ids) && ids.TryGetValue(pid, out string? receiverName)) name = receiverName;
                else if (BitMouseProtocol.Pids.TryGetValue((vid, pid), out string? bitName)) name = bitName;   // the R1 NK's NANO dongle
                charging = false; last[key] = cached = cached with { Name = name, Charging = false }; viaCable.Remove(key);
            }
            if (present.Contains(key) || pluggedCables.Contains(key))
            {
                // Source: providers/pulsar.py (#569). A mouse the receiver can no longer hear is
                // asleep, so its kept reading never keeps the charging flag (#109).
                Note($"[Pulsar] {name} did not answer; keeping {(cached.Level is int kept ? $"{kept}%" : "no level")}{(charging ? " (was charging)" : "")} greyed (its receiver is still plugged in; asleep, not charging)");
                output.Add(new(key, name, cached.Level, false, false, Name, Kind: cached.Kind, WakeOnInput: true, Asleep: true));
            }
            else { last.Remove(key); viaCable.Remove(key); models.Remove(key); }
        }
        token.ThrowIfCancellationRequested(); return output;
    }
    // #743: both 3554:F515 and F517 expose ff02:0002 on interface 1. Never guess
    // between multiple matching collections or fall back to another interface.
    private HidDeviceInfo? PickRevengerControl(HidDeviceInfo[] infos, CancellationToken token)
    {
        HidDeviceInfo? control = null;
        foreach (var info in infos)
        {
            if (info.InterfaceNumber != 1 || info.UsagePage != 0xff02 || info.Usage != 2) continue;
            if (control is not null) return null;
            control = info;
        }
        return control is not null && compx.OutputLength(control.Path, token) is null or CompXProtocol.PayloadLength
            ? control : null;
    }
    /// <summary>#743: a Revenger Pro 8K names itself in its product string ("Revenger Pro 8K" on
    /// the cable, "Revenger Pro 8K Wireless" on the receiver); other brands' F517 receivers do not.</summary>
    private static bool IsRevenger(HidDeviceInfo d) => (d.Product ?? "").ToUpperInvariant().Contains("REVENGER", StringComparison.Ordinal);
    /// <summary>The receiver key a plugged-in cable shares this poll, or null for its own key.
    /// The F517 receiver is shared by several brands (review on #809): the Revenger cable takes
    /// its icon only while no F517 receiver is plugged in, or while the cable and every F517
    /// receiver plugged in both name a Revenger. Another mouse on that receiver (or one whose
    /// product string says nothing) keeps its own icon, and the cable keeps F515.</summary>
    private static string? CableReceiver(string key, HidDeviceInfo[] cable, IReadOnlyList<HidDeviceInfo> infos)
    {
        if (!ReceiverOf.TryGetValue(key, out string? receiver)) return null;
        if (key != RevengerCable) return receiver;
        var dongles = infos.Where(d => d.VendorId == 0x3554 && d.ProductId == 0xf517).ToArray();
        return dongles.Length == 0 || (cable.All(IsRevenger) && dongles.All(IsRevenger)) ? receiver : null;
    }
    /// <summary>#544 review: the observed handoff for the NANO dongle's 12FF cable, re-judged every poll before the
    /// cable is asked (the dongle was asked earlier in the poll). A 12FF key names a model, not a mouse, so mere
    /// co-enumeration is no evidence. The cable shows on the dongle's icon only when it newly appeared while the
    /// mouse was on the dongle (the dongle answered, on the same path, in one of the two polls before the cable's
    /// first one) and the dongle then went quiet. The owner saw the dongle answer for a few seconds after the cable
    /// went in, so a dongle answer within NanoOverlapSeconds of the cable's first poll leaves it undecided (the cable
    /// is not shown, the dongle shows its own reading); a later answer means another mouse is on the dongle. Every
    /// enumerated cable and dongle control path counts: with two of either, none folds. A cable decided for the
    /// dongle stops for good when the dongle answers again, leaves or changes path, or a second cable or dongle
    /// appears. A decision is final while that cable stays plugged in. Display only: no alias is ever emitted, and the
    /// folded row is held (PollingPaused), so it never becomes a history sample or an alert under the dongle's key.
    /// Second review: the end of a fold, and the drop of the reading the dongle's icon kept from a cable, are decided
    /// here, before any control is picked: with two valid 12FF controls PickAtkHubControl reads none of them.</summary>
    private void NanoCablesSeen(HidDeviceInfo[] mine, IReadOnlyList<HidDeviceInfo> infos, (string Path, long? Answered)? dongle,
        Dictionary<string, (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff)> cablesNow, long poll)
    {
        var cables = mine.Where(NanoControl).Select(x => Convert.ToHexString(x.Path)).Distinct(StringComparer.Ordinal).ToArray();
        int dongles = infos.Where(x => x.ProductId == NanoDonglePid && NanoControl(x)).Select(x => Convert.ToHexString(x.Path)).Distinct(StringComparer.Ordinal).Count();
        bool single = cables.Length == 1 && dongles == 1, dongleAnswered = dongle is { Answered: long a } && a == poll;
        foreach (string path in cables)
        {
            if (!nano.Cables.TryGetValue(path, out var state))
            {
                bool eligible = dongle is { } now && nano.DonglePath == now.Path && nano.DongleAnswered is long answered && poll - answered <= 2;
                state = (poll, monotonic(), dongle?.Path, eligible, null);
            }
            if (state.Handoff == true && single && (dongle?.Path != state.Dongle || dongleAnswered))
                Note($"    {NanoDongle} answered, left or changed: the cable keeps its own icon from now on");
            else if (state.Handoff == true && !single)
                Note($"    {cables.Length} 12FF cables and {dongles} NANO dongles are plugged in: no cable shows on {NanoDongle}'s icon from now on");
            if (!single || (state.Handoff == true && (dongle?.Path != state.Dongle || dongleAnswered))) state = state with { Handoff = false };
            cablesNow[path] = state;
        }
        // A dongle that answered this poll already replaced the kept reading with its own (viaCable cleared).
        if (cables.Any(p => cablesNow[p].Handoff == false) && viaCable.Remove(NanoDongle))
        {
            last.Remove(NanoDongle);
            Note($"    {NanoDongle}'s kept reading came from a 12FF cable that is not on its icon: dropped");
        }
    }
    private static bool NanoControl(HidDeviceInfo x) => x.UsagePage == 0xff02 && x.Usage == 2;
    private (string Path, (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff) State, bool Pending) NanoCableStep(
        HidDeviceInfo d, (string Path, long? Answered)? dongle,
        Dictionary<string, (long Seen, double SeenAt, string? Dongle, bool Eligible, bool? Handoff)> cablesNow, long poll)
    {
        string path = Convert.ToHexString(d.Path);
        var state = cablesNow[path];   // NanoCablesSeen tracked (and ended folds for) every 12FF control path; d is one of them
        bool sameDongle = dongle is { } at && at.Path == state.Dongle, dongleAnswered = dongle is { Answered: long a } && a == poll;
        if (state.Handoff is null && dongleAnswered && state.Eligible && sameDongle)
        {
            if (monotonic() - state.SeenAt <= NanoOverlapSeconds) return (path, state, true);
            state = state with { Handoff = false };
            Note($"    {NanoDongle} still answers {NanoOverlapSeconds:0} s after this cable appeared: another mouse; the cable keeps its own icon");
        }
        cablesNow[path] = state;
        return (path, state, false);
    }
    /// <summary>The order ids are asked in, per vendor: cables first, then receivers and the rest,
    /// then the HandoffCables ids (#761 review) and the NANO dongle's cable (#544 review), each group in table order.</summary>
    private static int PollOrder(string key) => HandoffCables.Contains(key) || key == NanoCable ? 2 : ReceiverOf.ContainsKey(key) ? 0 : 1;
    private static string MvText(int? mv) => mv?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "None";

    /// <summary>3554:FB40, shared by IO (Red Square) Aurora Pro / Ergo Pro mouse receivers and BY
    /// keyboard receivers.</summary>
    public const ushort IoFb40Pid = 0xfb40;
    /// <summary>The IO mouse receiver layout, from BatteryHub 1.1.4 src/drivers/kysona.cpp
    /// IsIoMouseFb40 @ 1f964ae1 (GPL-3.0; clean-room port): interface 1 has FF02:0002 with 17-byte
    /// input and output reports and an FF04:0002 collection with only an 8-byte feature report.
    /// BY keyboards use 20-byte or larger FF02 reports. Unknown lengths never match, so no
    /// mouse frame reaches a keyboard receiver.</summary>
    private HidDeviceInfo? IoFb40Control(IReadOnlyList<HidDeviceInfo> mine, CancellationToken token)
    {
        HidDeviceInfo? control = null, feature = null;
        foreach (var d in mine)
        {
            if (d.VendorId != 0x3554 || d.InterfaceNumber != 1 || d.Usage != 2) continue;
            if (d.UsagePage == 0xff02 && compx.QueryReportLengths(d.Path, token) is { Input: 17, Output: 17 })
            {
                if (control is not null) return null;
                control = d;
            }
            if (d.UsagePage == 0xff04 && compx.QueryReportLengths(d.Path, token) is { Input: 0, Output: 0, Feature: 8 })
            {
                if (feature is not null) return null;
                feature = d;
            }
        }
        if (control is null || feature is null) return null;
        if (!string.Equals(control.SerialNumber, feature.SerialNumber, StringComparison.OrdinalIgnoreCase)) return null;
        var parent = InterfaceStem(control.Path);
        return parent is not null && string.Equals(parent, InterfaceStem(feature.Path), StringComparison.OrdinalIgnoreCase)
            ? control : null;
    }

    // Only pair sibling Windows HID collections. Ignore the collection number in
    // MI_01&ColXX and its four-digit ordinal, never the USB instance identifier.
    private static string? InterfaceStem(byte[] path)
    {
        string[] fields = System.Text.Encoding.UTF8.GetString(path).Split('#');
        if (fields.Length != 4 || !fields[1].StartsWith("vid_3554&pid_fb40&mi_01&col", StringComparison.OrdinalIgnoreCase)
            || fields[1].Length != "vid_3554&pid_fb40&mi_01&col00".Length
            || !fields[1][^2..].All(Uri.IsHexDigit)) return null;
        int split = fields[2].LastIndexOf('&');
        if (split <= 0 || split != fields[2].Length - 5 || !fields[2][^4..].All(Uri.IsHexDigit)) return null;
        return fields[2][..split];
    }
}
