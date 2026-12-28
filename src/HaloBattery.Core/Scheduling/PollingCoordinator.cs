using HaloBattery.Core.Abstractions;
using HaloBattery.Core.Diagnostics;
using HaloBattery.Core.Providers;
using HaloBattery.Core.Transport;

namespace HaloBattery.Core.Scheduling;

/// <param name="DeviceKey">Optional receiver identity, for a provider instance scoped to one dongle.
/// A stateful provider instance must never be registered more than once.</param>
public sealed record PollRegistration(IDeviceProvider Provider, TimeSpan? Interval = null, TimeSpan? Timeout = null, string? DeviceKey = null);
public sealed record PollSnapshot(IReadOnlyList<DeviceStatus> Statuses, IReadOnlyDictionary<string, string> Errors, IReadOnlySet<string> FreshKeys, long Revision = 0)
{
    public IReadOnlyDictionary<string, string> Aliases { get; init; } =
        System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
    public IReadOnlyList<ProviderDiagnostics> Diagnostics { get; init; } = [];
    public IReadOnlyDictionary<string,string> ProviderNamesByDeviceKey { get; init; } =
        System.Collections.ObjectModel.ReadOnlyDictionary<string,string>.Empty;
}

/// <summary>Bounded isolated scheduling derived from halo/polling.py. A timed-out operation keeps its
/// lease until it actually returns; .NET cancellation cannot abort arbitrary unmanaged code.
/// One independent provider instance per dongle permits per-device isolation in later vendor ports.</summary>
public sealed partial class PollingCoordinator : IDisposable
{
    private sealed class Slot(PollRegistration registration, string owner)
    {
        public PollRegistration Registration = registration;
        public readonly string Owner = owner;
        public DeviceStatus[] Statuses = [];
        public Task? Operation;
        public QaTimingCounter PollHeadTiming;
        public CancellationTokenSource? Cancellation;
        public int Failures;
        public double Due;
        public double? LastSample;
        public readonly HidPollInterest Interest = new();
        public long InterfaceGeneration;
        public HashSet<string>? RemovalCandidates;
        public double RemovalUntil;
        public Action<DeviceStatus>? ChargeHandler;
        public Dictionary<string, Providers.Vendors.Razer.BlacksharkChargeReader>? ChargeReaders;
        public DeviceStatus? SignalDuringRead;
        public bool Enabled = true;
        public long AdmissionVersion;
        public string? Error;
        public string[] Diagnostics = [];
        public ProviderDiagnostics DiagnosticSnapshot = new(registration.Provider.Name, Array.Empty<string>());
        public BackgroundSession? Background;
        public IReadOnlyDictionary<string, string> Aliases = System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
        // halo/polling.py _Slot.refresh_interval/refresh_due (#604): optional targeted refresh.
        public double? RefreshInterval;
        public double RefreshDue;
        // #816: a forced pass found every ordinary lease taken. The slot keeps that pass's token and
        // stays forced until it is admitted (by any pass, forced or not), so a freed lease starts it
        // even before it is due, without forcing the other slots again. A cancelled force no longer
        // counts: admission drops cancelled tokens, and the slot stays forced only while one of the
        // forced passes that deferred it is still live (null = not forced). No other path clears it:
        // turning the provider off or on, RequestRefresh and Resume all set Due = 0, which makes the
        // slot due anyway.
        public List<CancellationToken>? ForceTokens;
        // RequestRefresh arrived while this slot's read was in flight. That read began before the
        // hotplug or wake it should observe, and its completion sets the next Due, which used to
        // discard the request for a whole interval. Only the admission of a read of the whole
        // provider clears it (StartLocked), because only such a read starts after the request and
        // samples every device. Until then the slot stays due (ScheduleNextLocked keeps Due = 0),
        // and every read of this slot that retires (a whole read already in flight, a standard-HID
        // read of just the changed collections, a charge confirmation) asks for the re-read once
        // its lease is free. So a targeted probe that wins the retired lease ahead of the re-read
        // cannot consume it.
        public bool RefreshPending;
    }
    private sealed class BackgroundSession(CancellationTokenSource cancellation, long epoch, long admissionVersion)
    {
        public readonly CancellationTokenSource Cancellation = cancellation;
        public readonly CancellationToken Token = cancellation.Token;
        public readonly long Epoch = epoch;
        public readonly long AdmissionVersion = admissionVersion;
        public readonly TaskCompletionSource FirstPublication = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Activity = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public bool Accepting = true, FailureReported;
    }
    private static readonly Dictionary<string, int> Timeouts = new(StringComparer.Ordinal)
    { ["logitech"] = 45, ["xinput"] = 35, ["razer"] = 25, ["turtlebeach"] = 30, ["jbl"] = 15, ["dji"] = 15, ["discovery"] = 10 };
    private static readonly (string, string)[] Conflicts = [("razer", "barracuda"), ("razer", "barracuda_x"), ("pulsar", "gwolves"),
        ("logitech", "astro"), ("logitech", "logitech_centurion"), ("aula_f108", "lofree")];
    private readonly object _gate = new();
    private readonly Slot[] _slots;
    private readonly TimeProvider _time;
    private readonly int _maxConcurrentReaders;
    private readonly HashSet<string> _fresh = new(StringComparer.Ordinal);
    private readonly HashSet<string> _hidDuplicatesLogged = new(StringComparer.Ordinal); // standard-HID copies already reported
    private readonly HashSet<string> _phoneFallbacksLogged = new(StringComparer.Ordinal); // Phone Link fallbacks already reported
    // Informational merge lines ("[HID] ... is read by its own driver", the two "[Phone Link]"
    // fallback lines), each once per key until it stops applying. Invoked under _gate, so a
    // sink must only enqueue: it must not block or call back into this coordinator.
    private readonly Action<string>? _log;
    private bool _suspended, _disposed;
    // halo/polling.py PollingRuntime._refresh_enabled: off while quiet (a full-screen game).
    private bool _refreshEnabled = true;
    private GamePollingPolicy? _game;
    private long _epoch;
    private long _revision;
    // #816: a reader skipped only because every lease was taken is admitted as soon as one frees,
    // not at the caller's next pump; the tray pumps once a second, which capped polling at
    // _maxConcurrentReaders reads per second and starved the readers registered last.
    private bool _deferredForCapacity;
    private CancellationToken _pumpToken;
    /// <summary>Tests only: runs on the retiring read's thread after its lease was released to a
    /// waiting probe and before the re-read its pending refresh asked for is admitted, so a test
    /// can let a waiting probe win that handoff.</summary>
    internal Action? AfterLeaseReleased { get; set; }
    private IReadOnlyList<ProviderDiagnostics> _diagnostics = [];
    public event Action<PollSnapshot>? Updated;
    // Explicit QA snapshot: one identity per actual registry slot, including repeated family names.
    public QaTimingSnapshot[] ProviderPollHeadTimings => _slots.Select(slot =>
        QaTimingProbe.Read(ref slot.PollHeadTiming, slot.Owner)).ToArray();

    public PollingCoordinator(IEnumerable<PollRegistration> registrations, TimeProvider? timeProvider = null, Action<string>? log = null, int maxConcurrentReaders = 8)
    {
        _time = timeProvider ?? TimeProvider.System;
        _log = log;
        if (maxConcurrentReaders is < 1 or > 128)
            throw new ArgumentOutOfRangeException(nameof(maxConcurrentReaders));
        _maxConcurrentReaders = maxConcurrentReaders;
        PollRegistration[] items = registrations.ToArray();
        // Limit concurrent reads, not the number of registered devices or protocol families.
        if (items.Select(r => r.Provider).Distinct(ReferenceEqualityComparer.Instance).Count() != items.Length)
            throw new ArgumentException("Each provider instance can only be registered once.", nameof(registrations));
        foreach (var item in items)
        {
            if (item.Provider is null || string.IsNullOrEmpty(item.Provider.Name) || item.Provider.Name.Length > 64 ||
                item.Interval is { } interval && (interval <= TimeSpan.Zero || interval > TimeSpan.FromDays(1)) ||
                item.Timeout is { } timeout && (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5)))
                throw new ArgumentException("Invalid provider registration.", nameof(registrations));
        }
        _slots = items.Select((item, index) => new Slot(item, item.Provider.Name + ":" + index)).ToArray();
        _diagnostics = Array.AsReadOnly(_slots.Select(slot => slot.DiagnosticSnapshot).ToArray());
        foreach (var slot in _slots)
            if (slot.Registration.Provider is IChargeSignalSource source)
                source.ChargeChanged += slot.ChargeHandler = status => OnChargeSignal(slot, status);
    }

    private double Now => _time.GetTimestamp() / (double)_time.TimestampFrequency;
    public PollSnapshot Snapshot { get { lock (_gate) return SnapshotLocked(); } }
    /// <summary>Copy current state only when its revision is strictly newer than the caller's observation.</summary>
    public PollSnapshot? SnapshotIfNewerThan(long revision)
    {
        lock (_gate) return _revision > revision ? SnapshotLocked() : null;
    }
    private DeviceStatus[][]? _mergedInputs;
    private IReadOnlyList<DeviceStatus>? _mergedStatuses;
    private IReadOnlyDictionary<string,string> _mergedOwners = System.Collections.ObjectModel.ReadOnlyDictionary<string,string>.Empty;

    private IReadOnlyList<DeviceStatus> CopyMergedStatusesLocked()
    {
        bool rebuild = _mergedInputs is null;
        if (!rebuild)
            for (int index = 0; index < _slots.Length; index++)
                if (!ReferenceEquals(_mergedInputs![index], _slots[index].Statuses))
                {
                    rebuild = true;
                    break;
                }
        if (rebuild)
        {
            // Prepare/Validate own these records and dictionaries; status changes replace
            // slot arrays. Keep one private merge until an input changes, bounded by slots.
            _mergedStatuses = DeviceDeduplicator.Merge(_slots.SelectMany(slot => slot.Statuses), _hidDuplicatesLogged,
                _log is null ? null : LogMergeLine, _phoneFallbacksLogged);
            // Merge preserves the owned records. Track the actual winning provider,
            // never infer it from DeviceStatus.Source (which may name a shared protocol).
            // Runtime applies duplicate keys in order, so the final occurrence owns it.
            var referenceOwners=new Dictionary<DeviceStatus,string>(ReferenceEqualityComparer.Instance);
            foreach(var slot in _slots)
                foreach(var candidate in slot.Statuses)referenceOwners.TryAdd(candidate,slot.Registration.Provider.Name);
            var owners=new Dictionary<string,string>(StringComparer.Ordinal);
            foreach(var status in _mergedStatuses)
                if(referenceOwners.TryGetValue(status,out var owner))owners[status.Key]=owner;
            _mergedOwners=new System.Collections.ObjectModel.ReadOnlyDictionary<string,string>(owners);
            _mergedInputs ??= new DeviceStatus[_slots.Length][];
            for (int index = 0; index < _slots.Length; index++)
                _mergedInputs[index] = _slots[index].Statuses;
        }
        // Never expose canonical state: each caller retains its own array and UiParams.
        return _mergedStatuses!.Select(status => status with
            { UiParams = new Dictionary<string, object?>(status.UiParams) }).ToArray();
    }

    private void LogMergeLine(string line)
    {
        // A failing log sink must never cost a snapshot.
        try { _log!(line); }
        catch (Exception error) when (error is not OutOfMemoryException) { }
    }

    private PollSnapshot SnapshotLocked() => new(CopyMergedStatusesLocked(),
        _slots.Where(s => s.Error is not null).ToDictionary(s => s.Owner, s => s.Error!, StringComparer.Ordinal),
        new HashSet<string>(_fresh, StringComparer.Ordinal), _revision)
    {
        Aliases = AliasSnapshotLocked(),
        Diagnostics = _diagnostics,
        ProviderNamesByDeviceKey = _mergedOwners
    };

    // Called only by the completed ordinary poll observer or synchronously by the
    // background producer's publication callback, before its next poll can begin.
    // Report generation never calls a live provider's mutable diagnostic getter.
    private static string[] ReadDiagnostics(IDeviceProvider provider)
    {
        try { return provider.Diagnostics.ToArray(); }
        catch (Exception error) when (error is not OutOfMemoryException and not StackOverflowException)
        { return [$"[{provider.Name}] diagnostics unavailable: {error.GetType().Name}: {error.Message}"]; }
    }

    private IReadOnlyDictionary<string, string> AliasSnapshotLocked()
    {
        if (_fresh.Count == 0 || !_slots.Any(slot => slot.Aliases.Count > 0))
            return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
        var current = _slots.SelectMany(slot => slot.Statuses).ToArray();
        var counts = current.GroupBy(status => status.Key).ToDictionary(group => group.Key, group => group.Count(), StringComparer.Ordinal);
        var candidates = _slots.SelectMany(slot => slot.Aliases.Where(pair =>
                slot.Statuses.Any(status => status.Key == pair.Value && _fresh.Contains(status.Key) && status.Online && !status.PollingStale)))
            .Where(pair => !counts.ContainsKey(pair.Key))
            .GroupBy(pair => pair.Key, StringComparer.Ordinal)
            .Where(group => group.Select(pair => pair.Value).Distinct(StringComparer.Ordinal).Count() == 1)
            .Select(group => group.First()).Where(pair => counts[pair.Value] == 1).ToArray();
        var uniqueTargets = candidates.GroupBy(pair => pair.Value, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).Select(group => group.Key).ToHashSet(StringComparer.Ordinal);
        return candidates.Where(pair => uniqueTargets.Contains(pair.Value))
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.Ordinal);
    }

    private static IReadOnlyDictionary<string, string> ReadAliases(IDeviceProvider provider)
    {
        try
        {
            var source = provider.LegacyKeyAliases;
            if (source is null || source.Count > 256) return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
            if (source.Count == 0) return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
            if (source.Any(pair => !ValidAliasKey(pair.Key) || !ValidAliasKey(pair.Value) || pair.Key == pair.Value))
                return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
            return new Dictionary<string, string>(source, StringComparer.Ordinal);
        }
        catch (Exception) { return System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty; }
    }
    private static bool ValidAliasKey(string? value) => value is { Length: > 0 and <= 256 } && !value.Any(ch => ch < 32 || ch == 127);

    public Task<PollSnapshot> PollOnceAsync(bool force = false, CancellationToken cancellationToken = default) =>
        PollOnceAsync(force, cancellationToken, only: null);

    // only: admit that one slot and nothing else. A read that honoured a pending refresh re-reads
    // through this, so the request does not wait for the caller's next pump (up to five minutes
    // while quiet) and does not start the other families ahead of their own schedule either.
    private async Task<PollSnapshot> PollOnceAsync(bool force, CancellationToken cancellationToken, Slot? only)
    {
        List<Task> jobs = [];
        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            cancellationToken.ThrowIfCancellationRequested();
            if (_suspended) return SnapshotLocked();
            _pumpToken = cancellationToken;
            // A single-slot pass says nothing about the other slots still waiting for a lease.
            if (only is null) _deferredForCapacity = false;
            // #816: readers a forced pass left waiting for a lease first, then most overdue first
            // (registry order among equals), so a full set of leases can only delay a reader, never
            // skip the same readers on every pump. A force whose caller has cancelled it is dropped
            // here, at admission, before it can order or start anything.
            foreach (Slot slot in _slots) DropCancelledForceLocked(slot);
            foreach (Slot slot in _slots.OrderBy(slot => slot.ForceTokens is null).ThenBy(AdmissionDueLocked))
            {
                if (only is not null && !ReferenceEquals(slot, only)) continue;
                if (!slot.Enabled) continue;
                if (force && slot.Failures == 0 && slot.Background is { Accepting: true } && slot.Registration.Provider is IBackgroundDeviceProvider active)
                    SignalRefresh(active);
                bool forced = force || slot.ForceTokens is not null;
                if (slot.Operation is not null || (Now < slot.Due && !RefreshDueLocked(slot) && (!forced || slot.Failures > 0))) continue;
                if (ConflictingReaderLocked(slot)) continue;
                bool watch = slot.Registration.Provider is IBackgroundDeviceProvider && slot.Failures < 3;
                // Long-lived watches have independent slot leases. Bound ordinary readers,
                // including timed-out native calls, without queuing work behind a stuck call.
                // A freed lease admits deferred slots at once (RetireAsync); deadlines start on admission.
                if (!watch && AtCapacityLocked())
                {
                    _deferredForCapacity = true;
                    if (force) DeferForcedLocked(slot, cancellationToken);
                    continue;
                }
                jobs.Add(StartLocked(slot, watch, cancellationToken));
            }
        }
        await Task.WhenAll(jobs).WaitAsync(cancellationToken).ConfigureAwait(false);
        return Snapshot;
    }

    private bool ConflictingReaderLocked(Slot slot) => _slots.Any(other =>
        !ReferenceEquals(other, slot) && other.Operation is not null &&
        (SameReceiver(slot, other) || Conflict(slot.Registration.Provider.Name, other.Registration.Provider.Name)));

    private bool AtCapacityLocked() =>
        _slots.Count(other => other.Operation is not null && other.Background is null) >= _maxConcurrentReaders;

    private Task StartLocked(Slot slot, bool watch, CancellationToken cancellationToken,
        IReadOnlySet<(ushort Vid, ushort Pid)>? interfaces = null, ChargeProbe? charge = null)
    {
        slot.SignalDuringRead = null;
        if (charge is null) slot.ForceTokens = null;
        // #892 meets the USB/HID event probes here: the pump and ProbeAsync both admit through
        // StartLocked. Only a read of the whole provider starts after a pending RequestRefresh and
        // so answers it; this is the only place the flag is cleared. A charge confirmation, or a
        // standard-HID read of just the changed collections, leaves the flag set, also when it
        // took the lease the honouring read just retired, and ObserveAsync/RetireAsync then give
        // the slot its one full re-read.
        if (charge is null && !(interfaces is not null && slot.Registration.Provider is HidBatteryProvider))
            slot.RefreshPending = false;
        slot.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        if (watch && slot.Registration.Provider is IBackgroundDeviceProvider background)
        {
            var session = new BackgroundSession(slot.Cancellation, _epoch, slot.AdmissionVersion);
            slot.Background = session;
            var watcher = Task.Run(() =>
            {
                using var scope = slot.Interest.Enter();
                return background.WatchAsync(update => BackgroundPublished(slot, session, update), session.Cancellation.Token);
            }, CancellationToken.None);
            slot.Operation = watcher;
            var start = ObserveBackgroundStartAsync(slot, session);
            _ = ObserveBackgroundLifetimeAsync(slot, session, watcher);
            return start;
        }
        // Invoke on a worker even for providers whose async method blocks before its first await.
        var native = Task.Run(() =>
        {
            long started = QaTimingProbe.Begin(ref slot.PollHeadTiming);
            try
            {
                using var scope = slot.Interest.Enter();
                if (charge is not null)
                    return charge.Reader.Owner.ConfirmChargeAsync(charge.Reader, charge.Charging, slot.Cancellation.Token);
                return interfaces is not null && slot.Registration.Provider is HidBatteryProvider standard
                    ? standard.PollInterfacesAsync(interfaces, slot.Cancellation.Token)
                    : slot.Registration.Provider.PollAsync(slot.Cancellation.Token);
            }
            finally { QaTimingProbe.End(ref slot.PollHeadTiming, started); }
        }, CancellationToken.None);
        slot.Operation = native;
        return ObserveAsync(slot, native, slot.Cancellation, _epoch, slot.AdmissionVersion, interfaces, charge);
    }

    // #816: a forced pass deferred this slot for capacity. Its token joins the still-live tokens of
    // earlier forced passes (the pass dropped the cancelled ones on entry), so cancelling the newer
    // force leaves an older live one in effect. Each token is kept once: that bounds the list while
    // one caller keeps forcing, and it has no other effect.
    private static void DeferForcedLocked(Slot slot, CancellationToken token)
    {
        var tokens = slot.ForceTokens ??= [];
        if (!tokens.Contains(token)) tokens.Add(token);
    }

    // Drops the tokens of cancelled forced passes; the slot stays forced while one is still live.
    private static void DropCancelledForceLocked(Slot slot)
    {
        if (slot.ForceTokens is not { } tokens) return;
        tokens.RemoveAll(pending => pending.IsCancellationRequested);
        if (tokens.Count == 0) slot.ForceTokens = null;
    }

    // halo/polling.py pump (#604): an opted-in provider is polled again once its own refresh
    // interval has passed since its last successful poll, never while one is in flight (the
    // caller already skips running slots), never while refresh is off (quiet) or the provider
    // is disabled, and never ahead of a failure backoff.
    private double AdmissionDueLocked(Slot slot) => RefreshDueLocked(slot) ? Math.Min(slot.Due, slot.RefreshDue) : slot.Due;

    private bool RefreshDueLocked(Slot slot) => _refreshEnabled && slot.Failures == 0 &&
        slot.RefreshInterval is not null && Now >= slot.RefreshDue;

    /// <summary>The provider's own refresh request, or null unless it is a finite 2.5..60 s
    /// (halo/polling.py worker: `2.5 <= interval <= 60`).</summary>
    public static double? ValidRefreshInterval(double? interval) =>
        interval is double value && double.IsFinite(value) && value >= 2.5 && value <= 60 ? value : null;

    private static double? ReadRefreshInterval(IDeviceProvider provider)
    {
        // Optional metadata is read on the observer, outside the coordinator lock.
        if (provider is not IRefreshIntervalProvider refreshing) return null;
        try { return ValidRefreshInterval(refreshing.RefreshInterval); }
        catch (Exception) { return null; }
    }

    /// <summary>halo/polling.py configure(refresh=...): the app turns targeted receiver refresh
    /// off while quiet (a full-screen game) and back on afterwards.</summary>
    public void SetRefreshEnabled(bool enabled) { lock (_gate) _refreshEnabled = enabled; }
    public bool RefreshEnabled { get { lock (_gate) return _refreshEnabled; } }

    // One provider may read several devices in one transaction. Only its most urgent
    // device shortens that slot's deadline. No unrelated readers are woken.
    private void ScheduleNextLocked(Slot slot)
    {
        if (slot.LastSample is not double observed || slot.Failures != 0) return;
        double normal = slot.Registration.Interval?.TotalSeconds ?? Config.ConfigStore.DefaultPollIntervalSeconds;
        double delay = normal;
        if (_game is not null)
        {
            delay = Math.Max(300, normal);
            foreach (var status in slot.Statuses)
                delay = Math.Min(delay, _game.IntervalSeconds(status, normal));
        }
        slot.Due = observed + delay;
        // A single follow-up through the normal lease, including in games. A
        // standard HID scan would touch unrelated devices, and a background
        // watch already owns its reader. Those confirm on their next sample.
        if (slot.Registration.Provider is not (HidBatteryProvider or IBackgroundDeviceProvider))
            foreach (var row in slot.Statuses)
                if (row.VerifyFullAt is double due) slot.Due = Math.Min(slot.Due, due);
        // #892: a refresh requested during a read stays due until a whole read is admitted. A
        // charge confirmation or a cable probe that took the lease first, a passive charge signal,
        // or a game/interval change must not move it to the next interval.
        if (slot.RefreshPending) slot.Due = 0;
    }

    public void SetGamePolling(GamePollingPolicy? policy)
    {
        lock (_gate)
        {
            if (ReferenceEquals(_game, policy)) return;
            _game = policy;
            _refreshEnabled = policy is null;
            foreach (Slot slot in _slots) ScheduleNextLocked(slot);
        }
    }

    public bool HasDueReader()
    {
        lock (_gate)
        {
            double now = Now;
            foreach (Slot slot in _slots)
                if (slot.Enabled && slot.Operation is null && (now >= slot.Due || RefreshDueLocked(slot))) return true;
            return false;
        }
    }

    private static bool SameReceiver(Slot a, Slot b) => a.Registration.DeviceKey is { Length: > 0 } key && key == b.Registration.DeviceKey;
    private static bool Conflict(string a, string b) => Conflicts.Any(pair => pair == (a, b) || pair == (b, a));

    private async Task ObserveAsync(Slot slot, Task<IReadOnlyList<DeviceStatus>> operation, CancellationTokenSource cancellation, long epoch, long admissionVersion,
        IReadOnlySet<(ushort Vid, ushort Pid)>? interfaces, ChargeProbe? charge)
    {
        // Never run the observer synchronously inside the admission lock.
        await Task.Yield();
        string? error = null;
        DeviceStatus[]? values = null;
        IReadOnlyDictionary<string, string>? aliases = null;
        string[]? diagnostics = null;
        double? refresh = null;
        try
        {
            var timeout = slot.Registration.Timeout ?? TimeSpan.FromSeconds(Timeouts.GetValueOrDefault(slot.Registration.Provider.Name, 20));
            var result = await operation.WaitAsync(timeout, _time, cancellation.Token).ConfigureAwait(false);
            values = Prepare(slot.Registration.Provider, result);
            aliases = ReadAliases(slot.Registration.Provider);
            refresh = ReadRefreshInterval(slot.Registration.Provider);
        }
        catch (Exception failure)
        {
            error = ErrorText(failure);
            _ = CancelSafelyAsync(cancellation);
        }
        // A timeout/cancellation does not complete an unmanaged operation. Its
        // diagnostic list remains owned by that operation until it really exits.
        if (operation.IsCompleted) diagnostics = ReadDiagnostics(slot.Registration.Provider);
        PollSnapshot? changed = null;
        bool refreshHonoured = false;
        lock (_gate)
        {
            bool admitted = !_disposed && !_suspended && epoch == _epoch && slot.Enabled && slot.AdmissionVersion == admissionVersion;
            if (admitted && charge is not null)
            {
                if (error is null && !cancellation.IsCancellationRequested)
                    changed = ConfirmChargeLocked(slot, charge, values);
            }
            else if (admitted)
            {
                if (diagnostics is not null) slot.Diagnostics = diagnostics;
                HashSet<string>? fresh = null;
                if (values is not null && error is null)
                {
                    if (interfaces is not null && slot.Registration.Provider is HidBatteryProvider)
                    {
                        // Replace only the addressed collections. Absence removes a detached
                        // device, but neither removes nor refreshes its unrelated neighbours.
                        fresh = values.Select(s => s.Key).ToHashSet(StringComparer.Ordinal);
                        var targets = interfaces.Select(d => HidBatteryProvider.Key(d.Vid, d.Pid)).ToHashSet(StringComparer.Ordinal);
                        values = values.Concat(slot.Statuses.Where(s => !targets.Contains(s.Key))).Take(256).ToArray();
                    }
                    if (slot.SignalDuringRead is { } signal)
                        ApplyCharge(values, signal);
                }
                slot.SignalDuringRead = null;
                changed = CompleteLocked(slot, values, aliases, error, fresh,
                    partialRead: interfaces is not null && slot.Registration.Provider is HidBatteryProvider);
                if (slot.Registration.Provider is Providers.Vendors.RazerProvider razer)
                    SyncChargeReadersLocked(slot, error is null ? razer : null);
                if (error is null)
                {
                    // halo/polling.py: refresh_due = now + (refresh_interval or 0) after each accepted poll.
                    slot.RefreshInterval = refresh;
                    slot.RefreshDue = Now + (refresh ?? 0);
                }
                if (slot.RefreshPending)
                {
                    // One immediate re-read for the request this read could not have seen. A
                    // failure keeps its count; only this single retry skips the backoff delay,
                    // as RequestRefresh does for an idle slot. The flag stays set until a whole
                    // read is admitted: a waiting interface probe can take the freed lease first,
                    // and its completion must ask for the re-read again.
                    slot.Due = 0;
                    refreshHonoured = true;
                }
            }
        }
        if (changed is not null) Publish(changed);
        // Await late native completion only in a detached cleanup observer, never blocking peers or shutdown.
        _ = RetireAsync(slot, operation, cancellation, refreshHonoured);
    }

    private async Task RetireAsync(Slot slot, Task operation, CancellationTokenSource cancellation, bool refreshHonoured = false)
    {
        try { await operation.ConfigureAwait(false); } catch (Exception) { /* observed above, or deliberately discarded late result */ }
        bool admitMore;
        CancellationToken token;
        lock (_gate)
        {
            if (ReferenceEquals(slot.Operation, operation))
            {
                slot.Operation = null; slot.Cancellation = null;
                // A request that arrived after this read was already observed (it timed out, but its
                // native call still held the lease) set Due = 0 itself; nothing could admit the slot
                // until now. Start that read too. The same holds for a cable probe or a charge
                // confirmation that took this lease from the read that honoured the request.
                // Admission of the whole read clears the flag, so it is one read.
                refreshHonoured |= slot.RefreshPending;
            }
            // #892 + the USB/HID event probes (PollingCoordinator.Interfaces.cs): both run once the
            // lease is free, the pending-refresh re-read below and a probe waiting for this lease;
            // each still takes it only through StartLocked's capacity and conflict checks.
            ReaderReleasedLocked();
            // Disposed or suspended: PollOnceAsync admits nothing. Only ordinary leases retire here.
            admitMore = _deferredForCapacity;
            token = _pumpToken;
        }
        cancellation.Dispose();
        AfterLeaseReleased?.Invoke();
        if (token.IsCancellationRequested) return;
        // #816: a lease just freed while due readers waited for one: admit them now. The pass is
        // not forced; a slot a forced pass deferred carries that pass's token in ForceTokens.
        if (admitMore) _ = AdmitDeferredAsync(token);
        // The lease this read held is free now: start the re-read its pending refresh asked for.
        // The full pass above, when there is one, has already considered this slot.
        else if (refreshHonoured) _ = AdmitDeferredAsync(token, slot);
    }

    private async Task AdmitDeferredAsync(CancellationToken token, Slot? only = null)
    {
        try { await PollOnceAsync(false, token, only).ConfigureAwait(false); }
        catch (Exception) { /* disposed, cancelled or a provider failure already recorded on its slot */ }
    }

    private static DeviceStatus[] Prepare(IDeviceProvider provider, IReadOnlyList<DeviceStatus>? result, bool checkHealth = true)
    {
        if (result is null || result.Count > 256 || result.Any(status => status is null || string.IsNullOrEmpty(status.Key)))
            throw new InvalidDataException("Invalid or oversized provider result.");
        var values = result.Select(Validate).ToArray();
        if (checkHealth && provider is IProviderHealth health && health.ReadErrors.Count > 0)
            throw new IOException(string.Join("; ", health.ReadErrors.Take(8)));
        return values;
    }

    private PollSnapshot CompleteLocked(Slot slot, DeviceStatus[]? values, IReadOnlyDictionary<string, string>? aliases,
        string? error, IReadOnlySet<string>? freshKeys = null, bool isSnapshot = true, bool partialRead = false)
    {
        _revision++;
        if (error is null && values is not null)
            CheckUnpluggedLevels(slot, values, freshKeys);
        // Freshness belongs to this publication, never cached peers. An explicit background
        // projection (phone grace/expiry) may intentionally have no fresh measurements.
        _fresh.Clear();
        if (error is not null)
        {
            slot.Failures++;
            slot.Aliases = System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
            slot.Error = error;
            slot.Due = Now + (slot.Failures >= 3 ? 60 : 5 * Math.Pow(2, slot.Failures - 1));
            slot.Statuses = slot.Statuses.Select(status => status with { Online = false, Charging = false, ChargingKnown = false, Full = false, Asleep = false,
                PollingStale = true, PollingPaused = false, WakeOnInput = false }).ToArray();
        }
        else if (!isSnapshot)
        {
            // Expiry only changes the projection; it neither recovers nor fails another poll.
            slot.Statuses = values!;
            slot.Aliases = aliases!;
        }
        else
        {
            bool recovering = slot.Failures >= 3;
            bool observed = values!.Any(status => Observed(status) && (freshKeys is null || freshKeys.Contains(status.Key)));
            slot.Statuses = recovering ? RecoveryValues(slot.Statuses, values!, freshKeys) : values!;
            slot.Aliases = aliases!;
            if (!recovering || observed)
            {
                slot.Failures = 0;
                slot.Error = null;
                _fresh.UnionWith(slot.Statuses.Where(status => freshKeys is not null ?
                    freshKeys.Contains(status.Key) && Observed(status) : recovering ? Observed(status) : !status.PollingStale && !status.PollingPaused).Select(status => status.Key));
            }
            // A partial HID read must not postpone the ordinary full collection.
            if (!partialRead) slot.LastSample = Now;
            if (recovering && !observed) slot.Due = Now + 60;
            else ScheduleNextLocked(slot);
        }
        slot.DiagnosticSnapshot = new(slot.Registration.Provider.Name, Array.AsReadOnly(slot.Error is null ? slot.Diagnostics :
            slot.Diagnostics.Concat([$"[{slot.Registration.Provider.Name}] {slot.Error}"]).ToArray()));
        _diagnostics = Array.AsReadOnly(_slots.Select(item => item.DiagnosticSnapshot).ToArray());
        return SnapshotLocked();
    }

    private void BackgroundPublished(Slot slot, BackgroundSession session, BackgroundDeviceUpdate update)
    {
        lock (_gate) if (!AdmittedLocked(slot, session)) return;
        DeviceStatus[]? values = null;
        IReadOnlyDictionary<string, string>? aliases = null;
        HashSet<string>? fresh = null;
        string? error = null;
        bool isSnapshot = true;
        string[]? diagnostics = null;
        try
        {
            if (update is null) throw new InvalidDataException("Missing background update.");
            isSnapshot = update.IsSnapshot;
            values = Prepare(slot.Registration.Provider, update.Statuses, update.IsSnapshot);
            if (update.FreshKeys is null || update.FreshKeys.Count > 256) throw new InvalidDataException("Invalid background freshness.");
            fresh = new HashSet<string>(update.FreshKeys, StringComparer.Ordinal);
            if (!update.IsSnapshot && fresh.Count != 0) throw new InvalidDataException("Presentation-only update cannot contain fresh measurements.");
            if (fresh.Any(key => !values.Any(status => status.Key == key))) throw new InvalidDataException("Background freshness has an unknown device.");
            aliases = ReadAliases(slot.Registration.Provider);
            diagnostics = ReadDiagnostics(slot.Registration.Provider);
        }
        catch (Exception failure) { error = ErrorText(failure); }
        PollSnapshot? changed = null;
        lock (_gate)
        {
            if (AdmittedLocked(slot, session))
            {
                if (diagnostics is not null) slot.Diagnostics = diagnostics;
                changed = CompleteLocked(slot, values, aliases, error, fresh, isSnapshot);
                session.FirstPublication.TrySetResult();
                if (isSnapshot)
                {
                    var activity = session.Activity;
                    session.Activity = new(TaskCreationOptions.RunContinuationsAsynchronously);
                    activity.TrySetResult();
                }
            }
        }
        if (changed is not null) Publish(changed);
    }

    private bool AdmittedLocked(Slot slot, BackgroundSession session) => !_disposed && !_suspended && slot.Enabled && session.Epoch == _epoch && session.AdmissionVersion == slot.AdmissionVersion &&
        ReferenceEquals(slot.Background, session) && session.Accepting && !session.Token.IsCancellationRequested;
    private static string ErrorText(Exception failure)
        => ProviderFailureText.Describe(failure);
    private void BackgroundFailed(Slot slot, BackgroundSession session, Exception failure)
    {
        PollSnapshot? changed = null;
        lock (_gate)
        {
            if (!session.FailureReported)
            {
                session.FailureReported = true;
                if (AdmittedLocked(slot, session))
                    changed = CompleteLocked(slot, null, null, ErrorText(failure));
            }
            session.Accepting = false;
            session.FirstPublication.TrySetResult();
        }
        _ = CancelSafelyAsync(session.Cancellation);
        if (changed is not null) Publish(changed);
    }
    private async Task ObserveBackgroundStartAsync(Slot slot, BackgroundSession session)
    {
        await Task.Yield();
        try
        {
            var timeout = slot.Registration.Timeout ?? TimeSpan.FromSeconds(Timeouts.GetValueOrDefault(slot.Registration.Provider.Name, 20));
            await session.FirstPublication.Task.WaitAsync(timeout, _time, session.Token).ConfigureAwait(false);
            _ = ObserveBackgroundActivityAsync(slot, session);
        }
        catch (Exception failure) { BackgroundFailed(slot, session, failure); }
    }
    private async Task ObserveBackgroundActivityAsync(Slot slot, BackgroundSession session)
    {
        try
        {
            var timeout = ((IBackgroundDeviceProvider)slot.Registration.Provider).BackgroundStallTimeout;
            if (timeout <= TimeSpan.Zero || timeout > TimeSpan.FromMinutes(5)) throw new InvalidDataException("Invalid background stall timeout.");
            while (true)
            {
                Task activity;
                lock (_gate)
                {
                    if (!AdmittedLocked(slot, session)) return;
                    activity = session.Activity.Task;
                }
                // A background-only deadline resets on actual native snapshots, not cached UI
                // expiry. Timeout cancels publication but never releases the native lease.
                await activity.WaitAsync(timeout, _time, session.Token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
        catch (Exception failure) { BackgroundFailed(slot, session, failure); }
    }
    private async Task ObserveBackgroundLifetimeAsync(Slot slot, BackgroundSession session, Task operation)
    {
        await Task.Yield();
        try
        {
            await operation.ConfigureAwait(false);
            if (!session.Token.IsCancellationRequested) BackgroundFailed(slot, session, new IOException("Background provider watch ended."));
        }
        catch (Exception failure)
        {
            if (!session.Token.IsCancellationRequested) BackgroundFailed(slot, session, failure);
        }
        finally
        {
            lock (_gate)
            {
                session.Accepting = false;
                session.FirstPublication.TrySetResult();
                if (ReferenceEquals(slot.Operation, operation)) { slot.Operation = null; slot.Cancellation = null; slot.Background = null; }
                ReaderReleasedLocked();
            }
            session.Cancellation.Dispose();
        }
    }
    private void Publish(PollSnapshot snapshot)
    {
        if (Updated is not { } subscribers) return;
        foreach (Action<PollSnapshot> subscriber in subscribers.GetInvocationList())
            try { subscriber(snapshot); } catch (Exception) { /* an observer cannot poison provider ownership */ }
    }
    private static bool Observed(DeviceStatus status) => status.Online && !status.PollingStale && !status.PollingPaused && status.Level is not null;
    private static DeviceStatus[] RecoveryValues(DeviceStatus[] previous, DeviceStatus[] values, IReadOnlySet<string>? freshKeys = null) =>
        values.Where(status => Observed(status) && (freshKeys is null || freshKeys.Contains(status.Key))).Concat(previous.Where(s => s.Level is not null)).Concat(previous).Concat(values)
            .DistinctBy(s => s.Key).Take(256).ToArray();
    private static DeviceStatus Validate(DeviceStatus value) => value.Level is < 0 or > 100
        ? value with { Level = null, Approx = "", UiMessage = "", UiParams = new Dictionary<string, object?>() }
        : value with { UiParams = new Dictionary<string, object?>(value.UiParams) };

    /// <summary>Disable publication immediately, but retain an in-flight native lease
    /// until actual completion. Re-enabling never creates or replaces provider instances.</summary>
    public int SetProviderEnabled(string name, bool enabled)
    {
        ArgumentException.ThrowIfNullOrEmpty(name);
        List<CancellationTokenSource> cancellations=[];List<IBackgroundDeviceProvider> forget=[];List<ITurnOffAwareProvider> turnedOff=[];PollSnapshot? changed=null;int matched=0;
        lock(_gate)
        {
            ObjectDisposedException.ThrowIf(_disposed,this);
            foreach(var slot in _slots.Where(slot=>slot.Registration.Provider.Name==name))
            {
                matched++;
                if(slot.Enabled==enabled)continue;
                slot.Enabled=enabled;slot.AdmissionVersion++;slot.LastSample=null;slot.Due=0;slot.Failures=0;slot.Error=null;
                slot.RemovalCandidates = null;
                if(slot.Background is { } session)
                {
                    session.Accepting=false;session.FirstPublication.TrySetResult();session.Activity.TrySetResult();
                }
                if(slot.Cancellation is { } active)cancellations.Add(active);
                // A finished lease leaves no token to cancel; the provider forgets its readings itself.
                if(!enabled && slot.Registration.Provider is IBackgroundDeviceProvider background)forget.Add(background);
                // An ordinary reader can keep something open between polls (#952: the Hyzen's Raw Input listener).
                if(!enabled && slot.Registration.Provider is ITurnOffAwareProvider off)turnedOff.Add(off);
                if (!enabled) SyncChargeReadersLocked(slot);
                slot.Statuses=[];slot.Aliases=System.Collections.ObjectModel.ReadOnlyDictionary<string,string>.Empty;
                slot.Diagnostics=[];slot.DiagnosticSnapshot=new(slot.Registration.Provider.Name,Array.Empty<string>());
                _fresh.Clear();_revision++;changed=SnapshotLocked();
            }
            if(changed is not null)
            {
                _diagnostics=Array.AsReadOnly(_slots.Select(slot=>slot.DiagnosticSnapshot).ToArray());
                changed=SnapshotLocked();
            }
        }
        // Callbacks may enter provider/native code. Never invoke them under admission lock.
        foreach(var active in cancellations)_=CancelSafelyAsync(active);
        foreach(var background in forget)ForgetSafely(background);
        foreach(var off in turnedOff)TurnOffSafely(off);
        if(changed is not null)Publish(changed);
        return matched;
    }
    public bool IsProviderEnabled(string name)
    {lock(_gate)return _slots.Any(slot=>slot.Registration.Provider.Name==name && slot.Enabled);}

    public void SetInterval(TimeSpan interval)
    {
        if (interval < TimeSpan.FromSeconds(5) || interval > TimeSpan.FromHours(1)) throw new ArgumentOutOfRangeException(nameof(interval));
        lock (_gate) foreach (var slot in _slots)
        {
            slot.Registration = slot.Registration with { Interval = interval };
            ScheduleNextLocked(slot);
        }
    }
    public void RequestRefresh()
    {
        lock (_gate) foreach (Slot slot in _slots) if (slot.Enabled)
        {
            slot.LastSample = null;
            slot.Due = 0;
            slot.Failures = 0; // Explicit refresh/hotplug resets retry delay, not cached health.
            // An ordinary read still being observed will overwrite Due when it completes.
            if (slot.Operation is not null && slot.Background is null) slot.RefreshPending = true;
            if (slot.Background is { Accepting: true } && slot.Registration.Provider is IBackgroundDeviceProvider background)
                SignalRefresh(background);
        }
    }
    private static void SignalRefresh(IBackgroundDeviceProvider provider)
    { try { provider.RequestBackgroundRefresh(); } catch (Exception) { /* only the next actual observation can change provider health */ } }
    public void Suspend()
    {
        CancellationTokenSource[] cancellations;
        IBackgroundDeviceProvider[] background;
        PollSnapshot? changed = null;
        // Provider instances never change; read the opt-in outside the admission lock.
        var forgetting = _slots.Select(slot => slot.Registration.Provider is IBackgroundDeviceProvider provider && ForgetsSafely(provider)).ToArray();
        lock (_gate)
        {
            _suspended = true; _epoch++; _fresh.Clear(); cancellations = ActiveCancellations();
            background = _slots.Select(slot => slot.Registration.Provider).OfType<IBackgroundDeviceProvider>().ToArray();
            bool cleared = false;
            for (int index = 0; index < _slots.Length; index++)
            {
                _slots[index].RemovalCandidates = null;
                SyncChargeReadersLocked(_slots[index]);
                if (!forgetting[index]) continue;
                var slot = _slots[index];
                slot.Statuses = [];
                slot.Aliases = System.Collections.ObjectModel.ReadOnlyDictionary<string, string>.Empty;
                slot.Diagnostics = [];
                slot.DiagnosticSnapshot = new(slot.Registration.Provider.Name, Array.Empty<string>());
                slot.Error = null;
                cleared = true;
            }
            if (cleared)
            {
                _diagnostics = Array.AsReadOnly(_slots.Select(slot => slot.DiagnosticSnapshot).ToArray());
                _revision++;
                changed = SnapshotLocked();
            }
        }
        foreach (var cancellation in cancellations) _ = CancelSafelyAsync(cancellation);
        // Sleep ends every listening session; nothing heard before it is shown after it.
        foreach (var provider in background) ForgetSafely(provider);
        if (changed is not null) Publish(changed);
    }
    private static void ForgetSafely(IBackgroundDeviceProvider provider)
    { try { provider.ForgetReadings(); } catch (Exception) { /* the next lease still starts its own session */ } }
    private static void TurnOffSafely(ITurnOffAwareProvider provider)
    { try { provider.TurnedOff(); } catch (Exception) { /* the next poll after turning it on starts its own session */ } }
    private static bool ForgetsSafely(IBackgroundDeviceProvider provider)
    { try { return provider.ForgetsReadings; } catch (Exception) { return false; } }
    public void Resume()
    {
        lock (_gate) { _suspended = false; foreach (Slot slot in _slots) { slot.LastSample = null; slot.Due = 0; slot.Failures = 0; } }
    }
    private CancellationTokenSource[] ActiveCancellations() => _slots.Where(s => s.Cancellation is not null).Select(s => s.Cancellation!).ToArray();
    private static async Task CancelSafelyAsync(CancellationTokenSource cancellation)
    { try { await cancellation.CancelAsync().ConfigureAwait(false); } catch (Exception) { /* cancellation callbacks cannot release the retained native lease */ } }
    public void Dispose()
    {
        CancellationTokenSource[] cancellations;
        lock (_gate)
        {
            if (_disposed) return;
            _disposed = true; _epoch++; _fresh.Clear(); cancellations = ActiveCancellations();
            foreach (var slot in _slots) SyncChargeReadersLocked(slot);
        }
        foreach (var slot in _slots)
            if (slot.Registration.Provider is IChargeSignalSource source)
                source.ChargeChanged -= slot.ChargeHandler;
        foreach (var cancellation in cancellations) _ = CancelSafelyAsync(cancellation);
    }
}
